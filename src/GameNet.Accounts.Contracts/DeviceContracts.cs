namespace GameNet.Accounts.Contracts;

public sealed record DeviceCreateRequest(
    string StationCode,
    string DisplayName,
    string? StaticIpAddress);

public sealed record DeviceUpdateRequest(
    string DisplayName,
    string? StaticIpAddress,
    bool IsEnabled);

public sealed record DeviceSummary(
    Guid Id,
    string StationCode,
    string DisplayName,
    string? StaticIpAddress,
    bool IsEnabled,
    bool IsOnline,
    bool IsEnrolled,
    DateTimeOffset? LastSeenAtUtc,
    DateTimeOffset? EnrolledAtUtc,
    DateTimeOffset CreatedAtUtc);

/// <summary>
/// Enrollment token is returned exactly once when the manager creates or rotates it.
/// The server stores only a SHA-256 hash of the token.
/// </summary>
public sealed record DeviceEnrollmentResponse(
    DeviceSummary Device,
    string EnrollmentToken,
    DateTimeOffset ExpiresAtUtc);

public sealed record DeviceListResponse(
    IReadOnlyList<DeviceSummary> Devices);

public sealed record AssignmentCreateRequest(
    Guid DeviceId,
    string ServiceId,
    Guid AccountId,
    int MaxConcurrentSessions = 1);

public sealed record AssignmentUpdateRequest(
    Guid AccountId,
    int MaxConcurrentSessions = 1);

public sealed record AccountAssignmentSummary(
    Guid Id,
    Guid DeviceId,
    string StationCode,
    string DeviceDisplayName,
    Guid AccountId,
    string AccountDisplayName,
    string ServiceId,
    bool IsEnabled,
    DateTimeOffset UpdatedAtUtc,
    int MaxConcurrentSessions);

public sealed record AssignmentListResponse(
    IReadOnlyList<AccountAssignmentSummary> Assignments);
