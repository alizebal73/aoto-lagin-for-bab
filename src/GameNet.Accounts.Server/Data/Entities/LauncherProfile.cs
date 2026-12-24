namespace GameNet.Accounts.Server.Data.Entities;

public sealed class LauncherProfile
{
    public string ServiceId { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string SignerCertificateSha256 { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
