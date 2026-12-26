using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;

namespace GameNet.Accounts.Client;

public partial class EnrollmentWindow : Window
{
    private readonly ClientApiClient _apiClient;

    public EnrollmentWindow(ClientApiClient apiClient)
    {
        InitializeComponent();
        _apiClient = apiClient;
        Loaded += (_, _) => StationCodeBox.Focus();
    }

    private async void Enroll_Click(object sender, RoutedEventArgs e)
    {
        var stationCode = StationCodeBox.Text.Trim().ToUpperInvariant();
        var enrollmentToken = EnrollmentTokenBox.Password.Trim();
        if (string.IsNullOrWhiteSpace(stationCode) || string.IsNullOrWhiteSpace(enrollmentToken))
        {
            StatusText.Text = "شماره کیس و کد ثبت را وارد کن.";
            return;
        }

        EnrollButton.IsEnabled = false;
        StatusText.Text = "در حال ساخت کلید اختصاصی و ثبت این کامپیوتر...";

        try
        {
            using var key = DeviceIdentityStore.CreateKeyPair();
            var publicKey = DeviceIdentityStore.ExportPublicKey(key);
            var result = await _apiClient.EnrollAsync(stationCode, enrollmentToken, publicKey);

            using var savedIdentity = DeviceIdentityStore.Save(result.DeviceId, result.StationCode, key);
            StatusText.Text = $"کامپیوتر {result.StationCode} با موفقیت ثبت شد.";
            DialogResult = true;
        }
        catch (ClientApiException exception) { StatusText.Text = exception.Message; }
        catch (HttpRequestException) { StatusText.Text = "ارتباط امن با سرور برقرار نشد. آدرس سرور و گواهی TLS را بررسی کن."; }
        catch (CryptographicException) { StatusText.Text = "ساخت یا محافظت از کلید دستگاه انجام نشد."; }
        catch (IOException) { StatusText.Text = "ذخیره امن هویت این کامپیوتر انجام نشد."; }
        catch (InvalidOperationException exception) { StatusText.Text = exception.Message; }
        finally
        {
            EnrollButton.IsEnabled = true;
            EnrollmentTokenBox.Clear();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        EnrollmentTokenBox.Clear();
        DialogResult = false;
    }
}
