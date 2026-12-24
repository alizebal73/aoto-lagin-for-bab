using System.Net;
using System.Text.Json;
using GameNet.Accounts.Contracts;
using GameNet.Accounts.Security;
using GameNet.Accounts.Server.Data;
using GameNet.Accounts.Server.Endpoints;
using GameNet.Accounts.Server.Data.Entities;
using GameNet.Accounts.Server.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(builder.Configuration["Urls"] ?? "http://127.0.0.1:5080");

var connectionString = builder.Configuration.GetConnectionString("GameNet");
if (!string.IsNullOrWhiteSpace(connectionString))
{
    builder.Services.AddDbContextFactory<GameNetDbContext>(options =>
        options.UseNpgsql(connectionString));
}

builder.Services.AddSingleton<VaultSessionManager>();
builder.Services.AddSingleton<DeviceRequestAuthenticator>();
builder.Services.AddHostedService<VaultIdleLockService>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("vault-unlock", limiter =>
    {
        limiter.PermitLimit = 5;
        limiter.Window = TimeSpan.FromMinutes(15);
        limiter.QueueLimit = 0;
        limiter.AutoReplenishment = true;
    });
});

var app = builder.Build();
app.UseRateLimiter();

var dbFactory = app.Services.GetService<IDbContextFactory<GameNetDbContext>>();
if (dbFactory is not null)
{
    await using var startupDb = await dbFactory.CreateDbContextAsync();
    await startupDb.Database.MigrateAsync();
}

app.MapGet("/health/live", () =>
    Results.Json(new HealthResponse(
        "live",
        "GameNet Accounts",
        typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.1.0",
        DateTimeOffset.UtcNow)));

app.MapGet("/health/ready", async (IServiceProvider services) =>
{
    var factory = services.GetService<IDbContextFactory<GameNetDbContext>>();
    if (factory is null)
    {
        return Results.Json(
            new ApiError("database_not_configured", "Database connection is not configured."),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    try
    {
        await using var db = await factory.CreateDbContextAsync();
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

// These management endpoints are intentionally loopback-only.
// Client PCs will later use a separate authenticated LAN API with TLS and device identity.
app.MapAccountEndpoints();
app.MapDeviceEndpoints();
app.MapAssignmentEndpoints();
app.MapClientEndpoints();
app.MapLauncherProfileEndpoints();
app.MapAuditEndpoints();
app.MapBackupEndpoints();

app.MapGet("/api/v1/admin/vault/status", async (
    HttpContext context,
    IServiceProvider services,
    VaultSessionManager sessions) =>
{
    if (!IsLoopback(context))
    {
        return Results.NotFound();
    }

    var factory = services.GetService<IDbContextFactory<GameNetDbContext>>();
    if (factory is null)
    {
        return Results.Json(
            new ApiError("database_not_configured", "Configure the local PostgreSQL connection first."),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    await using var db = await factory.CreateDbContextAsync();
    var initialized = await db.VaultStates
        .AsNoTracking()
        .AnyAsync(item => item.Id == 1);

    return Results.Ok(new VaultStatusResponse(initialized, sessions.IsUnlocked));
});

app.MapPost("/api/v1/admin/vault/setup", async (
    VaultSetupRequest request,
    HttpContext context,
    IServiceProvider services,
    VaultSessionManager sessions) =>
{
    if (!IsLoopback(context))
    {
        return Results.NotFound();
    }

    var factory = services.GetService<IDbContextFactory<GameNetDbContext>>();
    if (factory is null)
    {
        return Results.Json(
            new ApiError("database_not_configured", "Configure the local PostgreSQL connection first."),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    if (string.IsNullOrEmpty(request.MasterPassword))
    {
        return Results.BadRequest(new ApiError("master_password_required", "رمز اصلی را وارد کن."));
    }

    await using var db = await factory.CreateDbContextAsync();
    if (await db.VaultStates.AnyAsync(item => item.Id == 1))
    {
        return Results.Conflict(new ApiError("vault_already_initialized", "گاوصندوق قبلاً ساخته شده است."));
    }

    VaultSession? newSession = null;
    try
    {
        var (header, session) = VaultFactory.Create(request.MasterPassword.AsSpan());
        newSession = session;

        db.VaultStates.Add(new VaultState
        {
            Id = 1,
            HeaderJson = JsonSerializer.Serialize(header),
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync();
        var adminToken = sessions.Replace(newSession);
        newSession = null;

        return Results.Ok(new VaultStatusResponse(
            IsInitialized: true,
            IsUnlocked: true,
            AdminSessionToken: adminToken));
    }
    catch (ArgumentException)
    {
        return Results.BadRequest(new ApiError(
            "invalid_master_password",
            "رمز اصلی باید حداقل ۱۴ نویسه داشته باشد و فقط از فاصله تشکیل نشده باشد."));
    }
    catch (DbUpdateException)
    {
        if (await db.VaultStates.AnyAsync(item => item.Id == 1))
        {
            return Results.Conflict(new ApiError("vault_already_initialized", "گاوصندوق قبلاً ساخته شده است."));
        }

        return Results.Json(
            new ApiError("database_write_failed", "ذخیره اطلاعات گاوصندوق در پایگاه داده انجام نشد."),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    finally
    {
        newSession?.Dispose();
    }
}).RequireRateLimiting("vault-unlock");

app.MapPost("/api/v1/admin/vault/unlock", async (
    VaultUnlockRequest request,
    HttpContext context,
    IServiceProvider services,
    VaultSessionManager sessions) =>
{
    if (!IsLoopback(context))
    {
        return Results.NotFound();
    }

    var factory = services.GetService<IDbContextFactory<GameNetDbContext>>();
    if (factory is null)
    {
        return Results.Json(
            new ApiError("database_not_configured", "Configure the local PostgreSQL connection first."),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    await using var db = await factory.CreateDbContextAsync();
    var state = await db.VaultStates
        .AsNoTracking()
        .SingleOrDefaultAsync(item => item.Id == 1);

    if (state is null)
    {
        return Results.NotFound(new ApiError("vault_not_initialized", "گاوصندوق هنوز ساخته نشده است."));
    }

    try
    {
        var header = JsonSerializer.Deserialize<VaultHeader>(state.HeaderJson);
        if (header is null)
        {
            return Results.Problem(
                title: "Vault metadata is invalid.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        var adminToken = sessions.Replace(VaultFactory.Unlock(header, request.MasterPassword.AsSpan()));
        return Results.Ok(new VaultStatusResponse(
            IsInitialized: true,
            IsUnlocked: true,
            AdminSessionToken: adminToken));
    }
    catch (VaultUnlockException)
    {
        return UnauthorizedResult(new ApiError(
            "vault_unlock_failed",
            "رمز اصلی اشتباه است یا اطلاعات گاوصندوق دست‌کاری شده است."));
    }
    catch (InvalidDataException)
    {
        return Results.Problem(
            title: "Vault metadata is invalid.",
            statusCode: StatusCodes.Status500InternalServerError);
    }
    catch (JsonException)
    {
        return Results.Problem(
            title: "Vault metadata is invalid.",
            statusCode: StatusCodes.Status500InternalServerError);
    }
}).RequireRateLimiting("vault-unlock");

app.MapPost("/api/v1/admin/vault/lock", (
    HttpContext context,
    VaultSessionManager sessions) =>
{
    if (!IsLoopback(context))
    {
        return Results.NotFound();
    }

    var adminToken = context.Request.Headers["X-GameNet-Admin-Session"].ToString();
    if (!sessions.TryLock(adminToken))
    {
        return UnauthorizedResult(new ApiError("admin_session_invalid", "نشست مدیریت معتبر نیست یا منقضی شده است."));
    }

    return Results.Ok(new VaultStatusResponse(IsInitialized: true, IsUnlocked: false));
});

app.MapPost("/api/v1/admin/vault/change-password", async (
    VaultChangePasswordRequest request,
    HttpContext context,
    IServiceProvider services,
    VaultSessionManager sessions) =>
{
    if (!IsLoopback(context))
    {
        return Results.NotFound();
    }

    var adminToken = context.Request.Headers["X-GameNet-Admin-Session"].ToString();
    var activeSession = sessions.Acquire(adminToken);
    if (activeSession is null)
    {
        return UnauthorizedResult(new ApiError("admin_session_invalid", "نشست مدیریت معتبر نیست یا منقضی شده است."));
    }

    var factory = services.GetService<IDbContextFactory<GameNetDbContext>>();
    if (factory is null)
    {
        return Results.Json(
            new ApiError("database_not_configured", "Configure the local PostgreSQL connection first."),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    await using var db = await factory.CreateDbContextAsync();
    var state = await db.VaultStates.SingleOrDefaultAsync(item => item.Id == 1);
    if (state is null)
    {
        return Results.NotFound(new ApiError("vault_not_initialized", "گاوصندوق پیدا نشد."));
    }

    try
    {
        var currentHeader = JsonSerializer.Deserialize<VaultHeader>(state.HeaderJson);
        if (currentHeader is null)
        {
            return Results.Problem(
                title: "Vault metadata is invalid.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        using var verificationSession = VaultFactory.Unlock(
            currentHeader,
            request.CurrentMasterPassword.AsSpan());

        var newHeader = activeSession.ChangeMasterPassword(request.NewMasterPassword.AsSpan());
        state.HeaderJson = JsonSerializer.Serialize(newHeader);
        state.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        return Results.Ok(new VaultStatusResponse(IsInitialized: true, IsUnlocked: true));
    }
    catch (VaultUnlockException)
    {
        return UnauthorizedResult(new ApiError(
            "current_password_invalid",
            "رمز اصلی فعلی درست نیست."));
    }
    catch (ArgumentException)
    {
        return Results.BadRequest(new ApiError(
            "new_password_invalid",
            "رمز اصلی جدید باید حداقل ۱۴ نویسه داشته باشد."));
    }
    catch (JsonException)
    {
        return Results.Problem(
            title: "Vault metadata is invalid.",
            statusCode: StatusCodes.Status500InternalServerError);
    }
});

app.Run();

static bool IsLoopback(HttpContext context)
{
    var address = context.Connection.RemoteIpAddress;
    if (address is null)
    {
        return false;
    }

    return IPAddress.IsLoopback(address)
        || (address.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(address.MapToIPv4()));
}

static IResult UnauthorizedResult(ApiError error) =>
    Results.Json(error, statusCode: StatusCodes.Status401Unauthorized);

public partial class Program
{
}
