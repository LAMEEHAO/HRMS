using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class RoleRecord
{
    [Key] public int RoleID { get; set; }
    [Required, MaxLength(50)] public string RoleName { get; set; } = string.Empty;
    [MaxLength(200)] public string? Description { get; set; }
}
