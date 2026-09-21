using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HQHRMS.Data;
using HQHRMS.Models.Setup;

namespace HQHRMS.Pages.HrPayroll.Leave;

public class LeavePolicyModel : PageModel
{
    private readonly HrmsDbContext _context;

    public LeavePolicyModel(HrmsDbContext context)
    {
        _context = context;
    }

    [BindProperty]
    public List<LeavePolicyRule> Rules { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task OnGetAsync()
    {
        Rules = await _context.LeavePolicyRules.ToListAsync();

        if (!Rules.Any())
        {
            // Seed default Malaysian HR statutory leave types if empty
            var defaultCompany = await _context.Companies.FirstOrDefaultAsync();
            if (defaultCompany != null)
            {
                var defaults = new List<LeavePolicyRule>
                {
                    new() { CompanyId = defaultCompany.Id, LeaveTypeName = "Annual Leave", AnnualEntitlementDays = 14, MaxCarryForwardDays = 5, AllowHalfDay = true },
                    new() { CompanyId = defaultCompany.Id, LeaveTypeName = "Medical Leave (MC)", AnnualEntitlementDays = 14, RequiresMedicalCertificate = true, McRequiredAfterDays = 1 },
                    new() { CompanyId = defaultCompany.Id, LeaveTypeName = "Hospitalization Leave", AnnualEntitlementDays = 60, RequiresMedicalCertificate = true },
                    new() { CompanyId = defaultCompany.Id, LeaveTypeName = "Maternity Leave", AnnualEntitlementDays = 98, AllowedDuringProbation = true },
                    new() { CompanyId = defaultCompany.Id, LeaveTypeName = "Paternity Leave", AnnualEntitlementDays = 7, AllowedDuringProbation = true }
                };

                _context.LeavePolicyRules.AddRange(defaults);
                await _context.SaveChangesAsync();
                Rules = defaults;
            }
        }
    }

    public async Task<IActionResult> OnPostSaveAllAsync()
    {
        foreach (var ruleInput in Rules)
        {
            var dbRule = await _context.LeavePolicyRules.FindAsync(ruleInput.Id);
            if (dbRule != null)
            {
                dbRule.AnnualEntitlementDays = ruleInput.AnnualEntitlementDays;
                dbRule.MaxCarryForwardDays = ruleInput.MaxCarryForwardDays;
                dbRule.CarryForwardExpiryMonths = ruleInput.CarryForwardExpiryMonths;
                dbRule.AllowHalfDay = ruleInput.AllowHalfDay;
                dbRule.AllowUnpaidIfExhausted = ruleInput.AllowUnpaidIfExhausted;
                dbRule.RequiresMedicalCertificate = ruleInput.RequiresMedicalCertificate;
                dbRule.AllowedDuringProbation = ruleInput.AllowedDuringProbation;
            }
        }

        await _context.SaveChangesAsync();
        StatusMessage = "Leave policy rules updated successfully!";
        return RedirectToPage();
    }
}