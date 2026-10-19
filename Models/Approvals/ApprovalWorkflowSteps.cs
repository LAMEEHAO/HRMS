using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models.Approvals;

public sealed class ApprovalWorkflowSteps
{
    public long Id { get; set; }

    public long ApprovalWorkflowVersionId { get; set; }

    public int StepOrder { get; set; }

    [Required, MaxLength(150)]
    public string StepName { get; set; } = string.Empty;

    public ApprovalApproverType ApproverType { get; set; }

    // Used for SpecificEmployee.
    public long? ApproverEmployeeId { get; set; }

    // Used for Role. Store an application-defined role key.
    [MaxLength(100)]
    public string? ApproverRole { get; set; }

    // Amount must be greater than this value to include this step.
    [Column(TypeName = "decimal(18,2)")]
    public decimal? MinimumAmountExclusive { get; set; }

    // Amount must be less than or equal to this value, when set.
    [Column(TypeName = "decimal(18,2)")]
    public decimal? MaximumAmountInclusive { get; set; }

    public bool IsRequired { get; set; } = true;

    public ApprovalWorkflowVersion WorkflowVersion { get; set; } = null!;
}
