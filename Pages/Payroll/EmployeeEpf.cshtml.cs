using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class EmployeeEpfModel(HrmsDbContext context, ICurrentCompanyContext companyContext)
    : PageModel
{
    [BindProperty(SupportsGet = true)]
    public long? BranchId { get; set; }
    public List<BranchSite> Branches { get; set; } = new();
    public List<Employee> Employees { get; set; } = new();
    public List<EmployeeEpfSetting> Settings { get; set; } = new();

    private bool IsHrOrAdmin() => User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN");

    public async Task<IActionResult> OnGetAsync()
    {
        if (!IsHrOrAdmin())
            return Forbid();
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        var company = companyContext.RequireCompanyId();
        Branches = await context
            .BranchSites.AsNoTracking()
            .Where(x => x.CompanyId == company && x.IsActive && x.DeletedAt == null)
            .OrderBy(x => x.SiteName)
            .ToListAsync();
        var q = context
            .Employees.AsNoTracking()
            .Where(x => x.CompanyId == company && x.DeletedAt == null);
        if (BranchId.HasValue)
            q = q.Where(x => x.BranchId == BranchId.Value);
        Employees = await q.OrderBy(x => x.FullName).ToListAsync();
        var ids = Employees.Select(x => x.Id).ToList();
        Settings = await context
            .EmployeeEpfSettings.AsNoTracking()
            .Where(x => ids.Contains(x.EmployeeId))
            .OrderByDescending(x => x.EffectiveFrom)
            .ToListAsync();
    }

    public async Task<IActionResult> OnPostSaveAsync(
        long employeeId,
        bool isExempt,
        bool isMalaysianOrPr,
        bool ageUnder60,
        decimal? employeeRate,
        decimal? employerRate,
        DateTime effectiveFrom,
        DateTime? effectiveTo,
        string? remarks
    )
    {
        if (!IsHrOrAdmin())
            return Forbid();
        var company = companyContext.RequireCompanyId();
        if (
            !await context.Employees.AnyAsync(x =>
                x.Id == employeeId && x.CompanyId == company && x.DeletedAt == null
            )
        )
            return NotFound();
        bool BadRate(decimal? r) => r is < 0 or > 1;
        if (
            BadRate(employeeRate)
            || BadRate(employerRate)
            || (effectiveTo.HasValue && effectiveTo < effectiveFrom)
        )
        {
            TempData["Toast"] =
                "Rates must be between 0 and 1 (e.g. 0.11) and the end date cannot precede the start date.";
            return RedirectToPage(new { BranchId });
        }

        var to = effectiveTo ?? DateTime.MaxValue.Date;
        var overlap = await context.EmployeeEpfSettings.AnyAsync(x =>
            x.EmployeeId == employeeId
            && x.EffectiveFrom <= to
            && (x.EffectiveTo == null || x.EffectiveTo >= effectiveFrom)
        );
        if (overlap)
        {
            TempData["Toast"] =
                "This employee already has an EPF setting covering those dates. End it first.";
            return RedirectToPage(new { BranchId });
        }

        context.EmployeeEpfSettings.Add(
            new EmployeeEpfSetting
            {
                EmployeeId = employeeId,
                IsExempt = isExempt,
                IsMalaysianOrPr = isMalaysianOrPr,
                AgeUnder60 = ageUnder60,
                EmployeeRateOverride = employeeRate,
                EmployerRateOverride = employerRate,
                EffectiveFrom = effectiveFrom.Date,
                EffectiveTo = effectiveTo?.Date,
                Remarks = remarks?.Trim(),
                CreatedBy = User.FindFirstValue(ClaimTypes.Name),
                CreatedAt = DateTime.Now,
            }
        );
        await context.SaveChangesAsync();
        TempData["Toast"] = "EPF setting saved. It applies to payroll runs for the covered months.";
        return RedirectToPage(new { BranchId });
    }

    public async Task<IActionResult> OnPostEndAsync(int id, DateTime endDate)
    {
        if (!IsHrOrAdmin())
            return Forbid();
        var company = companyContext.RequireCompanyId();
        var row = await context.EmployeeEpfSettings.FirstOrDefaultAsync(x =>
            x.Id == id && context.Employees.Any(e => e.Id == x.EmployeeId && e.CompanyId == company)
        );
        if (row != null && endDate.Date >= row.EffectiveFrom)
        {
            row.EffectiveTo = endDate.Date;
            await context.SaveChangesAsync();
        }
        return RedirectToPage(new { BranchId });
    }
}
