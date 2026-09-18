using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class LeaveType
{
    [Key] public int LeaveTypeID { get; set; }
    [Required, MaxLength(100)] public string Name { get; set; } = string.Empty;
    public int DefaultDays { get; set; }
}
