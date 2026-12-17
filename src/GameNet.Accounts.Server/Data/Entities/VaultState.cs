namespace GameNet.Accounts.Server.Data.Entities;

/// <summary>
/// Singleton persisted vault header. The wrapped vault key is useless without the master password.
/// </summary>
public sealed class VaultState
{
    public short Id { get; set; } = 1;
    public string HeaderJson { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
