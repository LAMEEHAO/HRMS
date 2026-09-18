using System.ComponentModel.DataAnnotations;

namespace HQHRMS.Models;

public class PayrollSettings
{
    public int Id { get; set; }
    [MaxLength(30)] public string PayrollFrequency { get; set; } = "Monthly";
    public int PayDay { get; set; } = 28;
    public int PayrollCutoffDay { get; set; } = 20;
    [MaxLength(10)] public string Currency { get; set; } = "MYR";
    public bool EpfEnabled { get; set; } = true;
    public bool SocsoEnabled { get; set; } = true;
    public bool EisEnabled { get; set; } = true;
    public bool PcbEnabled { get; set; } = true;
    [MaxLength(200)] public string BankName { get; set; } = string.Empty;
    [MaxLength(200)] public string BankAccountName { get; set; } = string.Empty;
    [MaxLength(100)] public string BankAccountNumber { get; set; } = string.Empty;
    [MaxLength(100)] public string BankFileFormat { get; set; } = string.Empty;
    [MaxLength(200)] public string CompanyName { get; set; } = string.Empty;
    [MaxLength(100)] public string CompanyRegistrationNumber { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    [MaxLength(450)] public string? UpdatedBy { get; set; }
}
