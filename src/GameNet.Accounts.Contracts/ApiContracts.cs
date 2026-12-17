namespace GameNet.Accounts.Contracts;

public sealed record VaultStatusResponse(
    bool IsInitialized,
    bool IsUnlocked);

public sealed record VaultSetupRequest(
    string MasterPassword);

public sealed record VaultUnlockRequest(
    string MasterPassword);

public sealed record VaultChangePasswordRequest(
    string CurrentMasterPassword,
    string NewMasterPassword);
