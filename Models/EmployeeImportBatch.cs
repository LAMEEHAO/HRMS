namespace HrmsLogin.Models;

/// <summary>Encrypted, short-lived preview; completed batches retain only IDs and outcomes.</summary>
public sealed class EmployeeImportBatch
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public long RequestedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string Status { get; set; } = "Preview";
    public int RowCount { get; set; }
    public byte[]? ProtectedPayload { get; set; }
    public string? ResultsJson { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
