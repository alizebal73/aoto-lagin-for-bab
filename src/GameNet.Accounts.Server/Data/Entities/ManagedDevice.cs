namespace GameNet.Accounts.Server.Data.Entities;

public sealed class ManagedDevice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string StationCode { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string DeviceCertificateThumbprint { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset? LastSeenAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
