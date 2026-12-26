using System.Net;
using System.Security.Cryptography;
using GameNet.Accounts.Contracts;
using GameNet.Accounts.Server.Data;
using GameNet.Accounts.Server.Services;
using Microsoft.EntityFrameworkCore;

namespace GameNet.Accounts.Server.Endpoints;

public static class ClientEndpoints
{
    public static IEndpointRouteBuilder MapClientEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/client");
        group.MapPost("/enroll", EnrollAsync);
        group.MapGet("/me/services", GetMyServicesAsync);
        return endpoints;
    }

    private static async Task<IResult> EnrollAsync(
        ClientEnrollmentRequest request,
        HttpContext context,
        IDbContextFactory<GameNetDbContext>? dbFactory,
        CancellationToken cancellationToken)
    {
        if (!context.Request.IsHttps && !IsLoopback(context))
            return Results.Json(new ApiError("https_required", "ثبت کلاینت از طریق LAN فقط با HTTPS امکان‌پذیر است."),
                statusCode: StatusCodes.Status426UpgradeRequired);
        if (dbFactory is null) return DatabaseNotConfigured();

        if (string.IsNullOrWhiteSpace(request.StationCode) || request.StationCode.Length > 32
            || string.IsNullOrWhiteSpace(request.EnrollmentToken) || request.EnrollmentToken.Length > 128
            || string.IsNullOrWhiteSpace(request.PublicKeySpkiBase64) || request.PublicKeySpkiBase64.Length > 1024)
            return Results.BadRequest(new ApiError("enrollment_request_invalid", "اطلاعات ثبت کلاینت کامل یا معتبر نیست."));

        byte[] token;
        byte[] publicKeyBytes;
        try { token = Convert.FromBase64String(request.EnrollmentToken); publicKeyBytes = Convert.FromBase64String(request.PublicKeySpkiBase64); }
        catch (FormatException)
        {
            return Results.BadRequest(new ApiError("enrollment_request_invalid", "کد ثبت یا کلید عمومی قالب معتبر ندارد."));
        }

        if (token.Length != 32 || publicKeyBytes.Length is < 64 or > 512)
        {
            CryptographicOperations.ZeroMemory(token);
            CryptographicOperations.ZeroMemory(publicKeyBytes);
            return Results.BadRequest(new ApiError("enrollment_request_invalid", "کد ثبت یا کلید عمومی اندازه معتبر ندارد."));
        }

        try
        {
            using var publicKey = ECDsa.Create();
            publicKey.ImportSubjectPublicKeyInfo(publicKeyBytes, out var read);
            if (read != publicKeyBytes.Length || publicKey.KeySize != 256) throw new CryptographicException();
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(token);
            CryptographicOperations.ZeroMemory(publicKeyBytes);
            return Results.BadRequest(new ApiError("device_key_invalid", "کلید عمومی دستگاه معتبر نیست."));
        }

        var tokenHash = SHA256.HashData(token);
        CryptographicOperations.ZeroMemory(token);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            var stationCode = request.StationCode.Trim().ToUpperInvariant();
            var device = await db.Devices.FromSqlInterpolated(
                $@"SELECT * FROM managed_devices WHERE ""StationCode"" = {stationCode} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);

            if (device is null || !device.IsEnabled || device.EnrolledAtUtc is not null
                || device.EnrollmentTokenHash is null || device.EnrollmentTokenExpiresAtUtc is null
                || device.EnrollmentTokenExpiresAtUtc <= DateTimeOffset.UtcNow)
                return Unauthorized();
            if (!CryptographicOperations.FixedTimeEquals(device.EnrollmentTokenHash, tokenHash)) return Unauthorized();

            var now = DateTimeOffset.UtcNow;
            device.DevicePublicKey = publicKeyBytes.ToArray();
            var publicKeyHash = SHA256.HashData(publicKeyBytes);
            device.DeviceCertificateThumbprint = Convert.ToHexString(publicKeyHash);
            CryptographicOperations.ZeroMemory(publicKeyHash);
            CryptographicOperations.ZeroMemory(device.EnrollmentTokenHash);
            device.EnrollmentTokenHash = null;
            device.EnrollmentTokenExpiresAtUtc = null;
            device.EnrolledAtUtc = now;
            device.LastSeenAtUtc = now;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.Ok(new ClientEnrollmentResponse(device.Id, device.StationCode, now));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(tokenHash);
            CryptographicOperations.ZeroMemory(publicKeyBytes);
        }
    }

    private static async Task<IResult> GetMyServicesAsync(
        HttpContext context,
        DeviceRequestAuthenticator authenticator,
        IDbContextFactory<GameNetDbContext>? dbFactory,
        CancellationToken cancellationToken)
    {
        var device = await authenticator.AuthenticateAsync(context, cancellationToken);
        if (dbFactory is null) return DatabaseNotConfigured();

        if (device is null)
        {
            // A manager-reset device has no public key until the client completes enrollment again.
            if (Guid.TryParse(
                context.Request.Headers[DeviceRequestAuthenticator.DeviceIdHeader].ToString(),
                out var candidateDeviceId))
            {
                await using var statusDb = await dbFactory.CreateDbContextAsync(cancellationToken);
                var registration = await statusDb.Devices.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == candidateDeviceId, cancellationToken);

                if (registration is { IsEnabled: true, DevicePublicKey: null, EnrolledAtUtc: null })
                {
                    return Results.Json(
                        new ApiError(
                            "device_reenrollment_required",
                            "مدیر ثبت این کامپیوتر را بازنشانی کرده است؛ کد ثبت جدید را وارد کن."),
                        statusCode: StatusCodes.Status409Conflict);
                }
            }

            return Results.Json(
                new ApiError("device_authentication_failed", "هویت این کامپیوتر معتبر نیست یا دستگاه غیرفعال شده است."),
                statusCode: StatusCodes.Status401Unauthorized);
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        // Revoke access immediately when either the assignment or managed account is disabled.
        // Also fail closed if an inconsistent service/account pair is ever found in the database.
        var serviceIds = await db.Assignments.AsNoTracking()
            .Join(
                db.Accounts.AsNoTracking().Where(account => account.IsEnabled),
                assignment => assignment.AccountId,
                account => account.Id,
                (assignment, account) => new { assignment, account })
            .Where(item => item.assignment.DeviceId == device.DeviceId
                && item.assignment.IsEnabled
                && item.assignment.ServiceId == item.account.ServiceId)
            .Select(item => item.assignment.ServiceId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var profiles = await db.LauncherProfiles.AsNoTracking()
            .Where(item => item.IsEnabled && serviceIds.Contains(item.ServiceId))
            .ToDictionaryAsync(item => item.ServiceId, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var services = serviceIds.Select(AccountServiceCatalog.Find)
            .Where(item => item is { IsClientLaunchable: true } && profiles.ContainsKey(item.Id))
            .Select(item =>
            {
                var profile = profiles[item!.Id];
                return new ClientServiceItem(item.Id, item.DisplayName, profile.ExecutablePath, profile.SignerCertificateSha256);
            }).OrderBy(item => item.DisplayName).ToArray();
        return Results.Ok(new ClientServiceListResponse(device.StationCode, services));
    }

    private static IResult Unauthorized() =>
        Results.Json(new ApiError("enrollment_token_invalid", "کد ثبت معتبر نیست، منقضی شده یا قبلاً استفاده شده است."),
            statusCode: StatusCodes.Status401Unauthorized);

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
