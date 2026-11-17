using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

public class Payslip
{
    [Key]
    public int PayslipID { get; set; }

    public int? PayrollRunID { get; set; }

    public long? EmployeeID { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal BasicSalary { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? Allowances { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? Overtime { get; set; }

    /// <summary>Approved bonuses paid in this run (also included in GrossPay).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal? Bonus { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? UnpaidLeaveDays { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? UnpaidLeaveDeduction { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal GrossPay { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? EPF_Deduction { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? SOCSO_Deduction { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? PCB_Deduction { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalDeductions { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal NetPay { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? EIS_Deduction { get; set; }

    // Navigation properties added
    [ForeignKey(nameof(EmployeeID))]
    public virtual Employee? Employee { get; set; }

    [ForeignKey(nameof(PayrollRunID))]
    public virtual PayrollRun? PayrollRun { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? TaxableAllowance { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? NonTaxableAllowance { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? TaxableDeductions { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? NonTaxableDeductions { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? OtherDeductions { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? TaxablePay { get; set; }
}
