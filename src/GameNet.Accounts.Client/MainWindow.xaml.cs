using System.IO;
using System.ComponentModel;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace GameNet.Accounts.Client;

public partial class MainWindow : Window
{
    private ClientApiClient? _apiClient;
    private ClientDeviceIdentity? _identity;
    private readonly LauncherProcessService _launcherProcessService = new();
    private readonly DispatcherTimer _heartbeatTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private bool _heartbeatInProgress;
    private bool _initializationInProgress;
    private bool _allowWindowClose;
    private bool _closingInProgress;
    private readonly Dictionary<string, GameNet.Accounts.Contracts.ClientServiceItem> _assignedServices =
        new(StringComparer.OrdinalIgnoreCase);

    public MainWindow()
    {
        InitializeComponent();
        _heartbeatTimer.Tick += HeartbeatTimer_Tick;
        Loaded += async (_, _) =>
        {
            _initializationInProgress = true;
            try
            {
                await InitializeClientAsync();
            }
            finally
            {
                _initializationInProgress = false;
            }
        };
        Closing += MainWindow_Closing;
        Closed += (_, _) =>
        {
            _heartbeatTimer.Stop();
            _launcherProcessService.Dispose();
            _identity?.Dispose();
            _apiClient?.Dispose();
        };
    }

    private async void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowWindowClose) return;
        e.Cancel = true;
        if (_closingInProgress) return;

        _closingInProgress = true;
        _launcherProcessService.PreventNewLaunches();
        _heartbeatTimer.Stop();
        IsEnabled = false;
        try
        {
            // Do not dispose the identity or HttpClient while an in-flight heartbeat
            // may still be signing or sending a request with them.
            while (_heartbeatInProgress || _initializationInProgress)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(25));
            }

            if (!await _launcherProcessService.StopAllAsync())
            {
                IsEnabled = true;
                _closingInProgress = false;
                SetDisconnected("کلاینت برای جلوگیری از اجرای مجدد لانچر قفل شده است؛ فرایند باقی‌مانده را دستی ببند و سپس خارج شو.");
                MessageBox.Show(
                    "ویندوز اجازه توقف کامل یکی از لانچرها یا بازی‌های تحت مدیریت را نداد. کلاینت باز می‌ماند تا فرایند را دستی ببندی؛ سپس دوباره خارج شو.",
                    "بستن امن کلاینت ممکن نشد",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            _allowWindowClose = true;
            Close();
        }
        catch (Exception)
        {
            IsEnabled = true;
            _closingInProgress = false;
            SetDisconnected("کلاینت برای جلوگیری از اجرای مجدد لانچر قفل شده است؛ فرایندها را بررسی کن و دوباره خارج شو.");
            MessageBox.Show(
                "توقف امن فرایندهای تحت مدیریت تأیید نشد. کلاینت باز می‌ماند؛ بازی‌ها را بررسی کن و دوباره خارج شو.",
                "بستن امن کلاینت ناموفق بود",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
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

            await LoadAssignedServicesAsync();
        }
        catch (ClientApiException exception) when (exception.Code == "device_reenrollment_required")
        {
            await ReenrollAfterManagerResetAsync();
        }
        catch (ClientApiException exception) { SetDisconnected(exception.Message); }
        catch (TaskCanceledException) { SetDisconnected("زمان پاسخ سرور تمام شد؛ ارتباط امن را دوباره بررسی کن."); }
        catch (System.Text.Json.JsonException) { SetDisconnected("پاسخ سرور قابل خواندن نبود؛ تا دریافت پاسخ معتبر اتصال قطع می‌ماند."); }
        catch (HttpRequestException) { SetDisconnected("ارتباط امن با سرور برقرار نشد. سرور، شبکه داخلی و گواهی TLS را بررسی کن."); }
        catch (CryptographicException) { SetDisconnected("هویت رمزنگاری‌شده این کامپیوتر قابل بازکردن نیست. از مدیر بخواه دستگاه را دوباره ثبت کند."); }
        catch (IOException) { SetDisconnected("فایل هویت محلی کامپیوتر قابل خواندن نیست."); }
        catch (InvalidOperationException exception) { SetDisconnected(exception.Message); }
    }

    private async Task ReenrollAfterManagerResetAsync()
    {
        if (_closingInProgress) return;
        _heartbeatTimer.Stop();
        if (!await _launcherProcessService.StopAllAsync())
        {
            SetDisconnected("ویندوز اجازه بستن یکی از لانچرهای فعال را نداد. ابتدا آن را ببند و سپس ثبت مجدد را انجام بده.");
            _heartbeatTimer.Start();
            return;
        }

        if (_closingInProgress) return;

        _identity?.Dispose();
        _identity = null;
        DeviceIdentityStore.Delete();

        SetDisconnected("مدیر ثبت این کیس را بازنشانی کرده است. کد ثبت جدید لازم است.");
        if (_apiClient is null) return;

        try
        {
            var enrollment = new EnrollmentWindow(_apiClient) { Owner = this };
            if (enrollment.ShowDialog() != true)
            {
                SetDisconnected("برای استفاده از این کیس، ثبت مجدد با کد مدیر لازم است.");
                return;
            }

            _identity = DeviceIdentityStore.TryLoad();
            if (_identity is null)
            {
                SetDisconnected("ثبت مجدد انجام نشد؛ هویت این کامپیوتر ذخیره نشده است.");
                return;
            }

            await LoadAssignedServicesAsync();
        }
        catch (ClientApiException exception)
        {
            var stopped = await _launcherProcessService.StopAllAsync();
            SetDisconnected(stopped
                ? exception.Message + " لانچرهای مدیریت‌شده بسته شدند."
                : exception.Message + " یک لانچر بسته نشد؛ آن را دستی ببند.");
        }
        catch (HttpRequestException)
        {
            SetDisconnected("ارتباط امن با سرور برقرار نشد. ثبت مجدد کامل نشد.");
        }
        catch (TaskCanceledException)
        {
            SetDisconnected("زمان پاسخ سرور تمام شد؛ ثبت مجدد کامل نشد.");
        }
        catch (System.Text.Json.JsonException)
        {
            SetDisconnected("پاسخ سرور برای ثبت مجدد معتبر نبود.");
        }
        catch (CryptographicException)
        {
            SetDisconnected("ساخت یا ذخیره کلید دستگاه انجام نشد.");
        }
        catch (IOException)
        {
            SetDisconnected("ذخیره هویت دستگاه انجام نشد.");
        }
    }

    private async void HeartbeatTimer_Tick(object? sender, EventArgs e)
    {
        if (_heartbeatInProgress || _closingInProgress || _apiClient is null || _identity is null)
        {
            return;
        }

        _heartbeatInProgress = true;
        try
        {
            // A signed service-list refresh revalidates assignments; active process leases are renewed separately.
            await LoadAssignedServicesAsync();
            if (_closingInProgress) return;
            await RenewActiveSessionsAsync();
        }
        catch (ClientApiException exception) when (exception.Code == "device_reenrollment_required")
        {
            _heartbeatTimer.Stop();
            await ReenrollAfterManagerResetAsync();
        }
        catch (ClientApiException exception) when (exception.Code == "device_authentication_failed")
        {
            await FailClosedAsync("مدیر این کامپیوتر را غیرفعال کرده یا هویت آن را باطل کرده است.");
        }
        catch (ClientApiException exception)
        {
            await FailClosedAsync("سرور مجوز این کامپیوتر یا نشست فعال را تأیید نکرد: " + exception.Message);
        }
        catch (HttpRequestException)
        {
            await FailClosedAsync("ارتباط امن با سرور قطع شده است.");
        }
        catch (CryptographicException)
        {
            await FailClosedAsync("اعتبار امضای رمزنگاری‌شده این کامپیوتر تأیید نشد.");
        }
        catch (Exception)
        {
            await FailClosedAsync("در بررسی وضعیت دسترسی یا نشست‌ها خطای غیرمنتظره رخ داد.");
        }
        finally
        {
            _heartbeatInProgress = false;
        }
    }

    private async Task RenewActiveSessionsAsync()
    {
        if (_apiClient is null || _identity is null)
        {
            return;
        }

        var activeSessions = _launcherProcessService.GetActiveSessions();
        if (activeSessions.Count == 0)
        {
            return;
        }

        var heartbeat = await _apiClient.HeartbeatSessionsAsync(
            _identity,
            activeSessions.Select(item => item.SessionId).ToArray());

        var renewed = heartbeat.RenewedSessionIds.ToHashSet();
        foreach (var session in activeSessions.Where(item => !renewed.Contains(item.SessionId)))
        {
            if (!await _launcherProcessService.StopAsync(session.ServiceId))
            {
                throw new InvalidOperationException(
                    $"مجوز نشست {session.ServiceId} دیگر معتبر نیست، اما ویندوز اجازه بستن لانچر را نداد؛ آن را دستی ببند.");
            }
        }
    }

    private async Task LoadAssignedServicesAsync()
    {
        if (_apiClient is null || _identity is null)
        {
            throw new InvalidOperationException("Client identity is unavailable.");
        }

        StationText.Text = $"کامپیوتر ثبت‌شده: {_identity.StationCode}";
        ServerStatusText.Text = "در حال دریافت سرویس‌های مجاز این کامپیوتر...";
        var result = await _apiClient.GetMyServicesAsync(_identity);
        if (_closingInProgress) return;

        // If the manager revoked an assignment or disabled its account/profile,
        // stop only the launcher processes that this GameNet client started.
        await ApplyAssignedServicesAsync(result.Services);

        ServerStatusDot.Fill = new SolidColorBrush(Color.FromRgb(57, 190, 130));
        ServerStatusText.Text = "ارتباط امن با سرور مدیر برقرار است";
        FooterText.Text = result.Services.Count == 0
            ? "برای این کامپیوتر هنوز هیچ سرویس یا اکانتی تخصیص داده نشده است."
            : $"{result.Services.Count} سرویس برای این کامپیوتر مجاز شده است.";
        if (!_closingInProgress) _heartbeatTimer.Start();
    }

    private async Task ApplyAssignedServicesAsync(
        IReadOnlyList<GameNet.Accounts.Contracts.ClientServiceItem> services)
    {
        var nextServiceIds = services
            .Select(item => item.ServiceId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var revokedServices = _assignedServices.Keys
            .Where(serviceId => !nextServiceIds.Contains(serviceId))
            .ToArray();

        foreach (var serviceId in revokedServices)
        {
            if (!await _launcherProcessService.StopAsync(serviceId))
            {
                throw new ManagedProcessRevocationException(
                    "مدیر دسترسی این سرویس را لغو کرده است، اما ویندوز اجازه بستن فرایندهای آن را نداد.");
            }
        }

        ShowAssignedServices(services);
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
        if (_closingInProgress) return;

        var serviceId = sender switch
        {
            FrameworkElement { Name: "SteamButton" } => "steam",
            FrameworkElement { Name: "EpicButton" } => "epic-games",
            FrameworkElement { Name: "ZulaButton" } => "zula",
            _ => string.Empty
        };

        if (string.IsNullOrWhiteSpace(serviceId) || _identity is null || _apiClient is null)
        {
            MessageBox.Show(
                "هویت یا ارتباط این کامپیوتر آماده نیست.",
                "عدم دسترسی",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        try
        {
            // Never rely on the service list fetched at startup. Revalidate allocation
            // and the currently enabled launcher profile immediately before execution.
            var latest = await _apiClient.GetMyServicesAsync(_identity);
            await ApplyAssignedServicesAsync(latest.Services);

            var service = latest.Services.FirstOrDefault(item =>
                string.Equals(item.ServiceId, serviceId, StringComparison.OrdinalIgnoreCase));

            if (service is null)
            {
                MessageBox.Show(
                    "مدیر این سرویس را غیرفعال کرده یا تخصیص آن را برداشته است.",
                    "دسترسی غیرمجاز",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (_closingInProgress) return;
            await _launcherProcessService.StartAsync(service, _apiClient, _identity);
        }
        catch (ClientApiException exception) when (exception.Code == "device_reenrollment_required")
        {
            await ReenrollAfterManagerResetAsync();
        }
        catch (ClientApiException exception) when (exception.Code == "device_authentication_failed")
        {
            await FailClosedAsync("مدیر هویت این کامپیوتر را غیرفعال یا باطل کرده است.");
        }
        catch (ClientApiException exception)
        {
            await FailClosedAsync("سرور مجوز اجرا یا دسترسی این کامپیوتر را تأیید نکرد: " + exception.Message);
        }
        catch (HttpRequestException)
        {
            await FailClosedAsync("ارتباط امن با سرور قطع است.");
        }
        catch (CryptographicException)
        {
            await FailClosedAsync("اعتبار امضای رمزنگاری‌شده این کامپیوتر تأیید نشد.");
        }
        catch (ManagedProcessRevocationException exception)
        {
            await FailClosedAsync(exception.Message);
        }
        catch (Exception exception) when (
            exception is InvalidOperationException
                or FileNotFoundException
                or System.ComponentModel.Win32Exception
                or IOException
                or TaskCanceledException
                or System.Text.Json.JsonException)
        {
            MessageBox.Show(
                exception.Message,
                "اجرای لانچر متوقف شد",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private async Task FailClosedAsync(string reason)
    {
        var stopped = false;
        try
        {
            stopped = await _launcherProcessService.StopAllAsync();
        }
        catch (Exception)
        {
            // Keep the client open and report failure if any managed process cannot be stopped.
        }

        SetDisconnected(stopped
            ? reason + " همه لانچرها و بازی‌های تحت مدیریت بسته شدند."
            : reason + " توقف همه فرایندها تأیید نشد؛ کلاینت را باز نگه دار و فرایند باقی‌مانده را دستی ببند.");
    }

    private sealed class ManagedProcessRevocationException(string message)
        : InvalidOperationException(message)
    {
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
