using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GameNet.Accounts.Contracts;

namespace GameNet.Accounts.Admin;

public partial class DevicesWindow : Window
{
    private const string ServerBaseUrl = "http://127.0.0.1:5080";
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly string _adminSessionToken;
    private List<DeviceSummary> _devices = [];

    public DevicesWindow(string adminSessionToken)
    {
        InitializeComponent();
        _adminSessionToken = adminSessionToken;
        Loaded += async (_, _) => await LoadDevicesAsync();
        Closed += (_, _) => _httpClient.Dispose();
    }

    private async Task LoadDevicesAsync()
    {
        StatusText.Text = "در حال دریافت فهرست کامپیوترها...";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{ServerBaseUrl}/api/v1/admin/devices/");
            AddAdminToken(request);

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                StatusText.Text = await ReadErrorAsync(response);
                return;
            }

            var result = await response.Content.ReadFromJsonAsync<DeviceListResponse>();
            _devices = result?.Devices.ToList() ?? [];
            DevicesGrid.ItemsSource = null;
            DevicesGrid.ItemsSource = _devices;
            var onlineCount = _devices.Count(item => item.IsOnline);
            StatusText.Text = $"{_devices.Count} کامپیوتر ثبت شده؛ {onlineCount} آنلاین.";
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

    private async Task OpenEditorAsync(DeviceSummary? existing)
    {
        var dialog = new DeviceEditWindow(_adminSessionToken, existing)
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (dialog.EnrollmentResponse is not null)
        {
            var tokenWindow = new EnrollmentTokenWindow(dialog.EnrollmentResponse)
            {
                Owner = this
            };
            tokenWindow.ShowDialog();
        }

        await LoadDevicesAsync();
    }

    private void AddAdminToken(HttpRequestMessage request) =>
        request.Headers.TryAddWithoutValidation("X-GameNet-Admin-Session", _adminSessionToken);

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response)
    {
        var error = await response.Content.ReadFromJsonAsync<ApiError>();
        return error?.Message ?? $"عملیات انجام نشد (کد {(int)response.StatusCode}).";
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await LoadDevicesAsync();

    private async void Add_Click(object sender, RoutedEventArgs e) =>
        await OpenEditorAsync(null);

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (DevicesGrid.SelectedItem is DeviceSummary selected)
        {
            await OpenEditorAsync(selected);
        }
    }

    private async void RotateToken_Click(object sender, RoutedEventArgs e)
    {
        if (DevicesGrid.SelectedItem is not DeviceSummary selected)
        {
            return;
        }

        if (selected.IsEnrolled)
        {
            var confirm = MessageBox.Show(
                "این کار کلید قبلی را فوراً باطل می‌کند و کامپیوتر فعلی دسترسی‌اش را از دست می‌دهد. تخصیص‌های اکانت حفظ می‌شوند، اما روی همان کیس باید کد جدید وارد شود. ادامه می‌دهی؟",
                "بازنشانی ثبت کامپیوتر",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;
        }

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"{ServerBaseUrl}/api/v1/admin/devices/{selected.Id}/enrollment-token");
            AddAdminToken(request);

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                StatusText.Text = await ReadErrorAsync(response);
                return;
            }

            var result = await response.Content.ReadFromJsonAsync<DeviceEnrollmentResponse>();
            if (result is not null)
            {
                var tokenWindow = new EnrollmentTokenWindow(result) { Owner = this };
                tokenWindow.ShowDialog();
            }

            await LoadDevicesAsync();
        }
        catch (HttpRequestException)
        {
            StatusText.Text = "ارتباط با سرور برقرار نشد.";
        }
    }

    private void DevicesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = DevicesGrid.SelectedItem as DeviceSummary;
        EditButton.IsEnabled = selected is not null;
        TokenButton.IsEnabled = selected is { IsEnabled: true };
        TokenButton.Content = selected?.IsEnrolled == true ? "بازنشانی ثبت" : "کد ثبت جدید";
    }

    private async void DevicesGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DevicesGrid.SelectedItem is DeviceSummary selected)
        {
            await OpenEditorAsync(selected);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
