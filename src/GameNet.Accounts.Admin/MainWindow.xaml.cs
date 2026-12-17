using System.Net.Http;
using System.Windows;
using System.Windows.Media;

namespace GameNet.Accounts.Admin;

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
                ServerStatusText.Text = "سرور محلی فعال است";
                return;
            }
        }
        catch (HttpRequestException)
        {
            // Expected while the local server has not been started.
        }
        catch (TaskCanceledException)
        {
            // A short timeout keeps the manager UI responsive.
        }

        ServerStatusDot.Fill = new SolidColorBrush(Color.FromRgb(220, 100, 100));
        ServerStatusText.Text = "سرور در دسترس نیست";
    }

    private void Navigation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string title })
        {
            return;
        }

        PageTitle.Text = title;
        if (!string.Equals(title, "داشبورد", StringComparison.Ordinal))
        {
            MessageBox.Show(
                "این بخش در نقشه راه قرار دارد و هنوز فعال نشده است.",
                title,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }
}
