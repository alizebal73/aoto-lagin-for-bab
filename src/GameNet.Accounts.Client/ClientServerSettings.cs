using System.IO;
using System.Net;
using System.Text.Json;

namespace GameNet.Accounts.Client;

public sealed record ClientServerSettings(string BaseUrl, string CertificateSha256)
{
    public static ClientServerSettings Load()
    {
        const string defaultUrl = "https://192.168.0.9:5081";
        const string defaultPin = "";
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");

        if (!File.Exists(path)) return new ClientServerSettings(defaultUrl, defaultPin);

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.TryGetProperty("Server", out var server)
                && server.TryGetProperty("BaseUrl", out var baseUrl)
                && Uri.TryCreate(baseUrl.GetString(), UriKind.Absolute, out var uri)
                && IsAllowedServerUri(uri))
            {
                var pin = server.TryGetProperty("CertificateSha256", out var certificatePin)
                    ? certificatePin.GetString() ?? defaultPin
                    : defaultPin;
                return new ClientServerSettings(uri.ToString().TrimEnd('/'), pin);
            }
        }
        catch (JsonException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return new ClientServerSettings(defaultUrl, defaultPin);
    }

    private static bool IsAllowedServerUri(Uri uri)
    {
        if (!string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || uri.AbsolutePath != "/")
        {
            return false;
        }

        if (IPAddress.TryParse(uri.Host, out var address))
        {
            if (IPAddress.IsLoopback(address)) return uri.Scheme is "http" or "https";
            return uri.Scheme == "https" && IsPrivateLanAddress(address);
        }

        return uri.Scheme == "https"
            && (uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsPrivateLanAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            return address.IsIPv6LinkLocal || (bytes[0] & 0xFE) == 0xFC;
        }

        var ipv4 = address.GetAddressBytes();
        return ipv4[0] == 10
            || (ipv4[0] == 172 && ipv4[1] is >= 16 and <= 31)
            || (ipv4[0] == 192 && ipv4[1] == 168)
            || (ipv4[0] == 169 && ipv4[1] == 254);
    }
}
