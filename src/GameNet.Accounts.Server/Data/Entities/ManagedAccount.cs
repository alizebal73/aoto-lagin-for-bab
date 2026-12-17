namespace GameNet.Accounts.Server.Data.Entities;

/// <summary>
/// Only non-sensitive routing/operational metadata remains queryable.
/// Display name, login name, passwords, recovery details, notes and MFA settings
/// belong in the authenticated encrypted record.
/// </summary>
public sealed class ManagedAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ServiceId { get; set; } = string.Empty;
    public byte[] EncryptedRecord { get; set; } = [];
    public int SecretKeyVersion { get; set; }
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
