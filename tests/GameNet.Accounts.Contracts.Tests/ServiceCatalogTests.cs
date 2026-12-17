using GameNet.Accounts.Contracts;
using Xunit;

namespace GameNet.Accounts.Contracts.Tests;

public sealed class ServiceCatalogTests
{
    [Fact]
    public void Catalog_HasUniqueStableIds()
    {
        var ids = AccountServiceCatalog.GetAll()
            .Select(item => item.Id)
            .ToArray();

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("steam", "Steam")]
    [InlineData("EPIC-GAMES", "Epic Games")]
    [InlineData("zula", "Zula")]
    public void Find_IsCaseInsensitive(string id, string expectedName)
    {
        Assert.Equal(expectedName, AccountServiceCatalog.Find(id)?.DisplayName);
    }

    [Fact]
    public void Mailboxes_AreNotClientLaunchers()
    {
        var launchers = AccountServiceCatalog.GetClientLaunchers();

        Assert.DoesNotContain(launchers, item => item.Category == ServiceCategory.Mailbox);
        Assert.Contains(launchers, item => item.Id == "steam");
        Assert.Contains(launchers, item => item.Id == "epic-games");
        Assert.Contains(launchers, item => item.Id == "zula");
    }
}
