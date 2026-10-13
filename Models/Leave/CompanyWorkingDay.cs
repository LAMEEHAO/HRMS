using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

/// <summary>
/// Company-specific weekly working calendar. DayOfWeek uses the .NET convention:
/// Sunday=0, Monday=1, ... Saturday=6.
/// </summary>
[Table("CompanyWorkingDays")]
public class CompanyWorkingDay
{
    [Key]
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long? BranchId { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public bool IsWorkingDay { get; set; }

    [Column(TypeName = "decimal(5,2)")]
    public decimal WorkingHours { get; set; } = 8m;
    public Company Company { get; set; } = null!;
}
