using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace GameNet.Accounts.Client;

public partial class MainWindow : Window
{
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly string _serverBaseUrl;

    public MainWindow()
    {
        InitializeComponent();
        _serverBaseUrl = ReadServerBaseUrl();
        Loaded += async (_, _) => await RefreshServerStatusAsync();
        Closed += (_, _) => _httpClient.Dispose();
    }

    private static string ReadServerBaseUrl()
    {
        const string safeDefault = "https://192.168.0.9:5081";
        var configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");

        if (!File.Exists(configPath))
        {
            return safeDefault;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(configPath));
            if (document.RootElement.TryGetProperty("Server", out var server)
                && server.TryGetProperty("BaseUrl", out var baseUrl)
                && Uri.TryCreate(baseUrl.GetString(), UriKind.Absolute, out var uri)
                && IsAllowedServerUri(uri))
            {
                return uri.ToString().TrimEnd('/');
            }
        }
        catch (JsonException)
        {
            // Invalid settings must not cause the client to contact an arbitrary host.
        }
        catch (IOException)
        {
            // Use the known local-network default if the settings file cannot be read.
        }
        catch (UnauthorizedAccessException)
        {
            // Use the known local-network default if the settings file cannot be read.
        }

        return safeDefault;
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
            if (IPAddress.IsLoopback(address))
            {
                return uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;
            }

            return uri.Scheme == Uri.UriSchemeHttps && IsPrivateLanAddress(address);
        }

        return uri.Scheme == Uri.UriSchemeHttps
            && (uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsPrivateLanAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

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

    private async Task RefreshServerStatusAsync()
    {
        try
        {
            using var response = await _httpClient.GetAsync($"{_serverBaseUrl}/health/live");
            if (response.IsSuccessStatusCode)
            {
                ServerStatusDot.Fill = new SolidColorBrush(Color.FromRgb(57, 190, 130));
                ServerStatusText.Text = "سرور مدیر در دسترس است؛ ثبت دستگاه هنوز انجام نشده است";
                return;
            }
        }
        catch (HttpRequestException)
        {
            // Expected until the manager server is configured for authenticated LAN/TLS access.
        }
        catch (TaskCanceledException)
        {
            // Keep the launcher responsive if the server is offline.
        }

        ServerStatusDot.Fill = new SolidColorBrush(Color.FromRgb(220, 100, 100));
        ServerStatusText.Text = "ارتباط امن با سرور مدیر برقرار نیست";
    }
}
