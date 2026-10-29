using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models.EmployeeDetails;

public class EmployeeAllowance
{
    [Key]
    public int EmployeeAllowanceID { get; set; }

    // Employee this allowance belongs to
    [Required]
    public long EmployeeID { get; set; }

    // Example: Housing Allowance, Transport Allowance
    [Required]
    [MaxLength(100)]
    public string AllowanceName { get; set; } = string.Empty;

    // Allowance amount
    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    // Monthly / Daily / OneTime
    [Required]
    [MaxLength(20)]
    public string Frequency { get; set; } = "Monthly";

    // Date this allowance starts
    [Required]
    public DateTime EffectiveFrom { get; set; }

    // Null = no end date
    public DateTime? EffectiveTo { get; set; }

    // Whether payroll should currently use this allowance
    public bool IsActive { get; set; } = true;

    // Whether the allowance is subject to taxable income
    public bool IsTaxable { get; set; } = true;

    // Optional explanation for why the allowance exists/changed
    [MaxLength(500)]
    public string? Reason { get; set; }

    // Creation audit
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string? CreatedBy { get; set; }

    // Modification audit
    public DateTime? UpdatedAt { get; set; }

    [MaxLength(100)]
    public string? UpdatedBy { get; set; }

    // Set when this row comes from a general allowance / deduction (one definition shared by many employees).
    // Edit it from Allowance & Deduction Setup > General items, not per employee.
    public int? GeneralPayrollItemID { get; set; }

    // Employee relationship
    [ForeignKey(nameof(EmployeeID))]
    public virtual Employee? Employee { get; set; }
}
