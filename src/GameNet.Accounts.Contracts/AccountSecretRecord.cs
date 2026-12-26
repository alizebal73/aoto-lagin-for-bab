namespace GameNet.Accounts.Contracts;

/// <summary>
/// Entire sensitive account record. This DTO is only used by the manager API;
/// it must never be returned by client-facing endpoints.
/// </summary>
public sealed record AccountSecretRecord(
    string DisplayName,
    string UserName,
    string Password,
    string? Notes,
    bool EmailMfaEnabled,
    Guid? RecoveryMailboxAccountId);

public sealed record AccountWriteRequest(
    string ServiceId,
    AccountSecretRecord Record);

public sealed record AccountSummary(
    Guid Id,
    string ServiceId,
    string DisplayName,
    string UserName,
    bool EmailMfaEnabled,
    Guid? RecoveryMailboxAccountId,
    bool IsEnabled,
    DateTimeOffset UpdatedAtUtc);

public sealed record AccountListResponse(
    IReadOnlyList<AccountSummary> Accounts);
