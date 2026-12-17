using System.Diagnostics;
using GameNet.Accounts.Contracts;

namespace GameNet.Accounts.Client;

public sealed class LauncherProcessService
{
    private static readonly TimeSpan SignatureCheckTimeout = TimeSpan.FromSeconds(20);

    public async Task StartAsync(ClientServiceItem service, CancellationToken cancellationToken = default)
    {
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

        var scriptPath = Path.Combine(AppContext.BaseDirectory, "scripts", "verify-authenticode-pin.ps1");
        if (!File.Exists(scriptPath))
        {
            throw new FileNotFoundException("اسکریپت بررسی امضای لانچر کنار کلاینت پیدا نشد.", scriptPath);
        }

        await VerifySignatureAsync(scriptPath, executablePath, expectedPin, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = Path.GetDirectoryName(executablePath)!,
            UseShellExecute = false,
            CreateNoWindow = false
        };

        // No username, password, OTP or other credential is passed in the command line.
        using var process = Process.Start(startInfo);
        if (process is null)
        {
            throw new InvalidOperationException($"اجرای {service.DisplayName} توسط ویندوز آغاز نشد.");
        }
    }

    private static async Task VerifySignatureAsync(
        string scriptPath,
        string executablePath,
        string expectedPin,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("RemoteSigned");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(scriptPath);
        startInfo.ArgumentList.Add("-FilePath");
        startInfo.ArgumentList.Add(executablePath);
        startInfo.ArgumentList.Add("-ExpectedSha256");
        startInfo.ArgumentList.Add(expectedPin);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("بررسی امضای دیجیتال لانچر شروع نشد.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SignatureCheckTimeout);

        try
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var stdout = (await stdoutTask).Trim();
            var stderr = (await stderrTask).Trim();

            if (process.ExitCode != 0 || !string.Equals(stdout, "VALID", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(stderr)
                        ? "امضای دیجیتال لانچر معتبر نیست یا با ناشر تأییدشده مدیر تطبیق ندارد."
                        : $"لانچر تأیید نشد: {stderr}");
            }
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) { }
            throw;
        }
    }
}
