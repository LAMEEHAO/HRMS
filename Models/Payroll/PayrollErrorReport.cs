using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models;

public class PayrollErrorReport
{
    public int Id { get; set; }

    public int PayrollRunId { get; set; }

    public int PayrollItemId { get; set; }

    public int EmployeeId { get; set; }

    [Required]
    [StringLength(2000)]
    public string Description { get; set; } = string.Empty;

    public DateTime ReportedAt { get; set; } = DateTime.Now;

    [StringLength(30)]
    public string Status { get; set; } = "Pending";

    [StringLength(2000)]
    public string? AdminRemarks { get; set; }

    public DateTime? ResolvedAt { get; set; }
}