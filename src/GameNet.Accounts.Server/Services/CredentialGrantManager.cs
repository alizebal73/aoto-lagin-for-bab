namespace GameNet.Accounts.Server.Services;

/// <summary>
/// Manager-approved, one-use credential permissions held only in server memory.
/// Each grant is bound to one device, service, account and vault generation.
/// A server restart or vault lock invalidates outstanding grants.
/// </summary>
public sealed class CredentialGrantManager
{
    public static readonly TimeSpan GrantLifetime = TimeSpan.FromSeconds(45);

    private readonly object _sync = new();
    private readonly Dictionary<(Guid DeviceId, string ServiceId), CredentialGrant> _grants = [];

    public CredentialGrant Create(
        Guid deviceId,
        Guid accountId,
        string serviceId,
        long vaultGeneration,
        DateTimeOffset nowUtc)
    {
        if (deviceId == Guid.Empty)
        {
            throw new ArgumentException("Device ID is required.", nameof(deviceId));
        }

        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("Account ID is required.", nameof(accountId));
        }

        if (string.IsNullOrWhiteSpace(serviceId) || serviceId.Length > 80)
        {
            throw new ArgumentException("A valid service ID is required.", nameof(serviceId));
        }

        var normalizedService = serviceId.Trim().ToLowerInvariant();
        var grant = new CredentialGrant(
            Guid.NewGuid(),
            deviceId,
            accountId,
            normalizedService,
            vaultGeneration,
            nowUtc.Add(GrantLifetime));

        lock (_sync)
        {
            RemoveExpiredCore(nowUtc);
            _grants[(deviceId, normalizedService)] = grant;
        }

        return grant;
    }

    /// <summary>
    /// Atomically removes a grant. A grant cannot be consumed twice, after expiry,
    /// or by a different vault generation.
    /// </summary>
    public CredentialGrant? TryConsume(
        Guid deviceId,
        string serviceId,
        long vaultGeneration,
        DateTimeOffset nowUtc)
    {
        if (deviceId == Guid.Empty || string.IsNullOrWhiteSpace(serviceId))
        {
            return null;
        }

        var key = (deviceId, serviceId.Trim().ToLowerInvariant());
        lock (_sync)
        {
            RemoveExpiredCore(nowUtc);
            if (!_grants.Remove(key, out var grant))
            {
                return null;
            }

            return grant.ExpiresAtUtc > nowUtc
                && grant.VaultGeneration == vaultGeneration
                ? grant
                : null;
        }
    }

    public bool Revoke(Guid deviceId, string serviceId)
    {
        if (deviceId == Guid.Empty || string.IsNullOrWhiteSpace(serviceId))
        {
            return false;
        }

        lock (_sync)
        {
            return _grants.Remove((deviceId, serviceId.Trim().ToLowerInvariant()));
        }
    }

    public int RevokeDevice(Guid deviceId)
    {
        if (deviceId == Guid.Empty) return 0;
        lock (_sync)
        {
            var keys = _grants.Keys.Where(key => key.DeviceId == deviceId).ToArray();
            foreach (var key in keys) _grants.Remove(key);
            return keys.Length;
        }
    }

    public int ClearAll()
    {
        lock (_sync)
        {
            var count = _grants.Count;
            _grants.Clear();
            return count;
        }
    }

    private void RemoveExpiredCore(DateTimeOffset nowUtc)
    {
        foreach (var key in _grants
            .Where(item => item.Value.ExpiresAtUtc <= nowUtc)
            .Select(item => item.Key)
            .ToArray())
        {
            _grants.Remove(key);
        }
    }
}

public sealed record CredentialGrant(
    Guid Id,
    Guid DeviceId,
    Guid AccountId,
    string ServiceId,
    long VaultGeneration,
    DateTimeOffset ExpiresAtUtc);
