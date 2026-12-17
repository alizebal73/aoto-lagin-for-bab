using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using GameNet.Accounts.Contracts;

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

        var scriptPath = Path.Combine(AppContext.BaseDirectory, "scripts", "read-authenticode-pin.ps1");
        if (!File.Exists(scriptPath))
        {
            StatusText.Text = "اسکریپت بررسی امضای ویندوز کنار برنامه پیدا نشد.";
            return;
        }

        StatusText.Text = "در حال بررسی امضای Authenticode...";
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-NonInteractive");
            startInfo.ArgumentList.Add("-ExecutionPolicy");
            startInfo.ArgumentList.Add("RemoteSigned");
            startInfo.ArgumentList.Add("-File");
            startInfo.ArgumentList.Add(scriptPath);
            startInfo.ArgumentList.Add("-FilePath");
            startInfo.ArgumentList.Add(path);

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("PowerShell process could not start.");

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await process.WaitForExitAsync(timeout.Token);
            var stdout = (await stdoutTask).Trim();
            var stderr = (await stderrTask).Trim();

            if (process.ExitCode != 0 || stdout.Length != 64 || !stdout.All(Uri.IsHexDigit))
            {
                StatusText.Text = string.IsNullOrWhiteSpace(stderr)
                    ? "امضای معتبر ناشر پیدا نشد."
                    : $"امضای فایل معتبر نیست: {stderr}";
                return;
            }

            SignerPinBox.Text = stdout.ToUpperInvariant();
            StatusText.Text = "امضای معتبر خوانده شد. این فایل روی کیس‌ها باید با همین گواهی امضا شده باشد.";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "زمان بررسی امضای فایل تمام شد.";
        }
        catch (Exception exception) when (
            exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            StatusText.Text = $"بررسی امضا انجام نشد: {exception.Message}";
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
