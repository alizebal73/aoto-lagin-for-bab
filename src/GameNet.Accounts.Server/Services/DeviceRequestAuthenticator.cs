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
    private const int MaximumSignedBodyLength = 64 * 1024;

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
        byte[]? requestBody = null;
        byte[]? bodyHash = null;
        try
        {
            // Session endpoints always carry JSON bodies. HTTP/2 requests may omit
            // both Content-Length and Transfer-Encoding, so body presence must not be
            // inferred from those headers on these routes.
            var sessionBodyEndpoint = HttpMethods.IsPost(context.Request.Method)
                && context.Request.Path.StartsWithSegments("/api/v1/client/me/sessions");
            var hasBody = sessionBodyEndpoint
                || context.Request.ContentLength is > 0
                || context.Request.Headers.ContainsKey("Transfer-Encoding");
            if (hasBody)
            {
                if (!context.Request.Body.CanSeek) return null;
                var originalPosition = context.Request.Body.Position;
                try
                {
                    context.Request.Body.Position = 0;
                    using var bodyBuffer = new MemoryStream();
                    await context.Request.Body.CopyToAsync(bodyBuffer, cancellationToken);
                    if (bodyBuffer.Length > MaximumSignedBodyLength) return null;
                    requestBody = bodyBuffer.ToArray();
                    bodyHash = SHA256.HashData(requestBody);
                }
                finally
                {
                    context.Request.Body.Position = originalPosition;
                }
            }

            var pathAndQuery = $"{context.Request.PathBase}{context.Request.Path}{context.Request.QueryString}";
            var canonical = string.Join("\n", context.Request.Method.ToUpperInvariant(),
                pathAndQuery, timestamp.ToString(CultureInfo.InvariantCulture), nonceText);
            if (bodyHash is not null) canonical += "\n" + Convert.ToHexString(bodyHash);
            signedData = Encoding.UTF8.GetBytes(canonical);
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
            if (requestBody is not null) CryptographicOperations.ZeroMemory(requestBody);
            if (bodyHash is not null) CryptographicOperations.ZeroMemory(bodyHash);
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
