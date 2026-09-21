using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models.Setup;

[Table("LeavePolicyRules")]
public class LeavePolicyRule
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid CompanyId { get; set; }

    [Required, MaxLength(100)]
    public string LeaveTypeName { get; set; } = string.Empty; // e.g. Annual, Medical, Maternity

    [Column(TypeName = "decimal(5,1)")]
    public decimal AnnualEntitlementDays { get; set; }

    [Column(TypeName = "decimal(5,1)")]
    public decimal MaxCarryForwardDays { get; set; }

    public int CarryForwardExpiryMonths { get; set; } = 3;

    public bool AllowHalfDay { get; set; } = true;

    public bool AllowUnpaidIfExhausted { get; set; } = false;

    public bool RequiresMedicalCertificate { get; set; } = false;

    public int McRequiredAfterDays { get; set; } = 1;

    public bool AllowedDuringProbation { get; set; } = false;

    public virtual Company Company { get; set; } = null!;
}