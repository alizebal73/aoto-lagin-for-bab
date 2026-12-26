namespace GameNet.Accounts.Contracts;

public sealed record ClientSessionStartRequest(Guid SessionId, string ServiceId);
public sealed record ClientSessionStartResponse(
    Guid SessionId,
    string ServiceId,
    int ActiveSessions,
    int MaximumSessions,
    DateTimeOffset ExpiresAtUtc);

public sealed record ClientSessionHeartbeatRequest(IReadOnlyList<Guid> SessionIds);
public sealed record ClientSessionHeartbeatResponse(
    IReadOnlyList<Guid> RenewedSessionIds,
    DateTimeOffset LeaseExpiresAtUtc);

public sealed record ClientSessionReference(string ServiceId, Guid SessionId);
