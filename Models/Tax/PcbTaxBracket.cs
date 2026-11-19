using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

public class PcbTaxBracket
{
    public int Id { get; set; }

    public int PayrollSetupId { get; set; }

    [ForeignKey(nameof(PayrollSetupId))]
    public PayrollSetup PayrollSetup { get; set; } = null!;

    /// <summary>Year of assessment this table applies to (LHDN publishes one each year).</summary>
    public int TaxYear { get; set; } = 2026;

    [Required]
    public int BracketOrder { get; set; }

    /// <summary>M in the LHDN specification: chargeable income above this figure falls in the band.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal LowerLimit { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal UpperLimit { get; set; }

    /// <summary>R in the specification, as a fraction (0.01 = 1%).</summary>
    [Column(TypeName = "decimal(18,6)")]
    public decimal TaxRate { get; set; }

    /// <summary>B for categories 1 and 3: tax on M after the RM400 individual rebate where it applies.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal BaseTaxCategory1And3 { get; set; }

    /// <summary>B for category 2 (spouse not working), which includes the spouse rebate.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal BaseTaxCategory2 { get; set; }

    public bool IsActive { get; set; } = true;
}
