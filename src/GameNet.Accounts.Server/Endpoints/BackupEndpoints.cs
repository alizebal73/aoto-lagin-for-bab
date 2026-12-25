using System.Net;
using System.Security.Cryptography;
using GameNet.Accounts.Contracts;
using GameNet.Accounts.Server.Backups;
using GameNet.Accounts.Server.Data;
using GameNet.Accounts.Server.Data.Entities;
using GameNet.Accounts.Server.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;

namespace GameNet.Accounts.Server.Endpoints;

public static class BackupEndpoints
{
    private const string AdminSessionHeader = "X-GameNet-Admin-Session";
    private const int MaximumEncodedBackupLength = 70 * 1024 * 1024;

    public static IEndpointRouteBuilder MapBackupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/admin/backups");
        group.MapPost("/", CreateAsync);
        group.MapPost("/restore", RestoreAsync)
            .WithMetadata(new RequestSizeLimitAttribute(MaximumEncodedBackupLength));
        return endpoints;
    }

    private static async Task<IResult> CreateAsync(
        BackupCreateRequest request,
        HttpContext context,
        IServiceProvider services,
        VaultSessionManager sessions,
        CancellationToken cancellationToken)
    {
        var auth = Authorize(context, sessions);
        if (auth is not null) return auth;

        var dbFactory = services.GetService<IDbContextFactory<GameNetDbContext>>();
        if (dbFactory is null) return DatabaseNotConfigured();

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var snapshotTransaction = await db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.RepeatableRead,
            cancellationToken);

        var vaultState = await db.VaultStates.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (vaultState is null)
        {
            return Results.Conflict(new ApiError(
                "vault_not_initialized",
                "ابتدا گاوصندوق را ایجاد کن."));
        }

        var accounts = await db.Accounts.AsNoTracking().ToListAsync(cancellationToken);
        var devices = await db.Devices.AsNoTracking().ToListAsync(cancellationToken);
        var assignments = await db.Assignments.AsNoTracking().ToListAsync(cancellationToken);
        var launcherProfiles = await db.LauncherProfiles.AsNoTracking().ToListAsync(cancellationToken);
        var auditEvents = await db.AuditEvents.AsNoTracking().OrderBy(item => item.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        var snapshot = new BackupSnapshot(
            SchemaVersion: 1,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            VaultState: vaultState,
            Accounts: accounts,
            Devices: devices,
            Assignments: assignments,
            LauncherProfiles: launcherProfiles,
            AuditEvents: auditEvents);

        await snapshotTransaction.CommitAsync(cancellationToken);

        byte[] backup;
        try
        {
            backup = BackupFileCryptography.Protect(snapshot, request.BackupPassword);
        }
        catch (ArgumentException exception)
        {
            return Results.BadRequest(new ApiError("backup_password_invalid", exception.Message));
        }
        catch (InvalidDataException exception)
        {
            return Results.Json(
                new ApiError("backup_too_large", exception.Message),
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            CreatedAtUtc = DateTimeOffset.UtcNow,
            Actor = "manager",
            Action = "BackupCreated",
            EntityType = "Backup",
            EntityId = null,
            Summary = $"accounts={accounts.Count};devices={devices.Count};assignments={assignments.Count}"
        });
        await db.SaveChangesAsync(cancellationToken);

        return Results.File(
            backup,
            "application/octet-stream",
            $"GameNet-Backup-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.gnbackup");
    }

    private static async Task<IResult> RestoreAsync(
        BackupRestoreRequest request,
        HttpContext context,
        IServiceProvider services,
        VaultSessionManager sessions,
        ClientSessionManager clientSessions,
        CredentialGrantManager credentialGrants,
        CancellationToken cancellationToken)
    {
        var auth = Authorize(context, sessions);
        if (auth is not null) return auth;

        if (string.IsNullOrWhiteSpace(request.BackupFileBase64)
            || request.BackupFileBase64.Length > MaximumEncodedBackupLength)
        {
            return Results.BadRequest(new ApiError("backup_file_invalid", "فایل پشتیبان خالی یا بیش از حد بزرگ است."));
        }

        byte[] backupBytes;
        try
        {
            backupBytes = Convert.FromBase64String(request.BackupFileBase64);
        }
        catch (FormatException)
        {
            return Results.BadRequest(new ApiError("backup_file_invalid", "فایل پشتیبان قالب معتبر ندارد."));
        }

        BackupSnapshot snapshot;
        try
        {
            snapshot = BackupFileCryptography.Unprotect<BackupSnapshot>(backupBytes, request.BackupPassword);
        }
        catch (ArgumentException exception)
        {
            return Results.BadRequest(new ApiError("backup_password_invalid", exception.Message));
        }
        catch (InvalidDataException exception)
        {
            return Results.BadRequest(new ApiError("backup_file_invalid", exception.Message));
        }
        catch (System.Text.Json.JsonException)
        {
            return Results.BadRequest(new ApiError("backup_file_invalid", "ساختار فایل پشتیبان معتبر نیست."));
        }
        catch (CryptographicException)
        {
            return Results.Json(new ApiError("backup_decryption_failed", "رمز پشتیبان اشتباه است یا فایل دست‌کاری شده است."),
                statusCode: StatusCodes.Status401Unauthorized);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(backupBytes);
        }

        if (snapshot.SchemaVersion != 1
            || snapshot.VaultState is null
            || snapshot.Accounts is null
            || snapshot.Devices is null
            || snapshot.Assignments is null
            || snapshot.LauncherProfiles is null
            || snapshot.AuditEvents is null)
        {
            return Results.BadRequest(new ApiError("backup_schema_invalid", "ساختار نسخه پشتیبان پشتیبانی نمی‌شود."));
        }

        var dbFactory = services.GetService<IDbContextFactory<GameNetDbContext>>();
        if (dbFactory is null) return DatabaseNotConfigured();

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable,
            cancellationToken);

        var isEmpty = !await db.Accounts.AnyAsync(cancellationToken)
            && !await db.Devices.AnyAsync(cancellationToken)
            && !await db.Assignments.AnyAsync(cancellationToken)
            && !await db.LauncherProfiles.AnyAsync(cancellationToken)
            && !await db.AuditEvents.AnyAsync(cancellationToken)
            && !await db.DeviceRequestNonces.AnyAsync(cancellationToken);

        if (!isEmpty)
        {
            return Results.Conflict(new ApiError(
                "restore_requires_empty_database",
                "برای جلوگیری از بازنویسی ناخواسته، بازیابی فقط روی دیتابیس خالی امکان‌پذیر است."));
        }

        var currentVaultState = await db.VaultStates.SingleOrDefaultAsync(cancellationToken);
        if (currentVaultState is null)
        {
            db.VaultStates.Add(snapshot.VaultState);
        }
        else
        {
            // The empty bootstrap vault is replaced with the original vault header from backup.
            currentVaultState.HeaderJson = snapshot.VaultState.HeaderJson;
            currentVaultState.CreatedAtUtc = snapshot.VaultState.CreatedAtUtc;
            currentVaultState.UpdatedAtUtc = snapshot.VaultState.UpdatedAtUtc;
        }

        db.Accounts.AddRange(snapshot.Accounts);
        db.Devices.AddRange(snapshot.Devices);
        db.Assignments.AddRange(snapshot.Assignments);
        db.LauncherProfiles.AddRange(snapshot.LauncherProfiles);
        db.AuditEvents.AddRange(snapshot.AuditEvents);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            CreatedAtUtc = DateTimeOffset.UtcNow,
            Actor = "manager",
            Action = "BackupRestored",
            EntityType = "Backup",
            EntityId = null,
            Summary = $"accounts={snapshot.Accounts.Count};devices={snapshot.Devices.Count};assignments={snapshot.Assignments.Count}"
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // Restore replaces all account/device state. Revoke in-memory access as soon as
        // the transaction commits; no pre-restore customer session or grant may survive.
        sessions.Lock();
        clientSessions.ClearAll();
        credentialGrants.ClearAll();

        return Results.Ok(new BackupOperationResponse(
            "restored",
            DateTimeOffset.UtcNow,
            snapshot.Accounts.Count,
            snapshot.Devices.Count,
            snapshot.Assignments.Count,
            snapshot.AuditEvents.Count));
    }

    private static IResult? Authorize(HttpContext context, VaultSessionManager sessions)
    {
        if (!IsLoopback(context)) return Results.NotFound();
        var token = context.Request.Headers[AdminSessionHeader].ToString();
        return sessions.Acquire(token) is null
            ? Results.Json(
                new ApiError("admin_session_invalid", "نشست مدیریت معتبر نیست یا منقضی شده است."),
                statusCode: StatusCodes.Status401Unauthorized)
            : null;
    }

    private static IResult DatabaseNotConfigured() =>
        Results.Json(
            new ApiError("database_not_configured", "پایگاه داده تنظیم نشده است."),
            statusCode: StatusCodes.Status503ServiceUnavailable);

    private static bool IsLoopback(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        return address is not null
            && (IPAddress.IsLoopback(address)
                || (address.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(address.MapToIPv4())));
    }
}
