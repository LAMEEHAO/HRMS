using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models.Setup;

[Table("Companies")]
public class Company
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(50)]
    public string RegistrationNumber { get; set; } = string.Empty;

    [MaxLength(20)]
    public string Code { get; set; } = string.Empty;

    public string? Address { get; set; }

    public bool IsActive { get; set; } = true;

    // Navigation properties
    public virtual ICollection<PublicHoliday> PublicHolidays { get; set; } = new List<PublicHoliday>();
    public virtual ICollection<LeavePolicyRule> LeavePolicyRules { get; set; } = new List<LeavePolicyRule>();
    public virtual ICollection<Employee> Employees { get; set; } = new List<Employee>();    

}