using System.Security.Cryptography;
using GameNet.Accounts.Client;
using Xunit;

namespace GameNet.Accounts.Client.Tests;

public sealed class DeviceIdentityStoreTests
{
    [Fact]
    public void SaveAndReload_ProtectsPrivateKeyWithCurrentUserDpapi()
    {
        DeviceIdentityStore.Delete();

        var deviceId = Guid.NewGuid();
        var stationCode = $"TEST-{Guid.NewGuid():N}"[..13];
        using var generatedKey = DeviceIdentityStore.CreateKeyPair();

        try
        {
            using var firstIdentity = DeviceIdentityStore.Save(deviceId, stationCode, generatedKey);
            Assert.Equal(deviceId, firstIdentity.DeviceId);
            Assert.Equal(stationCode, firstIdentity.StationCode);

            using var reloadedIdentity = DeviceIdentityStore.TryLoad();
            Assert.NotNull(reloadedIdentity);
            Assert.Equal(deviceId, reloadedIdentity.DeviceId);
            Assert.Equal(stationCode, reloadedIdentity.StationCode);

            var request = RandomNumberGenerator.GetBytes(48);
            var signature = reloadedIdentity.Sign(request);
            using var publicKey = ECDsa.Create();
            var exportedPublicKey = generatedKey.ExportSubjectPublicKeyInfo();
            try
            {
                publicKey.ImportSubjectPublicKeyInfo(exportedPublicKey, out var bytesRead);
                Assert.Equal(exportedPublicKey.Length, bytesRead);
                Assert.True(publicKey.VerifyData(
                    request,
                    signature,
                    HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(request);
                CryptographicOperations.ZeroMemory(signature);
                CryptographicOperations.ZeroMemory(exportedPublicKey);
            }
        }
        finally
        {
            DeviceIdentityStore.Delete();
        }
    }

    [Fact]
    public void ClientApi_RejectsHttpForRemoteLanAddress()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new ClientApiClient("http://192.168.0.9:5081", string.Empty));
    }

    [Fact]
    public void ClientApi_RejectsHttpsWithoutCertificatePin()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new ClientApiClient("https://192.168.0.9:5081", string.Empty));
    }

    [Fact]
    public void ClientApi_AcceptsConfiguredSha256PinWithoutOpeningNetworkConnection()
    {
        using var api = new ClientApiClient(
            "https://192.168.0.9:5081",
            new string('A', 64));
    }
}
