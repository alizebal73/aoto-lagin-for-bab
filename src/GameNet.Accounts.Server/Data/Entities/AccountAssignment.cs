namespace GameNet.Accounts.Server.Data.Entities;

public sealed class AccountAssignment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DeviceId { get; set; }
    public Guid AccountId { get; set; }
    public string ServiceId { get; set; } = string.Empty;
    public int MaxConcurrentSessions { get; set; } = 1;
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
