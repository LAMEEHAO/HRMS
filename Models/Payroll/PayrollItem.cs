using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

public class PayrollItem
{
    public int Id { get; set; }
    public int PayrollRunId { get; set; }
    public long EmployeeId { get; set; }

    [MaxLength(200)]
    public string EmployeeName { get; set; } = string.Empty;

    [MaxLength(50)]
    public string EmployeeNumber { get; set; } = string.Empty;

    [MaxLength(100)]
    public string Department { get; set; } = string.Empty;

    [Column(TypeName = "decimal(18,2)")]
    public decimal BasicSalary { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Allowance { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Overtime { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal UnpaidLeaveDays { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal UnpaidLeaveDeduction { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Bonus { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal GrossSalary { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal EpfEmployee { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal SocsoEmployee { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal EisEmployee { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Pcb { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal OtherDeductions { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalDeductions { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal NetSalary { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal EpfEmployer { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal SocsoEmployer { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal EisEmployer { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalEmployerContribution { get; set; }

    // Set by the employee when they confirm their own payslip figures
    // are correct. Reset to false whenever an admin edits this record.
    public bool EmployeeConfirmed { get; set; }
    public DateTime? EmployeeConfirmedAt { get; set; }
    public DateTime? EmployeeViewedAt { get; set; }

    // Per-run exclusion. An excluded employee stays in the Employees table and
    // keeps their row here (so the decision is auditable and reversible), but
    // is left out of validation, run totals, the bank file and payslips.
    public bool IsExcluded { get; set; }

    public bool IsManuallyAdjusted { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TaxableAllowance { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal NonTaxableAllowance { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TaxableDeductions { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal NonTaxableDeductions { get; set; }

    /// <summary>Pay that PCB was worked out on (regular taxable pay plus bonus and yearly / one-time taxable items).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal TaxablePay { get; set; }
}
