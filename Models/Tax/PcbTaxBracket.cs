using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

public class PcbTaxBracket
{
    public int Id { get; set; }

    public int PayrollSetupId { get; set; }

    [ForeignKey(nameof(PayrollSetupId))]
    public PayrollSetup PayrollSetup { get; set; } = null!;

    [Required]
    public int BracketOrder { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal LowerLimit { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal UpperLimit { get; set; }

    [Column(TypeName = "decimal(18,6)")]
    public decimal TaxRate { get; set; }

    public bool IsActive { get; set; } = true;
}