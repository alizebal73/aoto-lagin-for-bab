using System.Net.Http;
using System.Windows;
using System.Windows.Media;

namespace GameNet.Accounts.Client;

public partial class MainWindow : Window
{
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(2) };
    private const string ServerBaseUrl = "http://127.0.0.1:5080";

    public MainWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await RefreshServerStatusAsync();
        Closed += (_, _) => _httpClient.Dispose();
    }

    private async Task RefreshServerStatusAsync()
    {
        try
        {
            using var response = await _httpClient.GetAsync($"{ServerBaseUrl}/health/live");
            if (response.IsSuccessStatusCode)
            {
                ServerStatusDot.Fill = new SolidColorBrush(Color.FromRgb(57, 190, 130));
                ServerStatusText.Text = "سرور مدیر در دسترس است؛ ثبت دستگاه هنوز انجام نشده است";
                return;
            }
        }
        catch (HttpRequestException)
        {
            // Expected until the manager server is started.
        }
        catch (TaskCanceledException)
        {
            // Keep the launcher responsive if the server is offline.
        }

        ServerStatusDot.Fill = new SolidColorBrush(Color.FromRgb(220, 100, 100));
        ServerStatusText.Text = "ارتباط با سرور مدیر برقرار نیست";
    }
}
