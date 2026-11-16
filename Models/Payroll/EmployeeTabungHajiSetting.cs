using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

/// <summary>How a Tabung Haji deduction is worked out.</summary>
public static class TabungHajiMethods
{
    public const string FixedAmount = "FixedAmount";
    public const string PercentageOfBasic = "PercentageOfBasic";

    public static bool IsValid(string? method) => method is FixedAmount or PercentageOfBasic;
}

/// <summary>
/// An employee's Tabung Haji enrolment. An employee is deducted only while a row covers the pay
/// period. Method, amount and percentage are optional overrides: anything left empty falls back to
/// the company defaults in Payroll Setup.
/// </summary>
[Table("EmployeeTabungHajiSettings")]
public class EmployeeTabungHajiSetting
{
    public int Id { get; set; }

    public long EmployeeId { get; set; }

    /// Toggle to enabled for payroll deductions. New enrolments are disabled by default.
    public bool Enabled { get; set; } = false;

    /// <summary>FixedAmount or PercentageOfBasic. Null = company default method.</summary>
    [MaxLength(30)]
    public string? Method { get; set; }

    /// <summary>Monthly amount in RM when the method is FixedAmount. Null = company default.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal? FixedAmount { get; set; }

    /// <summary>Percent of basic salary (5 = 5%) when the method is PercentageOfBasic. Null = company default.</summary>
    [Column(TypeName = "decimal(9,4)")]
    public decimal? Percentage { get; set; }

    [Column(TypeName = "date")]
    public DateTime EffectiveFrom { get; set; }

    [Column(TypeName = "date")]
    public DateTime? EffectiveTo { get; set; }

    [MaxLength(500)]
    public string? Remarks { get; set; }

    [MaxLength(450)]
    public string? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
