using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text.Json;
using GameNet.Accounts.Contracts;
using GameNet.Accounts.Security;
using GameNet.Accounts.Server.Data;
using GameNet.Accounts.Server.Data.Entities;
using GameNet.Accounts.Server.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace GameNet.Accounts.Server.Endpoints;

/// <summary>
/// Manager-approved, one-use credential delivery. It is intentionally blocked
/// until a provider-specific launcher login flow has been inspected and accepted.
/// </summary>
public static class CredentialGrantEndpoints
{
    private const string AdminSessionHeader = "X-GameNet-Admin-Session";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan DeviceOnlineWindow = TimeSpan.FromSeconds(90);

    public static IEndpointRouteBuilder MapCredentialGrantEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/admin/credential-grants", CreateAsync)
            .RequireRateLimiting("credential-approval");
        endpoints.MapPost("/api/v1/client/me/credentials/{serviceId}", ConsumeAsync)
            .RequireRateLimiting("credential-delivery");
        return endpoints;
    }

    private static async Task<IResult> CreateAsync(
        CredentialGrantRequest request,
        HttpContext context,
        IServiceProvider services,
        VaultSessionManager sessions,
        CredentialGrantManager grants,
        CancellationToken cancellationToken)
    {
        PreventCaching(context);

        if (!IsLocalManagerConnection(context))
        {
            return Results.NotFound();
        }

        var admin = sessions.AcquireWithGeneration(
            context.Request.Headers[AdminSessionHeader].ToString());
        if (admin.Session is null)
        {
            return Results.Json(
                new ApiError("admin_session_invalid", "نشست مدیریت معتبر نیست یا منقضی شده است."),
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var service = AccountServiceCatalog.Find(request.ServiceId);
        if (request.DeviceId == Guid.Empty || service is null || !service.IsClientLaunchable)
        {
            return Results.BadRequest(
                new ApiError("credential_grant_request_invalid", "کامپیوتر یا سرویس انتخاب‌شده معتبر نیست."));
        }

        if (service.Readiness != IntegrationReadiness.LoginFlowReady)
        {
            return Results.Conflict(
                new ApiError(
                    "login_flow_not_ready",
                    "ورود خودکار این سرویس هنوز روی نسخه نصب‌شده بررسی و تأیید نشده است؛ تحویل رمز فعلاً مسدود است."));
        }

        var dbFactory = services.GetService<IDbContextFactory<GameNetDbContext>>();
        if (dbFactory is null)
        {
            return DatabaseNotConfigured();
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var device = await db.Devices.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == request.DeviceId
                && item.IsEnabled
                && item.EnrolledAtUtc != null
                && item.DevicePublicKey != null,
            cancellationToken);

        if (device is null)
        {
            return Results.Conflict(new ApiError("device_unavailable", "کامپیوتر ثبت‌نشده یا غیرفعال است."));
        }

        if (device.LastSeenAtUtc is null || now - device.LastSeenAtUtc.Value > DeviceOnlineWindow)
        {
            return Results.Conflict(new ApiError("device_offline", "این کامپیوتر آنلاین نیست؛ پس از اتصال دوباره مجوز صادر کن."));
        }

        var assignment = await db.Assignments.AsNoTracking().SingleOrDefaultAsync(
            item => item.DeviceId == device.Id
                && item.ServiceId == service.Id
                && item.IsEnabled,
            cancellationToken);

        if (assignment is null)
        {
            return Results.Conflict(new ApiError("assignment_required", "ابتدا این سرویس را به کامپیوتر تخصیص بده."));
        }

        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == assignment.AccountId
                && item.IsEnabled
                && item.ServiceId == assignment.ServiceId,
            cancellationToken);

        if (account is null)
        {
            return Results.Conflict(new ApiError("account_unavailable", "اکانت تخصیص‌یافته فعال یا معتبر نیست."));
        }

        var profileEnabled = await db.LauncherProfiles.AsNoTracking().AnyAsync(
            item => item.ServiceId == assignment.ServiceId && item.IsEnabled,
            cancellationToken);

        if (!profileEnabled)
        {
            return Results.Conflict(new ApiError("launcher_profile_unavailable", "پروفایل لانچر این سرویس تنظیم یا فعال نیست."));
        }

        var grant = grants.Create(
            device.Id,
            account.Id,
            assignment.ServiceId,
            admin.Generation,
            now);

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            CreatedAtUtc = now,
            Actor = "manager",
            Action = "CredentialGrantCreated",
            EntityType = "AccountCredential",
            EntityId = account.Id,
            Summary = $"service={assignment.ServiceId};device={device.StationCode};grant={grant.Id:N}"
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            grants.Revoke(device.Id, assignment.ServiceId);
            return Results.Json(
                new ApiError("credential_grant_audit_failed", "ثبت مجوز ورود در گزارش رویداد انجام نشد."),
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return Results.Ok(new CredentialGrantIssuedResponse(
            grant.Id,
            device.Id,
            device.StationCode,
            assignment.ServiceId,
            grant.ExpiresAtUtc));
    }

    private static async Task<IResult> ConsumeAsync(
        string serviceId,
        HttpContext context,
        DeviceRequestAuthenticator authenticator,
        IServiceProvider services,
        VaultSessionManager sessions,
        CredentialGrantManager grants,
        CancellationToken cancellationToken)
    {
        PreventCaching(context);

        if (!context.Request.IsHttps && !IsLoopback(context))
        {
            return Results.Json(
                new ApiError("https_required", "تحویل اطلاعات ورود فقط با HTTPS امکان‌پذیر است."),
                statusCode: StatusCodes.Status426UpgradeRequired);
        }

        var device = await authenticator.AuthenticateAsync(context, cancellationToken);
        if (device is null)
        {
            return Results.Json(
                new ApiError("device_authentication_failed", "هویت این کامپیوتر معتبر نیست یا دستگاه غیرفعال شده است."),
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var dbFactory = services.GetService<IDbContextFactory<GameNetDbContext>>();
        if (dbFactory is null)
        {
            return DatabaseNotConfigured();
        }

        var service = AccountServiceCatalog.Find(serviceId);
        if (service is null || !service.IsClientLaunchable)
        {
            return Results.BadRequest(new ApiError("service_unknown", "سرویس انتخاب‌شده معتبر نیست."));
        }

        if (service.Readiness != IntegrationReadiness.LoginFlowReady)
        {
            return Results.Conflict(
                new ApiError(
                    "login_flow_not_ready",
                    "ورود خودکار این سرویس هنوز تأیید نشده و دریافت رمز از کلاینت مسدود است."));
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
                new ApiError("credential_grant_missing", "مدیر هنوز اجازه ورود یک‌باره صادر نکرده است."),
                statusCode: StatusCodes.Status403Forbidden);
        }

        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == assignment.AccountId
                && item.IsEnabled
                && item.ServiceId == assignment.ServiceId,
            cancellationToken);

        var profileEnabled = await db.LauncherProfiles.AsNoTracking().AnyAsync(
            item => item.ServiceId == assignment.ServiceId && item.IsEnabled,
            cancellationToken);

        if (account is null || !profileEnabled)
        {
            return Results.Conflict(new ApiError("credential_source_unavailable", "اکانت یا پروفایل لانچر دیگر فعال نیست."));
        }

        var grant = grants.TryConsume(
            device.DeviceId,
            assignment.ServiceId,
            sessions.Generation,
            DateTimeOffset.UtcNow);

        if (grant is null)
        {
            return Results.Json(
                new ApiError("credential_grant_missing", "مجوز ورود وجود ندارد، منقضی شده یا قبلاً مصرف شده است."),
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (grant.AccountId != account.Id)
        {
            return Results.Conflict(
                new ApiError("credential_grant_stale", "تخصیص اکانت پس از صدور مجوز تغییر کرده است؛ مجوز جدید بگیر."));
        }

        var session = sessions.AcquireForGrant(grant.VaultGeneration);
        if (session is null)
        {
            return Results.Json(
                new ApiError("vault_locked", "گاوصندوق قفل شده است؛ مدیر باید دوباره آن را باز و مجوز صادر کند."),
                statusCode: StatusCodes.Status423Locked);
        }

        AccountSecretRecord? record;
        try
        {
            var payload = JsonSerializer.Deserialize<EncryptedPayload>(account.EncryptedRecord, JsonOptions);
            if (payload is null)
            {
                return VaultRecordInvalid();
            }

            var plaintext = session.Decrypt(payload, $"account:{account.Id:N}");
            try
            {
                record = JsonSerializer.Deserialize<AccountSecretRecord>(plaintext, JsonOptions);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
        catch (VaultPayloadAuthenticationException)
        {
            return VaultRecordInvalid();
        }
        catch (JsonException)
        {
            return VaultRecordInvalid();
        }
        catch (InvalidDataException)
        {
            return VaultRecordInvalid();
        }
        catch (ObjectDisposedException)
        {
            return Results.Json(
                new ApiError("vault_locked", "گاوصندوق قفل شده است؛ دوباره مجوز بگیر."),
                statusCode: StatusCodes.Status423Locked);
        }

        if (record is null || string.IsNullOrWhiteSpace(record.UserName)
            || string.IsNullOrEmpty(record.Password))
        {
            return VaultRecordInvalid();
        }

        var validationErrors = AccountSecretRecordValidator.Validate(assignment.ServiceId, record);
        if (validationErrors.Count > 0)
        {
            return VaultRecordInvalid();
        }

        var now = DateTimeOffset.UtcNow;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            CreatedAtUtc = now,
            Actor = $"device:{device.StationCode}",
            Action = "CredentialGrantConsumed",
            EntityType = "AccountCredential",
            EntityId = account.Id,
            Summary = $"service={assignment.ServiceId};device={device.StationCode};grant={grant.Id:N}"
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return Results.Json(
                new ApiError("credential_audit_failed", "ثبت مصرف مجوز در گزارش رویداد انجام نشد؛ اطلاعات ورود تحویل داده نشد."),
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        // Do not return notes, recovery mailbox contents, or administrative metadata.
        return Results.Ok(new ClientCredentialResponse(
            assignment.ServiceId,
            record.UserName,
            record.Password,
            record.EmailMfaEnabled));
    }

    private static void PreventCaching(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.Headers.Expires = "0";
    }

    private static IResult DatabaseNotConfigured() =>
        Results.Json(
            new ApiError("database_not_configured", "پایگاه داده تنظیم نشده است."),
            statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult VaultRecordInvalid() =>
        Results.Problem(
            title: "اطلاعات رمزگذاری‌شده معتبر نیست یا آسیب دیده است.",
            statusCode: StatusCodes.Status500InternalServerError);

    private static bool IsLoopback(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        return address is not null && (IPAddress.IsLoopback(address)
            || (address.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(address.MapToIPv4())));
    }

    private static bool IsLocalManagerConnection(HttpContext context)
    {
        var remote = context.Connection.RemoteIpAddress;
        if (remote is null)
        {
            return false;
        }

        if (remote.IsIPv4MappedToIPv6)
        {
            remote = remote.MapToIPv4();
        }

        if (IPAddress.IsLoopback(remote))
        {
            return true;
        }

        // The Admin WPF app may connect to the server's own LAN address
        // (e.g. https://192.168.0.9:5081), which is not reported as loopback.
        // Accept only source addresses assigned to this server machine, never
        // an arbitrary LAN client address.
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(item => item.OperationalStatus == OperationalStatus.Up)
                .SelectMany(item => item.GetIPProperties().UnicastAddresses)
                .Select(item => item.Address.IsIPv4MappedToIPv6 ? item.Address.MapToIPv4() : item.Address)
                .Any(item => item.Equals(remote));
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }
}
