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

public static class AccountEndpoints
{
    private const string AdminSessionHeader = "X-GameNet-Admin-Session";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/admin/accounts");

        group.MapGet("/", ListAsync);
        group.MapPost("/", CreateAsync);
        group.MapGet("/{id:guid}", GetAsync);
        group.MapPut("/{id:guid}", UpdateAsync);
        group.MapDelete("/{id:guid}", DeleteAsync);

        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        string? q,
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

        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
            var entities = await db.Accounts
                .AsNoTracking()
                .Where(item => item.IsEnabled)
                .OrderBy(item => item.ServiceId)
                .ThenBy(item => item.CreatedAtUtc)
                .ToListAsync(cancellationToken);

            var summaries = new List<AccountSummary>(entities.Count);
            foreach (var entity in entities)
            {
                var record = DecryptRecord(authorization.Session!, entity);
                if (record.Error is not null)
                {
                    return VaultRecordInvalid();
                }

                var secret = record.Value!;
                if (!MatchesSearch(secret, q))
                {
                    continue;
                }

                summaries.Add(new AccountSummary(
                    entity.Id,
                    entity.ServiceId,
                    secret.DisplayName,
                    secret.UserName,
                    secret.EmailMfaEnabled,
                    secret.RecoveryMailboxAccountId,
                    entity.IsEnabled,
                    entity.UpdatedAtUtc));
            }

            return Results.Ok(new AccountListResponse(summaries));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Results.StatusCode(499);
        }
        catch (VaultPayloadAuthenticationException)
        {
            return VaultRecordInvalid();
        }
        catch (JsonException)
        {
            return VaultRecordInvalid();
        }
    }

    private static async Task<IResult> GetAsync(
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
        var entity = await db.Accounts
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id && item.IsEnabled, cancellationToken);

        if (entity is null)
        {
            return Results.NotFound(new ApiError("account_not_found", "اکانت پیدا نشد."));
        }

        try
        {
            var result = DecryptRecord(authorization.Session!, entity);
            return result.Error is not null
                ? VaultRecordInvalid()
                : Results.Ok(result.Value);
        }
        catch (VaultPayloadAuthenticationException)
        {
            return VaultRecordInvalid();
        }
        catch (JsonException)
        {
            return VaultRecordInvalid();
        }
    }

    private static async Task<IResult> CreateAsync(
        AccountWriteRequest request,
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

        var validationError = ValidateRequest(request);
        if (validationError is not null)
        {
            return validationError;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var mailboxError = await ValidateRecoveryMailboxAsync(
            db,
            request.Record.RecoveryMailboxAccountId,
            cancellationToken);

        if (mailboxError is not null)
        {
            return mailboxError;
        }

        var accountId = Guid.NewGuid();
        var encryptedRecord = EncryptRecord(
            authorization.Session!,
            request.Record,
            GetPurpose(accountId));

        var entity = new ManagedAccount
        {
            Id = accountId,
            ServiceId = request.ServiceId.Trim().ToLowerInvariant(),
            EncryptedRecord = encryptedRecord,
            SecretKeyVersion = 1,
            IsEnabled = true,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };

        db.Accounts.Add(entity);
        await db.SaveChangesAsync(cancellationToken);

        return Results.Created(
            $"/api/v1/admin/accounts/{accountId}",
            new AccountSummary(
                entity.Id,
                entity.ServiceId,
                request.Record.DisplayName,
                request.Record.UserName,
                request.Record.EmailMfaEnabled,
                request.Record.RecoveryMailboxAccountId,
                entity.IsEnabled,
                entity.UpdatedAtUtc));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id,
        AccountWriteRequest request,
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

        var validationError = ValidateRequest(request);
        if (validationError is not null)
        {
            return validationError;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var entity = await db.Accounts
            .SingleOrDefaultAsync(item => item.Id == id && item.IsEnabled, cancellationToken);

        if (entity is null)
        {
            return Results.NotFound(new ApiError("account_not_found", "اکانت پیدا نشد."));
        }

        var requestedServiceId = request.ServiceId.Trim().ToLowerInvariant();
        if (!string.Equals(entity.ServiceId, requestedServiceId, StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new ApiError(
                "account_service_immutable",
                "نوع سرویس اکانت پس از ایجاد قابل تغییر نیست؛ برای سرویس دیگر یک اکانت جدید بساز."));
        }

        var mailboxError = await ValidateRecoveryMailboxAsync(
            db,
            request.Record.RecoveryMailboxAccountId,
            cancellationToken);

        if (mailboxError is not null)
        {
            return mailboxError;
        }

        entity.ServiceId = request.ServiceId.Trim().ToLowerInvariant();
        entity.EncryptedRecord = EncryptRecord(
            authorization.Session!,
            request.Record,
            GetPurpose(id));
        entity.SecretKeyVersion = 1;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(cancellationToken);

        return Results.Ok(new AccountSummary(
            entity.Id,
            entity.ServiceId,
            request.Record.DisplayName,
            request.Record.UserName,
            request.Record.EmailMfaEnabled,
            request.Record.RecoveryMailboxAccountId,
            entity.IsEnabled,
            entity.UpdatedAtUtc));
    }

    private static async Task<IResult> DeleteAsync(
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
        var entity = await db.Accounts.SingleOrDefaultAsync(
            item => item.Id == id && item.IsEnabled,
            cancellationToken);

        if (entity is null)
        {
            return Results.NotFound(new ApiError("account_not_found", "اکانت پیدا نشد."));
        }

        // Do not remove a mailbox while another encrypted account still references it for MFA.
        var hasActiveAssignment = await db.Assignments.AnyAsync(
            item => item.AccountId == id && item.IsEnabled,
            cancellationToken);

        if (hasActiveAssignment)
        {
            return Results.Conflict(new ApiError(
                "account_is_assigned",
                "ابتدا تخصیص‌های این اکانت را حذف کن."));
        }

        var accounts = await db.Accounts
            .AsNoTracking()
            .Where(item => item.Id != id && item.IsEnabled)
            .ToListAsync(cancellationToken);

        foreach (var other in accounts)
        {
            try
            {
                var result = DecryptRecord(authorization.Session!, other);
                if (result.Error is not null)
                {
                    return VaultRecordInvalid();
                }

                if (result.Value!.RecoveryMailboxAccountId == id)
                {
                    return Results.Conflict(new ApiError(
                        "mailbox_is_in_use",
                        "این حساب ایمیل برای تأیید دومرحله‌ای حساب دیگری استفاده می‌شود."));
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
        }

        entity.IsEnabled = false;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return Results.Conflict(new ApiError(
                "account_is_assigned",
                "ابتدا تخصیص‌های این اکانت را حذف کن."));
        }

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
            ? (null, UnauthorizedResult(new ApiError(
                "admin_session_invalid",
                "نشست مدیریت معتبر نیست یا منقضی شده است.")))
            : (session, null);
    }

    private static IResult? ValidateRequest(AccountWriteRequest? request)
    {
        if (request?.Record is null)
        {
            return Results.BadRequest(new ApiError("account_record_required", "اطلاعات اکانت کامل نیست."));
        }

        if (AccountServiceCatalog.Find(request.ServiceId) is null)
        {
            return Results.BadRequest(new ApiError("service_unknown", "سرویس انتخاب‌شده معتبر نیست."));
        }

        var errors = AccountSecretRecordValidator.Validate(request.ServiceId, request.Record);
        return errors.Count == 0
            ? null
            : Results.BadRequest(new ApiError("account_validation_failed", errors[0]));
    }

    private static async Task<IResult?> ValidateRecoveryMailboxAsync(
        GameNetDbContext db,
        Guid? mailboxAccountId,
        CancellationToken cancellationToken)
    {
        if (mailboxAccountId is null)
        {
            return null;
        }

        var mailbox = await db.Accounts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == mailboxAccountId.Value && item.IsEnabled,
                cancellationToken);

        var service = mailbox is null ? null : AccountServiceCatalog.Find(mailbox.ServiceId);
        return service?.Category == ServiceCategory.Mailbox
            ? null
            : Results.BadRequest(new ApiError(
                "recovery_mailbox_invalid",
                "حساب بازیابی باید یک اکانت ایمیل ثبت‌شده و فعال باشد."));
    }

    private static byte[] EncryptRecord(
        VaultSession session,
        AccountSecretRecord record,
        string purpose)
    {
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(record, JsonOptions);
        try
        {
            var payload = session.Encrypt(plaintext, purpose);
            return JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static (AccountSecretRecord? Value, IResult? Error) DecryptRecord(
        VaultSession session,
        ManagedAccount entity)
    {
        var payload = JsonSerializer.Deserialize<EncryptedPayload>(entity.EncryptedRecord, JsonOptions);
        if (payload is null)
        {
            return (null, VaultRecordInvalid());
        }

        var plaintext = session.Decrypt(payload, GetPurpose(entity.Id));
        try
        {
            var record = JsonSerializer.Deserialize<AccountSecretRecord>(plaintext, JsonOptions);
            return record is null
                ? (null, VaultRecordInvalid())
                : (record, null);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static string GetPurpose(Guid accountId) => $"account:{accountId:N}";

    private static bool MatchesSearch(AccountSecretRecord record, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        return record.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || record.UserName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (record.Notes?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private static IResult UnauthorizedResult(ApiError error) =>
        Results.Json(error, statusCode: StatusCodes.Status401Unauthorized);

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
        if (address is null)
        {
            return false;
        }

        return IPAddress.IsLoopback(address)
            || (address.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(address.MapToIPv4()));
    }
}
