namespace HrmsLogin.Models;

// Sidecar records deliberately leave legacy requisitions and approval rows untouched.
public sealed class RequisitionHrRule
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long? DepartmentId { get; set; }
    public long? Step1RoleId { get; set; }
    public long? ReviewerUserId { get; set; }
    public long? AlternateUserId { get; set; }
    public long? Step2RoleId { get; set; }
    public long? Step2ReviewerUserId { get; set; }
    public long? Step2AlternateUserId { get; set; }
    public int Version { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class RequisitionHrRoute
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long RequisitionId { get; set; }
    public string WorkflowVersion { get; set; } = "HR_REVIEW_V1";
    public string Stage { get; set; } = "DRAFT";
    public int Revision { get; set; }
    public long? RuleId { get; set; }
    public int? RuleVersion { get; set; }
    public long? Step1RoleId { get; set; }
    public long? Step2RoleId { get; set; }
    public long? ReviewerUserId { get; set; }
    public long? ManagementUserId { get; set; }
    public long? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public byte[]? ReviewNotesCiphertext { get; set; }
    public string? ReturnReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class RequisitionHrEvent
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long RequisitionId { get; set; }
    public int Revision { get; set; }
    public string Action { get; set; } = "";
    public string Stage { get; set; } = "";
    public string? Reason { get; set; }
    public long? PreviousReviewerUserId { get; set; }
    public long? ReviewerUserId { get; set; }
    public long? ManagementUserId { get; set; }
    public long? RuleId { get; set; }
    public int? RuleVersion { get; set; }
    public byte[] SnapshotCiphertext { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}
