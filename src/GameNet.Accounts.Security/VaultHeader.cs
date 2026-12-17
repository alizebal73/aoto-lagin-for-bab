namespace GameNet.Accounts.Security;

/// <summary>
/// Public vault metadata. It contains no plaintext password or vault key.
/// The metadata fields are authenticated as associated data when the vault key is wrapped.
/// </summary>
public sealed record VaultHeader(
    int FormatVersion,
    string Kdf,
    int MemorySizeKiB,
    int Iterations,
    int Parallelism,
    string Salt,
    string Nonce,
    string WrappedVaultKey,
    string Tag);

/// <summary>
/// An authenticated encrypted payload. Values are Base64-encoded for safe persistence.
/// </summary>
public sealed record EncryptedPayload(
    int FormatVersion,
    string Nonce,
    string Ciphertext,
    string Tag);
