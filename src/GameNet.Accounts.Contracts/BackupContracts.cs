namespace GameNet.Accounts.Contracts;

public sealed record BackupCreateRequest(string BackupPassword);

public sealed record BackupRestoreRequest(
    string BackupPassword,
    string BackupFileBase64);

public sealed record BackupOperationResponse(
    string Status,
    DateTimeOffset CompletedAtUtc,
    int Accounts,
    int Devices,
    int Assignments,
    int AuditEvents);
