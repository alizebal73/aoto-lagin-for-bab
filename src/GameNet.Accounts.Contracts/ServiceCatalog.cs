namespace GameNet.Accounts.Contracts;

/// <summary>
/// Describes a supported provider. Catalog entries are metadata only and do not
/// imply that a launcher integration or credential delivery flow is ready.
/// </summary>
public sealed record ServiceDefinition(
    string Id,
    string DisplayName,
    ServiceCategory Category,
    bool IsClientLaunchable,
    bool SupportsEmailMfa,
    IntegrationReadiness Readiness);

public enum ServiceCategory
{
    GamePlatform = 1,
    Game = 2,
    Mailbox = 3,
    Other = 4
}

public enum IntegrationReadiness
{
    CatalogOnly = 0,
    LauncherReady = 1,
    LoginFlowReady = 2
}

public static class AccountServiceCatalog
{
    private static readonly IReadOnlyList<ServiceDefinition> Definitions =
    [
        new("steam", "Steam", ServiceCategory.GamePlatform, true, true, IntegrationReadiness.CatalogOnly),
        new("epic-games", "Epic Games", ServiceCategory.GamePlatform, true, true, IntegrationReadiness.CatalogOnly),
        new("zula", "Zula", ServiceCategory.Game, true, false, IntegrationReadiness.CatalogOnly),
        new("gmail", "Gmail", ServiceCategory.Mailbox, false, false, IntegrationReadiness.CatalogOnly),
        new("outlook", "Outlook", ServiceCategory.Mailbox, false, false, IntegrationReadiness.CatalogOnly),
        new("yahoo-mail", "Yahoo Mail", ServiceCategory.Mailbox, false, false, IntegrationReadiness.CatalogOnly),
        new("custom", "سرویس دلخواه", ServiceCategory.Other, false, false, IntegrationReadiness.CatalogOnly)
    ];

    public static IReadOnlyList<ServiceDefinition> GetAll() => Definitions;

    public static IReadOnlyList<ServiceDefinition> GetClientLaunchers() =>
        Definitions.Where(item => item.IsClientLaunchable).ToArray();

    public static ServiceDefinition? Find(string? serviceId) =>
        string.IsNullOrWhiteSpace(serviceId)
            ? null
            : Definitions.FirstOrDefault(item =>
                string.Equals(item.Id, serviceId.Trim(), StringComparison.OrdinalIgnoreCase));
}
