using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using GameNet.Accounts.Contracts;

namespace GameNet.Accounts.Admin;

public partial class DeviceEditWindow : Window
{
    private const string ServerBaseUrl = "http://127.0.0.1:5080";
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly string _adminSessionToken;
    private readonly DeviceSummary? _existing;

    public DeviceEnrollmentResponse? EnrollmentResponse { get; private set; }

    public DeviceEditWindow(string adminSessionToken, DeviceSummary? existing)
    {
        InitializeComponent();

        _adminSessionToken = adminSessionToken;
        _existing = existing;

        if (existing is not null)
        {
            Title = "ویرایش کامپیوتر";
            HeadingText.Text = $"ویرایش {existing.StationCode}";
            StationCodeBox.Text = existing.StationCode;
            StationCodeBox.IsReadOnly = true;
            DisplayNameBox.Text = existing.DisplayName;
            StaticIpBox.Text = existing.StaticIpAddress ?? string.Empty;
            EnabledCheckBox.IsChecked = existing.IsEnabled;
        }
        else
        {
            StationCodeBox.Text = "PC-";
            DisplayNameBox.Text = "کامپیوتر جدید";
        }

        Closed += (_, _) => _httpClient.Dispose();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var stationCode = StationCodeBox.Text.Trim();
        var displayName = DisplayNameBox.Text.Trim();
        var ipAddress = string.IsNullOrWhiteSpace(StaticIpBox.Text)
            ? null
            : StaticIpBox.Text.Trim();

        SaveButton.IsEnabled = false;
        StatusText.Text = "در حال ذخیره کامپیوتر...";

        try
        {
            var isNew = _existing is null;
            HttpContent body = isNew
                ? JsonContent.Create(new DeviceCreateRequest(stationCode, displayName, ipAddress))
                : JsonContent.Create(new DeviceUpdateRequest(
                    displayName,
                    ipAddress,
                    EnabledCheckBox.IsChecked == true));

            using var request = new HttpRequestMessage(
                isNew ? HttpMethod.Post : HttpMethod.Put,
                isNew
                    ? $"{ServerBaseUrl}/api/v1/admin/devices/"
                    : $"{ServerBaseUrl}/api/v1/admin/devices/{_existing!.Id}")
            {
                Content = body
            };

            request.Headers.TryAddWithoutValidation("X-GameNet-Admin-Session", _adminSessionToken);

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadFromJsonAsync<ApiError>();
                StatusText.Text = error?.Message ?? $"ذخیره انجام نشد (کد {(int)response.StatusCode}).";
                return;
            }

            if (isNew)
            {
                EnrollmentResponse = await response.Content.ReadFromJsonAsync<DeviceEnrollmentResponse>();
            }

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
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
