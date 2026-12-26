using GameNet.Accounts.Server.Services;
using Xunit;

namespace GameNet.Accounts.Server.Tests;

public sealed class CredentialGrantManagerTests
{
    [Fact]
    public void TryConsume_ReturnsGrantExactlyOnce()
    {
        var manager = new CredentialGrantManager();
        var now = DateTimeOffset.UtcNow;
        var deviceId = Guid.NewGuid();
        var accountId = Guid.NewGuid();

        var grant = manager.Create(deviceId, accountId, "steam", 7, now);
        var first = manager.TryConsume(deviceId, "steam", 7, now.AddSeconds(1));
        var second = manager.TryConsume(deviceId, "steam", 7, now.AddSeconds(2));

        Assert.Equal(grant.Id, first?.Id);
        Assert.Equal(accountId, first?.AccountId);
        Assert.Null(second);
    }

    [Fact]
    public void TryConsume_RejectsDifferentVaultGeneration()
    {
        var manager = new CredentialGrantManager();
        var now = DateTimeOffset.UtcNow;
        var deviceId = Guid.NewGuid();

        manager.Create(deviceId, Guid.NewGuid(), "steam", 7, now);

        Assert.Null(manager.TryConsume(deviceId, "steam", 8, now.AddSeconds(1)));
        Assert.Null(manager.TryConsume(deviceId, "steam", 7, now.AddSeconds(2)));
    }

    [Fact]
    public void TryConsume_RejectsExpiredGrant()
    {
        var manager = new CredentialGrantManager();
        var now = DateTimeOffset.UtcNow;
        var deviceId = Guid.NewGuid();

        manager.Create(deviceId, Guid.NewGuid(), "steam", 7, now);

        Assert.Null(manager.TryConsume(deviceId, "steam", 7, now.Add(CredentialGrantManager.GrantLifetime)));
    }

    [Fact]
    public void Create_ReplacesOlderGrantForSameDeviceAndService()
    {
        var manager = new CredentialGrantManager();
        var now = DateTimeOffset.UtcNow;
        var deviceId = Guid.NewGuid();
        var olderAccountId = Guid.NewGuid();
        var newerAccountId = Guid.NewGuid();

        manager.Create(deviceId, olderAccountId, "steam", 7, now);
        var newer = manager.Create(deviceId, newerAccountId, "STEAM", 7, now.AddSeconds(1));
        var consumed = manager.TryConsume(deviceId, "steam", 7, now.AddSeconds(2));

        Assert.Equal(newer.Id, consumed?.Id);
        Assert.Equal(newerAccountId, consumed?.AccountId);
    }

    [Fact]
    public void TryConsume_IsBoundToDeviceAndService()
    {
        var manager = new CredentialGrantManager();
        var now = DateTimeOffset.UtcNow;
        var deviceId = Guid.NewGuid();

        manager.Create(deviceId, Guid.NewGuid(), "steam", 7, now);

        Assert.Null(manager.TryConsume(Guid.NewGuid(), "steam", 7, now.AddSeconds(1)));
        Assert.Null(manager.TryConsume(deviceId, "epic-games", 7, now.AddSeconds(1)));
        Assert.NotNull(manager.TryConsume(deviceId, "steam", 7, now.AddSeconds(2)));
    }

    [Fact]
    public void Revoke_RemovesOutstandingGrant()
    {
        var manager = new CredentialGrantManager();
        var now = DateTimeOffset.UtcNow;
        var deviceId = Guid.NewGuid();

        manager.Create(deviceId, Guid.NewGuid(), "steam", 7, now);

        Assert.True(manager.Revoke(deviceId, "steam"));
        Assert.Null(manager.TryConsume(deviceId, "steam", 7, now.AddSeconds(1)));
    }
    [Fact]
    public void RevokeDevice_RemovesAllPendingGrantsForThatDevice()
    {
        var manager = new CredentialGrantManager();
        var now = DateTimeOffset.UtcNow;
        var deviceId = Guid.NewGuid();
        var otherDeviceId = Guid.NewGuid();

        manager.Create(deviceId, Guid.NewGuid(), "steam", 7, now);
        manager.Create(deviceId, Guid.NewGuid(), "epic-games", 7, now);
        manager.Create(otherDeviceId, Guid.NewGuid(), "steam", 7, now);

        Assert.Equal(2, manager.RevokeDevice(deviceId));
        Assert.Null(manager.TryConsume(deviceId, "steam", 7, now.AddSeconds(1)));
        Assert.Null(manager.TryConsume(deviceId, "epic-games", 7, now.AddSeconds(1)));
        Assert.NotNull(manager.TryConsume(otherDeviceId, "steam", 7, now.AddSeconds(1)));

        manager.Create(otherDeviceId, Guid.NewGuid(), "zula", 7, now.AddSeconds(2));
        Assert.Equal(1, manager.ClearAll());
        Assert.Null(manager.TryConsume(otherDeviceId, "zula", 7, now.AddSeconds(3)));
    }

}
