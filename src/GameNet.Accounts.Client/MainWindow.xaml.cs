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
        var configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (!File.Exists(configPath))
        {
            return "https://192.168.0.9:5081";
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(configPath));
            if (document.RootElement.TryGetProperty("Server", out var server)
                && server.TryGetProperty("BaseUrl", out var baseUrl)
                && Uri.TryCreate(baseUrl.GetString(), UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback))
            {
                return uri.ToString().TrimEnd('/');
            }
        }
        catch (JsonException)
        {
            // A malformed local settings file must not cause the client to use an untrusted URL.
        }

        return "https://192.168.0.9:5081";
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
