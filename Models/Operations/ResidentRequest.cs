using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class ResidentRequest
{
    [Key] public int ResidentRequestID { get; set; }
    [Required, MaxLength(20)] public string Code { get; set; } = string.Empty;
    [Required, MaxLength(250)] public string Title { get; set; } = string.Empty;
    [MaxLength(40)] public string Status { get; set; } = "Open";
    public DateTime OpenedOn { get; set; } = DateTime.UtcNow;
    [MaxLength(200)] public string? OpenedBy { get; set; }
}
