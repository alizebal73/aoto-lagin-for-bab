using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using GameNet.Accounts.Server.Data;
using GameNet.Accounts.Server.Data.Entities;
using GameNet.Accounts.Server.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Xunit;

namespace GameNet.Accounts.Server.Tests;

public sealed class DeviceRequestAuthenticatorTests
{
    [Fact]
    public async Task AuthenticateAsync_AcceptsValidRequest_RejectsReplay_AndRejectsDisabledDevice()
    {
        var connectionString = Environment.GetEnvironmentVariable("GAMENET_TEST_DB");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // The PostgreSQL workflow supplies this variable.
            return;
        }

        var options = new DbContextOptionsBuilder<GameNetDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        var factory = new TestDbContextFactory(options);

        // The authentication test may run in parallel with the migration smoke test.
        // Ensure its schema independently before inserting a device or audit event.
        await using (var migrationDb = await factory.CreateDbContextAsync())
        {
            await migrationDb.Database.MigrateAsync();
        }

        var deviceId = Guid.NewGuid();
        var stationCode = $"CI-{Guid.NewGuid():N}"[..23];

        using var deviceKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = deviceKey.ExportSubjectPublicKeyInfo();
        var certificatePin = Convert.ToHexString(SHA256.HashData(publicKey));

        using var loggerFactory = LoggerFactory.Create(_ => { });
        var authenticator = new DeviceRequestAuthenticator(
            factory,
            loggerFactory.CreateLogger<DeviceRequestAuthenticator>());

        try
        {
            await using (var seedDb = await factory.CreateDbContextAsync())
            {
                seedDb.Devices.Add(new ManagedDevice
                {
                    Id = deviceId,
                    StationCode = stationCode,
                    DisplayName = "CI device",
                    DeviceCertificateThumbprint = certificatePin,
                    DevicePublicKey = publicKey,
                    EnrolledAtUtc = DateTimeOffset.UtcNow,
                    IsEnabled = true
                });
                await seedDb.SaveChangesAsync();
            }

            var firstRequest = CreateSignedRequest(deviceId, deviceKey);
            var authenticated = await authenticator.AuthenticateAsync(
                firstRequest,
                CancellationToken.None);

            Assert.NotNull(authenticated);
            Assert.Equal(deviceId, authenticated.DeviceId);
            Assert.Equal(stationCode, authenticated.StationCode);

            var requestBody = Encoding.UTF8.GetBytes("{\"sessionId\":\"00000000-0000-0000-0000-000000000001\",\"serviceId\":\"steam\"}");
            var signedBodyRequest = CreateSignedRequest(
                deviceId, deviceKey, HttpMethods.Post, "/api/v1/client/me/sessions/", requestBody);
            var authenticatedBody = await authenticator.AuthenticateAsync(signedBodyRequest, CancellationToken.None);
            Assert.NotNull(authenticatedBody);

            var bodyTamperRequest = CreateSignedRequest(
                deviceId, deviceKey, HttpMethods.Post, "/api/v1/client/me/sessions/", requestBody);
            var tamperedBody = Encoding.UTF8.GetBytes("{\"sessionId\":\"00000000-0000-0000-0000-000000000002\",\"serviceId\":\"steam\"}");
            bodyTamperRequest.Request.Body = new MemoryStream(tamperedBody);
            bodyTamperRequest.Request.ContentLength = tamperedBody.Length;
            var tamperedBodyResult = await authenticator.AuthenticateAsync(bodyTamperRequest, CancellationToken.None);
            Assert.Null(tamperedBodyResult);

            // HTTP/2 requests can carry a body without Content-Length or Transfer-Encoding.
            // A signature that omits the body hash must still be rejected on session routes.
            var missingLengthRequest = CreateSignedRequest(
                deviceId, deviceKey, HttpMethods.Post, "/api/v1/client/me/sessions/");
            missingLengthRequest.Request.Protocol = "HTTP/2";
            missingLengthRequest.Request.Body = new MemoryStream(requestBody, writable: false);
            missingLengthRequest.Request.ContentLength = null;
            var missingLengthResult = await authenticator.AuthenticateAsync(
                missingLengthRequest, CancellationToken.None);
            Assert.Null(missingLengthResult);

            CryptographicOperations.ZeroMemory(requestBody);
            CryptographicOperations.ZeroMemory(tamperedBody);

            // The exact same signed request must not be reusable.
            var replay = await authenticator.AuthenticateAsync(
                firstRequest,
                CancellationToken.None);
            Assert.Null(replay);

            await using (var disableDb = await factory.CreateDbContextAsync())
            {
                var device = await disableDb.Devices.SingleAsync(item => item.Id == deviceId);
                device.IsEnabled = false;
                await disableDb.SaveChangesAsync();
            }

            var afterDisable = CreateSignedRequest(deviceId, deviceKey);
            var disabledResult = await authenticator.AuthenticateAsync(
                afterDisable,
                CancellationToken.None);

            Assert.Null(disabledResult);
        }
        finally
        {
            await using var cleanupDb = await factory.CreateDbContextAsync();
            await cleanupDb.DeviceRequestNonces
                .Where(item => item.DeviceId == deviceId)
                .ExecuteDeleteAsync();
            await cleanupDb.Devices
                .Where(item => item.Id == deviceId)
                .ExecuteDeleteAsync();
            CryptographicOperations.ZeroMemory(publicKey);
        }
    }

    private static DefaultHttpContext CreateSignedRequest(
        Guid deviceId,
        ECDsa privateKey,
        string method = "GET",
        string path = "/api/v1/client/me/services",
        byte[]? body = null)
    {
        var nonceBytes = RandomNumberGenerator.GetBytes(16);
        var nonce = Convert.ToBase64String(nonceBytes);
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            .ToString(CultureInfo.InvariantCulture);
        var canonicalText = $"{method.ToUpperInvariant()}\n{path}\n{timestamp}\n{nonce}";
        byte[]? bodyHash = null;
        if (body is { Length: > 0 })
        {
            bodyHash = SHA256.HashData(body);
            canonicalText += "\n" + Convert.ToHexString(bodyHash);
        }

        var canonical = Encoding.UTF8.GetBytes(canonicalText);
        var signature = privateKey.SignData(
            canonical,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        try
        {
            var context = new DefaultHttpContext();
            context.Connection.RemoteIpAddress = IPAddress.Loopback;
            context.Request.Method = method;
            context.Request.Path = path;
            context.Request.Headers[DeviceRequestAuthenticator.DeviceIdHeader] = deviceId.ToString("D");
            context.Request.Headers[DeviceRequestAuthenticator.TimestampHeader] = timestamp;
            context.Request.Headers[DeviceRequestAuthenticator.NonceHeader] = nonce;
            context.Request.Headers[DeviceRequestAuthenticator.SignatureHeader] = Convert.ToBase64String(signature);
            if (body is { Length: > 0 })
            {
                context.Request.ContentType = "application/json";
                context.Request.ContentLength = body.Length;
                context.Request.Body = new MemoryStream(body, writable: false);
            }
            return context;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(nonceBytes);
            CryptographicOperations.ZeroMemory(canonical);
            CryptographicOperations.ZeroMemory(signature);
            if (bodyHash is not null) CryptographicOperations.ZeroMemory(bodyHash);
        }
    }

    private sealed class TestDbContextFactory(DbContextOptions<GameNetDbContext> options)
        : IDbContextFactory<GameNetDbContext>
    {
        public GameNetDbContext CreateDbContext() => new(options);

        public Task<GameNetDbContext> CreateDbContextAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameNetDbContext(options));
    }
}
