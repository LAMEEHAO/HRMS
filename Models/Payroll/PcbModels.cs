using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("PcbTaxReliefs")]
public class PcbTaxRelief
{
    [Key]
    public int Id { get; set; }
    public int TaxYear { get; set; }

    [Required, MaxLength(40)]
    public string Code { get; set; } = "";

    [Required, MaxLength(200)]
    public string Name { get; set; } = "";

    [Required, MaxLength(12)]
    public string Kind { get; set; } = "Optional"; // Compulsory / Optional

    [Column(TypeName = "decimal(18,2)")]
    public decimal AnnualLimit { get; set; }
    public bool IsPerUnit { get; set; }

    [MaxLength(30)]
    public string? GroupCode { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? GroupLimit { get; set; }
    public int? ValidFromYear { get; set; }
    public int? ValidToYear { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    [MaxLength(300)]
    public string? Notes { get; set; }
}

[Table("EmployeePcbProfiles")]
public class EmployeePcbProfile
{
    [Key]
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public int TaxYear { get; set; }

    [MaxLength(15)]
    public string ResidencyStatus { get; set; } = "Resident";
    public int TaxCategory { get; set; } = 1;
    public int ChildrenStandard { get; set; }
    public int ChildrenHigherEducation { get; set; }
    public int DisabledChildren { get; set; }
    public int DisabledChildrenHigherEducation { get; set; }
    public bool IsDisabledIndividual { get; set; }
    public bool IsSpouseDisabled { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal BroughtForwardGross { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal BroughtForwardEpf { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal BroughtForwardMtd { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal BroughtForwardZakat { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal BroughtForwardReliefs { get; set; }
    public DateOnly? Tp1ReceivedOn { get; set; }
    public DateOnly? Tp3ReceivedOn { get; set; }

    [MaxLength(500)]
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(200)]
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [MaxLength(200)]
    public string? UpdatedBy { get; set; }

    /// <summary>C in the specification: children counted for the RM2,000-per-child relief.</summary>
    [NotMapped]
    public int QualifyingChildCount =>
        ChildrenStandard
        + 4 * ChildrenHigherEducation
        + 4 * DisabledChildren
        + 8 * DisabledChildrenHigherEducation;
}

[Table("EmployeePcbReliefClaims")]
public class EmployeePcbReliefClaim
{
    [Key]
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public int TaxYear { get; set; }
    public int TaxMonth { get; set; }

    [MaxLength(10)]
    public string ClaimType { get; set; } = "Relief"; // Relief / Zakat
    public int? ReliefId { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [MaxLength(300)]
    public string? Description { get; set; }

    [MaxLength(100)]
    public string? DocumentReference { get; set; }
    public bool DeductedFromPayslip { get; set; }

    [MaxLength(10)]
    public string Status { get; set; } = "Pending";
    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(200)]
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }

    [MaxLength(300)]
    public string? RejectionReason { get; set; }
}

[Table("EmployeePcbHistory")]
public class EmployeePcbHistory
{
    [Key]
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public int TaxYear { get; set; }
    public int TaxMonth { get; set; }
    public int? PayrollRunId { get; set; }

    [MaxLength(15)]
    public string ResidencyStatus { get; set; } = "Resident";
    public int TaxCategory { get; set; }
    public bool UsedDefaultProfile { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal GrossNormal { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal EpfNormal { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal GrossAdditional { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal EpfAdditional { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal ReliefsCurrentMonth { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal ZakatCurrentMonth { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal AccGross { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal AccEpf { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal AccReliefs { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal AccMtd { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal AccZakat { get; set; }
    public int RemainingMonths { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal CompulsoryReliefs { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal ChargeableIncome { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal BandLower { get; set; }

    [Column(TypeName = "decimal(9,4)")]
    public decimal Rate { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal BaseTax { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal AnnualTax { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal NormalMtd { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal NetNormalMtd { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal AdditionalMtd { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal MtdPaid { get; set; }

    [MaxLength(20)]
    public string SpecVersion { get; set; } = "2026";

    [MaxLength(300)]
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[Table("PcbTaxYears")]
public class PcbTaxYear
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int TaxYear { get; set; }
    public bool IsVerified { get; set; }

    [MaxLength(200)]
    public string? VerifiedBy { get; set; }
    public DateTime? VerifiedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(200)]
    public string? CreatedBy { get; set; }
}
