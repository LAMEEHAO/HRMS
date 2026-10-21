using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models;

public class PayrollErrorReport
{
    public int Id { get; set; }
    public int PayrollRunId { get; set; }
    public int PayrollItemId { get; set; }
    public long EmployeeId { get; set; }

    [StringLength(200)]
    public string Sections { get; set; } = string.Empty; // comma-separated section codes

    [Required, StringLength(2000)]
    public string Description { get; set; } = string.Empty;
    public DateTime ReportedAt { get; set; } = DateTime.Now;

    // Pending | Amended | CarriedOver | Rejected
    [StringLength(30)]
    public string Status { get; set; } = "Pending";

    [StringLength(20)]
    public string? ResolutionType { get; set; }

    [StringLength(2000)]
    public string? AdminRemarks { get; set; }
    public DateTime? ResolvedAt { get; set; }

    [StringLength(450)]
    public string? ResolvedBy { get; set; }
}
