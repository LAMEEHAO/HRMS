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

    public bool IsPaid { get; set; } = true;

    public bool CarryForwardAllowed { get; set; }

    public int MaxCarryForwardDays { get; set; }

    public bool IsActive { get; set; } = true;

    public bool IsStandardLeave { get; set; } = false;

    [MaxLength(7)]
    public string? ColorCode { get; set; }
}
