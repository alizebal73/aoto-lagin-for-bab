namespace GameNet.Accounts.Server.Data.Entities;

/// <summary>
/// A registered gaming-cafe PC. The station code and optional IP are metadata;
/// the future client identity is established by its enrolled public key/certificate.
/// </summary>
public sealed class ManagedDevice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string StationCode { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? StaticIpAddress { get; set; }
    public string? DeviceCertificateThumbprint { get; set; }
    public byte[]? DevicePublicKey { get; set; }
    public byte[]? EnrollmentTokenHash { get; set; }
    public DateTimeOffset? EnrollmentTokenExpiresAtUtc { get; set; }
    public DateTimeOffset? EnrolledAtUtc { get; set; }
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset? LastSeenAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
