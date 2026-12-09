using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models.EmployeeDetails;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class AllowanceDeductionModel : PageModel
{
    private readonly HrmsDbContext _context;

    public AllowanceDeductionModel(HrmsDbContext context)
    {
        _context = context;
    }

    public List<EmployeeAllowance> Allowances { get; set; } = new();

    public List<EmployeeDeduction> Deductions { get; set; } = new();

    public decimal TotalAllowances { get; set; }

    public decimal TotalDeductions { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var employeeIdClaim = User.FindFirst("employee_id")?.Value;

        if (!long.TryParse(employeeIdClaim, out var employeeId) || employeeId <= 0)
        {
            TempData["Toast"] = Loc.T("EmployeeID claim not found.");
            return Page();
        }

        var today = DateTime.Today;

        Allowances = await _context
            .EmployeeAllowance.Where(x =>
                x.EmployeeID == employeeId
                && x.IsActive
                && x.EffectiveFrom <= today
                && (x.EffectiveTo == null || x.EffectiveTo >= today)
            )
            .OrderBy(x => x.AllowanceName)
            .ToListAsync();

        Deductions = await _context
            .EmployeeDeduction.Where(x =>
                x.EmployeeID == employeeId
                && x.IsActive
                && x.EffectiveFrom <= today
                && (x.EffectiveTo == null || x.EffectiveTo >= today)
            )
            .OrderBy(x => x.DeductionName)
            .ToListAsync();

        TotalAllowances = Allowances.Where(x => x.Frequency == "Monthly").Sum(x => x.Amount);

        TotalDeductions = Deductions.Where(x => x.Frequency == "Monthly").Sum(x => x.Amount);

        return Page();
    }
}
