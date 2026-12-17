using GameNet.Accounts.Contracts;
using GameNet.Accounts.Server.Data;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(builder.Configuration["Urls"] ?? "http://127.0.0.1:5080");

var connectionString = builder.Configuration.GetConnectionString("GameNet");
if (!string.IsNullOrWhiteSpace(connectionString))
{
    builder.Services.AddDbContext<GameNetDbContext>(options =>
        options.UseNpgsql(connectionString));
}

var app = builder.Build();

app.MapGet("/health/live", () =>
    Results.Json(new HealthResponse(
        "live",
        "GameNet Accounts",
        typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.1.0",
        DateTimeOffset.UtcNow)));

app.MapGet("/health/ready", async (IServiceScopeFactory scopeFactory) =>
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        return Results.Json(
            new ApiError("database_not_configured", "Database connection is not configured."),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    try
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameNetDbContext>();
        var canConnect = await db.Database.CanConnectAsync();

        return canConnect
            ? Results.Json(new HealthResponse("ready", "GameNet Accounts", "0.1.0", DateTimeOffset.UtcNow))
            : Results.Json(
                new ApiError("database_unavailable", "Database is unavailable."),
                statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    catch (Exception)
    {
        // Do not leak connection strings or provider exception details through health endpoints.
        return Results.Json(
            new ApiError("database_unavailable", "Database is unavailable."),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapGet("/api/v1/catalog/services", () =>
{
    var services = AccountServiceCatalog.GetAll()
        .Select(item => new ServiceCatalogItem(
            item.Id,
            item.DisplayName,
            item.Category.ToString(),
            item.IsClientLaunchable,
            item.SupportsEmailMfa,
            item.Readiness.ToString()))
        .ToArray();

    return Results.Json(new ServiceCatalogResponse(services));
});

app.Run();

public partial class Program
{
}
