using System.Security.Cryptography;
using System.Text;

namespace GameNet.Accounts.Security;

public static class VaultFactory
{
    private const int CurrentFormatVersion = 1;
    private const string CurrentKdf = "Argon2id";
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private const int VaultKeySizeBytes = 32;
    private static readonly byte[] VaultKeyAadPrefix =
        Encoding.UTF8.GetBytes("GameNet.Accounts|VaultKeyEnvelope|");

    public static (VaultHeader Header, VaultSession Session) Create(
        ReadOnlySpan<char> masterPassword)
        => Create(masterPassword, Argon2idProfile.Production);

    internal static (VaultHeader Header, VaultSession Session) Create(
        ReadOnlySpan<char> masterPassword,
        Argon2idProfile profile)
    {
        ValidateMasterPassword(masterPassword);
        profile.Validate();

        byte[] vaultKey = RandomNumberGenerator.GetBytes(VaultKeySizeBytes);
        try
        {
            var header = ProtectVaultKey(vaultKey, masterPassword, profile);
            return (header, new VaultSession(vaultKey));
        }
        catch
        {
            CryptographicOperations.ZeroMemory(vaultKey);
            throw;
        }
    }

    public static VaultSession Unlock(
        VaultHeader header,
        ReadOnlySpan<char> masterPassword)
    {
        ArgumentNullException.ThrowIfNull(header);
        ValidateHeader(header);

        if (masterPassword.Length < 14
            || masterPassword.Length > Argon2idKeyDeriver.MaximumPasswordLength)
        {
            throw new VaultUnlockException();
        }

        byte[] salt = Convert.FromBase64String(header.Salt);
        byte[] nonce = Convert.FromBase64String(header.Nonce);
        byte[] wrappedKey = Convert.FromBase64String(header.WrappedVaultKey);
        byte[] tag = Convert.FromBase64String(header.Tag);
        byte[]? wrappingKey = null;
        byte[] vaultKey = new byte[VaultKeySizeBytes];
        var keyTransferredToSession = false;

        var profile = new Argon2idProfile(
            header.MemorySizeKiB,
            header.Iterations,
            header.Parallelism);

        try
        {
            wrappingKey = Argon2idKeyDeriver.Derive(masterPassword, salt, profile);
            using var aes = new AesGcm(wrappingKey, TagSizeBytes);
            aes.Decrypt(nonce, wrappedKey, tag, vaultKey, BuildVaultKeyAad(header));

            var session = new VaultSession(vaultKey);
            keyTransferredToSession = true;
            return session;
        }
        catch (CryptographicException)
        {
            throw new VaultUnlockException();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(wrappedKey);
            CryptographicOperations.ZeroMemory(tag);
            if (wrappingKey is not null)
            {
                CryptographicOperations.ZeroMemory(wrappingKey);
            }

            if (!keyTransferredToSession)
            {
                CryptographicOperations.ZeroMemory(vaultKey);
            }
        }
    }

    internal static VaultHeader Rewrap(
        ReadOnlySpan<byte> vaultKey,
        ReadOnlySpan<char> newMasterPassword)
    {
        ValidateMasterPassword(newMasterPassword);
        return ProtectVaultKey(vaultKey, newMasterPassword, Argon2idProfile.Production);
    }

    internal static VaultHeader RewrapForTesting(
        ReadOnlySpan<byte> vaultKey,
        ReadOnlySpan<char> newMasterPassword,
        Argon2idProfile profile)
    {
        ValidateMasterPassword(newMasterPassword);
        return ProtectVaultKey(vaultKey, newMasterPassword, profile);
    }

    private static VaultHeader ProtectVaultKey(
        ReadOnlySpan<byte> vaultKey,
        ReadOnlySpan<char> masterPassword,
        Argon2idProfile profile)
    {
        if (vaultKey.Length != VaultKeySizeBytes)
        {
            throw new ArgumentException("Vault key must be 32 bytes.", nameof(vaultKey));
        }

        profile.Validate();

        byte[] salt = RandomNumberGenerator.GetBytes(Argon2idKeyDeriver.SaltSizeBytes);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        byte[]? wrappingKey = null;
        byte[] ciphertext = new byte[VaultKeySizeBytes];
        byte[] tag = new byte[TagSizeBytes];

        var header = new VaultHeader(
            CurrentFormatVersion,
            CurrentKdf,
            profile.MemorySizeKiB,
            profile.Iterations,
            profile.Parallelism,
            Convert.ToBase64String(salt),
            Convert.ToBase64String(nonce),
            string.Empty,
            string.Empty);

        try
        {
            wrappingKey = Argon2idKeyDeriver.Derive(masterPassword, salt, profile);
            using var aes = new AesGcm(wrappingKey, TagSizeBytes);
            aes.Encrypt(nonce, vaultKey, ciphertext, tag, BuildVaultKeyAad(header));

            return header with
            {
                WrappedVaultKey = Convert.ToBase64String(ciphertext),
                Tag = Convert.ToBase64String(tag)
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(ciphertext);
            CryptographicOperations.ZeroMemory(tag);
            if (wrappingKey is not null)
            {
                CryptographicOperations.ZeroMemory(wrappingKey);
            }
        }
    }

    private static byte[] BuildVaultKeyAad(VaultHeader header)
    {
        var metadata = string.Join(
            "|",
            header.FormatVersion,
            header.Kdf,
            header.MemorySizeKiB,
            header.Iterations,
            header.Parallelism,
            header.Salt);

        return [.. VaultKeyAadPrefix, .. Encoding.UTF8.GetBytes(metadata)];
    }

    private static void ValidateHeader(VaultHeader header)
    {
        if (header.FormatVersion != CurrentFormatVersion
            || !string.Equals(header.Kdf, CurrentKdf, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Unsupported vault format or key derivation function.");
        }

        // Check encoded lengths before Base64 decoding to prevent oversized header allocations.
        if (header.Salt?.Length != 24
            || header.Nonce?.Length != 16
            || header.WrappedVaultKey?.Length != 44
            || header.Tag?.Length != 24)
        {
            throw new InvalidDataException("Vault header is incomplete or contains oversized fields.");
        }

        var profile = new Argon2idProfile(
            header.MemorySizeKiB,
            header.Iterations,
            header.Parallelism);
        profile.Validate();

        byte[]? salt = null;
        byte[]? nonce = null;
        byte[]? wrappedKey = null;
        byte[]? tag = null;
        try
        {
            salt = Convert.FromBase64String(header.Salt);
            nonce = Convert.FromBase64String(header.Nonce);
            wrappedKey = Convert.FromBase64String(header.WrappedVaultKey);
            tag = Convert.FromBase64String(header.Tag);

            if (salt.Length != Argon2idKeyDeriver.SaltSizeBytes
                || nonce.Length != NonceSizeBytes
                || wrappedKey.Length != VaultKeySizeBytes
                || tag.Length != TagSizeBytes)
            {
                throw new InvalidDataException("Vault header contains invalid field lengths.");
            }
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException("Vault header contains invalid Base64 fields.", exception);
        }
        finally
        {
            if (salt is not null) CryptographicOperations.ZeroMemory(salt);
            if (nonce is not null) CryptographicOperations.ZeroMemory(nonce);
            if (wrappedKey is not null) CryptographicOperations.ZeroMemory(wrappedKey);
            if (tag is not null) CryptographicOperations.ZeroMemory(tag);
        }
    }

    private static void ValidateMasterPassword(ReadOnlySpan<char> password)
    {
        if (password.Length < 14 || password.Length > Argon2idKeyDeriver.MaximumPasswordLength)
        {
            throw new ArgumentException("رمز اصلی باید بین ۱۴ تا ۱۰۲۴ نویسه داشته باشد.", nameof(password));
        }

        var hasNonWhitespace = false;
        foreach (var character in password)
        {
            if (!char.IsWhiteSpace(character))
            {
                hasNonWhitespace = true;
                break;
            }
        }

        if (!hasNonWhitespace)
        {
            throw new ArgumentException("رمز اصلی نمی‌تواند فقط از فاصله تشکیل شود.", nameof(password));
        }
    }
}
