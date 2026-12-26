using System.Net;
using GameNet.Accounts.Contracts;
using GameNet.Accounts.Server.Data;
using GameNet.Accounts.Server.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GameNet.Accounts.Server.Endpoints;

public static class ClientSessionEndpoints
{
    private const int MaximumHeartbeatBatch = 16;

    public static IEndpointRouteBuilder MapClientSessionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/client/me/sessions");
        group.MapPost("/", StartAsync)
            .WithMetadata(new RequestSizeLimitAttribute(64 * 1024));
        group.MapPost("/heartbeat", HeartbeatAsync)
            .WithMetadata(new RequestSizeLimitAttribute(64 * 1024));
        group.MapDelete("/{sessionId:guid}", EndAsync);
        return endpoints;
    }

    private static async Task<IResult> StartAsync(
        ClientSessionStartRequest request,
        HttpContext context,
        DeviceRequestAuthenticator authenticator,
        IDbContextFactory<GameNetDbContext>? dbFactory,
        ClientSessionManager sessions,
        CancellationToken cancellationToken)
    {
        if (!context.Request.IsHttps && !IsLoopback(context))
        {
            return Results.Json(
                new ApiError("https_required", "شروع نشست لانچر فقط با HTTPS امکان‌پذیر است."),
                statusCode: StatusCodes.Status426UpgradeRequired);
        }

        var device = await authenticator.AuthenticateAsync(context, cancellationToken);
        if (device is null)
        {
            return DeviceUnauthorized();
        }

        if (request.SessionId == Guid.Empty
            || AccountServiceCatalog.Find(request.ServiceId) is not { IsClientLaunchable: true } service)
        {
            return Results.BadRequest(new ApiError("session_request_invalid", "شناسه نشست یا سرویس معتبر نیست."));
        }

        if (dbFactory is null)
        {
            return DatabaseNotConfigured();
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var assignment = await db.Assignments.AsNoTracking().SingleOrDefaultAsync(
            item => item.DeviceId == device.DeviceId
                && item.ServiceId == service.Id
                && item.IsEnabled,
            cancellationToken);

        if (assignment is null)
        {
            return Results.Json(
                new ApiError("assignment_required", "این سرویس دیگر به این کامپیوتر تخصیص ندارد."),
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (assignment.MaxConcurrentSessions is < 1 or > ClientSessionManager.MaximumAllowedConcurrentSessions)
        {
            return Results.Conflict(new ApiError("session_limit_invalid", "محدودیت نشست این تخصیص معتبر نیست؛ مدیر باید آن را اصلاح کند."));
        }

        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == assignment.AccountId
                && item.IsEnabled
                && item.ServiceId == assignment.ServiceId,
            cancellationToken);

        if (account is null)
        {
            return Results.Conflict(new ApiError("account_unavailable", "اکانت تخصیص‌یافته دیگر فعال نیست."));
        }

        var profileEnabled = await db.LauncherProfiles.AsNoTracking().AnyAsync(
            item => item.ServiceId == assignment.ServiceId && item.IsEnabled,
            cancellationToken);

        if (!profileEnabled)
        {
            return Results.Conflict(new ApiError("launcher_profile_unavailable", "پروفایل لانچر این سرویس غیرفعال است."));
        }

        var now = DateTimeOffset.UtcNow;
        var accountWideLimit = await db.Assignments.AsNoTracking()
            .Where(item => item.AccountId == account.Id && item.IsEnabled)
            .Select(item => item.MaxConcurrentSessions)
            .MinAsync(cancellationToken);

        var result = sessions.TryStart(
            request.SessionId,
            device.DeviceId,
            account.Id,
            assignment.ServiceId,
            accountWideLimit,
            now);

        if (!result.Started)
        {
            return result.AtCapacity
                ? Results.Conflict(new ApiError(
                    "session_limit_reached",
                    $"حداکثر {result.MaximumSessions} نشست هم‌زمان برای این اکانت مجاز است."))
                : Results.BadRequest(new ApiError("session_request_invalid", "درخواست شروع نشست معتبر نیست."));
        }

        return Results.Ok(new ClientSessionStartResponse(
            request.SessionId,
            assignment.ServiceId,
            result.ActiveSessions,
            result.MaximumSessions,
            result.ExpiresAtUtc!.Value));
    }

    private static async Task<IResult> HeartbeatAsync(
        ClientSessionHeartbeatRequest request,
        HttpContext context,
        DeviceRequestAuthenticator authenticator,
        IDbContextFactory<GameNetDbContext>? dbFactory,
        ClientSessionManager sessions,
        CancellationToken cancellationToken)
    {
        if (!context.Request.IsHttps && !IsLoopback(context))
        {
            return Results.Json(
                new ApiError("https_required", "تمدید نشست لانچر فقط با HTTPS امکان‌پذیر است."),
                statusCode: StatusCodes.Status426UpgradeRequired);
        }

        if (request.SessionIds is null || request.SessionIds.Count > MaximumHeartbeatBatch
            || request.SessionIds.Any(id => id == Guid.Empty)
            || request.SessionIds.Distinct().Count() != request.SessionIds.Count)
        {
            return Results.BadRequest(new ApiError("session_heartbeat_invalid", "فهرست نشست‌های ارسالی معتبر نیست."));
        }

        var device = await authenticator.AuthenticateAsync(context, cancellationToken);
        if (device is null)
        {
            return DeviceUnauthorized();
        }

        if (dbFactory is null)
        {
            return DatabaseNotConfigured();
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        // Include all active device assignments for an account so its configured
        // concurrency cap is enforced globally, while renewal remains device-bound.
        var allowedAssignments = await db.Assignments.AsNoTracking()
            .Join(
                db.Accounts.AsNoTracking().Where(item => item.IsEnabled),
                assignment => assignment.AccountId,
                account => account.Id,
                (assignment, account) => new { assignment, account })
            .Where(item => item.assignment.IsEnabled
                && item.assignment.ServiceId == item.account.ServiceId
                && db.LauncherProfiles.Any(profile =>
                    profile.IsEnabled && profile.ServiceId == item.assignment.ServiceId))
            .Select(item => new ClientSessionAssignmentLimit(
                item.assignment.DeviceId,
                item.assignment.AccountId,
                item.assignment.ServiceId,
                item.assignment.MaxConcurrentSessions))
            .ToListAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var renewed = sessions.RenewForDevice(device.DeviceId, request.SessionIds, allowedAssignments, now);

        return Results.Ok(new ClientSessionHeartbeatResponse(
            renewed.ToArray(),
            now.Add(ClientSessionManager.LeaseLifetime)));
    }

    private static async Task<IResult> EndAsync(
        Guid sessionId,
        HttpContext context,
        DeviceRequestAuthenticator authenticator,
        ClientSessionManager sessions,
        CancellationToken cancellationToken)
    {
        if (!context.Request.IsHttps && !IsLoopback(context))
        {
            return Results.Json(
                new ApiError("https_required", "بستن نشست لانچر فقط با HTTPS امکان‌پذیر است."),
                statusCode: StatusCodes.Status426UpgradeRequired);
        }

        var device = await authenticator.AuthenticateAsync(context, cancellationToken);
        if (device is null)
        {
            return DeviceUnauthorized();
        }

        _ = sessions.End(device.DeviceId, sessionId);
        return Results.NoContent();
    }

    private static IResult DeviceUnauthorized() =>
        Results.Json(
            new ApiError("device_authentication_failed", "هویت این کامپیوتر معتبر نیست یا غیرفعال شده است."),
            statusCode: StatusCodes.Status401Unauthorized);

    private static IResult DatabaseNotConfigured() =>
        Results.Json(
            new ApiError("database_not_configured", "پایگاه داده تنظیم نشده است."),
            statusCode: StatusCodes.Status503ServiceUnavailable);

    private static bool IsLoopback(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        return address is not null && (IPAddress.IsLoopback(address)
            || (address.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(address.MapToIPv4())));
    }
}
