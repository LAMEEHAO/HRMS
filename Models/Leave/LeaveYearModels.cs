using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

public class FiscalYearSetting
{
    public int Id { get; set; }
    public long CompanyId { get; set; }
    public int StartMonth { get; set; } = 1;
    public int StartDay { get; set; } = 1;
    public string LabelBy { get; set; } = "StartYear"; // StartYear | EndYear
    public string LeaveCycle { get; set; } = "Calendar"; // Calendar | Fiscal
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public bool CarryElectionEnabled { get; set; }
    public int CarryElectionOpenDays { get; set; } = 60;
    public string CarryDefaultChoice { get; set; } = "Carry"; // Carry | Forfeit
}

[Table("LeaveYearSettings")]
public class LeaveYearSetting
{
    [Key]
    public int Id { get; set; }
    public long CompanyId { get; set; }
    public int StartMonth { get; set; } = 1;
    public int StartDay { get; set; } = 1;

    [MaxLength(10)]
    public string LabelBy { get; set; } = "StartYear"; // StartYear / EndYear
    public DateTime? UpdatedAt { get; set; }

    [MaxLength(200)]
    public string? UpdatedBy { get; set; }
}

[Table("LeavePeriods")]
public class LeavePeriod
{
    [Key]
    public int Id { get; set; }
    public long CompanyId { get; set; }
    public int Label { get; set; }

    [Column(TypeName = "date")]
    public DateTime StartDate { get; set; }

    [Column(TypeName = "date")]
    public DateTime EndDate { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[Table("LeaveCarryOverLogs")]
public class LeaveCarryOverLog
{
    [Key]
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long EmployeeId { get; set; }
    public long LeaveTypeId { get; set; }
    public int FromLabel { get; set; }
    public int ToLabel { get; set; }

    [MaxLength(12)]
    public string Kind { get; set; } = "CarryOver";

    [Column(TypeName = "decimal(9,2)")]
    public decimal ClosingDays { get; set; }

    [Column(TypeName = "decimal(9,2)")]
    public decimal CarriedDays { get; set; }

    [Column(TypeName = "decimal(9,2)")]
    public decimal LostDays { get; set; }

    [Column(TypeName = "date")]
    public DateTime? ExpiresOn { get; set; }
    public DateTime RunAt { get; set; } = DateTime.UtcNow;

    [MaxLength(200)]
    public string? RunBy { get; set; }
}
