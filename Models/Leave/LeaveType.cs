using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models;

public class LeaveType
{
    [Key]
    public int LeaveTypeID { get; set; }

    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public int DefaultDays { get; set; }

    public bool IsPaid { get; set; } = true;

    public bool CarryForwardAllowed { get; set; }

    public int MaxCarryForwardDays { get; set; }

    public bool IsActive { get; set; } = true;

    // NEW
    public bool IsStandardLeave { get; set; } = false;

    // NEW
    [MaxLength(7)]
    public string? ColorCode { get; set; }
}