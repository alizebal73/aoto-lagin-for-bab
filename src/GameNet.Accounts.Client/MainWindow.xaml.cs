using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;

namespace GameNet.Accounts.Client;

public partial class MainWindow : Window
{
    private ClientApiClient? _apiClient;
    private ClientDeviceIdentity? _identity;

    public MainWindow()
    {
        InitializeComponent();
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

        foreach (var service in services)
        {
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

    private void Launcher_Click(object sender, RoutedEventArgs e)
    {
        var message = sender switch
        {
            FrameworkElement { Name: "SteamButton" } =>
                "اکانت Steam برای این کیس تخصیص داده شده است. اتصال کنترل‌شده به لانچر و ورود خودکار در مرحله بعد فعال می‌شود.",
            FrameworkElement { Name: "EpicButton" } =>
                "اکانت Epic Games برای این کیس تخصیص داده شده است. اتصال کنترل‌شده به لانچر و ورود خودکار در مرحله بعد فعال می‌شود.",
            FrameworkElement { Name: "ZulaButton" } =>
                "اکانت Zula برای این کیس تخصیص داده شده است. مسیر اجرای معتبر Zula باید در مرحله بعد توسط مدیر تأیید شود.",
            _ => "سرویس انتخاب‌شده شناخته نشد."
        };

        MessageBox.Show(message, "سرویس تخصیص‌یافته", MessageBoxButton.OK, MessageBoxImage.Information);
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
