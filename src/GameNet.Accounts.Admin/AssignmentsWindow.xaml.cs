using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using GameNet.Accounts.Contracts;

namespace GameNet.Accounts.Admin;

public partial class AssignmentsWindow : Window
{
    private const string ServerBaseUrl = "http://127.0.0.1:5080";
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly string _adminSessionToken;
    private List<DeviceSummary> _devices = [];
    private List<AccountSummary> _accounts = [];
    private List<AccountAssignmentSummary> _assignments = [];

    public AssignmentsWindow(string adminSessionToken)
    {
        InitializeComponent();
        _adminSessionToken = adminSessionToken;
        ServiceCombo.ItemsSource = AccountServiceCatalog.GetClientLaunchers();
        Loaded += async (_, _) => await LoadDataAsync();
        Closed += (_, _) => _httpClient.Dispose();
    }

    private async Task LoadDataAsync()
    {
        StatusText.Text = "در حال دریافت کامپیوترها، اکانت‌ها و تخصیص‌ها...";
        try
        {
            var devices = await GetAsync<DeviceListResponse>($"{ServerBaseUrl}/api/v1/admin/devices/");
            var accounts = await GetAsync<AccountListResponse>($"{ServerBaseUrl}/api/v1/admin/accounts/");
            var assignments = await GetAsync<AssignmentListResponse>($"{ServerBaseUrl}/api/v1/admin/assignments/");

            if (devices is null || accounts is null || assignments is null)
            {
                return;
            }

            _devices = devices.Devices.Where(item => item.IsEnabled).ToList();
            _accounts = accounts.Accounts.ToList();
            _assignments = assignments.Assignments.ToList();

            DeviceCombo.ItemsSource = _devices;
            AssignmentsGrid.ItemsSource = null;
            AssignmentsGrid.ItemsSource = _assignments;
            if (DeviceCombo.SelectedValue is null && _devices.Count > 0)
            {
                DeviceCombo.SelectedIndex = 0;
            }

            if (ServiceCombo.SelectedValue is null && ServiceCombo.Items.Count > 0)
            {
                ServiceCombo.SelectedIndex = 0;
            }

            RefreshAccountChoices();
            StatusText.Text = $"{_devices.Count} کامپیوتر فعال، {_accounts.Count} اکانت و {_assignments.Count} تخصیص فعال.";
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

    private async Task<T?> GetAsync<T>(string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddAdminToken(request);

        using var response = await _httpClient.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadFromJsonAsync<ApiError>();
            StatusText.Text = error?.Message ?? $"دریافت اطلاعات ناموفق بود (کد {(int)response.StatusCode}).";
            return default;
        }

        return await response.Content.ReadFromJsonAsync<T>();
    }

    private void RefreshAccountChoices()
    {
        var serviceId = ServiceCombo.SelectedValue as string;
        var availableAccounts = _accounts
            .Where(item => string.Equals(item.ServiceId, serviceId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.DisplayName)
            .ToList();

        AccountCombo.ItemsSource = availableAccounts;
        AccountCombo.SelectedIndex = availableAccounts.Count > 0 ? 0 : -1;
    }

    private void AddAdminToken(HttpRequestMessage request) =>
        request.Headers.TryAddWithoutValidation("X-GameNet-Admin-Session", _adminSessionToken);

    private void ServiceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AccountCombo is not null)
        {
            RefreshAccountChoices();
        }
    }

    private void AssignmentsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = AssignmentsGrid.SelectedItem as AccountAssignmentSummary;
        DisableButton.IsEnabled = selected is not null;
        GrantButton.IsEnabled = selected is not null;

        if (selected is null)
        {
            return;
        }

        DeviceCombo.SelectedValue = selected.DeviceId;
        ServiceCombo.SelectedValue = selected.ServiceId;
        AccountCombo.SelectedValue = selected.AccountId;
        MaxSessionsBox.Text = selected.MaxConcurrentSessions.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceCombo.SelectedValue is not Guid deviceId
            || ServiceCombo.SelectedValue is not string serviceId
            || AccountCombo.SelectedValue is not Guid accountId)
        {
            StatusText.Text = "کامپیوتر، سرویس و اکانت را انتخاب کن.";
            return;
        }

        if (!int.TryParse(MaxSessionsBox.Text.Trim(), out var maxSessions)
            || maxSessions is < 1 or > 16)
        {
            // Validate again on the server; this is only an immediate UI message.
            StatusText.Text = "حد نشست هم‌زمان باید عددی بین ۱ تا ۱۶ باشد.";
            return;
        }

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"{ServerBaseUrl}/api/v1/admin/assignments/")
            {
                Content = JsonContent.Create(new AssignmentCreateRequest(deviceId, serviceId, accountId, maxSessions))
            };
            AddAdminToken(request);

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadFromJsonAsync<ApiError>();
                StatusText.Text = error?.Message ?? $"تخصیص انجام نشد (کد {(int)response.StatusCode}).";
                return;
            }

            await LoadDataAsync();
            StatusText.Text = "تخصیص با موفقیت ذخیره شد.";
        }
        catch (HttpRequestException)
        {
            StatusText.Text = "ارتباط با سرور برقرار نشد.";
        }
    }

    private async void Grant_Click(object sender, RoutedEventArgs e)
    {
        if (AssignmentsGrid.SelectedItem is not AccountAssignmentSummary selected)
        {
            return;
        }

        var confirm = MessageBox.Show(
            $"برای {selected.StationCode} و سرویس {selected.ServiceId} اجازه دریافت یک‌باره اطلاعات ورود صادر شود؟ این مجوز فقط ۴۵ ثانیه اعتبار دارد و یک‌بار مصرف است.",
            "تأیید اجازه ورود",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        GrantButton.IsEnabled = false;
        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"{ServerBaseUrl}/api/v1/admin/credential-grants")
            {
                Content = JsonContent.Create(new CredentialGrantRequest(selected.DeviceId, selected.ServiceId))
            };
            AddAdminToken(request);

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadFromJsonAsync<ApiError>();
                StatusText.Text = error?.Message ?? $"صدور اجازه ورود ناموفق بود (کد {(int)response.StatusCode}).";
                return;
            }

            var grant = await response.Content.ReadFromJsonAsync<CredentialGrantIssuedResponse>();
            if (grant is null)
            {
                StatusText.Text = "پاسخ مجوز ورود از سرور خالی بود.";
                return;
            }

            StatusText.Text = $"اجازه ورود یک‌بارمصرف برای {grant.StationCode} صادر شد و تا {grant.ExpiresAtUtc.ToLocalTime():HH:mm:ss} اعتبار دارد.";
        }
        catch (HttpRequestException)
        {
            StatusText.Text = "ارتباط با سرور برقرار نشد.";
        }
        finally
        {
            GrantButton.IsEnabled = AssignmentsGrid.SelectedItem is AccountAssignmentSummary;
        }
    }

    private async void Disable_Click(object sender, RoutedEventArgs e)
    {
        if (AssignmentsGrid.SelectedItem is not AccountAssignmentSummary selected)
        {
            return;
        }

        var confirm = MessageBox.Show(
            $"تخصیص {selected.ServiceId} از {selected.StationCode} برداشته شود؟",
            "لغو تخصیص",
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
                $"{ServerBaseUrl}/api/v1/admin/assignments/{selected.Id}");
            AddAdminToken(request);

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadFromJsonAsync<ApiError>();
                StatusText.Text = error?.Message ?? $"لغو تخصیص انجام نشد (کد {(int)response.StatusCode}).";
                return;
            }

            await LoadDataAsync();
        }
        catch (HttpRequestException)
        {
            StatusText.Text = "ارتباط با سرور برقرار نشد.";
        }
    }
}
