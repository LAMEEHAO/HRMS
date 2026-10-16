using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models;

public class ShiftAssignment
{
    public long Id { get; set; }

    public long CompanyId { get; set; }

    // Null means this assignment is not restricted to a branch.
    public long? BranchId { get; set; }

    // Department-level assignment.
    public long? DepartmentId { get; set; }

    // Employee-level assignment takes priority over department assignment.
    public long? EmployeeId { get; set; }

    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    // Weekly schedule. Use 0 = Sunday through 6 = Saturday.
    public int DayOfWeek { get; set; }

    public bool IsWorkingDay { get; set; } = true;

    public TimeOnly? StartTime { get; set; }

    public TimeOnly? EndTime { get; set; }

    public int BreakMinutes { get; set; }

    public DateOnly EffectiveFrom { get; set; }

    public DateOnly? EffectiveTo { get; set; }

    public bool IsActive { get; set; } = true;
}

public class ShiftRosterEntry
{
    public long Id { get; set; }

    public long CompanyId { get; set; }

    public long EmployeeId { get; set; }

    public DateOnly WorkDate { get; set; }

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
