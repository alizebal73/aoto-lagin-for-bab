using GameNet.Accounts.Contracts;
using Xunit;

namespace GameNet.Accounts.Contracts.Tests;

public sealed class AccountSecretRecordValidatorTests
{
    [Fact]
    public void SteamAccount_WithLinkedRecoveryMailbox_IsValid()
    {
        var record = new AccountSecretRecord(
            "Steam Main",
            "steam-user",
            "a-strong-password",
            "main café account",
            EmailMfaEnabled: true,
            RecoveryMailboxAccountId: Guid.NewGuid());

        Assert.Empty(AccountSecretRecordValidator.Validate("steam", record));
    }

    [Fact]
    public void EmptyPassword_IsRejected()
    {
        var record = new AccountSecretRecord(
            "Steam Main",
            "steam-user",
            "",
            null,
            EmailMfaEnabled: false,
            RecoveryMailboxAccountId: null);

        Assert.Contains(
            AccountSecretRecordValidator.Validate("steam", record),
            error => error.Contains("رمز عبور", StringComparison.Ordinal));
    }

    [Fact]
    public void NotesOverLimit_AreRejected()
    {
        var record = new AccountSecretRecord(
            "Steam Main",
            "steam-user",
            "password",
            new string('x', 2001),
            EmailMfaEnabled: false,
            RecoveryMailboxAccountId: null);

        Assert.Contains(
            AccountSecretRecordValidator.Validate("steam", record),
            error => error.Contains("یادداشت", StringComparison.Ordinal));
    }

    [Fact]
    public void MfaEnabledWithoutMailbox_IsRejected()
    {
        var record = new AccountSecretRecord(
            "Steam Main",
            "steam-user",
            "password",
            null,
            EmailMfaEnabled: true,
            RecoveryMailboxAccountId: null);

        Assert.NotEmpty(AccountSecretRecordValidator.Validate("steam", record));
    }

    [Fact]
    public void ZulaDoesNotAllowEmailMfaInCatalog()
    {
        var record = new AccountSecretRecord(
            "Zula Main",
            "zula-user",
            "password",
            null,
            EmailMfaEnabled: true,
            RecoveryMailboxAccountId: Guid.NewGuid());

        Assert.Contains(
            AccountSecretRecordValidator.Validate("zula", record),
            error => error.Contains("پشتیبانی نمی‌کند", StringComparison.Ordinal));
    }
}
