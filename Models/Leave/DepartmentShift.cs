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
    public bool IsDefault { get; set; } = false;
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// How the shift is assigned: Department (every employee of the chosen departments),
    /// Employee (one specific employee chosen in Shift setup) or None (a general shift that is
    /// not tied to a department or employee; it can be given to individual employees from the
    /// Employee List). See ShiftAssignmentType.
    /// </summary>
    [Required, MaxLength(20)]
    public string AssignmentType { get; set; } = ShiftAssignmentType.None;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public List<DepartmentShiftDay> Days { get; set; } = new();
    public List<DepartmentShiftDepartment> Departments { get; set; } = new();
    public List<DepartmentShiftEmployee> Employees { get; set; } = new();
}

public static class ShiftAssignmentType
{
    public const string Department = "Department";
    public const string Employee = "Employee";
    public const string None = "None";

    public static readonly string[] All = [Department, Employee, None];

    public static string Normalize(string? value) =>
        All.FirstOrDefault(x => string.Equals(x, value?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? None;

    public static string Label(string? value) =>
        Normalize(value) switch
        {
            Department => "By department",
            Employee => "By employee",
            _ => "None",
        };
}

/// <summary>Start / end time arithmetic for shift days.</summary>
public static class ShiftTime
{
    /// <summary>
    /// Hours between start and end. An end time at or before the start means the shift
    /// finishes the next day (for example 22:00 to 06:00 is 8 hours). Equal times give 0,
    /// which callers reject.
    /// </summary>
    public static decimal Hours(TimeSpan start, TimeSpan end)
    {
        var span = end - start;
        if (span < TimeSpan.Zero)
            span += TimeSpan.FromHours(24);
        return Math.Round((decimal)span.TotalHours, 2);
    }

    public static bool TryParse(string? text, out TimeSpan value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        text = text.Trim();
        foreach (var format in new[] { @"hh\:mm", @"hh\:mm\:ss" })
            if (
                TimeSpan.TryParseExact(
                    text,
                    format,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out value
                )
                && value >= TimeSpan.Zero
                && value < TimeSpan.FromHours(24)
            )
                return true;
        return false;
    }

    public static string Format(TimeSpan? value) =>
        value.HasValue ? value.Value.ToString(@"hh\:mm") : string.Empty;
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

    /// <summary>Shift start / end for a working day. Null on rest days.</summary>
    [Column(TypeName = "time(0)")]
    public TimeSpan? StartTime { get; set; }

    [Column(TypeName = "time(0)")]
    public TimeSpan? EndTime { get; set; }

    /// <summary>Calculated from StartTime and EndTime when the shift is saved.</summary>
    [Column(TypeName = "decimal(5,2)")]
    public decimal WorkingHours { get; set; } = 8m;
}

/// <summary>Assigns a shift to one specific employee. An employee can have only one shift.</summary>
[Table("DepartmentShiftEmployees")]
public class DepartmentShiftEmployee
{
    [Key]
    public long Id { get; set; }

    public long ShiftId { get; set; }
    public long CompanyId { get; set; }
    public long EmployeeId { get; set; }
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
