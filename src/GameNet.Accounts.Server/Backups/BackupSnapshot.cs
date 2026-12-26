using GameNet.Accounts.Server.Data.Entities;

namespace GameNet.Accounts.Server.Backups;

/// <summary>
/// Backup snapshot contains already-encrypted account records. The entire snapshot
/// is then encrypted again using an independent backup password.
/// </summary>
public sealed record BackupSnapshot(
    int SchemaVersion,
    DateTimeOffset CreatedAtUtc,
    VaultState VaultState,
    IReadOnlyList<ManagedAccount> Accounts,
    IReadOnlyList<ManagedDevice> Devices,
    IReadOnlyList<AccountAssignment> Assignments,
    IReadOnlyList<LauncherProfile> LauncherProfiles,
    IReadOnlyList<AuditEvent> AuditEvents);
