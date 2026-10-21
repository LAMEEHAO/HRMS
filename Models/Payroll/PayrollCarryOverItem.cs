using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("PayrollCarryOverItems")]
public class PayrollCarryOverItem
{
    public int Id { get; set; }
    public long EmployeeId { get; set; }
    public int? SourceRunId { get; set; }
    public int? SourceReportId { get; set; }
    public int? ClaimId { get; set; }
    public int? TargetRunId { get; set; }

    [Required, MaxLength(30)]
    public string Section { get; set; } = "";

    [Required, MaxLength(500)]
    public string Description { get; set; } = "";

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [MaxLength(20)]
    public string Status { get; set; } = "Pending"; // Pending | Applied | Cancelled
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    [MaxLength(450)]
    public string? CreatedBy { get; set; }
    public DateTime? AppliedAt { get; set; }
}
