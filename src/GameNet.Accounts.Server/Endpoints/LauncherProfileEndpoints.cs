using System.ComponentModel;
using System.Net;
using System.Security.Cryptography;
using GameNet.Accounts.Contracts;
using GameNet.Accounts.Security;
using GameNet.Accounts.Server.Data;
using GameNet.Accounts.Server.Data.Entities;
using GameNet.Accounts.Server.Services;
using Microsoft.EntityFrameworkCore;

namespace GameNet.Accounts.Server.Endpoints;

public static class LauncherProfileEndpoints
{
    private const string AdminSessionHeader = "X-GameNet-Admin-Session";

    public static IEndpointRouteBuilder MapLauncherProfileEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/admin/launcher-profiles");
        group.MapGet("/", ListAsync);
        group.MapPut("/{serviceId}", SaveAsync);
        group.MapDelete("/{serviceId}", DisableAsync);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(HttpContext context, IDbContextFactory<GameNetDbContext>? dbFactory,
        VaultSessionManager sessions, CancellationToken cancellationToken)
    {
        var auth = Authorize(context, sessions);
        if (auth is not null) return auth;
        if (dbFactory is null) return DatabaseNotConfigured();

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.LauncherProfiles.AsNoTracking().OrderBy(x => x.ServiceId).ToListAsync(cancellationToken);
        var profiles = rows.Select(row => new LauncherProfileSummary(
            row.ServiceId, AccountServiceCatalog.Find(row.ServiceId)?.DisplayName ?? row.ServiceId,
            row.ExecutablePath, row.SignerCertificateSha256, row.IsEnabled, row.UpdatedAtUtc)).ToArray();
        return Results.Ok(new LauncherProfileListResponse(profiles));
    }

    private static async Task<IResult> SaveAsync(string serviceId, LauncherProfileDraft request, HttpContext context,
        IDbContextFactory<GameNetDbContext>? dbFactory, VaultSessionManager sessions, CancellationToken cancellationToken)
    {
        var auth = Authorize(context, sessions);
        if (auth is not null) return auth;

        var service = AccountServiceCatalog.Find(serviceId);
        if (service?.IsClientLaunchable != true
            || !string.Equals(serviceId, request.ServiceId, StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new ApiError("launcher_service_invalid", "سرویس لانچر معتبر نیست."));

        var path = request.ExecutablePath?.Trim();
        if (string.IsNullOrWhiteSpace(path) || path.Length > 500
            || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)
            || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new ApiError("launcher_path_invalid", "مسیر باید فایل EXE محلی و کامل باشد."));

        var pin = new string((request.SignerCertificateSha256 ?? string.Empty).Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        if (pin.Length != 64)
            return Results.BadRequest(new ApiError("launcher_signer_pin_invalid", "SHA-256 گواهی ناشر معتبر نیست."));
        if (!File.Exists(path))
            return Results.BadRequest(new ApiError("launcher_file_not_found", "فایل اجرایی روی کیس مدیر پیدا نشد."));

        try
        {
            if (!AuthenticodeVerifier.VerifySignerPin(path, pin))
                return Results.BadRequest(new ApiError("launcher_signer_mismatch", "امضای فایل با گواهی ناشر مطابقت ندارد."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception
            or CryptographicException or PlatformNotSupportedException)
        {
            return Results.BadRequest(new ApiError("launcher_signature_invalid", "امضای Authenticode قابل تأیید نیست."));
        }

        if (dbFactory is null) return DatabaseNotConfigured();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var entity = await db.LauncherProfiles.SingleOrDefaultAsync(x => x.ServiceId == service.Id, cancellationToken);
        if (entity is null)
        {
            entity = new LauncherProfile { ServiceId = service.Id };
            db.LauncherProfiles.Add(entity);
        }

        entity.ExecutablePath = path;
        entity.SignerCertificateSha256 = pin;
        entity.IsEnabled = true;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(new LauncherProfileSummary(entity.ServiceId, service.DisplayName, entity.ExecutablePath,
            entity.SignerCertificateSha256, entity.IsEnabled, entity.UpdatedAtUtc));
    }

    private static async Task<IResult> DisableAsync(string serviceId, HttpContext context,
        IDbContextFactory<GameNetDbContext>? dbFactory, VaultSessionManager sessions, CancellationToken cancellationToken)
    {
        var auth = Authorize(context, sessions);
        if (auth is not null) return auth;
        if (dbFactory is null) return DatabaseNotConfigured();
        var service = AccountServiceCatalog.Find(serviceId);
        if (service?.IsClientLaunchable != true)
            return Results.BadRequest(new ApiError("launcher_service_invalid", "سرویس لانچر معتبر نیست."));
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var profile = await db.LauncherProfiles.SingleOrDefaultAsync(x => x.ServiceId == service.Id, cancellationToken);
        if (profile is null) return Results.NotFound();
        profile.IsEnabled = false;
        profile.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static IResult? Authorize(HttpContext context, VaultSessionManager sessions)
    {
        if (!IsLoopback(context)) return Results.NotFound();
        var token = context.Request.Headers[AdminSessionHeader].ToString();
        return sessions.Acquire(token) is null
            ? Results.Json(new ApiError("admin_session_invalid", "نشست مدیریت معتبر نیست یا منقضی شده است."),
                statusCode: StatusCodes.Status401Unauthorized)
            : null;
    }
    private static IResult DatabaseNotConfigured() =>
        Results.Json(new ApiError("database_not_configured", "پایگاه داده تنظیم نشده است."),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    private static bool IsLoopback(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        return address is not null && (IPAddress.IsLoopback(address)
            || (address.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(address.MapToIPv4())));
    }
}
