using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class UserAccount
{
    [Key] public int UserID { get; set; }
    public int? EmployeeID { get; set; }
    public int? RoleID { get; set; }
    [Required, MaxLength(100)] public string Username { get; set; } = string.Empty;
    [Required, MaxLength(256)] public string PasswordHash { get; set; } = string.Empty;
    public bool? IsActive { get; set; }
    public DateTime? LastLoginDate { get; set; }
}
