using System.Diagnostics;
using GameNet.Accounts.Contracts;
using GameNet.Accounts.Security;

namespace GameNet.Accounts.Client;

public sealed class LauncherProcessService
{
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

        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = Path.GetDirectoryName(executablePath)!,
            UseShellExecute = false,
            CreateNoWindow = false
        };

        // No username, password, OTP, clipboard or command-line credential is used.
        using var process = Process.Start(startInfo);
        if (process is null)
        {
            throw new InvalidOperationException($"اجرای {service.DisplayName} توسط ویندوز آغاز نشد.");
        }
    }
}
