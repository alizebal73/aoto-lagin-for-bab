using System.IO;
using System.Collections.Concurrent;
using System.Diagnostics;
using GameNet.Accounts.Contracts;
using GameNet.Accounts.Security;

namespace GameNet.Accounts.Client;

public sealed class LauncherProcessService : IDisposable
{
    private readonly ConcurrentDictionary<string, Process> _runningProcesses =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _serviceLocks =
        new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public async Task StartAsync(ClientServiceItem service, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(service);

        if (!AccountServiceCatalog.GetClientLaunchers().Any(item => item.Id == service.ServiceId))
        {
            throw new InvalidOperationException("این سرویس در فهرست لانچرهای مجاز برنامه وجود ندارد.");
        }

        var executablePath = service.ExecutablePath;
        if (string.IsNullOrWhiteSpace(executablePath)
            || !Path.IsPathFullyQualified(executablePath)
            || executablePath.StartsWith(@"\\", StringComparison.Ordinal)
            || !executablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("مسیر فایل اجرایی لانچر معتبر یا محلی نیست.");
        }

        if (!File.Exists(executablePath))
        {
            throw new FileNotFoundException(
                $"لانچر {service.DisplayName} در مسیر تنظیم‌شده پیدا نشد.",
                executablePath);
        }

        var expectedPin = new string((service.SignerCertificateSha256 ?? string.Empty)
            .Where(Uri.IsHexDigit)
            .ToArray())
            .ToUpperInvariant();

        if (expectedPin.Length != 64)
        {
            throw new InvalidOperationException("اثر انگشت SHA-256 ناشر برای این لانچر تنظیم نشده است.");
        }

        // WinVerifyTrust uses cache-only verification and never requests Internet revocation data.
        var verified = await Task.Run(
            () => AuthenticodeVerifier.VerifySignerPin(executablePath, expectedPin),
            cancellationToken);

        if (!verified)
        {
            throw new InvalidOperationException(
                "امضای لانچر با گواهی ناشر مورد تأیید مدیر مطابقت ندارد.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        var serviceLock = _serviceLocks.GetOrAdd(service.ServiceId, _ => new SemaphoreSlim(1, 1));
        await serviceLock.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_runningProcesses.TryGetValue(service.ServiceId, out var tracked))
            {
                if (!tracked.HasExited)
                {
                    throw new InvalidOperationException(
                        $"{service.DisplayName} از قبل روی این کامپیوتر در حال اجرا است.");
                }

                _runningProcesses.TryRemove(service.ServiceId, out _);
                tracked.Dispose();
            }

            var processName = Path.GetFileNameWithoutExtension(executablePath);
            var externalInstances = Process.GetProcessesByName(processName);
            try
            {
                if (externalInstances.Any(process => !process.HasExited))
                {
                    throw new InvalidOperationException(
                        $"{service.DisplayName} از قبل خارج از کلاینت باز است. ابتدا آن را ببند و از لانچر گیم‌نت اجرا کن.");
                }
            }
            finally
            {
                foreach (var process in externalInstances) process.Dispose();
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                WorkingDirectory = Path.GetDirectoryName(executablePath)!,
                UseShellExecute = false,
                CreateNoWindow = false
            };

            // No username, password, OTP, clipboard or command-line credential is used.
            var started = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"اجرای {service.DisplayName} توسط ویندوز آغاز نشد.");

            started.EnableRaisingEvents = true;
            _runningProcesses[service.ServiceId] = started;

            started.Exited += (_, _) =>
            {
                if (_runningProcesses.TryGetValue(service.ServiceId, out var current)
                    && ReferenceEquals(current, started)
                    && _runningProcesses.TryRemove(service.ServiceId, out var removed))
                {
                    removed.Dispose();
                }
            };
        }
        finally
        {
            serviceLock.Release();
        }
    }

    public async Task StopAsync(
        string serviceId,
        CancellationToken cancellationToken = default)
    {
        if (_disposed) return;
        if (!_serviceLocks.TryGetValue(serviceId, out var serviceLock)) return;

        await serviceLock.WaitAsync(cancellationToken);
        try
        {
            if (!_runningProcesses.TryRemove(serviceId, out var process))
            {
                return;
            }

            try
            {
                if (process.HasExited) return;

                // First request a normal window close. If the manager revoked access,
                // force-stop the process tree after a short grace period.
                try
                {
                    _ = process.CloseMainWindow();
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // Fall through to the bounded wait and force-stop path.
                }

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));

                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        if (!process.HasExited)
                        {
                            process.Kill(entireProcessTree: true);
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        // The process exited between the state check and Kill.
                    }

                    await process.WaitForExitAsync(CancellationToken.None);
                }
            }
            finally
            {
                process.Dispose();
            }
        }
        finally
        {
            serviceLock.Release();
        }
    }

    public async Task StopAllAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) return;

        var serviceIds = _runningProcesses.Keys.ToArray();
        foreach (var serviceId in serviceIds)
        {
            await StopAsync(serviceId, cancellationToken);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (var pair in _runningProcesses)
        {
            if (_runningProcesses.TryRemove(pair.Key, out var process))
            {
                process.Dispose();
            }
        }

        foreach (var gate in _serviceLocks.Values) gate.Dispose();
        _serviceLocks.Clear();
    }
}
