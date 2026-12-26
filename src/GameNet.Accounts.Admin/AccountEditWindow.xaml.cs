using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using GameNet.Accounts.Contracts;

namespace GameNet.Accounts.Admin;

public partial class AccountEditWindow : Window
{
    private const string ServerBaseUrl = "http://127.0.0.1:5080";
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly string _adminSessionToken;
    private readonly AccountSummary? _existing;
    private readonly IReadOnlyList<AccountSummary> _mailboxes;

    public AccountEditWindow(
        string adminSessionToken,
        IReadOnlyList<AccountSummary> accounts,
        AccountSummary? existing,
        AccountSecretRecord? record)
    {
        InitializeComponent();

        _adminSessionToken = adminSessionToken;
        _existing = existing;
        _mailboxes = accounts
            .Where(item => AccountServiceCatalog.Find(item.ServiceId)?.Category == ServiceCategory.Mailbox)
            .ToArray();

        ServiceCombo.ItemsSource = AccountServiceCatalog.GetAll();
        RecoveryMailboxCombo.ItemsSource = _mailboxes;

        if (existing is null)
        {
            Title = "افزودن اکانت";
            HeadingText.Text = "افزودن اکانت جدید";
            ServiceCombo.SelectedValue = "steam";
        }
        else
        {
            Title = "ویرایش اکانت";
            HeadingText.Text = $"ویرایش اکانت: {existing.DisplayName}";
            ServiceCombo.SelectedValue = existing.ServiceId;
            ServiceCombo.IsEnabled = false;

            if (record is not null)
            {
                DisplayNameBox.Text = record.DisplayName;
                UserNameBox.Text = record.UserName;
                PasswordBox.Password = record.Password;
                NotesBox.Text = record.Notes ?? string.Empty;
                EmailMfaCheckBox.IsChecked = record.EmailMfaEnabled;
                RecoveryMailboxCombo.SelectedValue = record.RecoveryMailboxAccountId;
            }
        }

        UpdateMfaAvailability();
        Closed += (_, _) => _httpClient.Dispose();
    }

    private void ServiceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateMfaAvailability();
    }

    private void Mfa_Changed(object sender, RoutedEventArgs e)
    {
        RecoveryMailboxCombo.IsEnabled = EmailMfaCheckBox.IsEnabled
            && EmailMfaCheckBox.IsChecked == true;
    }

    private void UpdateMfaAvailability()
    {
        var serviceId = ServiceCombo.SelectedValue as string;
        var service = AccountServiceCatalog.Find(serviceId);
        var supportsMfa = service?.SupportsEmailMfa == true;

        EmailMfaCheckBox.IsEnabled = supportsMfa;
        if (!supportsMfa)
        {
            EmailMfaCheckBox.IsChecked = false;
            RecoveryMailboxCombo.SelectedValue = null;
        }

        RecoveryMailboxCombo.IsEnabled = supportsMfa && EmailMfaCheckBox.IsChecked == true;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var serviceId = ServiceCombo.SelectedValue as string;
        if (string.IsNullOrWhiteSpace(serviceId))
        {
            StatusText.Text = "نوع سرویس را انتخاب کن.";
            return;
        }

        var record = new AccountSecretRecord(
            DisplayNameBox.Text.Trim(),
            UserNameBox.Text.Trim(),
            PasswordBox.Password,
            string.IsNullOrWhiteSpace(NotesBox.Text) ? null : NotesBox.Text.Trim(),
            EmailMfaCheckBox.IsChecked == true,
            RecoveryMailboxCombo.SelectedValue is Guid mailboxId ? mailboxId : null);

        var errors = AccountSecretRecordValidator.Validate(serviceId, record);
        if (errors.Count > 0)
        {
            StatusText.Text = errors[0];
            return;
        }

        SaveButton.IsEnabled = false;
        StatusText.Text = "در حال ذخیره امن اکانت...";

        try
        {
            var isNew = _existing is null;
            var url = isNew
                ? $"{ServerBaseUrl}/api/v1/admin/accounts/"
                : $"{ServerBaseUrl}/api/v1/admin/accounts/{_existing!.Id}";

            using var request = new HttpRequestMessage(
                isNew ? HttpMethod.Post : HttpMethod.Put,
                url)
            {
                Content = JsonContent.Create(new AccountWriteRequest(serviceId, record))
            };

            request.Headers.TryAddWithoutValidation("X-GameNet-Admin-Session", _adminSessionToken);

            using var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadFromJsonAsync<ApiError>();
                StatusText.Text = error?.Message ?? $"ذخیره انجام نشد (کد {(int)response.StatusCode}).";
                return;
            }

            PasswordBox.Clear();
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
            PasswordBox.Clear();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        PasswordBox.Clear();
        DialogResult = false;
    }
}
