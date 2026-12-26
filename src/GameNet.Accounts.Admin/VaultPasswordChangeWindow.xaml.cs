using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using GameNet.Accounts.Contracts;

namespace GameNet.Accounts.Admin;

public partial class VaultPasswordChangeWindow : Window
{
    private const string ServerBaseUrl = "http://127.0.0.1:5080";
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly string _adminSessionToken;

    public VaultPasswordChangeWindow(string adminSessionToken)
    {
        InitializeComponent();
        _adminSessionToken = adminSessionToken;
        Closed += (_, _) => _httpClient.Dispose();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var currentPassword = CurrentPasswordBox.Password;
        var newPassword = NewPasswordBox.Password;
        var confirmation = ConfirmPasswordBox.Password;

        if (newPassword.Length < 14)
        {
            StatusText.Text = "رمز جدید باید حداقل ۱۴ نویسه داشته باشد.";
            return;
        }

        if (!string.Equals(newPassword, confirmation, StringComparison.Ordinal))
        {
            StatusText.Text = "تکرار رمز جدید یکسان نیست.";
            return;
        }

        SaveButton.IsEnabled = false;
        StatusText.Text = "در حال تغییر رمز اصلی...";

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"{ServerBaseUrl}/api/v1/admin/vault/change-password")
            {
                Content = JsonContent.Create(new VaultChangePasswordRequest(currentPassword, newPassword))
            };
            request.Headers.TryAddWithoutValidation("X-GameNet-Admin-Session", _adminSessionToken);

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadFromJsonAsync<ApiError>();
                StatusText.Text = error?.Message ?? $"تغییر رمز انجام نشد (کد {((int)response.StatusCode)}).";
                return;
            }

            CurrentPasswordBox.Clear();
            NewPasswordBox.Clear();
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
            SaveButton.IsEnabled = true;
            CurrentPasswordBox.Clear();
            NewPasswordBox.Clear();
            ConfirmPasswordBox.Clear();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        CurrentPasswordBox.Clear();
        NewPasswordBox.Clear();
        ConfirmPasswordBox.Clear();
        DialogResult = false;
    }
}
