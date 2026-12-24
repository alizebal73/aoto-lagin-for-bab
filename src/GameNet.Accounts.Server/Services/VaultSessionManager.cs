using System.Security.Cryptography;
using System.Text;
using GameNet.Accounts.Security;

namespace GameNet.Accounts.Server.Services;

/// <summary>
/// Owns the vault key in server memory and issues a short-lived, in-memory admin capability.
/// The capability is rotated whenever the vault is opened and cleared when locked or idle.
/// </summary>
public sealed class VaultSessionManager : IDisposable
{
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(5);
    private readonly object _sync = new();
    private VaultSession? _session;
    private byte[]? _adminTokenHash;
    private DateTimeOffset? _lastActivityUtc;
    private long _generation;

    public bool IsUnlocked
    {
        get
        {
            lock (_sync)
            {
                LockIfIdleCore(DateTimeOffset.UtcNow);
                return _session is not null;
            }
        }
    }

    /// <summary>
    /// Changes whenever the vault is replaced or locked. Grants are tied to
    /// this generation so a lock/unlock cycle invalidates older permissions.
    /// </summary>
    public long Generation
    {
        get
        {
            lock (_sync)
            {
                LockIfIdleCore(DateTimeOffset.UtcNow);
                return _generation;
            }
        }
    }

    public string Replace(VaultSession newSession)
    {
        ArgumentNullException.ThrowIfNull(newSession);

        lock (_sync)
        {
            _session?.Dispose();
            ClearAdminTokenCore();

            _session = newSession;
            _lastActivityUtc = DateTimeOffset.UtcNow;
            _generation = unchecked(_generation + 1);

            var tokenBytes = RandomNumberGenerator.GetBytes(32);
            try
            {
                var token = Convert.ToBase64String(tokenBytes);
                _adminTokenHash = SHA256.HashData(tokenBytes);
                return token;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(tokenBytes);
            }
        }
    }

    public VaultSession? Acquire(string? adminToken)
    {
        lock (_sync)
        {
            LockIfIdleCore(DateTimeOffset.UtcNow);
            if (!ValidateAdminTokenCore(adminToken))
            {
                return null;
            }

            _lastActivityUtc = DateTimeOffset.UtcNow;
            return _session;
        }
    }

    public (VaultSession? Session, long Generation) AcquireWithGeneration(string? adminToken)
    {
        lock (_sync)
        {
            LockIfIdleCore(DateTimeOffset.UtcNow);
            if (!ValidateAdminTokenCore(adminToken))
            {
                return (null, _generation);
            }

            _lastActivityUtc = DateTimeOffset.UtcNow;
            return (_session, _generation);
        }
    }

    /// <summary>
    /// Server-internal access path for a previously approved grant. The vault
    /// generation is rechecked under the same lock used by vault lock/replace.
    /// </summary>
    public VaultSession? AcquireForGrant(long expectedGeneration)
    {
        lock (_sync)
        {
            LockIfIdleCore(DateTimeOffset.UtcNow);
            if (_session is null || _generation != expectedGeneration)
            {
                return null;
            }

            _lastActivityUtc = DateTimeOffset.UtcNow;
            return _session;
        }
    }

    public bool TryLock(string? adminToken)
    {
        lock (_sync)
        {
            LockIfIdleCore(DateTimeOffset.UtcNow);
            if (!ValidateAdminTokenCore(adminToken))
            {
                return false;
            }

            LockCore();
            return true;
        }
    }

    public void Lock()
    {
        lock (_sync)
        {
            LockCore();
        }
    }

    public void LockIfIdle()
    {
        lock (_sync)
        {
            LockIfIdleCore(DateTimeOffset.UtcNow);
        }
    }

    private bool ValidateAdminTokenCore(string? token)
    {
        if (_session is null || _adminTokenHash is null || string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        byte[]? candidate = null;
        byte[]? candidateHash = null;

        try
        {
            candidate = Convert.FromBase64String(token);
            if (candidate.Length != 32)
            {
                return false;
            }

            candidateHash = SHA256.HashData(candidate);
            return CryptographicOperations.FixedTimeEquals(_adminTokenHash, candidateHash);
        }
        catch (FormatException)
        {
            return false;
        }
        finally
        {
            if (candidate is not null)
            {
                CryptographicOperations.ZeroMemory(candidate);
            }

            if (candidateHash is not null)
            {
                CryptographicOperations.ZeroMemory(candidateHash);
            }
        }
    }

    private void LockIfIdleCore(DateTimeOffset now)
    {
        if (_session is null || _lastActivityUtc is null)
        {
            return;
        }

        if (now - _lastActivityUtc.Value >= IdleTimeout)
        {
            LockCore();
        }
    }

    private void LockCore()
    {
        _session?.Dispose();
        _session = null;
        _lastActivityUtc = null;
        _generation = unchecked(_generation + 1);
        ClearAdminTokenCore();
    }

    private void ClearAdminTokenCore()
    {
        if (_adminTokenHash is not null)
        {
            CryptographicOperations.ZeroMemory(_adminTokenHash);
            _adminTokenHash = null;
        }
    }

    public void Dispose()
    {
        Lock();
        GC.SuppressFinalize(this);
    }
}
