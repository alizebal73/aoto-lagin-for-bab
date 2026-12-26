using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Input;
using GameNet.Accounts.Contracts;

namespace GameNet.Accounts.Admin;

public partial class AccountsWindow : Window
{
    private const string ServerBaseUrl = "http://127.0.0.1:5080";
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly string _adminSessionToken;
    private List<AccountSummary> _accounts = [];

    public AccountsWindow(string adminSessionToken)
    {
        InitializeComponent();
        _adminSessionToken = adminSessionToken;
        Loaded += async (_, _) => await LoadAccountsAsync();
        Closed += (_, _) => _httpClient.Dispose();
    }

    private async Task LoadAccountsAsync()
    {
        StatusText.Text = "در حال دریافت فهرست حساب‌ها...";
        var query = SearchBox.Text.Trim();
        var url = $"{ServerBaseUrl}/api/v1/admin/accounts/";
        if (!string.IsNullOrWhiteSpace(query))
        {
            url += $"?q={Uri.EscapeDataString(query)}";
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            AddAdminToken(request);

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                StatusText.Text = await ReadErrorAsync(response);
                return;
            }

            var result = await response.Content.ReadFromJsonAsync<AccountListResponse>();
            _accounts = result?.Accounts.ToList() ?? [];
            AccountsGrid.ItemsSource = null;
            AccountsGrid.ItemsSource = _accounts;
            StatusText.Text = $"{_accounts.Count} حساب فعال ثبت شده است.";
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

    private async Task OpenEditorAsync(AccountSummary? existing)
    {
        AccountSecretRecord? record = null;
        if (existing is not null)
        {
            try
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"{ServerBaseUrl}/api/v1/admin/accounts/{existing.Id}");
                AddAdminToken(request);

                using var response = await _httpClient.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                {
                    StatusText.Text = await ReadErrorAsync(response);
                    return;
                }

                record = await response.Content.ReadFromJsonAsync<AccountSecretRecord>();
                if (record is null)
                {
                    StatusText.Text = "اطلاعات اکانت از سرور قابل خواندن نبود.";
                    return;
                }
            }
            catch (HttpRequestException)
            {
                StatusText.Text = "ارتباط با سرور برقرار نشد.";
                return;
            }
        }

        var dialog = new AccountEditWindow(_adminSessionToken, _accounts, existing, record)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            await LoadAccountsAsync();
        }
    }

    private void AddAdminToken(HttpRequestMessage request) =>
        request.Headers.TryAddWithoutValidation("X-GameNet-Admin-Session", _adminSessionToken);

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response)
    {
        var error = await response.Content.ReadFromJsonAsync<ApiError>();
        return error?.Message ?? $"عملیات انجام نشد (کد {(int)response.StatusCode}).";
    }

    private async void Add_Click(object sender, RoutedEventArgs e) =>
        await OpenEditorAsync(null);

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (AccountsGrid.SelectedItem is AccountSummary selected)
        {
            await OpenEditorAsync(selected);
        }
    }

    private async void Disable_Click(object sender, RoutedEventArgs e)
    {
        if (AccountsGrid.SelectedItem is not AccountSummary selected)
        {
            return;
        }

        var confirm = MessageBox.Show(
            $"اکانت «{selected.DisplayName}» غیرفعال شود؟",
            "تأیید غیرفعال‌سازی",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Delete,
                $"{ServerBaseUrl}/api/v1/admin/accounts/{selected.Id}");
            AddAdminToken(request);

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                StatusText.Text = await ReadErrorAsync(response);
                return;
            }

            await LoadAccountsAsync();
        }
        catch (HttpRequestException)
        {
            StatusText.Text = "ارتباط با سرور برقرار نشد.";
        }
    }

    private async void Search_Click(object sender, RoutedEventArgs e) =>
        await LoadAccountsAsync();

    private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            await LoadAccountsAsync();
        }
    }

    private void AccountsGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var hasSelection = AccountsGrid.SelectedItem is AccountSummary;
        EditButton.IsEnabled = hasSelection;
        DisableButton.IsEnabled = hasSelection;
    }

    private async void AccountsGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AccountsGrid.SelectedItem is AccountSummary selected)
        {
            await OpenEditorAsync(selected);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
