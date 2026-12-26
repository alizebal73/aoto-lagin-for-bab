namespace GameNet.Accounts.Contracts;

public sealed record AuditEventSummary(Guid Id, DateTimeOffset CreatedAtUtc, string Actor, string Action, string EntityType, Guid? EntityId, string Summary);
public sealed record AuditEventListResponse(IReadOnlyList<AuditEventSummary> Events);
