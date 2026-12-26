using System.IO;
using System.Collections.Concurrent;
using System.Diagnostics;
using GameNet.Accounts.Contracts;
using GameNet.Accounts.Security;

namespace GameNet.Accounts.Client;

public sealed class LauncherProcessService : IDisposable
{
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly ConcurrentDictionary<string, WindowsProcessTree> _runningTrees =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _serviceLocks =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Guid> _runningSessionIds =
        new(StringComparer.OrdinalIgnoreCase);
    private ClientApiClient? _apiClient;
    private ClientDeviceIdentity? _identity;
    private bool _disposed;
    private volatile bool _shutdownRequested;

    public async Task StartAsync(
        ClientServiceItem service,
        ClientApiClient apiClient,
        ClientDeviceIdentity identity,
        CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken);
        try
        {
            await StartCoreAsync(service, apiClient, identity, cancellationToken);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private async Task StartCoreAsync(
        ClientServiceItem service,
        ClientApiClient apiClient,
        ClientDeviceIdentity identity,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_shutdownRequested)
        {
            throw new InvalidOperationException("کلاینت در حال خروج است و اجرای لانچر جدید مجاز نیست.");
        }

        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(identity);
        _apiClient = apiClient;
        _identity = identity;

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
            if (_shutdownRequested)
            {
                throw new InvalidOperationException("کلاینت در حال خروج است و اجرای لانچر جدید مجاز نیست.");
            }

            if (_runningTrees.TryGetValue(service.ServiceId, out var tracked))
            {
                if (tracked.ActiveProcessCount > 0)
                {
                    throw new InvalidOperationException(
                        $"{service.DisplayName} از قبل روی این کامپیوتر یا در یکی از بازی‌های وابسته در حال اجرا است.");
                }

                if (_runningTrees.TryRemove(service.ServiceId, out var exitedTree))
                {
                    exitedTree.Dispose();

                    // The process monitor may not yet have released the previous
                    // lease when a customer immediately relaunches the same service.
                    // Release it before asking the server for a new concurrency slot.
                    if (_runningSessionIds.TryRemove(service.ServiceId, out var exitedSessionId))
                    {
                        await ReleaseRemoteSessionAsync(
                            apiClient, identity, exitedSessionId, cancellationToken);
                    }
                }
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

            // Reserve the server-side account/session slot before starting the process.
            // If managed process-tree creation fails, release the lease immediately.
            var sessionId = Guid.NewGuid();
            WindowsProcessTree? startedTree = null;
            try
            {
                await apiClient.StartSessionAsync(identity, service.ServiceId, sessionId, cancellationToken);
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_shutdownRequested)
                {
                    throw new InvalidOperationException("کلاینت در حال خروج است و اجرای لانچر جدید مجاز نیست.");
                }

                startedTree = WindowsProcessTree.Start(executablePath);
                _runningTrees[service.ServiceId] = startedTree;
                _runningSessionIds[service.ServiceId] = sessionId;
                _ = MonitorProcessTreeAsync(
                    service.ServiceId,
                    startedTree,
                    apiClient,
                    identity,
                    sessionId);
            }
            catch
            {
                if (startedTree is not null)
                {
                    if (_runningTrees.TryRemove(service.ServiceId, out var trackedTree))
                        trackedTree.Dispose();
                    else
                        startedTree.Dispose();
                }

                _runningSessionIds.TryRemove(service.ServiceId, out _);
                await ReleaseRemoteSessionAsync(apiClient, identity, sessionId, cancellationToken);
                throw;
            }
        }
        finally
        {
            serviceLock.Release();
        }
    }

    private async Task MonitorProcessTreeAsync(
        string serviceId,
        WindowsProcessTree tree,
        ClientApiClient apiClient,
        ClientDeviceIdentity identity,
        Guid sessionId)
    {
        var serviceLock = _serviceLocks.GetOrAdd(serviceId, _ => new SemaphoreSlim(1, 1));
        while (true)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500));
            var releaseRemoteSession = false;

            await serviceLock.WaitAsync();
            try
            {
                // StopAsync uses this same lock. If it failed to terminate the process,
                // it restores the tree before releasing the lock and this monitor keeps running.
                if (!_runningTrees.TryGetValue(serviceId, out var current)
                    || !ReferenceEquals(current, tree))
                {
                    return;
                }

                int activeProcesses;
                try
                {
                    activeProcesses = tree.ActiveProcessCount;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    continue;
                }

                if (activeProcesses > 0) continue;

                if (_runningTrees.TryRemove(serviceId, out var completedTree)
                    && ReferenceEquals(completedTree, tree))
                {
                    completedTree.Dispose();
                    if (_runningSessionIds.TryGetValue(serviceId, out var trackedSessionId)
                        && trackedSessionId == sessionId)
                    {
                        _runningSessionIds.TryRemove(serviceId, out _);
                        releaseRemoteSession = true;
                    }
                }
            }
            finally
            {
                serviceLock.Release();
            }

            if (releaseRemoteSession)
            {
                await ReleaseRemoteSessionAsync(apiClient, identity, sessionId);
            }

            return;
        }
    }

    public async Task<bool> StopAsync(
        string serviceId,
        CancellationToken cancellationToken = default)
    {
        if (_disposed) return true;
        if (!_serviceLocks.TryGetValue(serviceId, out var serviceLock))
        {
            await ReleaseSessionIfPresentAsync(serviceId, cancellationToken);
            return true;
        }

        await serviceLock.WaitAsync(cancellationToken);
        try
        {
            if (!_runningTrees.TryRemove(serviceId, out var tree))
            {
                await ReleaseSessionIfPresentAsync(serviceId, cancellationToken);
                return true;
            }

            var process = tree.RootProcess;
            var keepTracking = false;
            try
            {
                if (process.HasExited) return true;

                try
                {
                    _ = process.CloseMainWindow();
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // Fall through to the bounded wait and force-stop path.
                }
                catch (InvalidOperationException)
                {
                    return true;
                }

                using var gracefulTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                gracefulTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                try
                {
                    await process.WaitForExitAsync(gracefulTimeout.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        if (!process.HasExited) process.Kill(entireProcessTree: true);
                    }
                    catch (InvalidOperationException)
                    {
                        if (process.HasExited) return true;
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        if (process.HasExited) return true;
                        _runningTrees[serviceId] = tree;
                        keepTracking = true;
                        return false;
                    }

                    using var forcedTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    forcedTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                    try
                    {
                        await process.WaitForExitAsync(forcedTimeout.Token);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        if (process.HasExited) return true;
                        _runningTrees[serviceId] = tree;
                        keepTracking = true;
                        return false;
                    }
                }

                // Closing the Job Object terminates any remaining child game processes.
                return true;
            }
            finally
            {
                if (!keepTracking)
                {
                    tree.Dispose();
                    await ReleaseSessionIfPresentAsync(serviceId, cancellationToken);
                }
            }
        }
        finally
        {
            serviceLock.Release();
        }
    }

    public IReadOnlyList<ClientSessionReference> GetActiveSessions() =>
        _runningSessionIds
            .Select(item => new ClientSessionReference(item.Key, item.Value))
            .ToArray();

    private async Task ReleaseSessionIfPresentAsync(string serviceId, CancellationToken cancellationToken)
    {
        if (_runningSessionIds.TryRemove(serviceId, out var sessionId))
        {
            await ReleaseRemoteSessionAsync(_apiClient, _identity, sessionId, cancellationToken);
        }
    }

    private static async Task ReleaseRemoteSessionAsync(
        ClientApiClient? apiClient,
        ClientDeviceIdentity? identity,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        if (apiClient is null || identity is null || sessionId == Guid.Empty)
        {
            return;
        }

        try
        {
            await apiClient.EndSessionAsync(identity, sessionId, cancellationToken);
        }
        catch
        {
            // The server lease expires automatically if release cannot be delivered.
        }
    }

    public void PreventNewLaunches() => _shutdownRequested = true;

    public async Task<bool> StopAllAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken);
        try
        {
            if (_disposed) return true;

            var allStopped = true;
            var serviceIds = _runningTrees.Keys
                .Union(_runningSessionIds.Keys, StringComparer.OrdinalIgnoreCase)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            foreach (var serviceId in serviceIds)
            {
                if (!await StopAsync(serviceId, cancellationToken)) allStopped = false;
            }

            return allStopped;
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Closing every Job Object is a final safety net if the application exits unexpectedly.
        foreach (var pair in _runningTrees)
        {
            if (_runningTrees.TryRemove(pair.Key, out var tree)) tree.Dispose();
        }

        // Monitor tasks may still be in their short delay before observing that their
        // process tree was removed. Keep these small semaphores alive until those tasks
        // exit; disposing them here would race their next WaitAsync call.
    }

}
