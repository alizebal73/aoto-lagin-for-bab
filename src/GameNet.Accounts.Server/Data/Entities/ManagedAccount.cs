namespace GameNet.Accounts.Server.Data.Entities;

/// <summary>
/// Account metadata plus an encrypted credential envelope.
/// Plaintext credentials must never be mapped to this entity.
/// </summary>
public sealed class ManagedAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ServiceId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public byte[] EncryptedCredentials { get; set; } = [];
    public int SecretKeyVersion { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool EmailMfaEnabled { get; set; }
    public Guid? RecoveryMailboxAccountId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
