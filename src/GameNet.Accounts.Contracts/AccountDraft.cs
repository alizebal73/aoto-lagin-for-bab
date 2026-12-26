namespace GameNet.Accounts.Contracts;

/// <summary>
/// Non-secret account metadata submitted by the manager UI.
/// Credential values will use a separate protected command after the server-side
/// vault and administrator authorization are implemented.
/// </summary>
public sealed record AccountDraft(
    string ServiceId,
    string DisplayName,
    string UserName,
    bool EmailMfaEnabled,
    Guid? RecoveryMailboxAccountId);

public static class AccountDraftValidator
{
    public static IReadOnlyList<string> Validate(AccountDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var errors = new List<string>();
        var service = AccountServiceCatalog.Find(draft.ServiceId);

        if (service is null)
        {
            errors.Add("سرویس انتخاب‌شده معتبر نیست.");
        }

        if (string.IsNullOrWhiteSpace(draft.DisplayName) || draft.DisplayName.Trim().Length > 80)
        {
            errors.Add("نام نمایشی باید بین ۱ تا ۸۰ نویسه باشد.");
        }

        if (string.IsNullOrWhiteSpace(draft.UserName) || draft.UserName.Trim().Length > 254)
        {
            errors.Add("نام کاربری یا ایمیل باید بین ۱ تا ۲۵۴ نویسه باشد.");
        }

        if (draft.EmailMfaEnabled && service is not null && !service.SupportsEmailMfa)
        {
            errors.Add("این سرویس در کاتالوگ فعلی از MFA ایمیلی پشتیبانی نمی‌کند.");
        }

        if (draft.EmailMfaEnabled && draft.RecoveryMailboxAccountId is null)
        {
            errors.Add("برای MFA ایمیلی باید حساب صندوق ایمیل بازیابی انتخاب شود.");
        }

        if (!draft.EmailMfaEnabled && draft.RecoveryMailboxAccountId is not null)
        {
            errors.Add("حساب ایمیل بازیابی فقط وقتی MFA ایمیلی فعال است قابل انتخاب است.");
        }

        return errors;
    }
}
