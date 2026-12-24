using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using GameNet.Accounts.Contracts;
using GameNet.Accounts.Security;
using System.Security.Cryptography;
using System.ComponentModel;

namespace GameNet.Accounts.Admin;

public partial class LauncherProfilesWindow : Window
{
    private const string ServerBaseUrl = "http://127.0.0.1:5080";
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly string _adminSessionToken;
    private List<LauncherProfileSummary> _profiles = [];

    public LauncherProfilesWindow(string adminSessionToken)
    {
        InitializeComponent();
        _adminSessionToken = adminSessionToken;
        ServiceCombo.ItemsSource = AccountServiceCatalog.GetClientLaunchers();
        Loaded += async (_, _) => await LoadProfilesAsync();
        Closed += (_, _) => _httpClient.Dispose();
    }

    private async Task LoadProfilesAsync()
    {
        StatusText.Text = "در حال دریافت تنظیمات لانچرها...";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{ServerBaseUrl}/api/v1/admin/launcher-profiles/");
            AddAdminToken(request);
            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                StatusText.Text = await ReadErrorAsync(response);
                return;
            }

            var result = await response.Content.ReadFromJsonAsync<LauncherProfileListResponse>();
            _profiles = result?.Profiles.ToList() ?? [];
            ProfilesGrid.ItemsSource = null;
            ProfilesGrid.ItemsSource = _profiles;
            StatusText.Text = $"{_profiles.Count} پروفایل لانچر ثبت شده است.";
        }
        catch (HttpRequestException)
        {
            StatusText.Text = "ارتباط با سرور برقرار نشد.";
        }
        catch (TaskCanceledException)
        {
            StatusText.Text = "زمان پاسخ سرور تمام شد.";
        }
    }

    private void AddAdminToken(HttpRequestMessage request) =>
        request.Headers.TryAddWithoutValidation("X-GameNet-Admin-Session", _adminSessionToken);

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response)
    {
        var error = await response.Content.ReadFromJsonAsync<ApiError>();
        return error?.Message ?? $"عملیات ناموفق بود (کد {(int)response.StatusCode}).";
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "انتخاب فایل اجرایی لانچر",
            Filter = "Windows Executable (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
        {
            ExecutablePathBox.Text = dialog.FileName;
        }
    }

    private async void Inspect_Click(object sender, RoutedEventArgs e)
    {
        var path = ExecutablePathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            StatusText.Text = "ابتدا یک فایل EXE موجود انتخاب کن.";
            return;
        }

        StatusText.Text = "در حال بررسی آفلاین امضای Authenticode...";
        try
        {
            var pin = await Task.Run(() => AuthenticodeVerifier.GetSignerCertificateSha256(path));
            SignerPinBox.Text = pin;
            StatusText.Text = "امضای معتبر ویندوز تأیید شد. SHA-256 گواهی ناشر ثبت شد.";
        }
        catch (Exception exception) when (
            exception is IOException
                or UnauthorizedAccessException
                or InvalidOperationException
                or Win32Exception
                or CryptographicException
                or PlatformNotSupportedException)
        {
            StatusText.Text = $"امضای فایل تأیید نشد: {exception.Message}";
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ServiceCombo.SelectedValue is not string serviceId)
        {
            StatusText.Text = "سرویس را انتخاب کن.";
            return;
        }

        var path = ExecutablePathBox.Text.Trim();
        var pin = SignerPinBox.Text.Trim();
        if (!Path.IsPathFullyQualified(path)
            || path.StartsWith(@"\\", StringComparison.Ordinal)
            || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            StatusText.Text = "مسیر باید یک فایل EXE با مسیر محلی کامل باشد.";
            return;
        }

        if (pin.Length != 64 || !pin.All(Uri.IsHexDigit))
        {
            StatusText.Text = "SHA-256 گواهی ناشر باید ۶۴ رقم هگزادسیمال باشد.";
            return;
        }

        StatusText.Text = "در حال ذخیره پروفایل لانچر...";
        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Put,
                $"{ServerBaseUrl}/api/v1/admin/launcher-profiles/{Uri.EscapeDataString(serviceId)}")
            {
                Content = JsonContent.Create(new LauncherProfileDraft(serviceId, path, pin))
            };
            AddAdminToken(request);

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                StatusText.Text = await ReadErrorAsync(response);
                return;
            }

            await LoadProfilesAsync();
            StatusText.Text = "پروفایل لانچر ذخیره شد. مسیر یکسان باید روی کیس‌های مشتری نیز وجود داشته باشد.";
        }
        catch (HttpRequestException)
        {
            StatusText.Text = "ارتباط با سرور برقرار نشد.";
        }
    }

    private void ProfilesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not LauncherProfileSummary profile) return;
        ServiceCombo.SelectedValue = profile.ServiceId;
        ExecutablePathBox.Text = profile.ExecutablePath;
        SignerPinBox.Text = profile.SignerCertificateSha256;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        ProfilesGrid.SelectedItem = null;
        ServiceCombo.SelectedIndex = -1;
        ExecutablePathBox.Clear();
        SignerPinBox.Clear();
        StatusText.Text = "فرم پاک شد.";
    }
}
