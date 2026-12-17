using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using GameNet.Accounts.Contracts;

namespace GameNet.Accounts.Admin;

public partial class VaultGateWindow : Window
{
    private const string ServerBaseUrl = "http://127.0.0.1:5080";
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly bool _isSetup;

    public string? AdminSessionToken { get; private set; }

    public VaultGateWindow(bool isSetup)
    {
        InitializeComponent();
        _isSetup = isSetup;

        if (_isSetup)
        {
            Title = "ساخت گاوصندوق";
            HeadingText.Text = "ساخت گاوصندوق جدید";
            DescriptionText.Text = "یک رمز اصلی قوی انتخاب کن. این رمز قابل بازیابی نیست؛ آن را در جای امن نگهداری کن.";
            ConfirmPanel.Visibility = Visibility.Visible;
        }
        else
        {
            Title = "بازکردن گاوصندوق";
            HeadingText.Text = "بازکردن گاوصندوق";
            DescriptionText.Text = "برای دسترسی به حساب‌ها، رمز اصلی را وارد کن.";
        }

        Closed += (_, _) => _httpClient.Dispose();
        Loaded += (_, _) => MasterPasswordBox.Focus();
    }

    private async void Continue_Click(object sender, RoutedEventArgs e)
    {
        var masterPassword = MasterPasswordBox.Password;
        var confirmation = ConfirmPasswordBox.Password;

        if (masterPassword.Length < 14)
        {
            StatusText.Text = "رمز اصلی باید حداقل ۱۴ نویسه داشته باشد.";
            return;
        }

        if (_isSetup && !string.Equals(masterPassword, confirmation, StringComparison.Ordinal))
        {
            StatusText.Text = "تکرار رمز با رمز اصلی یکسان نیست.";
            return;
        }

        ContinueButton.IsEnabled = false;
        StatusText.Text = "در حال بررسی و بازکردن گاوصندوق...";

        try
        {
            using var response = _isSetup
                ? await _httpClient.PostAsJsonAsync(
                    $"{ServerBaseUrl}/api/v1/admin/vault/setup",
                    new VaultSetupRequest(masterPassword))
                : await _httpClient.PostAsJsonAsync(
                    $"{ServerBaseUrl}/api/v1/admin/vault/unlock",
                    new VaultUnlockRequest(masterPassword));

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadFromJsonAsync<ApiError>();
                StatusText.Text = error?.Message ?? $"عملیات انجام نشد (کد {((int)response.StatusCode)}).";
                return;
            }

            var result = await response.Content.ReadFromJsonAsync<VaultStatusResponse>();
            if (result is null || !result.IsUnlocked || string.IsNullOrWhiteSpace(result.AdminSessionToken))
            {
                StatusText.Text = "پاسخ سرور معتبر نبود؛ دوباره تلاش کن.";
                return;
            }

            AdminSessionToken = result.AdminSessionToken;
            MasterPasswordBox.Clear();
            ConfirmPasswordBox.Clear();
            DialogResult = true;
        }
        catch (HttpRequestException)
        {
            StatusText.Text = "ارتباط با سرور برقرار نشد.";
        }
        catch (TaskCanceledException)
        {
            StatusText.Text = "زمان پاسخ سرور تمام شد.";
        }
        finally
        {
            ContinueButton.IsEnabled = true;
            MasterPasswordBox.Clear();
            ConfirmPasswordBox.Clear();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        MasterPasswordBox.Clear();
        ConfirmPasswordBox.Clear();
        DialogResult = false;
    }
}
