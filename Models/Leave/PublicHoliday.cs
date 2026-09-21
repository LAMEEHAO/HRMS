using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models.Setup;

[Table("PublicHolidays")]
public class PublicHoliday
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid CompanyId { get; set; }

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [Required]
    public DateTime Date { get; set; }

    [MaxLength(50)]
    public string ApplicableState { get; set; } = "ALL"; // e.g. ALL, Selangor, KL, Johor

    public bool IsPaid { get; set; } = true;

    public bool IsRecurringYearly { get; set; } = false;

    public virtual Company Company { get; set; } = null!;
}