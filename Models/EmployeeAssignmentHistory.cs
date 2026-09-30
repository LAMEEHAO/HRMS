namespace HrmsLogin.Models;

/// <summary>
/// Maps the existing dbo.employee_assignment_history table. The table is part
/// of the HRMS baseline schema; this model does not create a second history store.
/// </summary>
public sealed class EmployeeAssignmentHistory
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public long CompanyId { get; set; }
    public long BranchId { get; set; }
    public long DepartmentId { get; set; }
    public long PositionId { get; set; }
    public long JobGradeId { get; set; }
    public long? SuperiorId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public long? ChangeReasonId { get; set; }
    public long? ApprovedBy { get; set; }
    public string? Remarks { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}
