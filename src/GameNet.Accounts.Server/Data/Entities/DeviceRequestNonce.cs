namespace GameNet.Accounts.Server.Data.Entities;

/// <summary>Short-lived anti-replay marker; only a digest of the nonce is stored.</summary>
public sealed class DeviceRequestNonce
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DeviceId { get; set; }
    public byte[] NonceHash { get; set; } = [];
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
