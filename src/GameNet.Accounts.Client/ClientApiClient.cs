using System.IO;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameNet.Accounts.Contracts;

namespace GameNet.Accounts.Client;

public sealed class ClientApiClient : IDisposable
{
    private static readonly JsonSerializerOptions SignedRequestJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _httpClient;
    private readonly byte[]? _expectedPin;

    public ClientApiClient(string baseUrl, string certificateSha256)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
            || !string.IsNullOrEmpty(baseUri.UserInfo)
            || !string.IsNullOrEmpty(baseUri.Query)
            || !string.IsNullOrEmpty(baseUri.Fragment)
            || baseUri.AbsolutePath != "/")
        {
            throw new ArgumentException("Server address is invalid.", nameof(baseUrl));
        }

        if (baseUri.Scheme != Uri.UriSchemeHttps && !baseUri.IsLoopback)
        {
            throw new InvalidOperationException("Client LAN connections require HTTPS.");
        }

        if (baseUri.Scheme == Uri.UriSchemeHttps)
        {
            try
            {
                _expectedPin = Convert.FromHexString(
                    new string((certificateSha256 ?? string.Empty).Where(Uri.IsHexDigit).ToArray()));
            }
            catch (FormatException)
            {
                throw new InvalidOperationException("Server certificate SHA-256 pin is invalid.");
            }

            if (_expectedPin.Length != 32)
            {
                throw new InvalidOperationException(
                    "Server certificate SHA-256 pin is not configured. The client will not connect.");
            }
        }

        var handler = new HttpClientHandler();
        if (baseUri.Scheme == Uri.UriSchemeHttps)
        {
            handler.ServerCertificateCustomValidationCallback = (_, certificate, _, errors) =>
            {
                if (certificate is null
                    || (errors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0)
                {
                    return false;
                }

                var now = DateTime.UtcNow;
                if (now < certificate.NotBefore.ToUniversalTime()
                    || now > certificate.NotAfter.ToUniversalTime())
                {
                    return false;
                }

                var actualPin = certificate.GetCertHash(HashAlgorithmName.SHA256);
                try { return CryptographicOperations.FixedTimeEquals(_expectedPin!, actualPin); }
                finally { CryptographicOperations.ZeroMemory(actualPin); }
            };
        }

        _httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri(baseUri.ToString().TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(10)
        };
    }

    public async Task<ClientEnrollmentResponse> EnrollAsync(
        string stationCode,
        string enrollmentToken,
        string publicKeySpki,
        CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync(
            "api/v1/client/enroll",
            new ClientEnrollmentRequest(stationCode, enrollmentToken, publicKeySpki),
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw await CreateApiExceptionAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<ClientEnrollmentResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidDataException("Server returned an empty enrollment response.");
    }

    public async Task<ClientServiceListResponse> GetMyServicesAsync(
        ClientDeviceIdentity identity,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        const string relativePath = "api/v1/client/me/services";
        var absoluteUri = new Uri(_httpClient.BaseAddress!, relativePath);
        var requestPath = absoluteUri.AbsolutePath + absoluteUri.Query;
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var nonceBytes = RandomNumberGenerator.GetBytes(16);
        var nonce = Convert.ToBase64String(nonceBytes);
        var canonical = Encoding.UTF8.GetBytes($"GET\n{requestPath}\n{timestamp}\n{nonce}");
        byte[]? signature = null;

        try
        {
            signature = identity.Sign(canonical);
            using var request = new HttpRequestMessage(HttpMethod.Get, relativePath);
            request.Headers.TryAddWithoutValidation("X-GameNet-Device-Id", identity.DeviceId.ToString("D"));
            request.Headers.TryAddWithoutValidation("X-GameNet-Timestamp", timestamp);
            request.Headers.TryAddWithoutValidation("X-GameNet-Nonce", nonce);
            request.Headers.TryAddWithoutValidation("X-GameNet-Signature", Convert.ToBase64String(signature));

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw await CreateApiExceptionAsync(response, cancellationToken);
            }

            return await response.Content.ReadFromJsonAsync<ClientServiceListResponse>(
                cancellationToken: cancellationToken)
                ?? throw new InvalidDataException("Server returned an empty service list.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(nonceBytes);
            CryptographicOperations.ZeroMemory(canonical);
            if (signature is not null) CryptographicOperations.ZeroMemory(signature);
        }
    }

    /// <summary>
    /// Consumes the manager-approved, one-use credential grant for this device
    /// and service. Call only when a verified provider-specific login adapter is ready.
    /// </summary>
    public async Task<ClientCredentialResponse> GetMyCredentialAsync(
        ClientDeviceIdentity identity,
        string serviceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (string.IsNullOrWhiteSpace(serviceId) || serviceId.Length > 80)
        {
            throw new ArgumentException("Service ID is invalid.", nameof(serviceId));
        }

        var relativePath = "api/v1/client/me/credentials/" + Uri.EscapeDataString(serviceId);
        var absoluteUri = new Uri(_httpClient.BaseAddress!, relativePath);
        var requestPath = absoluteUri.AbsolutePath + absoluteUri.Query;
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var nonceBytes = RandomNumberGenerator.GetBytes(16);
        var nonce = Convert.ToBase64String(nonceBytes);
        var canonical = Encoding.UTF8.GetBytes($"POST\n{requestPath}\n{timestamp}\n{nonce}");
        byte[]? signature = null;

        try
        {
            signature = identity.Sign(canonical);
            using var request = new HttpRequestMessage(HttpMethod.Post, relativePath);
            request.Headers.TryAddWithoutValidation("X-GameNet-Device-Id", identity.DeviceId.ToString("D"));
            request.Headers.TryAddWithoutValidation("X-GameNet-Timestamp", timestamp);
            request.Headers.TryAddWithoutValidation("X-GameNet-Nonce", nonce);
            request.Headers.TryAddWithoutValidation("X-GameNet-Signature", Convert.ToBase64String(signature));

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw await CreateApiExceptionAsync(response, cancellationToken);
            }

            return await response.Content.ReadFromJsonAsync<ClientCredentialResponse>(
                cancellationToken: cancellationToken)
                ?? throw new InvalidDataException("Server returned an empty credential response.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(nonceBytes);
            CryptographicOperations.ZeroMemory(canonical);
            if (signature is not null)
            {
                CryptographicOperations.ZeroMemory(signature);
            }
        }
    }

    public Task<ClientSessionStartResponse> StartSessionAsync(
        ClientDeviceIdentity identity,
        string serviceId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serviceId) || sessionId == Guid.Empty)
        {
            throw new ArgumentException("Session or service ID is invalid.");
        }

        return SendSignedJsonAsync<ClientSessionStartRequest, ClientSessionStartResponse>(
            identity,
            HttpMethod.Post,
            "api/v1/client/me/sessions/",
            new ClientSessionStartRequest(sessionId, serviceId),
            cancellationToken);
    }

    public Task<ClientSessionHeartbeatResponse> HeartbeatSessionsAsync(
        ClientDeviceIdentity identity,
        IReadOnlyList<Guid> sessionIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sessionIds);
        if (sessionIds.Count > 16 || sessionIds.Any(id => id == Guid.Empty)
            || sessionIds.Distinct().Count() != sessionIds.Count)
        {
            throw new ArgumentException("Active session list is invalid.", nameof(sessionIds));
        }

        return SendSignedJsonAsync<ClientSessionHeartbeatRequest, ClientSessionHeartbeatResponse>(
            identity,
            HttpMethod.Post,
            "api/v1/client/me/sessions/heartbeat",
            new ClientSessionHeartbeatRequest(sessionIds),
            cancellationToken);
    }

    public Task EndSessionAsync(
        ClientDeviceIdentity identity,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (sessionId == Guid.Empty)
        {
            throw new ArgumentException("Session ID is invalid.", nameof(sessionId));
        }

        var relativePath = "api/v1/client/me/sessions/" + sessionId.ToString("D");
        return SendSignedNoContentAsync(identity, HttpMethod.Delete, relativePath, cancellationToken);
    }

    private async Task<TResponse> SendSignedJsonAsync<TRequest, TResponse>(
        ClientDeviceIdentity identity,
        HttpMethod method,
        string relativePath,
        TRequest body,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var absoluteUri = new Uri(_httpClient.BaseAddress!, relativePath);
        var requestPath = absoluteUri.AbsolutePath + absoluteUri.Query;
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var nonceBytes = RandomNumberGenerator.GetBytes(16);
        var nonce = Convert.ToBase64String(nonceBytes);
        var bodyBytes = JsonSerializer.SerializeToUtf8Bytes(body, SignedRequestJsonOptions);
        var bodyHash = SHA256.HashData(bodyBytes);
        var bodyHashText = Convert.ToHexString(bodyHash);
        var canonical = Encoding.UTF8.GetBytes(
            $"{method.Method.ToUpperInvariant()}\n{requestPath}\n{timestamp}\n{nonce}\n{bodyHashText}");
        byte[]? signature = null;

        try
        {
            signature = identity.Sign(canonical);
            using var request = new HttpRequestMessage(method, relativePath)
            {
                Content = new ByteArrayContent(bodyBytes)
            };
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            AddDeviceSignatureHeaders(request, identity, timestamp, nonce, signature);
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw await CreateApiExceptionAsync(response, cancellationToken);
            }

            return await response.Content.ReadFromJsonAsync<TResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidDataException("Server returned an empty session response.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(nonceBytes);
            CryptographicOperations.ZeroMemory(bodyBytes);
            CryptographicOperations.ZeroMemory(bodyHash);
            CryptographicOperations.ZeroMemory(canonical);
            if (signature is not null) CryptographicOperations.ZeroMemory(signature);
        }
    }

    private async Task SendSignedNoContentAsync(
        ClientDeviceIdentity identity,
        HttpMethod method,
        string relativePath,
        CancellationToken cancellationToken)
    {
        var absoluteUri = new Uri(_httpClient.BaseAddress!, relativePath);
        var requestPath = absoluteUri.AbsolutePath + absoluteUri.Query;
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var nonceBytes = RandomNumberGenerator.GetBytes(16);
        var nonce = Convert.ToBase64String(nonceBytes);
        var canonical = Encoding.UTF8.GetBytes($"{method.Method.ToUpperInvariant()}\n{requestPath}\n{timestamp}\n{nonce}");
        byte[]? signature = null;

        try
        {
            signature = identity.Sign(canonical);
            using var request = new HttpRequestMessage(method, relativePath);
            AddDeviceSignatureHeaders(request, identity, timestamp, nonce, signature);
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw await CreateApiExceptionAsync(response, cancellationToken);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(nonceBytes);
            CryptographicOperations.ZeroMemory(canonical);
            if (signature is not null) CryptographicOperations.ZeroMemory(signature);
        }
    }

    private static void AddDeviceSignatureHeaders(
        HttpRequestMessage request,
        ClientDeviceIdentity identity,
        string timestamp,
        string nonce,
        byte[] signature)
    {
        request.Headers.TryAddWithoutValidation("X-GameNet-Device-Id", identity.DeviceId.ToString("D"));
        request.Headers.TryAddWithoutValidation("X-GameNet-Timestamp", timestamp);
        request.Headers.TryAddWithoutValidation("X-GameNet-Nonce", nonce);
        request.Headers.TryAddWithoutValidation("X-GameNet-Signature", Convert.ToBase64String(signature));
    }

    private static async Task<ClientApiException> CreateApiExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        ApiError? error = null;
        try
        {
            error = await response.Content.ReadFromJsonAsync<ApiError>(
                cancellationToken: cancellationToken);
        }
        catch (System.Text.Json.JsonException)
        {
            // Proxies, server crashes, or non-JSON error pages must not turn a
            // normal API failure into an unhandled UI exception.
        }
        catch (NotSupportedException)
        {
            // Treat an unsupported error payload as a generic HTTP API failure.
        }

        return new ClientApiException(
            (int)response.StatusCode,
            error?.Code ?? "client_api_error",
            error?.Message ?? $"Server returned HTTP {(int)response.StatusCode}.");
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        if (_expectedPin is not null) CryptographicOperations.ZeroMemory(_expectedPin);
    }
}

public sealed class ClientApiException(int statusCode, string code, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}
