using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models.Approvals;

public sealed class ApprovalWorkflow
{
    public long Id { get; set; }

    public long CompanyId { get; set; }

    [Required, MaxLength(100)]
    public string Code { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    // Claims, Leave, Overtime, Bonus, Payroll, etc.
    [Required, MaxLength(50)]
    public string ModuleKey { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public long? CreatedByEmployeeId { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public long? UpdatedByEmployeeId { get; set; }

    public ICollection<ApprovalWorkflowVersion> Versions { get; set; } =
        new List<ApprovalWorkflowVersion>();
}
