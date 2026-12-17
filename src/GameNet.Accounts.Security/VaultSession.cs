using System.Security.Cryptography;
using System.Text;

namespace GameNet.Accounts.Security;

/// <summary>
/// Holds the vault data-encryption key only in process memory.
/// Dispose the session when the administrator locks or closes the vault.
/// </summary>
public sealed class VaultSession : IDisposable
{
    private const int CurrentPayloadVersion = 1;
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private static readonly byte[] PayloadAadPrefix =
        Encoding.UTF8.GetBytes("GameNet.Accounts|SecretPayload|");
    private readonly object _sync = new();
    private byte[]? _vaultKey;

    internal VaultSession(byte[] vaultKey)
    {
        ArgumentNullException.ThrowIfNull(vaultKey);
        if (vaultKey.Length != 32)
        {
            throw new ArgumentException("Vault key must be 32 bytes.", nameof(vaultKey));
        }

        _vaultKey = vaultKey;
    }

    public EncryptedPayload Encrypt(ReadOnlySpan<byte> plaintext, string purpose)
    {
        ValidatePurpose(purpose);

        lock (_sync)
        {
            var vaultKey = GetKey();
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
            byte[] ciphertext = new byte[plaintext.Length];
            byte[] tag = new byte[TagSizeBytes];
            byte[] aad = BuildAad(purpose, CurrentPayloadVersion);

            try
            {
                using var aes = new AesGcm(vaultKey, TagSizeBytes);
                aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);

                return new EncryptedPayload(
                    CurrentPayloadVersion,
                    Convert.ToBase64String(nonce),
                    Convert.ToBase64String(ciphertext),
                    Convert.ToBase64String(tag));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(nonce);
                CryptographicOperations.ZeroMemory(ciphertext);
                CryptographicOperations.ZeroMemory(tag);
                CryptographicOperations.ZeroMemory(aad);
            }
        }
    }

    public byte[] Decrypt(EncryptedPayload payload, string purpose)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ValidatePurpose(purpose);

        if (payload.FormatVersion != CurrentPayloadVersion)
        {
            throw new InvalidDataException("Unsupported encrypted payload version.");
        }

        byte[]? nonce = null;
        byte[]? ciphertext = null;
        byte[]? tag = null;
        byte[]? plaintext = null;
        byte[]? aad = null;

        try
        {
            nonce = Convert.FromBase64String(payload.Nonce);
            ciphertext = Convert.FromBase64String(payload.Ciphertext);
            tag = Convert.FromBase64String(payload.Tag);

            if (nonce.Length != NonceSizeBytes || tag.Length != TagSizeBytes)
            {
                throw new InvalidDataException("Encrypted payload contains invalid nonce or tag length.");
            }

            plaintext = new byte[ciphertext.Length];
            aad = BuildAad(purpose, payload.FormatVersion);

            lock (_sync)
            {
                var vaultKey = GetKey();
                using var aes = new AesGcm(vaultKey, TagSizeBytes);
                aes.Decrypt(nonce, ciphertext, tag, plaintext, aad);
            }

            var result = plaintext;
            plaintext = null;
            return result;
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException("Encrypted payload contains invalid Base64 fields.", exception);
        }
        catch (CryptographicException)
        {
            throw new VaultPayloadAuthenticationException();
        }
        finally
        {
            if (nonce is not null) CryptographicOperations.ZeroMemory(nonce);
            if (ciphertext is not null) CryptographicOperations.ZeroMemory(ciphertext);
            if (tag is not null) CryptographicOperations.ZeroMemory(tag);
            if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext);
            if (aad is not null) CryptographicOperations.ZeroMemory(aad);
        }
    }

    public VaultHeader ChangeMasterPassword(ReadOnlySpan<char> newMasterPassword)
    {
        lock (_sync)
        {
            return VaultFactory.Rewrap(GetKey(), newMasterPassword);
        }
    }

    internal VaultHeader ChangeMasterPasswordForTesting(
        ReadOnlySpan<char> newMasterPassword,
        int memorySizeKiB,
        int iterations,
        int parallelism)
    {
        lock (_sync)
        {
            var profile = new Argon2idProfile(memorySizeKiB, iterations, parallelism);
            return VaultFactory.RewrapForTesting(GetKey(), newMasterPassword, profile);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_vaultKey is null)
            {
                return;
            }

            CryptographicOperations.ZeroMemory(_vaultKey);
            _vaultKey = null;
        }

        GC.SuppressFinalize(this);
    }

    private byte[] GetKey() =>
        _vaultKey ?? throw new ObjectDisposedException(nameof(VaultSession));

    private static byte[] BuildAad(string purpose, int version)
    {
        var metadata = Encoding.UTF8.GetBytes($"v{version}|{purpose}");
        return [.. PayloadAadPrefix, .. metadata];
    }

    private static void ValidatePurpose(string purpose)
    {
        if (string.IsNullOrWhiteSpace(purpose) || purpose.Length > 256)
        {
            throw new ArgumentException("A non-empty purpose of at most 256 characters is required.", nameof(purpose));
        }
    }
}
