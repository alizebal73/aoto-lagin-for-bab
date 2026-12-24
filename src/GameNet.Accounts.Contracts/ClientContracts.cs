namespace GameNet.Accounts.Contracts;

public sealed record ClientEnrollmentRequest(string StationCode, string EnrollmentToken, string PublicKeySpkiBase64);
public sealed record ClientEnrollmentResponse(Guid DeviceId, string StationCode, DateTimeOffset EnrolledAtUtc);
public sealed record ClientServiceItem(string ServiceId, string DisplayName, string ExecutablePath, string SignerCertificateSha256);
public sealed record ClientServiceListResponse(string StationCode, IReadOnlyList<ClientServiceItem> Services);
