using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GameNet.Accounts.Client;

public static class DeviceIdentityStore
{
    private const int CurrentFormatVersion = 1;
    private const int MaximumIdentityFileBytes = 16 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string IdentityPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GameNet",
        "Accounts",
        "device.identity.json");

    public static bool Exists => File.Exists(IdentityPath);
    public static ECDsa CreateKeyPair() => ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public static string ExportPublicKey(ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    }

    public static ClientDeviceIdentity Save(Guid deviceId, string stationCode, ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (deviceId == Guid.Empty || string.IsNullOrWhiteSpace(stationCode) || stationCode.Length > 32)
        {
            throw new ArgumentException("Device identity data is invalid.");
        }

        byte[] privateKey = key.ExportPkcs8PrivateKey();
        byte[] entropy = BuildEntropy(deviceId, stationCode);
        byte[]? protectedPrivateKey = null;

        try
        {
            protectedPrivateKey = ProtectedData.Protect(privateKey, entropy, DataProtectionScope.CurrentUser);
            var stored = new StoredIdentity(
                CurrentFormatVersion,
                deviceId,
                stationCode,
                ExportPublicKey(key),
                Convert.ToBase64String(protectedPrivateKey));

            PersistAtomically(stored);

            var inMemoryKey = ECDsa.Create();
            inMemoryKey.ImportPkcs8PrivateKey(privateKey, out var bytesRead);
            if (bytesRead != privateKey.Length)
            {
                inMemoryKey.Dispose();
                throw new CryptographicException("Generated device key could not be imported completely.");
            }

            return new ClientDeviceIdentity(deviceId, stationCode, inMemoryKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateKey);
            CryptographicOperations.ZeroMemory(entropy);
            if (protectedPrivateKey is not null) CryptographicOperations.ZeroMemory(protectedPrivateKey);
        }
    }

    public static ClientDeviceIdentity? TryLoad()
    {
        if (!File.Exists(IdentityPath)) return null;

        var fileInfo = new FileInfo(IdentityPath);
        if (fileInfo.Length is <= 0 or > MaximumIdentityFileBytes)
        {
            throw new InvalidDataException("Client identity file size is invalid.");
        }

        var json = File.ReadAllBytes(IdentityPath);
        byte[]? protectedPrivateKey = null;
        byte[]? entropy = null;
        byte[]? privateKey = null;

        try
        {
            var stored = JsonSerializer.Deserialize<StoredIdentity>(json, JsonOptions);
            if (stored is null
                || stored.FormatVersion != CurrentFormatVersion
                || stored.DeviceId == Guid.Empty
                || string.IsNullOrWhiteSpace(stored.StationCode)
                || stored.StationCode.Length > 32
                || string.IsNullOrWhiteSpace(stored.PublicKeySpki)
                || string.IsNullOrWhiteSpace(stored.ProtectedPrivateKey))
            {
                throw new InvalidDataException("Client identity file is invalid.");
            }

            protectedPrivateKey = Convert.FromBase64String(stored.ProtectedPrivateKey);
            entropy = BuildEntropy(stored.DeviceId, stored.StationCode);
            privateKey = ProtectedData.Unprotect(protectedPrivateKey, entropy, DataProtectionScope.CurrentUser);

            var ecdsa = ECDsa.Create();
            try
            {
                ecdsa.ImportPkcs8PrivateKey(privateKey, out var bytesRead);
                if (bytesRead != privateKey.Length || ecdsa.KeySize != 256)
                {
                    throw new CryptographicException("Stored device key is invalid.");
                }

                var actualPublicKey = ecdsa.ExportSubjectPublicKeyInfo();
                var expectedPublicKey = Convert.FromBase64String(stored.PublicKeySpki);
                try
                {
                    if (!CryptographicOperations.FixedTimeEquals(actualPublicKey, expectedPublicKey))
                    {
                        throw new CryptographicException("Stored public and private keys do not match.");
                    }
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(actualPublicKey);
                    CryptographicOperations.ZeroMemory(expectedPublicKey);
                }

                return new ClientDeviceIdentity(stored.DeviceId, stored.StationCode, ecdsa);
            }
            catch
            {
                ecdsa.Dispose();
                throw;
            }
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException("Client identity file contains invalid Base64 data.", exception);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
            if (protectedPrivateKey is not null) CryptographicOperations.ZeroMemory(protectedPrivateKey);
            if (entropy is not null) CryptographicOperations.ZeroMemory(entropy);
            if (privateKey is not null) CryptographicOperations.ZeroMemory(privateKey);
        }
    }

    public static void Delete()
    {
        if (File.Exists(IdentityPath)) File.Delete(IdentityPath);
    }

    private static void PersistAtomically(StoredIdentity stored)
    {
        var directory = Path.GetDirectoryName(IdentityPath)
            ?? throw new InvalidOperationException("Client identity directory is unavailable.");

        Directory.CreateDirectory(directory);
        var temporaryPath = $"{IdentityPath}.{Guid.NewGuid():N}.tmp";
        var json = JsonSerializer.SerializeToUtf8Bytes(stored, JsonOptions);

        try
        {
            using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.WriteThrough))
            {
                stream.Write(json);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, IdentityPath, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static byte[] BuildEntropy(Guid deviceId, string stationCode)
    {
        var material = Encoding.UTF8.GetBytes(
            $"GameNet.Accounts.Client.DeviceIdentity.v1|{deviceId:N}|{stationCode}");
        try { return SHA256.HashData(material); }
        finally { CryptographicOperations.ZeroMemory(material); }
    }

    private sealed record StoredIdentity(
        int FormatVersion,
        Guid DeviceId,
        string StationCode,
        string PublicKeySpki,
        string ProtectedPrivateKey);
}
