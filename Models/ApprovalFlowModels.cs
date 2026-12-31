using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

/// <summary>Business processes that can follow a multi-level approval flow.</summary>
public static class ApprovalProcess
{
    public const string Claim = "CLAIM";
    public const string Leave = "LEAVE";
    public const string Overtime = "OVERTIME";
    public const string Bonus = "BONUS";
    public const string LeaveCancellation = "LeaveCancellation";
}

/// <summary>How the approver of one level is chosen.</summary>
public static class ApprovalApproverType
{
    /// <summary>Anyone who holds a given role (for example HR Manager).</summary>
    public const string Role = "ROLE";

    /// <summary>The head of the applicant's department.</summary>
    public const string DepartmentHead = "DEPARTMENT_HEAD";

    /// <summary>The applicant's direct supervisor.</summary>
    public const string Supervisor = "SUPERVISOR";

    /// <summary>One specific employee.</summary>
    public const string Employee = "EMPLOYEE";

    public static readonly string[] All = [Role, DepartmentHead, Supervisor, Employee];

    public static bool IsValid(string? value) => All.Contains(value);

    public static string Label(string? value) =>
        value switch
        {
            Role => "Role",
            DepartmentHead => "Department head",
            Supervisor => "Direct supervisor",
            Employee => "Specific employee",
            _ => value ?? "",
        };
}

public static class ApprovalStatuses
{
    // Request
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";

    // Step only
    public const string Waiting = "Waiting"; // an earlier level has not approved yet
    public const string Skipped = "Skipped"; // the request ended before this level was reached
}

/// <summary>
/// A company's approval set-up for one process: which requests it applies to (optionally a category
/// such as a claim type, and a value range such as an amount) and the ordered levels that must
/// approve it one after another.
/// </summary>
[Table("ApprovalFlows")]
public class ApprovalFlow
{
    [Key]
    public long Id { get; set; }

    public long CompanyId { get; set; }

    [Required, MaxLength(30)]
    public string ProcessCode { get; set; } = ApprovalProcess.Claim;

    [Required, MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Only requests of this category (e.g. a claim type) follow the flow. Null = every category.</summary>
    [MaxLength(50)]
    public string? Category { get; set; }

    /// <summary>The flow applies from this value (inclusive). Null = no lower limit.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal? MinValue { get; set; }

    /// <summary>The flow applies up to this value (exclusive). Null = no upper limit.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal? MaxValue { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }

    public List<ApprovalFlowLevel> Levels { get; set; } = new();
}

[Table("ApprovalFlowLevels")]
public class ApprovalFlowLevel
{
    [Key]
    public long Id { get; set; }

    public long FlowId { get; set; }

    /// <summary>1 = first to approve.</summary>
    public int LevelOrder { get; set; }

    [Required, MaxLength(100)]
    public string LevelName { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string ApproverType { get; set; } = ApprovalApproverType.Role;

    /// <summary>Used when <see cref="ApproverType"/> is ROLE.</summary>
    [MaxLength(50)]
    public string? RoleCode { get; set; }

    /// <summary>Used when <see cref="ApproverType"/> is EMPLOYEE.</summary>
    public long? ApproverEmployeeId { get; set; }
}

/// <summary>
/// One submitted item (a claim, ...) that is going through a flow. The flow is copied into
/// <see cref="Steps"/> when the item is submitted, so editing the set-up later never changes an
/// item that is already in progress.
/// </summary>
[Table("ApprovalFlowRequests")]
public class ApprovalFlowRequest
{
    [Key]
    public long Id { get; set; }

    public long CompanyId { get; set; }
    public long? FlowId { get; set; }

    [MaxLength(100)]
    public string FlowName { get; set; } = string.Empty;

    [Required, MaxLength(30)]
    public string ProcessCode { get; set; } = ApprovalProcess.Claim;

    /// <summary>Id of the claim (or other item) being approved.</summary>
    public long EntityId { get; set; }

    public long ApplicantUserId { get; set; }
    public long ApplicantEmployeeId { get; set; }

    /// <summary>Short text shown to approvers, e.g. "Travel claim RM 120.00".</summary>
    [MaxLength(300)]
    public string Summary { get; set; } = string.Empty;

    [Column(TypeName = "decimal(18,2)")]
    public decimal RequestValue { get; set; }

    [MaxLength(20)]
    public string Status { get; set; } = ApprovalStatuses.Pending;

    public int CurrentLevel { get; set; } = 1;
    public int TotalLevels { get; set; }

    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }

    [Timestamp]
    public byte[] RowVersion { get; set; } = [];

    public List<ApprovalFlowRequestStep> Steps { get; set; } = new();
}

[Table("ApprovalFlowRequestSteps")]
public class ApprovalFlowRequestStep
{
    [Key]
    public long Id { get; set; }

    public long RequestId { get; set; }
    public int LevelOrder { get; set; }

    [MaxLength(100)]
    public string LevelName { get; set; } = string.Empty;

    [MaxLength(20)]
    public string ApproverType { get; set; } = ApprovalApproverType.Role;

    /// <summary>Anyone holding this role may decide the step.</summary>
    [MaxLength(50)]
    public string? RoleCode { get; set; }

    /// <summary>The one user who may decide the step (department head, supervisor, specific employee).</summary>
    public long? AssignedUserId { get; set; }

    /// <summary>Who the step is waiting for, as text.</summary>
    [MaxLength(200)]
    public string AssignedLabel { get; set; } = string.Empty;

    /// <summary>True when the configured approver could not be used and the step went to HR instead.</summary>
    public bool IsFallback { get; set; }

    [MaxLength(20)]
    public string Status { get; set; } = ApprovalStatuses.Waiting;

    public long? DecidedByUserId { get; set; }

    [MaxLength(200)]
    public string? DecidedByName { get; set; }

    public DateTime? DecidedAt { get; set; }

    [MaxLength(1000)]
    public string? Comment { get; set; }
}
