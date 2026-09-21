using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

[Table("PayrollSetup")]
public class PayrollSetup
{
    [Key]
    public int Id { get; set; }

    // Optional: Include if multi-tenant / multi-company scoping is used
    public Guid? CompanyId { get; set; }

    // 1. Incomplete month divisor basis (Payroll.IncompleteMonthBasis)
    [Required]
    [MaxLength(50)]
    public string IncompleteMonthBasis { get; set; } = "CalendarDays";

    // 2. Incomplete month fixed days (Payroll.IncompleteMonthFixedDays)
    public int? IncompleteMonthFixedDays { get; set; } = 26;

    // 3. Normal hours of work per day (Payroll.NormalHoursPerDay)
    public int? NormalHoursPerDay { get; set; } = 8;

    // 4. Ordinary rate divisor basis (Payroll.OrdinaryRateBasis)
    [Required]
    [MaxLength(50)]
    public string OrdinaryRateBasis { get; set; } = "Fixed";

    // 5. Ordinary rate fixed days (Payroll.OrdinaryRateFixedDays)
    public int? OrdinaryRateFixedDays { get; set; } = 26;

    // 6. Overtime counts as wages for EPF (Payroll.OtEpfApplicable)
    public bool? OtEpfApplicable { get; set; } = true;

    // 7. Overtime entitlement wage ceiling (Payroll.OtEligibleWage)
    [Column(TypeName = "decimal(18,2)")]
    public decimal? OtEligibleWage { get; set; } = 4000.00m;

    // 8. Overtime is taxable for PCB (Payroll.OtPcbApplicable)
    public bool? OtPcbApplicable { get; set; } = true;

    // 9. Overtime multiplier - normal working day (Payroll.OtRateNormalDay)
    [Column(TypeName = "decimal(5,2)")]
    public decimal? OtRateNormalDay { get; set; } = 1.50m;

    // 10. Overtime multiplier - public holiday (Payroll.OtRatePublicHoliday)
    [Column(TypeName = "decimal(5,2)")]
    public decimal? OtRatePublicHoliday { get; set; } = 3.00m;

    // 11. Overtime multiplier - rest day (Payroll.OtRateRestDay)
    [Column(TypeName = "decimal(5,2)")]
    public decimal? OtRateRestDay { get; set; } = 2.00m;

    // 12. Public holiday - days of pay for working it (Payroll.PublicHolidayWorkedDays)
    [Column(TypeName = "decimal(5,2)")]
    public decimal? PublicHolidayWorkedDays { get; set; } = 2.00m;

    // 13. Rest day - days of pay beyond half, up to normal hours (Payroll.RestDayFullDayFactor)
    [Column(TypeName = "decimal(5,2)")]
    public decimal? RestDayFullDayFactor { get; set; } = 1.00m;

    // 14. Rest day - days of pay for half normal hours or less (Payroll.RestDayHalfDayFactor)
    [Column(TypeName = "decimal(5,2)")]
    public decimal? RestDayHalfDayFactor { get; set; } = 0.50m;

    // 15. Unpaid leave divisor basis (Payroll.UnpaidLeaveBasis)
    [Required]
    [MaxLength(50)]
    public string UnpaidLeaveBasis { get; set; } = "CalendarDays";

    // 16. Unpaid leave fixed days (Payroll.UnpaidLeaveFixedDays)
    public int? UnpaidLeaveFixedDays { get; set; } = 26;

    // Audit Fields
    public DateTime LastUpdatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(450)]
    public string? LastUpdatedBy { get; set; }
}