using System.Net;
using GameNet.Accounts.Contracts;
using GameNet.Accounts.Server.Data;
using GameNet.Accounts.Server.Services;
using Microsoft.EntityFrameworkCore;

namespace GameNet.Accounts.Server.Endpoints;

public static class AuditEndpoints
{
    private const string AdminSessionHeader = "X-GameNet-Admin-Session";
    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/admin/audit-events", ListAsync);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(HttpContext context, int? take,
        IDbContextFactory<GameNetDbContext>? dbFactory, VaultSessionManager sessions, CancellationToken cancellationToken)
    {
        if (!IsLoopback(context)) return Results.NotFound();
        var token = context.Request.Headers[AdminSessionHeader].ToString();
        if (sessions.Acquire(token) is null)
            return Results.Json(new ApiError("admin_session_invalid", "نشست مدیریت معتبر نیست یا منقضی شده است."),
                statusCode: StatusCodes.Status401Unauthorized);
        if (dbFactory is null)
            return Results.Json(new ApiError("database_not_configured", "پایگاه داده تنظیم نشده است."),
                statusCode: StatusCodes.Status503ServiceUnavailable);

        var pageSize = Math.Clamp(take ?? 200, 1, 500);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var events = await db.AuditEvents.AsNoTracking().OrderByDescending(x => x.CreatedAtUtc).Take(pageSize)
            .Select(x => new AuditEventSummary(x.Id, x.CreatedAtUtc, x.Actor, x.Action, x.EntityType, x.EntityId, x.Summary))
            .ToListAsync(cancellationToken);
        return Results.Ok(new AuditEventListResponse(events));
    }

    private static bool IsLoopback(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        return address is not null && (IPAddress.IsLoopback(address)
            || (address.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(address.MapToIPv4())));
    }
}
