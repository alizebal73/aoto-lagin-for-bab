namespace GameNet.Accounts.Contracts;

public sealed record CredentialGrantRequest(Guid DeviceId, string ServiceId);

public sealed record CredentialGrantIssuedResponse(
    Guid GrantId,
    Guid DeviceId,
    string StationCode,
    string ServiceId,
    DateTimeOffset ExpiresAtUtc);

/// <summary>
/// One-use secret response returned only over the pinned TLS channel to the
/// enrolled device after manager approval and launcher login-flow verification.
/// Never persist or log this response.
/// </summary>
public sealed record ClientCredentialResponse(
    string ServiceId,
    string UserName,
    string Password,
    bool EmailMfaEnabled);
