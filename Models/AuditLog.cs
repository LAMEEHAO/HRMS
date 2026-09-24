namespace HrmsLogin.Models;

public sealed class AuditLog
{
    public long Id { get; set; }
    public long? UserId { get; set; }
    public long? CompanyId { get; set; }
    public long? ActionTypeId { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public long? EntityId { get; set; }
    public string? ActionDescription { get; set; }
    public string? RequestId { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public string? MetadataJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
