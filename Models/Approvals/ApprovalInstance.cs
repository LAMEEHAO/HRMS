using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models.Approvals;

public sealed class ApprovalInstance
{
    public long Id { get; set; }

    public long CompanyId { get; set; }

    public long ApprovalWorkflowVersionId { get; set; }

    [Required, MaxLength(50)]
    public string ModuleKey { get; set; } = string.Empty;

    // Stable module identifier, e.g. "ExpenseClaim".
    [Required, MaxLength(100)]
    public string RequestType { get; set; } = string.Empty;

    // String accommodates modules with different key types.
    [Required, MaxLength(100)]
    public string RequestId { get; set; } = string.Empty;

    public long SubmittedByEmployeeId { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal RequestAmount { get; set; }

    public ApprovalInstanceStatus Status { get; set; } = ApprovalInstanceStatus.Pending;

    public int CurrentStepOrder { get; set; } = 1;

    public DateTimeOffset SubmittedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? CompletedAt { get; set; }

    [Timestamp]
    public byte[] RowVersion { get; set; } = [];

    public ICollection<ApprovalInstanceStep> Steps { get; set; } = new List<ApprovalInstanceStep>();
}
