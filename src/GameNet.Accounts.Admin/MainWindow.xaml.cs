using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using GameNet.Accounts.Contracts;

namespace GameNet.Accounts.Admin;

public partial class MainWindow : Window
{
    private const string ServerBaseUrl = "http://127.0.0.1:5080";
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer _vaultStatusTimer = new()
    {
        Interval = TimeSpan.FromSeconds(20)
    };

    private string? _adminSessionToken;
    private bool _serverOnline;

    public MainWindow()
    {
        InitializeComponent();

        Loaded += async (_, _) => await InitializeManagerAsync();
        Closed += (_, _) =>
        {
            _vaultStatusTimer.Stop();
            _httpClient.Dispose();
        };

        _vaultStatusTimer.Tick += async (_, _) => await RefreshVaultStateAsync();
    }

    private async Task InitializeManagerAsync()
    {
        _serverOnline = await RefreshServerStatusAsync();
        if (!_serverOnline)
        {
            VaultSummaryText.Text = "سرور محلی اجرا نشده است. ابتدا سرویس GameNet Accounts Server را اجرا کن.";
            return;
        }

        OpenVaultButton.IsEnabled = true;
        await OpenVaultAsync();
        _vaultStatusTimer.Start();
    }

    private async Task<bool> RefreshServerStatusAsync()
    {
        try
        {
            using var response = await _httpClient.GetAsync($"{ServerBaseUrl}/health/live");
            if (response.IsSuccessStatusCode)
            {
                ServerStatusDot.Fill = new SolidColorBrush(Color.FromRgb(57, 190, 130));
                ServerStatusText.Text = "سرور محلی فعال است";
                return true;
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
        return false;
    }

    private async Task<VaultStatusResponse?> ReadVaultStatusAsync()
    {
        try
        {
            using var response = await _httpClient.GetAsync($"{ServerBaseUrl}/api/v1/admin/vault/status");
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<VaultStatusResponse>();
            }

            var error = await response.Content.ReadFromJsonAsync<ApiError>();
            var message = error?.Code == "database_not_configured"
                ? "پایگاه داده PostgreSQL تنظیم نشده است. ابتدا دیتابیس GameNet را روی کیس مدیر ایجاد و ConnectionStrings__GameNet را تنظیم کن."
                : error?.Message ?? $"وضعیت گاوصندوق دریافت نشد (کد {(int)response.StatusCode}).";

            MessageBox.Show(message, "گاوصندوق", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (HttpRequestException)
        {
            MessageBox.Show("ارتباط با سرور برقرار نشد.", "گاوصندوق", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (TaskCanceledException)
        {
            MessageBox.Show("زمان پاسخ سرور تمام شد.", "گاوصندوق", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        return null;
    }

    private async Task OpenVaultAsync()
    {
        if (!_serverOnline)
        {
            return;
        }

        var status = await ReadVaultStatusAsync();
        if (status is null)
        {
            return;
        }

        var dialog = new VaultGateWindow(isSetup: !status.IsInitialized)
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.AdminSessionToken))
        {
            SetVaultUiState(false, "گاوصندوق قفل است. برای دسترسی، رمز اصلی را وارد کن.");
            return;
        }

        _adminSessionToken = dialog.AdminSessionToken;
        SetVaultUiState(true, status.IsInitialized
            ? "گاوصندوق باز است. کلید فقط در حافظه سرور نگهداری می‌شود و پس از پنج دقیقه بی‌استفاده‌ماندن قفل خواهد شد."
            : "گاوصندوق ساخته شد و باز است. رمز اصلی را خارج از سیستم و در محل امن نگهداری کن.");
    }

    private async Task RefreshVaultStateAsync()
    {
        if (string.IsNullOrWhiteSpace(_adminSessionToken))
        {
            return;
        }

        var status = await ReadVaultStatusQuietlyAsync();
        if (status is { IsUnlocked: false })
        {
            _adminSessionToken = null;
            SetVaultUiState(false, "گاوصندوق پس از بی‌استفاده‌ماندن قفل شد. برای ادامه، دوباره بازش کن.");
        }
    }

    private async Task<VaultStatusResponse?> ReadVaultStatusQuietlyAsync()
    {
        try
        {
            using var response = await _httpClient.GetAsync($"{ServerBaseUrl}/api/v1/admin/vault/status");
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content.ReadFromJsonAsync<VaultStatusResponse>();
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException)
        {
            return null;
        }
    }

    private void SetVaultUiState(bool isUnlocked, string message)
    {
        _adminSessionToken = isUnlocked ? _adminSessionToken : null;
        VaultSummaryText.Text = message;
        ChangePasswordButton.IsEnabled = isUnlocked;
        LockVaultButton.IsEnabled = isUnlocked;
        OpenVaultButton.IsEnabled = _serverOnline;
        ServerStatusText.Text = isUnlocked ? "گاوصندوق باز است" : "گاوصندوق قفل است";
        ServerStatusDot.Fill = new SolidColorBrush(
            isUnlocked ? Color.FromRgb(57, 190, 130) : Color.FromRgb(220, 164, 75));
    }

    private async void OpenVault_Click(object sender, RoutedEventArgs e)
    {
        await OpenVaultAsync();
    }

    private async void LockVault_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_adminSessionToken))
        {
            SetVaultUiState(false, "گاوصندوق قفل است.");
            return;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{ServerBaseUrl}/api/v1/admin/vault/lock");
            request.Headers.TryAddWithoutValidation("X-GameNet-Admin-Session", _adminSessionToken);

            using var response = await _httpClient.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                SetVaultUiState(false, "گاوصندوق قفل شد. کلید از حافظه سرور پاک شده است.");
                return;
            }

            SetVaultUiState(false, "نشست مدیریت منقضی شده است. برای ادامه دوباره گاوصندوق را باز کن.");
        }
        catch (HttpRequestException)
        {
            MessageBox.Show("ارتباط با سرور برقرار نشد.", "قفل گاوصندوق", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_adminSessionToken))
        {
            return;
        }

        var dialog = new VaultPasswordChangeWindow(_adminSessionToken)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            VaultSummaryText.Text = "رمز اصلی با موفقیت تغییر کرد. کلید داده بازرمزگذاری شد؛ محتوای حساب‌ها تغییر نکرد.";
        }
    }

    private void Navigation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string title })
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_adminSessionToken))
        {
            MessageBox.Show(
                "برای دسترسی به بخش‌های مدیریتی ابتدا گاوصندوق را باز کن.",
                "گاوصندوق قفل است",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        PageTitle.Text = title;
        if (string.Equals(title, "مدیریت اکانت‌ها", StringComparison.Ordinal))
        {
            var accountsWindow = new AccountsWindow(_adminSessionToken!)
            {
                Owner = this
            };
            accountsWindow.ShowDialog();
            return;
        }

        if (string.Equals(title, "کامپیوترها و کیس‌ها", StringComparison.Ordinal))
        {
            var devicesWindow = new DevicesWindow(_adminSessionToken!)
            {
                Owner = this
            };
            devicesWindow.ShowDialog();
            return;
        }

        if (string.Equals(title, "تخصیص اکانت‌ها", StringComparison.Ordinal))
        {
            var assignmentsWindow = new AssignmentsWindow(_adminSessionToken!)
            {
                Owner = this
            };
            assignmentsWindow.ShowDialog();
            return;
        }

        if (string.Equals(title, "تنظیمات لانچرها", StringComparison.Ordinal))
        {
            var launchersWindow = new LauncherProfilesWindow(_adminSessionToken!)
            {
                Owner = this
            };
            launchersWindow.ShowDialog();
            return;
        }

        if (string.Equals(title, "گزارش‌ها و رویدادها", StringComparison.Ordinal))
        {
            var auditWindow = new AuditWindow(_adminSessionToken!)
            {
                Owner = this
            };
            auditWindow.ShowDialog();
            return;
        }

        if (string.Equals(title, "پشتیبان‌گیری و بازیابی", StringComparison.Ordinal))
        {
            var backupWindow = new BackupWindow(_adminSessionToken!)
            {
                Owner = this
            };
            backupWindow.ShowDialog();
            return;
        }

        if (!string.Equals(title, "داشبورد", StringComparison.Ordinal))
        {
            MessageBox.Show(
                "این بخش در مرحله توسعه بعدی فعال می‌شود.",
                title,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }
}
