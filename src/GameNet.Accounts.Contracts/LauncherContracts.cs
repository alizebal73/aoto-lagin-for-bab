namespace GameNet.Accounts.Contracts;

public sealed record LauncherProfileDraft(string ServiceId, string ExecutablePath, string SignerCertificateSha256);
public sealed record LauncherProfileSummary(string ServiceId, string DisplayName, string ExecutablePath, string SignerCertificateSha256, bool IsEnabled, DateTimeOffset UpdatedAtUtc);
public sealed record LauncherProfileListResponse(IReadOnlyList<LauncherProfileSummary> Profiles);
