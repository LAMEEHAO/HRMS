using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

/// <summary>
/// A weekly work pattern that applies to every employee of the departments it is
/// assigned to. Each weekday is either a working day or a rest day; public holidays
/// can optionally be observed. The two deduction factors say how much salary (in days)
/// is deducted for a rest day / holiday that falls inside an unpaid leave period.
/// </summary>
[Table("DepartmentShifts")]
public class DepartmentShift
{
    [Key]
    public long Id { get; set; }

    public long CompanyId { get; set; }

    [Required, MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    /// <summary>When true, company public holidays are holidays for this shift.</summary>
    public bool ObservePublicHolidays { get; set; } = true;

    /// <summary>Days of salary deducted for each rest day sandwiched inside unpaid leave (0 to 1).</summary>
    [Column(TypeName = "decimal(4,2)")]
    public decimal RestDayDeductionDays { get; set; }

    /// <summary>Days of salary deducted for each holiday sandwiched inside unpaid leave (0 to 1).</summary>
    [Column(TypeName = "decimal(4,2)")]
    public decimal HolidayDeductionDays { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public List<DepartmentShiftDay> Days { get; set; } = new();
    public List<DepartmentShiftDepartment> Departments { get; set; } = new();
}

/// <summary>One weekday of a shift. DayOfWeek: Sunday=0 ... Saturday=6.</summary>
[Table("DepartmentShiftDays")]
public class DepartmentShiftDay
{
    [Key]
    public long Id { get; set; }

    public long ShiftId { get; set; }
    public DayOfWeek DayOfWeek { get; set; }

    /// <summary>False means the weekday is a rest day.</summary>
    public bool IsWorkingDay { get; set; }

    [Column(TypeName = "decimal(5,2)")]
    public decimal WorkingHours { get; set; } = 8m;
}

/// <summary>Assigns a shift to a department. A department can have only one shift.</summary>
[Table("DepartmentShiftDepartments")]
public class DepartmentShiftDepartment
{
    [Key]
    public long Id { get; set; }

    public long ShiftId { get; set; }
    public long CompanyId { get; set; }
    public long DepartmentId { get; set; }
}

public static class LeaveProrationBasis
{
    /// <summary>Follow Payroll Setup -> Unpaid leave basis (the behaviour before this setting existed).</summary>
    public const string PayrollDefault = "PayrollDefault";

    /// <summary>Divide by the employee's working days in the pay period (from their shift / company calendar).</summary>
    public const string WorkingDays = "WorkingDays";

    /// <summary>Divide by a fixed number of days, e.g. 26.</summary>
    public const string FixedDays = "FixedDays";

    /// <summary>Divide by the calendar days in the pay period.</summary>
    public const string CalendarDays = "CalendarDays";

    public static readonly string[] All = [PayrollDefault, WorkingDays, FixedDays, CalendarDays];

    public static string Normalize(string? value) =>
        All.FirstOrDefault(x => string.Equals(x, value?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? PayrollDefault;

    public static string Label(string? value) =>
        Normalize(value) switch
        {
            WorkingDays => "Working days",
            FixedDays => "Fixed days",
            CalendarDays => "Calendar days",
            _ => "Payroll default",
        };
}
