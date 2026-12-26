using System.Security.Cryptography;

namespace GameNet.Accounts.Client;

public sealed class ClientDeviceIdentity : IDisposable
{
    private readonly object _sync = new();
    private readonly ECDsa _privateKey;

    internal ClientDeviceIdentity(Guid deviceId, string stationCode, ECDsa privateKey)
    {
        DeviceId = deviceId;
        StationCode = stationCode;
        _privateKey = privateKey;
    }

    public Guid DeviceId { get; }
    public string StationCode { get; }

    public byte[] Sign(ReadOnlySpan<byte> canonicalRequest)
    {
        lock (_sync)
        {
            return _privateKey.SignData(
                canonicalRequest,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _privateKey.Dispose();
        }

        GC.SuppressFinalize(this);
    }
}
