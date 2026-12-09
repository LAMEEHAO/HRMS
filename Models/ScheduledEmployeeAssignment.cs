namespace HrmsLogin.Models;

public sealed class ScheduledEmployeeAssignment
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long EmployeeId { get; set; }
    public long BranchId { get; set; }
    public long PositionId { get; set; }
    public long? SuperiorId { get; set; }
    public long ReasonId { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public string? Remarks { get; set; }
    public bool AcknowledgeWarning { get; set; }
    public byte[]? AssignmentVersion { get; set; }
    public long? RequestedBy { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? Failure { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
