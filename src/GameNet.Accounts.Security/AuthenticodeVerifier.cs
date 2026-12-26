using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32.SafeHandles;

namespace GameNet.Accounts.Security;

/// <summary>
/// Verifies a local Windows Authenticode signature without network retrieval.
/// Revocation is intentionally not checked online: the manager-approved SHA-256
/// signer-certificate pin is the additional local trust decision.
/// </summary>
public static class AuthenticodeVerifier
{
    private static readonly Guid GenericVerifyV2 =
        new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");

    private const uint WtdUiNone = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint WtdCacheOnlyUrlRetrieval = 0x00001000;
    private const uint WtdRevocationCheckNone = 0x00000010;

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo
    {
        public uint Size;
        public IntPtr FilePath;
        public IntPtr FileHandle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint Size;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr FileInfo;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, PreserveSig = true)]
    private static extern uint WinVerifyTrust(
        IntPtr windowHandle,
        ref Guid actionId,
        IntPtr trustData);

    public static string GetSignerCertificateSha256(string executablePath)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Authenticode verification is available only on Windows.");
        }

        if (string.IsNullOrWhiteSpace(executablePath)
            || !Path.IsPathFullyQualified(executablePath)
            || executablePath.StartsWith(@"\\", StringComparison.Ordinal)
            || !executablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("A fully-qualified local EXE path is required.", nameof(executablePath));
        }

        var fullPath = Path.GetFullPath(executablePath);
        using var stream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            FileOptions.SequentialScan);

        VerifyTrust(fullPath, stream.SafeFileHandle);

#pragma warning disable SYSLIB0057 // WinVerifyTrust validates the executable; this API extracts its embedded Authenticode signer certificate.
        using var signer = X509Certificate.CreateFromSignedFile(fullPath);
#pragma warning restore SYSLIB0057
        var certificateBytes = signer.GetRawCertData();
        var hash = SHA256.HashData(certificateBytes);

        try
        {
            return Convert.ToHexString(hash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(certificateBytes);
            CryptographicOperations.ZeroMemory(hash);
        }
    }

    public static bool VerifySignerPin(string executablePath, string expectedSha256)
    {
        var normalized = new string((expectedSha256 ?? string.Empty)
            .Where(Uri.IsHexDigit)
            .ToArray())
            .ToUpperInvariant();

        if (normalized.Length != 64)
        {
            return false;
        }

        var actual = GetSignerCertificateSha256(executablePath);
        var expectedBytes = Convert.FromHexString(normalized);
        var actualBytes = Convert.FromHexString(actual);

        try
        {
            return CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(actualBytes);
            CryptographicOperations.ZeroMemory(expectedBytes);
        }
    }

    private static void VerifyTrust(string fullPath, SafeFileHandle fileHandle)
    {
        var pathPointer = Marshal.StringToCoTaskMemUni(fullPath);
        var fileInfoPointer = IntPtr.Zero;
        var trustDataPointer = IntPtr.Zero;
        var stateHandleCreated = false;

        try
        {
            var fileInfo = new WinTrustFileInfo
            {
                Size = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                FilePath = pathPointer,
                FileHandle = fileHandle.DangerousGetHandle(),
                KnownSubject = IntPtr.Zero
            };

            fileInfoPointer = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, fileInfoPointer, fDeleteOld: false);

            var trustData = new WinTrustData
            {
                Size = (uint)Marshal.SizeOf<WinTrustData>(),
                PolicyCallbackData = IntPtr.Zero,
                SipClientData = IntPtr.Zero,
                UiChoice = WtdUiNone,
                RevocationChecks = WtdRevokeNone,
                UnionChoice = WtdChoiceFile,
                FileInfo = fileInfoPointer,
                StateAction = WtdStateActionVerify,
                StateData = IntPtr.Zero,
                UrlReference = IntPtr.Zero,
                ProviderFlags = WtdCacheOnlyUrlRetrieval | WtdRevocationCheckNone,
                UiContext = 0,
                SignatureSettings = IntPtr.Zero
            };

            trustDataPointer = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustData>());
            Marshal.StructureToPtr(trustData, trustDataPointer, fDeleteOld: false);

            var action = GenericVerifyV2;
            var status = WinVerifyTrust(IntPtr.Zero, ref action, trustDataPointer);
            var returnedData = Marshal.PtrToStructure<WinTrustData>(trustDataPointer);
            stateHandleCreated = returnedData.StateData != IntPtr.Zero;

            if (status != 0)
            {
                throw new Win32Exception(
                    unchecked((int)status),
                    $"Windows rejected the Authenticode signature (0x{status:X8}).");
            }
        }
        finally
        {
            if (stateHandleCreated && trustDataPointer != IntPtr.Zero)
            {
                try
                {
                    var closeData = Marshal.PtrToStructure<WinTrustData>(trustDataPointer);
                    closeData.StateAction = WtdStateActionClose;
                    Marshal.StructureToPtr(closeData, trustDataPointer, fDeleteOld: false);
                    var action = GenericVerifyV2;
                    _ = WinVerifyTrust(IntPtr.Zero, ref action, trustDataPointer);
                }
                catch
                {
                    // Verification already failed or completed; state cleanup is best effort.
                }
            }

            if (trustDataPointer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(trustDataPointer);
            }

            if (fileInfoPointer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(fileInfoPointer);
            }

            Marshal.FreeCoTaskMem(pathPointer);
        }
    }
}
