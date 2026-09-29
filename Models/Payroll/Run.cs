using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

public class PayrollRun
{
    [Key]
    public int PayrollRunID { get; set; }

    [MaxLength(50)]
    public string PayPeriod { get; set; } = string.Empty;
    public DateTime? PayDate { get; set; }

    [MaxLength(50)]
    public string? Status { get; set; }
    public ICollection<Payslip> Payslips { get; set; } = new List<Payslip>();
    public int EmployeeCount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalGross { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalEmployeeDeductions { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalNetPayout { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalEmployerContributions { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalEpfEmployee { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalEpfEmployer { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalSocsoEmployee { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalSocsoEmployer { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalEisEmployee { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalEisEmployer { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalPcb { get; set; }

    [MaxLength(450)]
    public string? CreatedBy { get; set; }
    public DateTime? CreatedAt { get; set; }

    [MaxLength(450)]
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }

    [MaxLength(1000)]
    public string? RejectionReason { get; set; }
    public ICollection<PayrollItem> PayrollItems { get; set; } = new List<PayrollItem>();

    // Add to PayrollRun.cs
    public bool HasEditsDuringValidation { get; set; }

    [MaxLength(2000)]
    public string? ValidationNotes { get; set; } // Stores a summary like: "Allowance edited for Emp #102 by Admin"
}
