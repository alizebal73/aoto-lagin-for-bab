using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using GameNet.Accounts.Server.Data;
using GameNet.Accounts.Server.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace GameNet.Accounts.Server.Services;

public sealed class DeviceRequestAuthenticator(
    IDbContextFactory<GameNetDbContext> dbFactory,
    ILogger<DeviceRequestAuthenticator> logger)
{
    public const string DeviceIdHeader = "X-GameNet-Device-Id";
    public const string TimestampHeader = "X-GameNet-Timestamp";
    public const string NonceHeader = "X-GameNet-Nonce";
    public const string SignatureHeader = "X-GameNet-Signature";
    private static readonly TimeSpan AllowedClockSkew = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan NonceRetention = TimeSpan.FromMinutes(10);

    public async Task<AuthenticatedDevice?> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (!context.Request.IsHttps && !IsLoopback(context)) return null;
        if (!Guid.TryParse(context.Request.Headers[DeviceIdHeader].ToString(), out var deviceId)
            || !long.TryParse(context.Request.Headers[TimestampHeader].ToString(), NumberStyles.None,
                CultureInfo.InvariantCulture, out var timestamp)) return null;

        var nonceText = context.Request.Headers[NonceHeader].ToString();
        var signatureText = context.Request.Headers[SignatureHeader].ToString();
        if (string.IsNullOrWhiteSpace(nonceText) || string.IsNullOrWhiteSpace(signatureText)) return null;

        DateTimeOffset requestTime;
        try { requestTime = DateTimeOffset.FromUnixTimeSeconds(timestamp); }
        catch (ArgumentOutOfRangeException) { return null; }
        var now = DateTimeOffset.UtcNow;
        if ((now - requestTime).Duration() > AllowedClockSkew) return null;

        byte[] nonce;
        byte[] signature;
        try { nonce = Convert.FromBase64String(nonceText); signature = Convert.FromBase64String(signatureText); }
        catch (FormatException) { return null; }

        if (nonce.Length != 16 || signature.Length != 64)
        {
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(signature);
            return null;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var device = await db.Devices.SingleOrDefaultAsync(
            item => item.Id == deviceId && item.IsEnabled && item.EnrolledAtUtc != null, cancellationToken);
        if (device?.DevicePublicKey is null)
        {
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(signature);
            return null;
        }

        byte[]? signedData = null;
        byte[]? nonceHash = null;
        try
        {
            var pathAndQuery = $"{context.Request.PathBase}{context.Request.Path}{context.Request.QueryString}";
            signedData = Encoding.UTF8.GetBytes(string.Join("\n", context.Request.Method.ToUpperInvariant(),
                pathAndQuery, timestamp.ToString(CultureInfo.InvariantCulture), nonceText));
            using var publicKey = ECDsa.Create();
            publicKey.ImportSubjectPublicKeyInfo(device.DevicePublicKey, out var bytesRead);
            if (bytesRead != device.DevicePublicKey.Length || publicKey.KeySize != 256
                || !publicKey.VerifyData(signedData, signature, HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) return null;

            nonceHash = SHA256.HashData(nonce);
            await db.DeviceRequestNonces.Where(item => item.CreatedAtUtc < now.Subtract(NonceRetention))
                .ExecuteDeleteAsync(cancellationToken);
            db.DeviceRequestNonces.Add(new DeviceRequestNonce
            {
                Id = Guid.NewGuid(), DeviceId = device.Id, NonceHash = nonceHash, CreatedAtUtc = now
            });
            device.LastSeenAtUtc = now;
            await db.SaveChangesAsync(cancellationToken);
            return new AuthenticatedDevice(device.Id, device.StationCode);
        }
        catch (CryptographicException) { return null; }
        catch (DbUpdateException)
        {
            logger.LogWarning("A repeated signed client request was rejected for device {DeviceId}.", deviceId);
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(signature);
            if (signedData is not null) CryptographicOperations.ZeroMemory(signedData);
            if (nonceHash is not null) CryptographicOperations.ZeroMemory(nonceHash);
        }
    }

    private static bool IsLoopback(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        return address is not null && (IPAddress.IsLoopback(address)
            || (address.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(address.MapToIPv4())));
    }
}

public sealed record AuthenticatedDevice(Guid DeviceId, string StationCode);
