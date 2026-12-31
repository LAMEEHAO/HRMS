using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

public static class ContributionSchemes
{
    public const string Socso = "SOCSO";
    public const string Eis = "EIS";

    public static bool IsValid(string? scheme) => scheme is Socso or Eis;

    public static string Normalize(string? scheme) =>
        string.Equals(scheme, Eis, StringComparison.OrdinalIgnoreCase) ? Eis : Socso;
}

/// <summary>One uploaded SOCSO or EIS contribution table (a Draft until verified).</summary>
[Table("ContributionSchedules")]
public class ContributionSchedule
{
    [Key]
    public int Id { get; set; }

    [Required, MaxLength(10)]
    public string Scheme { get; set; } = ContributionSchemes.Socso;

    [Column(TypeName = "date")]
    public DateTime EffectiveFrom { get; set; }

    [Required, MaxLength(20)]
    public string Status { get; set; } = "Draft"; // Draft | Verified | Superseded

    public bool IsVerified { get; set; }

    [MaxLength(256)]
    public string? UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(256)]
    public string? VerifiedBy { get; set; }
    public DateTime? VerifiedAt { get; set; }

    public List<ContributionScheduleBand> Bands { get; set; } = new();
    public List<ContributionScheduleFile> Files { get; set; } = new();
}

/// <summary>
/// One wage band. The main amounts are SOCSO First Category (employment injury + invalidity)
/// or the whole EIS row. The Second* amounts are SOCSO Second Category (employment injury only)
/// and stay 0 for EIS.
/// </summary>
[Table("ContributionScheduleBands")]
public class ContributionScheduleBand
{
    [Key]
    public int Id { get; set; }

    public int ScheduleId { get; set; }

    [ForeignKey(nameof(ScheduleId))]
    public ContributionSchedule? Schedule { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal LowerWage { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal UpperWage { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal EmployerAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal EmployeeAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal SecondEmployerAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal SecondEmployeeAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal SecondTotalAmount { get; set; }
}

[Table("ContributionScheduleFiles")]
public class ContributionScheduleFile
{
    [Key]
    public int Id { get; set; }

    public int ScheduleId { get; set; }

    [ForeignKey(nameof(ScheduleId))]
    public ContributionSchedule? Schedule { get; set; }

    [Required, MaxLength(260)]
    public string FileName { get; set; } = "";

    [Required, MaxLength(100)]
    public string StoredFileName { get; set; } = "";

    [MaxLength(100)]
    public string? ContentType { get; set; }

    [MaxLength(64)]
    public string? Sha256 { get; set; }

    [MaxLength(256)]
    public string? UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}
