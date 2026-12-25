using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Konscious.Security.Cryptography;

namespace GameNet.Accounts.Server.Backups;

public static class BackupFileCryptography
{
    private const int FormatVersion = 1;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int KeySize = 32;
    private const int TagSize = 16;
    private const int MemoryKiB = 65_536;
    private const int Iterations = 3;
    private const int Parallelism = 4;
    private const int MaximumBackupFileBytes = 50 * 1024 * 1024;
    private static readonly byte[] AssociatedData = Encoding.UTF8.GetBytes("GameNet.Accounts.Backup.v1");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static byte[] Protect<T>(T snapshot, string password)
    {
        ValidatePassword(password);
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonOptions);
        var passwordBytes = Encoding.UTF8.GetBytes(password);
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var key = DeriveKey(passwordBytes, salt);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSize];

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, AssociatedData);

            var envelope = new BackupEnvelope(
                FormatVersion,
                DateTimeOffset.UtcNow,
                Convert.ToBase64String(salt),
                Convert.ToBase64String(nonce),
                Convert.ToBase64String(ciphertext),
                Convert.ToBase64String(tag));

            var encodedEnvelope = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);
            if (encodedEnvelope.Length > MaximumBackupFileBytes)
            {
                CryptographicOperations.ZeroMemory(encodedEnvelope);
                throw new InvalidDataException("Backup file exceeds the maximum supported size of 50 MiB.");
            }

            return encodedEnvelope;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(ciphertext);
            CryptographicOperations.ZeroMemory(tag);
        }
    }

    public static T Unprotect<T>(ReadOnlySpan<byte> backupFile, string password)
    {
        ValidatePassword(password);
        if (backupFile.Length is <= 0 or > 50 * 1024 * 1024)
        {
            throw new InvalidDataException("Backup file size is outside the permitted range.");
        }

        var envelope = JsonSerializer.Deserialize<BackupEnvelope>(backupFile, JsonOptions)
            ?? throw new InvalidDataException("Backup file is empty or invalid.");

        if (envelope.FormatVersion != FormatVersion)
        {
            throw new InvalidDataException("Backup format version is not supported.");
        }

        // Validate every encoded field before Base64 decoding. A malformed envelope
        // must be reported as invalid data, not leak ArgumentNullException as HTTP 500.
        if (string.IsNullOrEmpty(envelope.Salt) || envelope.Salt.Length != 24
            || string.IsNullOrEmpty(envelope.Nonce) || envelope.Nonce.Length != 16
            || string.IsNullOrEmpty(envelope.Ciphertext) || envelope.Ciphertext.Length % 4 != 0
            || string.IsNullOrEmpty(envelope.Tag) || envelope.Tag.Length != 24)
        {
            throw new InvalidDataException("Backup envelope contains missing or invalid encoded fields.");
        }

        byte[] salt;
        byte[] nonce;
        byte[] ciphertext;
        byte[] tag;
        try
        {
            salt = Convert.FromBase64String(envelope.Salt);
            nonce = Convert.FromBase64String(envelope.Nonce);
            ciphertext = Convert.FromBase64String(envelope.Ciphertext);
            tag = Convert.FromBase64String(envelope.Tag);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException("Backup file contains invalid encoded fields.", exception);
        }

        if (salt.Length != SaltSize || nonce.Length != NonceSize || tag.Length != TagSize
            || ciphertext.Length is <= 0 or > 45 * 1024 * 1024)
        {
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(ciphertext);
            CryptographicOperations.ZeroMemory(tag);
            throw new InvalidDataException("Backup cryptographic metadata is invalid.");
        }

        var passwordBytes = Encoding.UTF8.GetBytes(password);
        var key = DeriveKey(passwordBytes, salt);
        var plaintext = new byte[ciphertext.Length];

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, AssociatedData);

            return JsonSerializer.Deserialize<T>(plaintext, JsonOptions)
                ?? throw new InvalidDataException("Backup contents are empty or invalid.");
        }
        catch (CryptographicException exception)
        {
            throw new CryptographicException(
                "Backup password is incorrect or the backup file has been modified.",
                exception);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(ciphertext);
            CryptographicOperations.ZeroMemory(tag);
        }
    }

    private static byte[] DeriveKey(byte[] passwordBytes, byte[] salt)
    {
        var argon2 = new Argon2id(passwordBytes)
        {
            Salt = salt,
            MemorySize = MemoryKiB,
            Iterations = Iterations,
            DegreeOfParallelism = Parallelism
        };
        return argon2.GetBytes(KeySize);
    }

    private static void ValidatePassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 16 || password.Length > 256)
        {
            throw new ArgumentException("Backup password must contain between 16 and 256 characters.");
        }
    }

    private sealed record BackupEnvelope(
        int FormatVersion,
        DateTimeOffset CreatedAtUtc,
        string Salt,
        string Nonce,
        string Ciphertext,
        string Tag);
}
