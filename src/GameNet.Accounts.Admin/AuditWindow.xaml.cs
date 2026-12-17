using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using GameNet.Accounts.Contracts;

namespace GameNet.Accounts.Admin;

public partial class AuditWindow : Window
{
    private const string ServerBaseUrl = "http://127.0.0.1:5080";
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly string _adminSessionToken;

    public AuditWindow(string adminSessionToken)
    {
        InitializeComponent();
        _adminSessionToken = adminSessionToken;
        Loaded += async (_, _) => await LoadEventsAsync();
        Closed += (_, _) => _httpClient.Dispose();
    }

    private async Task LoadEventsAsync()
    {
        StatusText.Text = "در حال دریافت آخرین رویدادها...";
        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{ServerBaseUrl}/api/v1/admin/audit-events?take=300");
            request.Headers.TryAddWithoutValidation(
                "X-GameNet-Admin-Session",
                _adminSessionToken);

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadFromJsonAsync<ApiError>();
                StatusText.Text = error?.Message ?? $"دریافت گزارش ناموفق بود (کد {(int)response.StatusCode}).";
                return;
            }

            var result = await response.Content.ReadFromJsonAsync<AuditEventListResponse>();
            var events = result?.Events ?? [];
            AuditGrid.ItemsSource = events;
            StatusText.Text = $"{events.Count} رویداد اخیر نمایش داده شده است. رمز، کد تأیید و محتوای ایمیل در این گزارش ثبت نمی‌شوند.";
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

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await LoadEventsAsync();
}
