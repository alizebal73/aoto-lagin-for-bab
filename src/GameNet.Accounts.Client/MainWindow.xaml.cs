using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;

namespace GameNet.Accounts.Client;

public partial class MainWindow : Window
{
    private ClientApiClient? _apiClient;
    private ClientDeviceIdentity? _identity;
    private readonly LauncherProcessService _launcherProcessService = new();
    private readonly Dictionary<string, GameNet.Accounts.Contracts.ClientServiceItem> _assignedServices =
        new(StringComparer.OrdinalIgnoreCase);

    public MainWindow()
    {
        InitializeComponent();
        Closed += (_, _) => _launcherProcessService.Dispose();
        Loaded += async (_, _) => await InitializeClientAsync();
        Closed += (_, _) =>
        {
            _identity?.Dispose();
            _apiClient?.Dispose();
        };
    }

    private async Task InitializeClientAsync()
    {
        try
        {
            var settings = ClientServerSettings.Load();
            _apiClient = new ClientApiClient(settings.BaseUrl, settings.CertificateSha256);

            _identity = DeviceIdentityStore.TryLoad();
            if (_identity is null)
            {
                var enrollment = new EnrollmentWindow(_apiClient) { Owner = this };
                if (enrollment.ShowDialog() != true)
                {
                    SetDisconnected("این کامپیوتر هنوز در سرور مدیر ثبت نشده است.");
                    return;
                }
                _identity = DeviceIdentityStore.TryLoad();
            }

            if (_identity is null)
            {
                SetDisconnected("هویت این کامپیوتر پیدا نشد؛ با مدیر تماس بگیر.");
                return;
            }

            StationText.Text = $"کامپیوتر ثبت‌شده: {_identity.StationCode}";
            ServerStatusText.Text = "در حال دریافت سرویس‌های مجاز این کامپیوتر...";
            var result = await _apiClient.GetMyServicesAsync(_identity);
            ShowAssignedServices(result.Services);

            ServerStatusDot.Fill = new SolidColorBrush(Color.FromRgb(57, 190, 130));
            ServerStatusText.Text = "ارتباط امن با سرور مدیر برقرار است";
            FooterText.Text = result.Services.Count == 0
                ? "برای این کامپیوتر هنوز هیچ سرویس یا اکانتی تخصیص داده نشده است."
                : $"{result.Services.Count} سرویس برای این کامپیوتر مجاز شده است.";
        }
        catch (ClientApiException exception) { SetDisconnected(exception.Message); }
        catch (HttpRequestException) { SetDisconnected("ارتباط امن با سرور برقرار نشد. سرور، شبکه داخلی و گواهی TLS را بررسی کن."); }
        catch (CryptographicException) { SetDisconnected("هویت رمزنگاری‌شده این کامپیوتر قابل بازکردن نیست. از مدیر بخواه دستگاه را دوباره ثبت کند."); }
        catch (IOException) { SetDisconnected("فایل هویت محلی کامپیوتر قابل خواندن نیست."); }
        catch (InvalidOperationException exception) { SetDisconnected(exception.Message); }
    }

    private void ShowAssignedServices(IReadOnlyList<GameNet.Accounts.Contracts.ClientServiceItem> services)
    {
        SteamButton.Visibility = Visibility.Collapsed;
        EpicButton.Visibility = Visibility.Collapsed;
        ZulaButton.Visibility = Visibility.Collapsed;
        _assignedServices.Clear();

        foreach (var service in services)
        {
            _assignedServices[service.ServiceId] = service;
            switch (service.ServiceId)
            {
                case "steam":
                    SteamButton.Visibility = Visibility.Visible;
                    SteamButton.IsEnabled = true;
                    break;
                case "epic-games":
                    EpicButton.Visibility = Visibility.Visible;
                    EpicButton.IsEnabled = true;
                    break;
                case "zula":
                    ZulaButton.Visibility = Visibility.Visible;
                    ZulaButton.IsEnabled = true;
                    break;
            }
        }
    }

    private async void Launcher_Click(object sender, RoutedEventArgs e)
    {
        var serviceId = sender switch
        {
            FrameworkElement { Name: "SteamButton" } => "steam",
            FrameworkElement { Name: "EpicButton" } => "epic-games",
            FrameworkElement { Name: "ZulaButton" } => "zula",
            _ => string.Empty
        };

        if (string.IsNullOrWhiteSpace(serviceId)
            || !_assignedServices.TryGetValue(serviceId, out var service))
        {
            MessageBox.Show(
                "این سرویس برای این کامپیوتر تخصیص داده نشده است.",
                "دسترسی غیرمجاز",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        try
        {
            await _launcherProcessService.StartAsync(service);
        }
        catch (Exception exception) when (
            exception is InvalidOperationException
                or FileNotFoundException
                or System.ComponentModel.Win32Exception
                or IOException)
        {
            MessageBox.Show(
                exception.Message,
                "اجرای لانچر متوقف شد",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void SetDisconnected(string message)
    {
        ServerStatusDot.Fill = new SolidColorBrush(Color.FromRgb(220, 100, 100));
        ServerStatusText.Text = message;
        FooterText.Text = "تا برقراری ارتباط امن و تأیید تخصیص، هیچ اکانتی در این کامپیوتر قابل استفاده نیست.";
        SteamButton.IsEnabled = false;
        EpicButton.IsEnabled = false;
        ZulaButton.IsEnabled = false;
    }
}
