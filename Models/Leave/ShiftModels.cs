using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("ShiftAssignments")]
public class ShiftAssignment
{
    public long Id { get; set; }

    public long CompanyId { get; set; }

    public long? BranchId { get; set; }

    public long? DepartmentId { get; set; }

    public long? EmployeeId { get; set; }

    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    // Sunday = 0, Monday = 1, ..., Saturday = 6.
    public int DayOfWeek { get; set; }

    public bool IsWorkingDay { get; set; } = true;

    public TimeOnly? StartTime { get; set; }

    public TimeOnly? EndTime { get; set; }

    public int BreakMinutes { get; set; }

    public DateOnly EffectiveFrom { get; set; }

    public DateOnly? EffectiveTo { get; set; }

    public bool IsActive { get; set; } = true;
}

[Table("ShiftRosterEntries")]
public class ShiftRosterEntry
{
    public long Id { get; set; }

    public long CompanyId { get; set; }

    public long EmployeeId { get; set; }

    public DateOnly WorkDate { get; set; }

    // Explicitly record rest days; do not infer them from missing shifts.
    public bool IsRestDay { get; set; }

    [MaxLength(100)]
    public string? ShiftName { get; set; }

    public TimeOnly? StartTime { get; set; }

    public TimeOnly? EndTime { get; set; }

    public int BreakMinutes { get; set; }

    [MaxLength(500)]
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
