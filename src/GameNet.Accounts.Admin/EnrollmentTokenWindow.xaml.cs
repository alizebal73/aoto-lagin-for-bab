using System.Windows;
using GameNet.Accounts.Contracts;

namespace GameNet.Accounts.Admin;

public partial class EnrollmentTokenWindow : Window
{
    public EnrollmentTokenWindow(DeviceEnrollmentResponse response)
    {
        InitializeComponent();
        DeviceText.Text = $"{response.Device.StationCode} — {response.Device.DisplayName}";
        TokenBox.Text = response.EnrollmentToken;
        ExpiryText.Text = $"این کد فقط یک‌بار نمایش داده می‌شود و تا {response.ExpiresAtUtc.ToLocalTime():HH:mm:ss} اعتبار دارد. آن را فقط در فرایند ثبت همان کامپیوتر وارد کن.";
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(TokenBox.Text);
        MessageBox.Show(
            "کد ثبت در کلیپ‌بورد کپی شد. پس از استفاده، آن را پاک کن.",
            "کپی کد",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
