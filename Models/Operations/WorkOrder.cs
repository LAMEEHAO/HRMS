using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class WorkOrder
{
    [Key] public int WorkOrderID { get; set; }
    [Required, MaxLength(20)] public string Code { get; set; } = string.Empty;
    [MaxLength(150)] public string? Site { get; set; }
    [Required, MaxLength(250)] public string Title { get; set; } = string.Empty;
    [MaxLength(20)] public string Sla { get; set; } = "8h";
    [MaxLength(40)] public string Status { get; set; } = "Open";
    [MaxLength(120)] public string? Assignee { get; set; }
    [MaxLength(20)] public string Priority { get; set; } = "Medium";
}
