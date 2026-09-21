using System.ComponentModel.DataAnnotations;

namespace HQHRMS.Models;

public class LeaveType
{
    [Key]
    public int LeaveTypeID { get; set; }
    
    [Required, MaxLength(100)]
    public string Name { get; set; } = string.Empty;
    
    [MaxLength(500)]
    public string? Description { get; set; }
    
    public int DefaultDays { get; set; }
    
    public bool IsPaid { get; set; } = true;
    
    public bool CarryForwardAllowed { get; set; } = false;
    
    public int MaxCarryForwardDays { get; set; } = 0;
    
    public bool IsActive { get; set; } = true;
}