using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using GameNet.Accounts.Contracts;
using GameNet.Accounts.Security;
using GameNet.Accounts.Server.Data;
using GameNet.Accounts.Server.Data.Entities;
using GameNet.Accounts.Server.Services;
using Microsoft.EntityFrameworkCore;

namespace GameNet.Accounts.Server.Endpoints;

public static class AssignmentEndpoints
{
    private const string AdminSessionHeader = "X-GameNet-Admin-Session";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapAssignmentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/admin/assignments");
        group.MapGet("/", ListAsync);
        group.MapPost("/", CreateAsync);
        group.MapPut("/{id:guid}", UpdateAsync);
        group.MapDelete("/{id:guid}", DisableAsync);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        Guid? deviceId,
        IServiceProvider services,
        VaultSessionManager sessions,
        CancellationToken cancellationToken)
    {
        var authorization = Authorize(context, sessions);
        if (authorization.Error is not null)
        {
            return authorization.Error;
        }

        var dbFactory = services.GetService<IDbContextFactory<GameNetDbContext>>();
        if (dbFactory is null)
        {
            return DatabaseNotConfigured();
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var query = db.Assignments
            .AsNoTracking()
            .Where(item => item.IsEnabled);

        if (deviceId.HasValue)
        {
            query = query.Where(item => item.DeviceId == deviceId.Value);
        }

        var assignments = await query
            .Join(
                db.Devices.AsNoTracking(),
                assignment => assignment.DeviceId,
                device => device.Id,
                (assignment, device) => new { assignment, device })
            .Join(
                db.Accounts.AsNoTracking(),
                item => item.assignment.AccountId,
                account => account.Id,
                (item, account) => new { item.assignment, item.device, account })
            .Where(item => item.account.IsEnabled
                && item.assignment.ServiceId == item.account.ServiceId)
            .OrderBy(item => item.device.StationCode)
            .ThenBy(item => item.assignment.ServiceId)
            .ToListAsync(cancellationToken);

        var result = new List<AccountAssignmentSummary>(assignments.Count);
        foreach (var item in assignments)
        {
            var record = DecryptAccount(authorization.Session!, item.account);
            if (record is null)
            {
                return VaultRecordInvalid();
            }

            result.Add(ToSummary(item.assignment, item.device, record));
        }

        return Results.Ok(new AssignmentListResponse(result));
    }

    private static async Task<IResult> CreateAsync(
        AssignmentCreateRequest request,
        HttpContext context,
        IServiceProvider services,
        VaultSessionManager sessions,
        CancellationToken cancellationToken)
    {
        var authorization = Authorize(context, sessions);
        if (authorization.Error is not null)
        {
            return authorization.Error;
        }

        var validationError = ValidateService(request.ServiceId);
        var normalizedServiceId = AccountServiceCatalog.Find(request.ServiceId)?.Id;
        if (request.MaxConcurrentSessions is < 1 or > ClientSessionManager.MaximumAllowedConcurrentSessions)
        {
            return Results.BadRequest(new ApiError(
                "session_limit_invalid",
                $"تعداد نشست‌های هم‌زمان باید بین ۱ تا {ClientSessionManager.MaximumAllowedConcurrentSessions} باشد."));
        }
        if (validationError is not null)
        {
            return validationError;
        }

        var dbFactory = services.GetService<IDbContextFactory<GameNetDbContext>>();
        if (dbFactory is null)
        {
            return DatabaseNotConfigured();
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var device = await db.Devices.SingleOrDefaultAsync(
            item => item.Id == request.DeviceId,
            cancellationToken);
        if (device is null || !device.IsEnabled)
        {
            return Results.BadRequest(new ApiError(
                "device_unavailable",
                "کامپیوتر انتخاب‌شده وجود ندارد یا غیرفعال است."));
        }

        var account = await db.Accounts.SingleOrDefaultAsync(
            item => item.Id == request.AccountId && item.IsEnabled,
            cancellationToken);
        if (account is null)
        {
            return Results.BadRequest(new ApiError("account_unavailable", "اکانت انتخاب‌شده وجود ندارد یا غیرفعال است."));
        }

        if (normalizedServiceId is null
            || !string.Equals(account.ServiceId, normalizedServiceId, StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new ApiError(
                "account_service_mismatch",
                "اکانت انتخاب‌شده متعلق به این سرویس نیست."));
        }

        // The session cap belongs to the account, not to an individual station.
        // Keep every active assignment for this account on the same global limit.
        var existingAccountAssignments = await db.Assignments
            .Where(item => item.AccountId == account.Id && item.IsEnabled)
            .ToListAsync(cancellationToken);
        foreach (var existingAssignment in existingAccountAssignments)
        {
            existingAssignment.MaxConcurrentSessions = request.MaxConcurrentSessions;
            existingAssignment.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        var assignment = await db.Assignments.SingleOrDefaultAsync(
            item => item.DeviceId == device.Id
                && item.ServiceId == normalizedServiceId,
            cancellationToken);

        if (assignment is null)
        {
            assignment = new AccountAssignment
            {
                Id = Guid.NewGuid(),
                DeviceId = device.Id,
                ServiceId = normalizedServiceId!,
                AccountId = account.Id,
                MaxConcurrentSessions = request.MaxConcurrentSessions,
                IsEnabled = true,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            db.Assignments.Add(assignment);
        }
        else
        {
            assignment.AccountId = account.Id;
            assignment.MaxConcurrentSessions = request.MaxConcurrentSessions;
            assignment.IsEnabled = true;
            assignment.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return Results.Conflict(new ApiError(
                "assignment_conflict",
                "این کامپیوتر یا اکانت قبلاً تخصیص فعال دیگری دارد."));
        }

        var record = DecryptAccount(authorization.Session!, account);
        if (record is null)
        {
            return VaultRecordInvalid();
        }

        return Results.Ok(ToSummary(assignment, device, record));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id,
        AssignmentUpdateRequest request,
        HttpContext context,
        IServiceProvider services,
        VaultSessionManager sessions,
        CancellationToken cancellationToken)
    {
        var authorization = Authorize(context, sessions);
        if (authorization.Error is not null)
        {
            return authorization.Error;
        }

        var dbFactory = services.GetService<IDbContextFactory<GameNetDbContext>>();
        if (dbFactory is null)
        {
            return DatabaseNotConfigured();
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var assignment = await db.Assignments.SingleOrDefaultAsync(
            item => item.Id == id && item.IsEnabled,
            cancellationToken);

        if (assignment is null)
        {
            return Results.NotFound(new ApiError("assignment_not_found", "تخصیص پیدا نشد."));
        }

        if (request.MaxConcurrentSessions is < 1 or > ClientSessionManager.MaximumAllowedConcurrentSessions)
        {
            return Results.BadRequest(new ApiError(
                "session_limit_invalid",
                $"تعداد نشست‌های هم‌زمان باید بین ۱ تا {ClientSessionManager.MaximumAllowedConcurrentSessions} باشد."));
        }

        var account = await db.Accounts.SingleOrDefaultAsync(
            item => item.Id == request.AccountId && item.IsEnabled,
            cancellationToken);

        if (account is null
            || !string.Equals(account.ServiceId, assignment.ServiceId, StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new ApiError(
                "account_service_mismatch",
                "اکانت فعال و متعلق به همان سرویس را انتخاب کن."));
        }

        assignment.AccountId = account.Id;
        assignment.MaxConcurrentSessions = request.MaxConcurrentSessions;
        assignment.UpdatedAtUtc = DateTimeOffset.UtcNow;

        var accountAssignments = await db.Assignments
            .Where(item => item.AccountId == account.Id && item.IsEnabled)
            .ToListAsync(cancellationToken);
        foreach (var accountAssignment in accountAssignments)
        {
            accountAssignment.MaxConcurrentSessions = request.MaxConcurrentSessions;
            accountAssignment.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }
        await db.SaveChangesAsync(cancellationToken);

        var device = await db.Devices.SingleAsync(item => item.Id == assignment.DeviceId, cancellationToken);
        var record = DecryptAccount(authorization.Session!, account);
        return record is null
            ? VaultRecordInvalid()
            : Results.Ok(ToSummary(assignment, device, record));
    }

    private static async Task<IResult> DisableAsync(
        Guid id,
        HttpContext context,
        IServiceProvider services,
        VaultSessionManager sessions,
        CancellationToken cancellationToken)
    {
        var authorization = Authorize(context, sessions);
        if (authorization.Error is not null)
        {
            return authorization.Error;
        }

        var dbFactory = services.GetService<IDbContextFactory<GameNetDbContext>>();
        if (dbFactory is null)
        {
            return DatabaseNotConfigured();
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var assignment = await db.Assignments.SingleOrDefaultAsync(
            item => item.Id == id && item.IsEnabled,
            cancellationToken);

        if (assignment is null)
        {
            return Results.NotFound(new ApiError("assignment_not_found", "تخصیص پیدا نشد."));
        }

        assignment.IsEnabled = false;
        assignment.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static (VaultSession? Session, IResult? Error) Authorize(
        HttpContext context,
        VaultSessionManager sessions)
    {
        if (!IsLoopback(context))
        {
            return (null, Results.NotFound());
        }

        var token = context.Request.Headers[AdminSessionHeader].ToString();
        var session = sessions.Acquire(token);

        return session is null
            ? (null, UnauthorizedResult())
            : (session, null);
    }

    private static IResult? ValidateService(string? serviceId)
    {
        var service = AccountServiceCatalog.Find(serviceId);
        return service?.IsClientLaunchable == true
            ? null
            : Results.BadRequest(new ApiError(
                "service_not_launchable",
                "فقط سرویس‌های قابل اجرای مشتری را می‌توان به کامپیوتر تخصیص داد."));
    }

    private static AccountSecretRecord? DecryptAccount(VaultSession session, ManagedAccount account)
    {
        var payload = JsonSerializer.Deserialize<EncryptedPayload>(account.EncryptedRecord, JsonOptions);
        if (payload is null)
        {
            return null;
        }

        var plaintext = session.Decrypt(payload, $"account:{account.Id:N}");
        try
        {
            return JsonSerializer.Deserialize<AccountSecretRecord>(plaintext, JsonOptions);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static AccountAssignmentSummary ToSummary(
        AccountAssignment assignment,
        ManagedDevice device,
        AccountSecretRecord account) =>
        new(
            assignment.Id,
            device.Id,
            device.StationCode,
            device.DisplayName,
            assignment.AccountId,
            account.DisplayName,
            assignment.ServiceId,
            assignment.IsEnabled,
            assignment.UpdatedAtUtc,
            assignment.MaxConcurrentSessions);

    private static IResult DatabaseNotConfigured() =>
        Results.Json(
            new ApiError("database_not_configured", "پایگاه داده تنظیم نشده است."),
            statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult VaultRecordInvalid() =>
        Results.Problem(
            title: "اطلاعات رمزگذاری‌شده معتبر نیست یا آسیب دیده است.",
            statusCode: StatusCodes.Status500InternalServerError);

    private static IResult UnauthorizedResult() =>
        Results.Json(
            new ApiError("admin_session_invalid", "نشست مدیریت معتبر نیست یا منقضی شده است."),
            statusCode: StatusCodes.Status401Unauthorized);

    private static bool IsLoopback(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        if (address is null)
        {
            return false;
        }

        return IPAddress.IsLoopback(address)
            || (address.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(address.MapToIPv4()));
    }
}
