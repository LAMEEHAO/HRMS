using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models.EmployeeDetails;

[Table("EmployeeBonuses")]
public sealed class EmployeeBonus
{
    public long Id { get; set; }

    // Keep this type aligned with the CompanyId used by
    // ICurrentCompanyContext and the existing Employee model.
    public long CompanyId { get; set; }

    public long EmployeeId { get; set; }

    [Required, MaxLength(7)]
    public string PayPeriod { get; set; } = ""; // yyyy-MM

    [Required, MaxLength(100)]
    public string BonusType { get; set; } = "Year-End Bonus";

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [Required, MaxLength(30)]
    public string Status { get; set; } = "Draft";

    // Draft, PendingApproval, Approved, Rejected, Paid

    [MaxLength(500)]
    public string? Reason { get; set; }

    [MaxLength(450)]
    public string? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(450)]
    public string? ApprovedBy { get; set; }

    public DateTime? ApprovedAt { get; set; }

    [MaxLength(450)]
    public string? RejectedBy { get; set; }

    public DateTime? RejectedAt { get; set; }

    [MaxLength(500)]
    public string? RejectionReason { get; set; }

    // Set only when this approved bonus is included in a monthly run.
    public int? PayrollRunID { get; set; }

    public DateTime? PaidAt { get; set; }

    // SQL Server generates this value automatically.
    // Do not assign it when creating or updating a bonus.
    [Timestamp]
    public byte[]? RowVersion { get; set; }
}
