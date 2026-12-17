namespace GameNet.Accounts.Contracts;

public sealed record ServiceCatalogResponse(
    IReadOnlyList<ServiceCatalogItem> Services);

public sealed record ServiceCatalogItem(
    string Id,
    string DisplayName,
    string Category,
    bool IsClientLaunchable,
    bool SupportsEmailMfa,
    string Readiness);

public sealed record HealthResponse(
    string Status,
    string Product,
    string Version,
    DateTimeOffset CheckedAtUtc);

public sealed record ApiError(
    string Code,
    string Message);
