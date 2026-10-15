using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("CompanyShifts")]
public class CompanyShift
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long? BranchId { get; set; }
    public DayOfWeek DayOfWeek { get; set; }

    [Required, MaxLength(60)]
    public string Name { get; set; } = "";
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; } // earlier than StartTime = overnight shift
    public int BreakMinutes { get; set; }
    public int SortOrder { get; set; }
}
