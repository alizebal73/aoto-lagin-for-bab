using GameNet.Accounts.Security;

namespace GameNet.Accounts.Server.Services;

/// <summary>
/// Owns the currently unlocked vault key in server memory and applies an idle lock.
/// The manager never persists plaintext key material.
/// </summary>
public sealed class VaultSessionManager : IDisposable
{
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(5);
    private readonly object _sync = new();
    private VaultSession? _session;
    private DateTimeOffset? _lastActivityUtc;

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

    public void Replace(VaultSession newSession)
    {
        ArgumentNullException.ThrowIfNull(newSession);

        lock (_sync)
        {
            _session?.Dispose();
            _session = newSession;
            _lastActivityUtc = DateTimeOffset.UtcNow;
        }
    }

    /// <summary>
    /// Returns the active session and renews its idle window for an authenticated local operation.
    /// </summary>
    public VaultSession? Acquire()
    {
        lock (_sync)
        {
            LockIfIdleCore(DateTimeOffset.UtcNow);
            if (_session is null)
            {
                return null;
            }

            _lastActivityUtc = DateTimeOffset.UtcNow;
            return _session;
        }
    }

    public void Lock()
    {
        lock (_sync)
        {
            _session?.Dispose();
            _session = null;
            _lastActivityUtc = null;
        }
    }

    public void LockIfIdle()
    {
        lock (_sync)
        {
            LockIfIdleCore(DateTimeOffset.UtcNow);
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
            _session.Dispose();
            _session = null;
            _lastActivityUtc = null;
        }
    }

    public void Dispose()
    {
        Lock();
        GC.SuppressFinalize(this);
    }
}
