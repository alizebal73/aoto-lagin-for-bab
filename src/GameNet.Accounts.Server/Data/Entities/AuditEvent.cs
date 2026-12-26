namespace GameNet.Accounts.Server.Data.Entities;

/// <summary>Operational audit entry. Passwords, OTPs, tokens and mailbox contents are never recorded.</summary>
public sealed class AuditEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string Actor { get; set; } = "manager";
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public Guid? EntityId { get; set; }
    public string Summary { get; set; } = string.Empty;
}
