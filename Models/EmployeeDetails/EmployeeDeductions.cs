using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models.EmployeeDetails;

public class EmployeeDeduction
{
    [Key]
    public int EmployeeDeductionID { get; set; }

    [Required]
    public long EmployeeID { get; set; }

    [Required]
    [MaxLength(150)]
    public string DeductionName { get; set; } = string.Empty;

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [Required]
    [MaxLength(30)]
    public string Frequency { get; set; } = "Monthly";

    public DateTime EffectiveFrom { get; set; } = DateTime.Today;

    public DateTime? EffectiveTo { get; set; }

    public bool IsActive { get; set; } = true;

    [MaxLength(500)]
    public string? Reason { get; set; }

    [MaxLength(100)]
    public string? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string? UpdatedBy { get; set; }

    public DateTime? UpdatedAt { get; set; }

    [ForeignKey(nameof(EmployeeID))]
    public virtual Employee? Employee { get; set; }

    // Set when this row comes from a general allowance / deduction (one definition shared by many employees).
    // Edit it from Allowance & Deduction Setup > General items, not per employee.
    public int? GeneralPayrollItemID { get; set; }
    public bool IsTaxable { get; set; }
}
