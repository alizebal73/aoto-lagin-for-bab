using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace GameNet.Accounts.Security;

internal static class Argon2idKeyDeriver
{
    internal const int KeySizeBytes = 32;
    internal const int SaltSizeBytes = 16;
    internal const int MaximumPasswordLength = 1024;

    internal static byte[] Derive(
        ReadOnlySpan<char> password,
        ReadOnlySpan<byte> salt,
        Argon2idProfile profile)
    {
        if (password.IsEmpty || password.Length > MaximumPasswordLength)
        {
            throw new ArgumentException("Password length is outside the allowed range.", nameof(password));
        }

        if (salt.Length != SaltSizeBytes)
        {
            throw new ArgumentException("Argon2id salt must be 16 bytes.", nameof(salt));
        }

        profile.Validate();

        char[] passwordCharacters = password.ToArray();
        byte[] passwordBytes = Encoding.UTF8.GetBytes(passwordCharacters);
        byte[] saltBytes = salt.ToArray();

        try
        {
            using var argon2 = new Argon2id(passwordBytes)
            {
                Salt = saltBytes,
                DegreeOfParallelism = profile.Parallelism,
                Iterations = profile.Iterations,
                MemorySize = profile.MemorySizeKiB
            };

            return argon2.GetBytes(KeySizeBytes);
        }
        finally
        {
            Array.Clear(passwordCharacters, 0, passwordCharacters.Length);
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(saltBytes);
        }
    }
}
