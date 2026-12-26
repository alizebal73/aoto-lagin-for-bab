namespace GameNet.Accounts.Security;

public sealed class VaultUnlockException : Exception
{
    public VaultUnlockException()
        : base("گاوصندوق باز نشد؛ رمز اصلی اشتباه است یا اطلاعات گاوصندوق دست‌کاری شده است.")
    {
    }
}

public sealed class VaultPayloadAuthenticationException : Exception
{
    public VaultPayloadAuthenticationException()
        : base("اطلاعات رمزگذاری‌شده معتبر نیست یا زمینه رمزگشایی مطابقت ندارد.")
    {
    }
}
