using GameNet.Accounts.Server.Services;
using Xunit;

namespace GameNet.Accounts.Server.Tests;

public sealed class ClientSessionManagerTests
{
    [Fact]
    public void TryStart_AllowsSessionsUpToConfiguredLimitAcrossDevices()
    {
        var manager = new ClientSessionManager();
        var now = DateTimeOffset.UtcNow;
        var accountId = Guid.NewGuid();

        var first = manager.TryStart(Guid.NewGuid(), Guid.NewGuid(), accountId, "steam", 2, now);
        var second = manager.TryStart(Guid.NewGuid(), Guid.NewGuid(), accountId, "steam", 2, now.AddSeconds(1));

        Assert.True(first.Started);
        Assert.True(second.Started);
        Assert.Equal(2, second.ActiveSessions);
    }

    [Fact]
    public void TryStart_RejectsSessionAboveConfiguredAccountLimit()
    {
        var manager = new ClientSessionManager();
        var now = DateTimeOffset.UtcNow;
        var accountId = Guid.NewGuid();

        manager.TryStart(Guid.NewGuid(), Guid.NewGuid(), accountId, "steam", 1, now);
        var rejected = manager.TryStart(Guid.NewGuid(), Guid.NewGuid(), accountId, "steam", 1, now.AddSeconds(1));

        Assert.False(rejected.Started);
        Assert.True(rejected.AtCapacity);
        Assert.Equal(1, rejected.ActiveSessions);
    }

    [Fact]
    public void TryStart_IsIdempotentForSameSessionAndDevice()
    {
        var manager = new ClientSessionManager();
        var now = DateTimeOffset.UtcNow;
        var sessionId = Guid.NewGuid();
        var deviceId = Guid.NewGuid();
        var accountId = Guid.NewGuid();

        var first = manager.TryStart(sessionId, deviceId, accountId, "steam", 1, now);
        var retry = manager.TryStart(sessionId, deviceId, accountId, "steam", 1, now.AddSeconds(1));

        Assert.True(first.Started);
        Assert.True(retry.Started);
        Assert.False(retry.AtCapacity);
        Assert.Equal(1, manager.GetActiveCount(accountId, now.AddSeconds(2)));
    }

    [Fact]
    public void TryStart_DoesNotAllowSessionIdToMoveToAnotherDevice()
    {
        var manager = new ClientSessionManager();
        var now = DateTimeOffset.UtcNow;
        var sessionId = Guid.NewGuid();

        manager.TryStart(sessionId, Guid.NewGuid(), Guid.NewGuid(), "steam", 1, now);
        var attempt = manager.TryStart(sessionId, Guid.NewGuid(), Guid.NewGuid(), "steam", 1, now.AddSeconds(1));

        Assert.False(attempt.Started);
        Assert.False(attempt.AtCapacity);
    }

    [Fact]
    public void RenewForDevice_RejectsRevokedAssignmentAndOtherDevice()
    {
        var manager = new ClientSessionManager();
        var now = DateTimeOffset.UtcNow;
        var device = Guid.NewGuid();
        var otherDevice = Guid.NewGuid();
        var account = Guid.NewGuid();
        var session = Guid.NewGuid();

        manager.TryStart(session, device, account, "steam", 1, now);

        var wrongDevice = manager.RenewForDevice(
            otherDevice, [session], [new ClientSessionAssignmentLimit(device, account, "steam", 1)], now.AddSeconds(1));
        var revoked = manager.RenewForDevice(
            device, [session], [], now.AddSeconds(2));

        Assert.Empty(wrongDevice);
        Assert.Empty(revoked);
        Assert.Equal(0, manager.GetActiveCount(account, now.AddSeconds(3)));
    }

    [Fact]
    public void RenewForDevice_ExpiresNewestLeaseAfterAccountLimitIsReduced()
    {
        var manager = new ClientSessionManager();
        var now = DateTimeOffset.UtcNow;
        var account = Guid.NewGuid();
        var oldestDevice = Guid.NewGuid();
        var newestDevice = Guid.NewGuid();
        var oldestSession = Guid.NewGuid();
        var newestSession = Guid.NewGuid();

        manager.TryStart(oldestSession, oldestDevice, account, "steam", 2, now);
        manager.TryStart(newestSession, newestDevice, account, "steam", 2, now.AddSeconds(1));

        var renewed = manager.RenewForDevice(
            oldestDevice,
            [oldestSession],
            [
                new ClientSessionAssignmentLimit(oldestDevice, account, "steam", 1),
                new ClientSessionAssignmentLimit(newestDevice, account, "steam", 1)
            ],
            now.AddSeconds(2));

        Assert.Contains(oldestSession, renewed);
        Assert.Equal(1, manager.GetActiveCount(account, now.AddSeconds(3)));
        Assert.Empty(manager.RenewForDevice(
            newestDevice,
            [newestSession],
            [new ClientSessionAssignmentLimit(oldestDevice, account, "steam", 1), new ClientSessionAssignmentLimit(newestDevice, account, "steam", 1)],
            now.AddSeconds(4)));
    }

    [Fact]
    public void ExpiredLease_DoesNotConsumeCapacity()
    {
        var manager = new ClientSessionManager();
        var now = DateTimeOffset.UtcNow;
        var account = Guid.NewGuid();

        manager.TryStart(Guid.NewGuid(), Guid.NewGuid(), account, "steam", 1, now);
        var next = manager.TryStart(
            Guid.NewGuid(),
            Guid.NewGuid(),
            account,
            "steam",
            1,
            now.Add(ClientSessionManager.LeaseLifetime).AddSeconds(1));

        Assert.True(next.Started);
        Assert.Equal(1, next.ActiveSessions);
    }

    [Fact]
    public void End_OnlyRemovesSessionForOwningDevice()
    {
        var manager = new ClientSessionManager();
        var device = Guid.NewGuid();
        var session = Guid.NewGuid();
        var account = Guid.NewGuid();

        manager.TryStart(session, device, account, "steam", 1, DateTimeOffset.UtcNow);

        Assert.False(manager.End(Guid.NewGuid(), session));
        Assert.True(manager.End(device, session));
        Assert.Equal(0, manager.GetActiveCount(account, DateTimeOffset.UtcNow));
    }
    [Fact]
    public void TryStart_IdempotentRetryDoesNotKeepNewestSessionAfterLimitIsReduced()
    {
        var manager = new ClientSessionManager();
        var now = DateTimeOffset.UtcNow;
        var account = Guid.NewGuid();
        var oldestSession = Guid.NewGuid();
        var newestSession = Guid.NewGuid();
        var oldestDevice = Guid.NewGuid();
        var newestDevice = Guid.NewGuid();

        manager.TryStart(oldestSession, oldestDevice, account, "steam", 2, now);
        manager.TryStart(newestSession, newestDevice, account, "steam", 2, now.AddSeconds(1));

        var newestRetry = manager.TryStart(newestSession, newestDevice, account, "steam", 1, now.AddSeconds(2));
        var oldestRetry = manager.TryStart(oldestSession, oldestDevice, account, "steam", 1, now.AddSeconds(3));

        Assert.False(newestRetry.Started);
        Assert.True(newestRetry.AtCapacity);
        Assert.True(oldestRetry.Started);
        Assert.Equal(1, manager.GetActiveCount(account, now.AddSeconds(4)));
    }

    [Fact]
    public void ClearAllAndRevokeDevice_RemoveOnlyExpectedLeases()
    {
        var manager = new ClientSessionManager();
        var now = DateTimeOffset.UtcNow;
        var device = Guid.NewGuid();
        var otherDevice = Guid.NewGuid();
        var account = Guid.NewGuid();

        manager.TryStart(Guid.NewGuid(), device, account, "steam", 3, now);
        manager.TryStart(Guid.NewGuid(), device, account, "epic-games", 3, now);
        manager.TryStart(Guid.NewGuid(), otherDevice, account, "steam", 3, now);

        Assert.Equal(2, manager.RevokeDevice(device));
        Assert.Equal(1, manager.GetActiveCount(account, now.AddSeconds(1)));
        Assert.Equal(1, manager.ClearAll());
        Assert.Equal(0, manager.GetActiveCount(account, now.AddSeconds(2)));
    }

}
