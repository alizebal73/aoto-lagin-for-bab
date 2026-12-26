using System.Security.Cryptography;
using System.Text;

namespace GameNet.Accounts.Server.Security;

public static class ServerSecretStore
{
    private const int MaximumProtectedFileBytes = 16 * 1024;
    private static readonly string DatabaseSecretPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "GameNet", "Secrets", "postgres.connection.dpapi");
    private static readonly byte[] Entropy =
        SHA256.HashData(Encoding.UTF8.GetBytes("GameNet.Accounts.Server.PostgreSqlConnection.v1"));

    public static string? TryLoadDatabaseConnectionString()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(DatabaseSecretPath)) return null;

        var info = new FileInfo(DatabaseSecretPath);
        if (info.Length is <= 0 or > MaximumProtectedFileBytes)
            throw new InvalidDataException("The protected database connection file has an invalid size.");

        var protectedBytes = File.ReadAllBytes(DatabaseSecretPath);
        byte[]? clearBytes = null;
        try
        {
            clearBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.LocalMachine);
            var connectionString = Encoding.UTF8.GetString(clearBytes);
            if (string.IsNullOrWhiteSpace(connectionString) || connectionString.Length > 8192)
                throw new InvalidDataException("The protected database connection string is invalid.");
            return connectionString;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(protectedBytes);
            if (clearBytes is not null) CryptographicOperations.ZeroMemory(clearBytes);
        }
    }
}
