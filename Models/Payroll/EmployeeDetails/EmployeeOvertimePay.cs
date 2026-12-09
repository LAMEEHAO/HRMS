using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models.EmployeeDetails;

public class EmployeeOvertimePay
{
    [Key]
    public int EmployeeOvertimeID { get; set; }

    [Required]
    public long EmployeeID { get; set; }

    public int? PayrollRunID { get; set; }

    public string? OvertimeType { get; set; } = "Normal";

    [Required]
    public DateTime OvertimeDate { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    [Range(0, 24)]
    public decimal Hours { get; set; }

    [Column(TypeName = "decimal(5,2)")]
    public decimal RateMultiplier { get; set; } = 1.50m;

    [Column(TypeName = "decimal(18,2)")]
    public decimal HourlyRate { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [Required]
    [MaxLength(30)]
    public string Status { get; set; } = "Pending";

    public string? Reason { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public string? CreatedBy { get; set; }

    public DateTime? DecidedAt { get; set; }

    public long? DecidedBy { get; set; }

    [MaxLength(1000)]
    public string? Comment { get; set; }

    [ForeignKey(nameof(EmployeeID))]
    public virtual Employee? Employee { get; set; }

    [ForeignKey(nameof(PayrollRunID))]
    public virtual PayrollRun? PayrollRun { get; set; }
}
