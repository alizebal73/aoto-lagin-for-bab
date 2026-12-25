namespace GameNet.Accounts.Server.Services;

/// <summary>
/// In-memory leases for customer launcher processes. Leases are tied to the
/// enrolled device, assigned account and service. Expired leases are purged
/// on every operation; a server restart clears all leases and fails closed.
/// </summary>
public sealed class ClientSessionManager
{
    public static readonly TimeSpan LeaseLifetime = TimeSpan.FromSeconds(75);
    public const int MaximumAllowedConcurrentSessions = 16;

    private readonly object _sync = new();
    private readonly Dictionary<Guid, ClientSessionLease> _sessions = [];

    public ClientSessionStartResult TryStart(
        Guid sessionId,
        Guid deviceId,
        Guid accountId,
        string serviceId,
        int maxConcurrentSessions,
        DateTimeOffset nowUtc)
    {
        if (sessionId == Guid.Empty || deviceId == Guid.Empty || accountId == Guid.Empty)
        {
            return ClientSessionStartResult.Invalid;
        }

        if (string.IsNullOrWhiteSpace(serviceId)
            || serviceId.Length > 80
            || maxConcurrentSessions is < 1 or > MaximumAllowedConcurrentSessions)
        {
            return ClientSessionStartResult.Invalid;
        }

        var normalizedService = serviceId.Trim().ToLowerInvariant();
        lock (_sync)
        {
            RemoveExpiredCore(nowUtc);

            if (_sessions.TryGetValue(sessionId, out var existing))
            {
                if (existing.DeviceId != deviceId
                    || existing.AccountId != accountId
                    || !string.Equals(existing.ServiceId, normalizedService, StringComparison.Ordinal))
                {
                    return ClientSessionStartResult.Invalid;
                }

                var renewed = existing with { ExpiresAtUtc = nowUtc.Add(LeaseLifetime) };
                _sessions[sessionId] = renewed;
                return new ClientSessionStartResult(true, false, CountForAccountCore(accountId), maxConcurrentSessions, renewed.ExpiresAtUtc);
            }

            var active = CountForAccountCore(accountId);
            if (active >= maxConcurrentSessions)
            {
                return new ClientSessionStartResult(false, true, active, maxConcurrentSessions, null);
            }

            var lease = new ClientSessionLease(
                sessionId,
                deviceId,
                accountId,
                normalizedService,
                nowUtc,
                nowUtc.Add(LeaseLifetime));
            _sessions.Add(sessionId, lease);

            return new ClientSessionStartResult(true, false, active + 1, maxConcurrentSessions, lease.ExpiresAtUtc);
        }
    }

    public IReadOnlySet<Guid> RenewForDevice(
        Guid deviceId,
        IReadOnlyCollection<Guid> requestedSessionIds,
        IReadOnlyCollection<(Guid AccountId, string ServiceId)> allowedAssignments,
        DateTimeOffset nowUtc)
    {
        if (deviceId == Guid.Empty || requestedSessionIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var allowed = allowedAssignments
            .Select(item => (item.AccountId, Service: item.ServiceId.Trim().ToLowerInvariant()))
            .ToHashSet();

        lock (_sync)
        {
            RemoveExpiredCore(nowUtc);
            var renewed = new HashSet<Guid>();

            foreach (var id in requestedSessionIds.Distinct())
            {
                if (!_sessions.TryGetValue(id, out var lease) || lease.DeviceId != deviceId)
                {
                    continue;
                }

                if (!allowed.Contains((lease.AccountId, lease.ServiceId)))
                {
                    _sessions.Remove(id);
                    continue;
                }

                _sessions[id] = lease with { ExpiresAtUtc = nowUtc.Add(LeaseLifetime) };
                renewed.Add(id);
            }

            return renewed;
        }
    }

    public bool End(Guid deviceId, Guid sessionId)
    {
        if (deviceId == Guid.Empty || sessionId == Guid.Empty)
        {
            return false;
        }

        lock (_sync)
        {
            if (!_sessions.TryGetValue(sessionId, out var lease) || lease.DeviceId != deviceId)
            {
                return false;
            }

            return _sessions.Remove(sessionId);
        }
    }

    public int GetActiveCount(Guid accountId, DateTimeOffset nowUtc)
    {
        lock (_sync)
        {
            RemoveExpiredCore(nowUtc);
            return CountForAccountCore(accountId);
        }
    }

    public IReadOnlyList<ClientSessionLease> GetActiveForDevice(Guid deviceId, DateTimeOffset nowUtc)
    {
        lock (_sync)
        {
            RemoveExpiredCore(nowUtc);
            return _sessions.Values.Where(item => item.DeviceId == deviceId).ToArray();
        }
    }

    private int CountForAccountCore(Guid accountId) =>
        _sessions.Values.Count(item => item.AccountId == accountId);

    private void RemoveExpiredCore(DateTimeOffset nowUtc)
    {
        foreach (var id in _sessions
            .Where(item => item.Value.ExpiresAtUtc <= nowUtc)
            .Select(item => item.Key)
            .ToArray())
        {
            _sessions.Remove(id);
        }
    }
}

public sealed record ClientSessionLease(
    Guid SessionId,
    Guid DeviceId,
    Guid AccountId,
    string ServiceId,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset ExpiresAtUtc);

public sealed record ClientSessionStartResult(
    bool Started,
    bool AtCapacity,
    int ActiveSessions,
    int MaximumSessions,
    DateTimeOffset? ExpiresAtUtc)
{
    public static ClientSessionStartResult Invalid { get; } = new(false, false, 0, 0, null);
}
