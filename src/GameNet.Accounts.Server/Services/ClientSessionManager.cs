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

                var accountSessions = _sessions.Values
                    .Where(item => item.AccountId == accountId)
                    .OrderBy(item => item.StartedAtUtc)
                    .ThenBy(item => item.SessionId)
                    .ToArray();

                foreach (var excess in accountSessions.Skip(maxConcurrentSessions))
                {
                    _sessions.Remove(excess.SessionId);
                }

                if (!_sessions.TryGetValue(sessionId, out existing))
                {
                    return new ClientSessionStartResult(
                        false, true, CountForAccountCore(accountId), maxConcurrentSessions, null);
                }

                var renewed = existing with { ExpiresAtUtc = nowUtc.Add(LeaseLifetime) };
                _sessions[sessionId] = renewed;
                return new ClientSessionStartResult(
                    true, false, CountForAccountCore(accountId), maxConcurrentSessions, renewed.ExpiresAtUtc);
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
        IReadOnlyCollection<ClientSessionAssignmentLimit> allowedAssignments,
        DateTimeOffset nowUtc)
    {
        if (deviceId == Guid.Empty || requestedSessionIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var normalizedAssignments = allowedAssignments
            .Where(item => item.MaxConcurrentSessions is >= 1 and <= MaximumAllowedConcurrentSessions)
            .Select(item => new
            {
                item.DeviceId,
                item.AccountId,
                ServiceId = item.ServiceId.Trim().ToLowerInvariant(),
                item.MaxConcurrentSessions
            })
            .ToArray();

        var allowedDevices = normalizedAssignments
            .Select(item => (item.DeviceId, item.AccountId, item.ServiceId))
            .ToHashSet();

        // The account-wide cap is the strictest active assignment value. The
        // admin UI updates all of them together, while Min also fails closed
        // if older data contains inconsistent limits.
        var maxByAccount = normalizedAssignments
            .GroupBy(item => (item.AccountId, item.ServiceId))
            .ToDictionary(
                group => group.Key,
                group => group.Min(item => item.MaxConcurrentSessions));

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

                if (!allowedDevices.Contains((lease.DeviceId, lease.AccountId, lease.ServiceId))
                    || !maxByAccount.TryGetValue((lease.AccountId, lease.ServiceId), out var maxSessions))
                {
                    _sessions.Remove(id);
                    continue;
                }

                // If the manager reduced the account-wide cap, keep the oldest
                // leases and expire newer ones. All active station assignments
                // carry the same account-wide limit.
                var activeForAccount = _sessions.Values
                    .Where(item => item.AccountId == lease.AccountId)
                    .OrderBy(item => item.StartedAtUtc)
                    .ThenBy(item => item.SessionId)
                    .ToArray();

                if (activeForAccount.Length > maxSessions)
                {
                    foreach (var excess in activeForAccount.Skip(maxSessions))
                    {
                        _sessions.Remove(excess.SessionId);
                    }
                }

                if (!_sessions.ContainsKey(id))
                {
                    continue;
                }

                _sessions[id] = lease with { ExpiresAtUtc = nowUtc.Add(LeaseLifetime) };
                renewed.Add(id);
            }

            return renewed;
        }
    }

    public int RevokeDevice(Guid deviceId)
    {
        if (deviceId == Guid.Empty) return 0;
        lock (_sync)
        {
            var ids = _sessions.Values.Where(item => item.DeviceId == deviceId)
                .Select(item => item.SessionId).ToArray();
            foreach (var id in ids) _sessions.Remove(id);
            return ids.Length;
        }
    }

    public int ClearAll()
    {
        lock (_sync)
        {
            var count = _sessions.Count;
            _sessions.Clear();
            return count;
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


public sealed record ClientSessionAssignmentLimit(
    Guid DeviceId,
    Guid AccountId,
    string ServiceId,
    int MaxConcurrentSessions);
