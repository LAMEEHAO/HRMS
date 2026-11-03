using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

/// <summary>Item types for a general allowance / deduction.</summary>
public static class GeneralPayrollItemTypes
{
    public const string Allowance = "Allowance";
    public const string Deduction = "Deduction";

    public static bool IsValid(string? type) => type is Allowance or Deduction;
}

/// <summary>
/// An allowance or deduction that is defined once and applied to every employee it covers
/// (all active employees, or the selected departments).
///
/// Payroll keeps reading the per-employee EmployeeAllowance / EmployeeDeduction rows, so no payroll
/// calculation changes: each covered employee owns one row that points back here through
/// GeneralPayrollItemID. Saving this item rewrites all of those rows, so it only has to be edited once.
/// </summary>
[Table("GeneralPayrollItems")]
public class GeneralPayrollItem
{
    public int Id { get; set; }

    public long CompanyId { get; set; }

    /// <summary>Allowance or Deduction. Cannot be changed after the item is created.</summary>
    [Required]
    [MaxLength(20)]
    public string ItemType { get; set; } = GeneralPayrollItemTypes.Allowance;

    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    /// <summary>Monthly / Daily / OneTime.</summary>
    [Required]
    [MaxLength(20)]
    public string Frequency { get; set; } = "Monthly";

    [Column(TypeName = "date")]
    public DateTime EffectiveFrom { get; set; } = DateTime.Today;

    [Column(TypeName = "date")]
    public DateTime? EffectiveTo { get; set; }

    /// <summary>Allowances only.</summary>
    public bool IsTaxable { get; set; }

    /// <summary>Deductions only.</summary>
    [MaxLength(500)]
    public string? Reason { get; set; }

    /// <summary>All = every active employee of the company; Departments = the departments listed below.</summary>
    [Required]
    [MaxLength(20)]
    public string Scope { get; set; } = "All";

    /// <summary>Comma separated department ids when Scope is Departments.</summary>
    [MaxLength(500)]
    public string? DepartmentIds { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string? CreatedBy { get; set; }

    public DateTime? UpdatedAt { get; set; }

    [MaxLength(100)]
    public string? UpdatedBy { get; set; }
}
