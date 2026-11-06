using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models;

public class LeaveType
{
    [Key]
    public int LeaveTypeID { get; set; }

    public long CompanyId { get; set; }

    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    [Required]
    public int DefaultDays { get; set; }

    // Leave classification
    [Required]
    [MaxLength(30)]
    public string Category { get; set; } = LeaveCategory.Company;

    // How entitlement is granted
    [Required]
    [MaxLength(30)]
    public string AccrualMethod { get; set; } = LeaveAccrualMethod.None;

    // How the entitlement limit is applied
    [Required]
    [MaxLength(30)]
    public string EntitlementBasis { get; set; } = LeaveEntitlementBasis.Annual;

    // Payment
    public bool IsPaid { get; set; } = true;

    // Carry-forward
    public bool CarryForwardAllowed { get; set; }

    public int MaxCarryForwardDays { get; set; }

    public bool IsActive { get; set; } = true;

    // Retained for compatibility with existing implementation
    public bool IsStandardLeave { get; set; } = false;

    [MaxLength(7)]
    public string? ColorCode { get; set; }

    /// <summary>
    /// How salary is prorated when this unpaid leave is taken.
    /// PayrollDefault, WorkingDays, FixedDays or CalendarDays.
    /// </summary>
    [MaxLength(30)]
    public string ProrationBasis { get; set; } = LeaveProrationBasis.PayrollDefault;

    /// <summary>
    /// Divisor used when ProrationBasis is FixedDays.
    /// </summary>
    public int? ProrationFixedDays { get; set; }

    [Required, MaxLength(30)]
    public string AccrualSchedule { get; set; } = "EmploymentAnniversary";
    public bool ProRateFirstYear { get; set; }

    [MaxLength(20)]
    public string ProRateRounding { get; set; } = "NearestHalf"; // NearestHalf, Nearest, Up, Down
    public bool RequiresAttachment { get; set; }
    public int MinNoticeDays { get; set; }

}

// Leave categories
public static class LeaveCategory
{
    public const string Earned = "Earned";
    public const string Statutory = "Statutory";
    public const string Company = "Company";
    public const string Unpaid = "Unpaid";
}

// Accrual methods
public static class LeaveAccrualMethod
{
    // No automatic accrual
    public const string None = "None";

    // Entitlement accumulates monthly
    public const string Monthly = "Monthly";

    // Entitlement is granted annually
    public const string Annually = "Annually";

    // Full entitlement is granted upfront
    public const string Upfront = "Upfront";
}

// Entitlement basis
public static class LeaveEntitlementBasis
{
    // Entitlement is calculated per calendar year
    public const string Annual = "Annual";

    // Entitlement is granted for each qualifying occurrence
    public const string PerOccurrence = "PerOccurrence";

    // Entitlement is granted once during employment
    public const string OncePerEmployment = "OncePerEmployment";
}
