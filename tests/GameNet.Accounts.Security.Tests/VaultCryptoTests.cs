using System.Security.Cryptography;
using System.Text;
using GameNet.Accounts.Security;
using Xunit;

namespace GameNet.Accounts.Security.Tests;

public sealed class VaultCryptoTests
{
    private const string MasterPassword = "correct horse battery staple 2026";

    [Fact]
    public void CreateUnlockEncryptDecryptAndChangePassword_RoundTrips()
    {
        var (header, session) = VaultFactory.Create(MasterPassword, Argon2idProfile.Test);
        using (session)
        {
            var secret = Encoding.UTF8.GetBytes("test-password-with-characters-!@#");
            var encrypted = session.Encrypt(secret, "account:00000000-0000-0000-0000-000000000001");

            Assert.NotEqual(Convert.ToBase64String(secret), encrypted.Ciphertext);

            using var unlocked = VaultFactory.Unlock(header, MasterPassword);
            var decrypted = unlocked.Decrypt(
                encrypted,
                "account:00000000-0000-0000-0000-000000000001");

            try
            {
                Assert.Equal(secret, decrypted);

                var changedHeader = unlocked.ChangeMasterPasswordForTesting(
                    "a different and longer master password",
                    Argon2idProfile.Test.MemorySizeKiB,
                    Argon2idProfile.Test.Iterations,
                    Argon2idProfile.Test.Parallelism);

                using var changedSession = VaultFactory.Unlock(
                    changedHeader,
                    "a different and longer master password");

                var decryptedAfterChange = changedSession.Decrypt(
                    encrypted,
                    "account:00000000-0000-0000-0000-000000000001");

                try
                {
                    Assert.Equal(secret, decryptedAfterChange);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(decryptedAfterChange);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(secret);
                CryptographicOperations.ZeroMemory(decrypted);
            }
        }
    }

    [Fact]
    public void WrongMasterPassword_DoesNotUnlockVault()
    {
        var (header, session) = VaultFactory.Create(MasterPassword, Argon2idProfile.Test);
        using (session)
        {
            Assert.Throws<VaultUnlockException>(() =>
                VaultFactory.Unlock(header, "not the right master password"));
        }
    }

    [Fact]
    public void PayloadCannotBeMovedToAnotherAccountContext()
    {
        var (header, session) = VaultFactory.Create(MasterPassword, Argon2idProfile.Test);
        using (session)
        {
            var plaintext = Encoding.UTF8.GetBytes("not-for-another-account");
            try
            {
                var encrypted = session.Encrypt(plaintext, "account:one");
                Assert.Throws<VaultPayloadAuthenticationException>(() =>
                    session.Decrypt(encrypted, "account:two"));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    [Fact]
    public void TamperedCiphertextIsRejected()
    {
        var (header, session) = VaultFactory.Create(MasterPassword, Argon2idProfile.Test);
        using (session)
        {
            var plaintext = Encoding.UTF8.GetBytes("sensitive");
            try
            {
                var encrypted = session.Encrypt(plaintext, "account:test");
                var ciphertext = Convert.FromBase64String(encrypted.Ciphertext);
                ciphertext[0] ^= 0x40;

                var tampered = encrypted with
                {
                    Ciphertext = Convert.ToBase64String(ciphertext)
                };

                CryptographicOperations.ZeroMemory(ciphertext);
                Assert.Throws<VaultPayloadAuthenticationException>(() =>
                    session.Decrypt(tampered, "account:test"));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    [Fact]
    public void MasterPasswordMustBeLongEnough()
    {
        Assert.Throws<ArgumentException>(() =>
            VaultFactory.Create("short", Argon2idProfile.Test));
    }
}
