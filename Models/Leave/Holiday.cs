using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("PublicHolidays")]
public class PublicHoliday
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    public long CompanyId { get; set; }

    public long? BranchId { get; set; }

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [Required]
    public DateTime Date { get; set; }

    // Retained for compatibility with existing calendar logic.
    [MaxLength(50)]
    public string ApplicableState { get; set; } = "ALL";

    public bool IsRecurringYearly { get; set; } = false;

    public virtual Company Company { get; set; } = null!;

    public virtual BranchSite? Branch { get; set; }
}