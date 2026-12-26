using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using GameNet.Accounts.Contracts;
using Microsoft.Win32;

namespace GameNet.Accounts.Admin;

public partial class BackupWindow : Window
{
    private const string ServerBaseUrl = "http://127.0.0.1:5080";
    private const int MaximumBackupBytes = 50 * 1024 * 1024;
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromMinutes(3) };
    private readonly string _adminSessionToken;

    public BackupWindow(string adminSessionToken)
    {
        InitializeComponent();
        _adminSessionToken = adminSessionToken;
        Closed += (_, _) => _httpClient.Dispose();
    }

    private async void CreateBackup_Click(object sender, RoutedEventArgs e)
    {
        var password = CreatePasswordBox.Password;
        var confirmation = ConfirmPasswordBox.Password;
        if (password.Length < 16 || password.Length > 256)
        {
            StatusText.Text = "رمز پشتیبان باید بین ۱۶ تا ۲۵۶ نویسه باشد.";
            return;
        }
        if (!string.Equals(password, confirmation, StringComparison.Ordinal))
        {
            StatusText.Text = "تکرار رمز پشتیبان مطابقت ندارد.";
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "ذخیره نسخه پشتیبان",
            Filter = "GameNet encrypted backup (*.gnbackup)|*.gnbackup",
            DefaultExt = ".gnbackup",
            AddExtension = true,
            FileName = $"GameNet-Backup-{DateTime.Now:yyyyMMdd-HHmmss}.gnbackup"
        };
        if (dialog.ShowDialog(this) != true) return;

        StatusText.Text = "در حال ساخت نسخه پشتیبان رمزگذاری‌شده...";
        byte[]? bytes = null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{ServerBaseUrl}/api/v1/admin/backups/")
            {
                Content = JsonContent.Create(new BackupCreateRequest(password))
            };
            AddAdminToken(request);
            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                StatusText.Text = await ReadErrorAsync(response);
                return;
            }

            bytes = await response.Content.ReadAsByteArrayAsync();
            if (bytes.Length is <= 0 or > MaximumBackupBytes)
            {
                StatusText.Text = "اندازه فایل پشتیبان خارج از محدوده مجاز است.";
                return;
            }

            await File.WriteAllBytesAsync(dialog.FileName, bytes);
            StatusText.Text = $"نسخه پشتیبان ذخیره شد: {Path.GetFileName(dialog.FileName)}";
        }
        catch (HttpRequestException) { StatusText.Text = "ارتباط با سرور برقرار نشد."; }
        catch (TaskCanceledException) { StatusText.Text = "زمان ساخت نسخه پشتیبان تمام شد."; }
        catch (IOException exception) { StatusText.Text = $"ذخیره فایل انجام نشد: {exception.Message}"; }
        finally
        {
            if (bytes is not null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
            CreatePasswordBox.Clear();
            ConfirmPasswordBox.Clear();
        }
    }

    private async void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        var password = RestorePasswordBox.Password;
        if (password.Length < 16 || password.Length > 256)
        {
            StatusText.Text = "رمز پشتیبان باید بین ۱۶ تا ۲۵۶ نویسه باشد.";
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "انتخاب فایل پشتیبان",
            Filter = "GameNet encrypted backup (*.gnbackup)|*.gnbackup",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;

        var confirmation = MessageBox.Show(
            "بازیابی فقط وقتی مجاز است که دیتابیس مقصد خالی باشد یا فقط گاوصندوق اولیه داشته باشد. پس از بازیابی، نشست فعلی قفل می‌شود و باید با رمز اصلی نسخه پشتیبان دوباره وارد شوی. ادامه می‌دهی؟",
            "تأیید بازیابی",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirmation != MessageBoxResult.Yes) return;

        StatusText.Text = "در حال بررسی و بازیابی فایل...";
        byte[]? bytes = null;
        try
        {
            var info = new FileInfo(dialog.FileName);
            if (info.Length is <= 0 or > MaximumBackupBytes)
            {
                StatusText.Text = "اندازه فایل پشتیبان خارج از محدوده مجاز است.";
                return;
            }

            bytes = await File.ReadAllBytesAsync(dialog.FileName);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{ServerBaseUrl}/api/v1/admin/backups/restore")
            {
                Content = JsonContent.Create(new BackupRestoreRequest(password, Convert.ToBase64String(bytes)))
            };
            AddAdminToken(request);
            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                StatusText.Text = await ReadErrorAsync(response);
                return;
            }

            var result = await response.Content.ReadFromJsonAsync<BackupOperationResponse>();
            StatusText.Text = result is null
                ? "بازیابی انجام شد؛ پاسخ سرور خالی بود."
                : $"بازیابی کامل شد: {result.Accounts} اکانت، {result.Devices} کامپیوتر و {result.Assignments} تخصیص. نشست فعلی قفل شد؛ پنجره را ببند و با رمز اصلی نسخه پشتیبان دوباره وارد شو.";
        }
        catch (HttpRequestException) { StatusText.Text = "ارتباط با سرور برقرار نشد."; }
        catch (TaskCanceledException) { StatusText.Text = "زمان بازیابی تمام شد."; }
        catch (IOException exception) { StatusText.Text = $"خواندن فایل انجام نشد: {exception.Message}"; }
        finally
        {
            if (bytes is not null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
            RestorePasswordBox.Clear();
        }
    }

    private void AddAdminToken(HttpRequestMessage request) =>
        request.Headers.TryAddWithoutValidation("X-GameNet-Admin-Session", _adminSessionToken);

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response)
    {
        var error = await response.Content.ReadFromJsonAsync<ApiError>();
        return error?.Message ?? $"عملیات ناموفق بود (کد {(int)response.StatusCode}).";
    }
}
