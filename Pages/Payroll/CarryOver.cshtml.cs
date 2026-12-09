using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class CarryOverModel(
    HrmsDbContext context,
    ICurrentCompanyContext companyContext,
    INavigationPermissionService? navigation = null
) : PageModel
{
    // HR_MANAGER / SUPER_ADMIN, or anyone given Edit on this module in Access Right Setup.
    private bool _canManage;
    private bool _canView;

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext handlerContext,
        PageHandlerExecutionDelegate next
    )
    {
        var ct = HttpContext.RequestAborted;
        if (navigation?.IsDatabaseDriven == true)
        {
            var access = await navigation.GetModuleAccessAsync(User, "payroll-carry-over", ct)
                ?? await navigation.GetModuleAccessAsync(User, "payroll-run", ct);
            _canView = access != null && (access.IsSystemAccount || access.CanViewSensitive || access.CanEdit);
            _canManage = access?.IsSystemAccount == true || access?.CanEdit == true;
        }
        else
            _canView = _canManage = await PayrollPageAccess.HasAsync(navigation, User, "payroll-carry-over", _ => true,
                ct, "HR_MANAGER", "SUPER_ADMIN");
        await next();
    }

    public List<PayrollCarryOverItem> Items { get; set; } = new();
    public Dictionary<long, string> Names { get; set; } = new();
    public List<(long Id, string Name)> Employees { get; set; } = new();

    private bool IsHrOrAdmin() => _canManage;

    private IQueryable<long> CompanyEmployees() =>
        context
            .Employees.Where(x =>
                x.CompanyId == companyContext.RequireCompanyId() && x.DeletedAt == null
            )
            .Select(x => x.Id);

    public async Task<IActionResult> OnGetAsync()
    {
        if (!_canView) return Forbid();
        var employees = CompanyEmployees();
        Items = await context
            .PayrollCarryOverItems.AsNoTracking()
            .Where(x => employees.Contains(x.EmployeeId))
            .OrderBy(x => x.Status == "Pending" ? 0 : 1)
            .ThenByDescending(x => x.Id)
            .ToListAsync();
        var ids = Items.Select(x => x.EmployeeId).Distinct().ToList();
        Names = await context
            .Employees.Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.FullName);
        Employees = (
            await context
                .Employees.AsNoTracking()
                .Where(x => employees.Contains(x.Id))
                .OrderBy(x => x.FullName)
                .Select(x => new { x.Id, x.FullName })
                .ToListAsync()
        )
            .Select(x => (x.Id, x.FullName))
            .ToList();
        return Page();
    }

    public async Task<IActionResult> OnPostAddAsync(
        long employeeId,
        string section,
        string description,
        decimal amount
    )
    {
        if (!IsHrOrAdmin())
            return Forbid();
        section = PayrollReview.NormalizeSection(section);
        if (
            amount == 0
            || !PayrollReview.Sections.Any(s => s.Code == section)
            || string.IsNullOrWhiteSpace(description)
            || !await CompanyEmployees().ContainsAsync(employeeId)
        )
        {
            TempData["Toast"] =
                Loc.T("Employee, section, description and a non-zero amount are required.");
            return RedirectToPage();
        }
        // Added now, it belongs to the NEXT payroll run: stamping the latest run keeps an open run
        // from picking it up on Refresh.
        var latestRun = await context
            .PayrollRuns.Where(x => x.CompanyId == companyContext.RequireCompanyId()).OrderByDescending(x => x.PayrollRunID)
            .Select(x => (int?)x.PayrollRunID)
            .FirstOrDefaultAsync();
        context.PayrollCarryOverItems.Add(
            new PayrollCarryOverItem
            {
                EmployeeId = employeeId,
                SourceRunId = latestRun,
                Section = section,
                Description = description.Trim(),
                Amount = decimal.Round(amount, 2),
                CreatedBy = User.FindFirstValue(ClaimTypes.Name) ?? "System",
                CreatedAt = DateTime.Now,
            }
        );
        await context.SaveChangesAsync();
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCancelAsync(int id)
    {
        if (!IsHrOrAdmin())
            return Forbid();
        var employees = CompanyEmployees();
        var row = await context.PayrollCarryOverItems.FirstOrDefaultAsync(x =>
            x.Id == id && x.Status == "Pending" && employees.Contains(x.EmployeeId)
        );
        if (row != null)
        {
            row.Status = "Cancelled";
            await context.SaveChangesAsync();
        }
        return RedirectToPage();
    }
}
