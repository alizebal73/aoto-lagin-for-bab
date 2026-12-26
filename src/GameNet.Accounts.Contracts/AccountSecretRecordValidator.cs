namespace GameNet.Accounts.Contracts;

public static class AccountSecretRecordValidator
{
    public static IReadOnlyList<string> Validate(string serviceId, AccountSecretRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var errors = new List<string>();
        var draft = new AccountDraft(
            serviceId,
            record.DisplayName,
            record.UserName,
            record.EmailMfaEnabled,
            record.RecoveryMailboxAccountId);

        errors.AddRange(AccountDraftValidator.Validate(draft));

        if (string.IsNullOrWhiteSpace(record.Password) || record.Password.Length > 1024)
        {
            errors.Add("رمز عبور باید بین ۱ تا ۱۰۲۴ نویسه باشد.");
        }

        if (record.Notes is { Length: > 2000 })
        {
            errors.Add("یادداشت نمی‌تواند بیشتر از ۲۰۰۰ نویسه باشد.");
        }

        return errors;
    }
}
