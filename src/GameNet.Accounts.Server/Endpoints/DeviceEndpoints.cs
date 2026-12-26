using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using GameNet.Accounts.Contracts;
using GameNet.Accounts.Server.Data;
using GameNet.Accounts.Server.Data.Entities;
using GameNet.Accounts.Server.Services;
using Microsoft.EntityFrameworkCore;

namespace GameNet.Accounts.Server.Endpoints;

public static partial class DeviceEndpoints
{
    private const string AdminSessionHeader = "X-GameNet-Admin-Session";
    private static readonly TimeSpan EnrollmentTokenLifetime = TimeSpan.FromMinutes(30);

    public static IEndpointRouteBuilder MapDeviceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/admin/devices");
        group.MapGet("/", ListAsync);
        group.MapPost("/", CreateAsync);
        group.MapPut("/{id:guid}", UpdateAsync);
        group.MapPost("/{id:guid}/enrollment-token", RotateEnrollmentTokenAsync);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        IServiceProvider services,
        VaultSessionManager sessions,
        CancellationToken cancellationToken)
    {
        var authorized = Authorize(context, sessions);
        if (authorized.Error is not null)
        {
            return authorized.Error;
        }

        var dbFactory = services.GetService<IDbContextFactory<GameNetDbContext>>();
        if (dbFactory is null)
        {
            return DatabaseNotConfigured();
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var devices = await db.Devices
            .AsNoTracking()
            .OrderBy(item => item.StationCode)
            .Select(item => ToSummary(item))
            .ToListAsync(cancellationToken);

        return Results.Ok(new DeviceListResponse(devices));
    }

    private static async Task<IResult> CreateAsync(
        DeviceCreateRequest request,
        HttpContext context,
        IServiceProvider services,
        VaultSessionManager sessions,
        CancellationToken cancellationToken)
    {
        var authorized = Authorize(context, sessions);
        if (authorized.Error is not null)
        {
            return authorized.Error;
        }

        var dbFactory = services.GetService<IDbContextFactory<GameNetDbContext>>();
        if (dbFactory is null)
        {
            return DatabaseNotConfigured();
        }

        var validationError = ValidateDeviceInput(request.StationCode, request.DisplayName, request.StaticIpAddress);
        if (validationError is not null)
        {
            return validationError;
        }

        var stationCode = request.StationCode.Trim().ToUpperInvariant();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        if (await db.Devices.AnyAsync(item => item.StationCode == stationCode, cancellationToken))
        {
            return Results.Conflict(new ApiError("station_code_exists", "این شماره کیس قبلاً ثبت شده است."));
        }

        var tokenBytes = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToBase64String(tokenBytes);
        var tokenHash = SHA256.HashData(tokenBytes);
        CryptographicOperations.ZeroMemory(tokenBytes);

        var expiresAt = DateTimeOffset.UtcNow.Add(EnrollmentTokenLifetime);
        var device = new ManagedDevice
        {
            Id = Guid.NewGuid(),
            StationCode = stationCode,
            DisplayName = request.DisplayName.Trim(),
            StaticIpAddress = NormalizeIp(request.StaticIpAddress),
            EnrollmentTokenHash = tokenHash,
            EnrollmentTokenExpiresAtUtc = expiresAt,
            IsEnabled = true,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        db.Devices.Add(device);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            CryptographicOperations.ZeroMemory(tokenHash);
            return Results.Conflict(new ApiError("station_code_exists", "این شماره کیس قبلاً ثبت شده است."));
        }

        return Results.Created(
            $"/api/v1/admin/devices/{device.Id}",
            new DeviceEnrollmentResponse(ToSummary(device), token, expiresAt));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id,
        DeviceUpdateRequest request,
        HttpContext context,
        IServiceProvider services,
        VaultSessionManager sessions,
        ClientSessionManager clientSessions,
        CredentialGrantManager credentialGrants,
        CancellationToken cancellationToken)
    {
        var authorized = Authorize(context, sessions);
        if (authorized.Error is not null)
        {
            return authorized.Error;
        }

        var dbFactory = services.GetService<IDbContextFactory<GameNetDbContext>>();
        if (dbFactory is null)
        {
            return DatabaseNotConfigured();
        }

        var validationError = ValidateDeviceInput("PC-1", request.DisplayName, request.StaticIpAddress);
        if (validationError is not null)
        {
            return validationError;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var device = await db.Devices.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (device is null)
        {
            return Results.NotFound(new ApiError("device_not_found", "کامپیوتر پیدا نشد."));
        }

        device.DisplayName = request.DisplayName.Trim();
        device.StaticIpAddress = NormalizeIp(request.StaticIpAddress);
        device.IsEnabled = request.IsEnabled;
        if (!device.IsEnabled && device.EnrollmentTokenHash is not null)
        {
            CryptographicOperations.ZeroMemory(device.EnrollmentTokenHash);
            device.EnrollmentTokenHash = null;
            device.EnrollmentTokenExpiresAtUtc = null;
        }

        await db.SaveChangesAsync(cancellationToken);
        if (!device.IsEnabled)
        {
            clientSessions.RevokeDevice(device.Id);
            credentialGrants.RevokeDevice(device.Id);
        }

        return Results.Ok(ToSummary(device));
    }

    private static async Task<IResult> RotateEnrollmentTokenAsync(
        Guid id,
        HttpContext context,
        IServiceProvider services,
        VaultSessionManager sessions,
        ClientSessionManager clientSessions,
        CredentialGrantManager credentialGrants,
        CancellationToken cancellationToken)
    {
        var authorized = Authorize(context, sessions);
        if (authorized.Error is not null)
        {
            return authorized.Error;
        }

        var dbFactory = services.GetService<IDbContextFactory<GameNetDbContext>>();
        if (dbFactory is null)
        {
            return DatabaseNotConfigured();
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var device = await db.Devices.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (device is null)
        {
            return Results.NotFound(new ApiError("device_not_found", "کامپیوتر پیدا نشد."));
        }

        if (!device.IsEnabled)
        {
            return Results.Conflict(new ApiError("device_disabled", "ابتدا کامپیوتر را فعال کن."));
        }

        var wasEnrolled = device.EnrolledAtUtc is not null
            || device.DevicePublicKey is not null;

        if (wasEnrolled)
        {
            // Revoke the old device key immediately. Existing account assignments remain bound
            // to the StationCode/DeviceId and become usable again only after a fresh enrollment.
            await db.DeviceRequestNonces
                .Where(item => item.DeviceId == device.Id)
                .ExecuteDeleteAsync(cancellationToken);

            device.DevicePublicKey = null;
            device.DeviceCertificateThumbprint = null;
            device.EnrolledAtUtc = null;
            device.LastSeenAtUtc = null;
        }

        var tokenBytes = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToBase64String(tokenBytes);
        var tokenHash = SHA256.HashData(tokenBytes);
        CryptographicOperations.ZeroMemory(tokenBytes);

        if (device.EnrollmentTokenHash is not null)
        {
            CryptographicOperations.ZeroMemory(device.EnrollmentTokenHash);
        }

        var expiresAt = DateTimeOffset.UtcNow.Add(EnrollmentTokenLifetime);
        device.EnrollmentTokenHash = tokenHash;
        device.EnrollmentTokenExpiresAtUtc = expiresAt;
        await db.SaveChangesAsync(cancellationToken);

        clientSessions.RevokeDevice(device.Id);
        credentialGrants.RevokeDevice(device.Id);

        return Results.Ok(new DeviceEnrollmentResponse(ToSummary(device), token, expiresAt));
    }

    private static (bool Success, IResult? Error) Authorize(
        HttpContext context,
        VaultSessionManager sessions)
    {
        if (!IsLoopback(context))
        {
            return (false, Results.NotFound());
        }

        var token = context.Request.Headers[AdminSessionHeader].ToString();
        return sessions.Acquire(token) is null
            ? (false, UnauthorizedResult())
            : (true, null);
    }

    private static IResult? ValidateDeviceInput(
        string? stationCode,
        string? displayName,
        string? staticIpAddress)
    {
        if (string.IsNullOrWhiteSpace(stationCode)
            || stationCode.Trim().Length > 32
            || !StationCodePattern().IsMatch(stationCode.Trim()))
        {
            return Results.BadRequest(new ApiError(
                "station_code_invalid",
                "شماره کیس فقط می‌تواند شامل حروف لاتین، عدد، خط فاصله و زیرخط باشد و حداکثر ۳۲ نویسه باشد."));
        }

        if (string.IsNullOrWhiteSpace(displayName) || displayName.Trim().Length > 80)
        {
            return Results.BadRequest(new ApiError(
                "device_name_invalid",
                "نام کامپیوتر باید بین ۱ تا ۸۰ نویسه باشد."));
        }

        if (!string.IsNullOrWhiteSpace(staticIpAddress)
            && !IPAddress.TryParse(staticIpAddress.Trim(), out _))
        {
            return Results.BadRequest(new ApiError(
                "static_ip_invalid",
                "آدرس IP معتبر نیست."));
        }

        return null;
    }

    private static string? NormalizeIp(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : IPAddress.Parse(value.Trim()).ToString();

    private static DeviceSummary ToSummary(ManagedDevice device) =>
        new(
            device.Id,
            device.StationCode,
            device.DisplayName,
            device.StaticIpAddress,
            device.IsEnabled,
            device.IsEnabled
                && device.LastSeenAtUtc is { } lastSeen
                && DateTimeOffset.UtcNow - lastSeen <= TimeSpan.FromSeconds(90),
            device.EnrolledAtUtc is not null && device.DevicePublicKey is not null,
            device.LastSeenAtUtc,
            device.EnrolledAtUtc,
            device.CreatedAtUtc);

    private static IResult DatabaseNotConfigured() =>
        Results.Json(
            new ApiError("database_not_configured", "پایگاه داده تنظیم نشده است."),
            statusCode: StatusCodes.Status503ServiceUnavailable);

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

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]{0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex StationCodePattern();
}
