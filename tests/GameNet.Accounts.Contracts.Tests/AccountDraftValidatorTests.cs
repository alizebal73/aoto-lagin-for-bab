using GameNet.Accounts.Contracts;
using Xunit;

namespace GameNet.Accounts.Contracts.Tests;

public sealed class AccountDraftValidatorTests
{
    [Fact]
    public void ValidSteamAccount_WithEmailMfa_RequiresMailboxReference()
    {
        var draft = new AccountDraft(
            "steam",
            "Steam Main",
            "steam-user",
            EmailMfaEnabled: true,
            RecoveryMailboxAccountId: null);

        var errors = AccountDraftValidator.Validate(draft);

        Assert.Contains(errors, error => error.Contains("ایمیل بازیابی", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidSteamAccount_WithMailboxReference_PassesMetadataRules()
    {
        var draft = new AccountDraft(
            "steam",
            "Steam Main",
            "steam-user",
            EmailMfaEnabled: true,
            RecoveryMailboxAccountId: Guid.NewGuid());

        Assert.Empty(AccountDraftValidator.Validate(draft));
    }

    [Fact]
    public void Zula_DoesNotAcceptEmailMfaInCurrentCatalog()
    {
        var draft = new AccountDraft(
            "zula",
            "Zula Main",
            "zula-user",
            EmailMfaEnabled: true,
            RecoveryMailboxAccountId: Guid.NewGuid());

        Assert.Contains(
            AccountDraftValidator.Validate(draft),
            error => error.Contains("پشتیبانی نمی‌کند", StringComparison.Ordinal));
    }

    [Fact]
    public void UnknownService_IsRejected()
    {
        var draft = new AccountDraft(
            "unknown-provider",
            "Account",
            "username",
            EmailMfaEnabled: false,
            RecoveryMailboxAccountId: null);

        Assert.NotEmpty(AccountDraftValidator.Validate(draft));
    }
}
