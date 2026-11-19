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

/// <summary>
/// Employee EPF settings. A list of the current company's employees (filter by branch and department,
/// search by name or number); selecting an employee shows their EPF settings and history. Users with
/// the Edit right can add, change and end settings; everyone else sees them read-only.
/// </summary>
[Authorize]
public class EmployeeEpfModel(
    HrmsDbContext context,
    ICurrentCompanyContext companyContext,
    INavigationPermissionService? navigation = null,
    IHrmsAuditWriter? audit = null
) : PageModel
{
    public const int PageSize = 20;

    // ------------------------------------------------------------ access
    /// <summary>May see employees' EPF settings. Without it the page opens but shows nothing.</summary>
    public bool CanView { get; private set; }

    /// <summary>May add, change and end EPF settings.</summary>
    public bool CanEdit { get; private set; }

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext handlerContext,
        PageHandlerExecutionDelegate next
    )
    {
        if (navigation?.IsDatabaseDriven != true)
        {
            CanView = CanEdit = User.Identity?.IsAuthenticated == true
                && (User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN"));
        }
        else
        {
            // The Employee EPF module, or failing that Payroll Setup (EPF settings are payroll setup).
            var ct = HttpContext.RequestAborted;
            var access =
                await navigation.GetModuleAccessAsync(User, "employee-epf", ct)
                ?? await navigation.GetModuleAccessAsync(User, "payroll-setup", ct);
            CanView = access != null;
            CanEdit = access != null && (access.IsSystemAccount || access.CanEdit);
        }

        await next();
    }

    // ------------------------------------------------------------ filters (kept in the URL)
    [BindProperty(SupportsGet = true)]
    public long? BranchId { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? DepartmentId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty(SupportsGet = true, Name = "employee")]
    public long? SelectedEmployeeId { get; set; }

    // ------------------------------------------------------------ view data
    public List<BranchSite> Branches { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<EmployeeRow> Rows { get; private set; } = new();
    public int Total { get; private set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));

    public EmployeeRow? Selected { get; private set; }
    public List<EmployeeEpfSetting> History { get; private set; } = new();
    public EmployeeEpfSetting? Current { get; private set; }

    public sealed class EmployeeRow
    {
        public long Id { get; init; }
        public string Name { get; init; } = "";
        public string? EmployeeNo { get; init; }
        public string Branch { get; init; } = "";
        public string Department { get; init; } = "";
        public EmployeeEpfSetting? Current { get; init; }
    }

    /// <summary>One-line description of an EPF setting, for the list and the detail panel.</summary>
    public static string Describe(EmployeeEpfSetting? s)
    {
        if (s == null)
            return Loc.T("Standard (company rates)");
        if (s.IsExempt)
            return Loc.T("Exempt from EPF");
        var text =
            (s.IsMalaysianOrPr ? Loc.T("Malaysian/PR") : Loc.T("Foreign"))
            + (s.Age60Above ? Loc.T(", 60 or above") : Loc.T(", under 60"));
        if (s.EmployeeRateOverride != null || s.EmployerRateOverride != null)
            text += Loc.T(" · EE {0} / ER {1}", Rate(s.EmployeeRateOverride), Rate(s.EmployerRateOverride));
        return text;
    }

    public static string Rate(decimal? rate) =>
        rate == null ? Loc.T("default") : (rate.Value * 100m).ToString("0.##") + "%";

    // ------------------------------------------------------------ GET
    public async Task<IActionResult> OnGetAsync()
    {
        if (CanView)
            await LoadAsync();
        return Page();
    }

    private IQueryable<Employee> CompanyEmployees(long company) =>
        context.Employees.AsNoTracking().Where(x => x.CompanyId == company && x.DeletedAt == null);

    private async Task LoadAsync()
    {
        var company = companyContext.RequireCompanyId();
        Branches = await context
            .BranchSites.AsNoTracking()
            .Where(x => x.CompanyId == company && x.IsActive && x.DeletedAt == null)
            .OrderBy(x => x.SiteName)
            .ToListAsync();
        Departments = await context
            .Departments.AsNoTracking()
            .Where(x => x.CompanyId == company && x.IsActive)
            .OrderBy(x => x.DepartmentName)
            .ToListAsync();

        var query = CompanyEmployees(company);
        if (BranchId.HasValue)
            query = query.Where(x => x.BranchId == BranchId.Value);
        if (DepartmentId.HasValue)
            query = query.Where(x => x.DepartmentId == DepartmentId.Value);
        var term = Search?.Trim();
        if (!string.IsNullOrEmpty(term))
            query = query.Where(x => x.FullName!.Contains(term) || x.EmployeeNo!.Contains(term));

        Total = await query.CountAsync();
        PageNumber = Math.Clamp(PageNumber, 1, Pages);
        var employees = await query
            .OrderBy(x => x.FullName)
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync();

        var today = DateTime.Today;
        var ids = employees.Select(x => x.Id).ToList();
        if (SelectedEmployeeId.HasValue && !ids.Contains(SelectedEmployeeId.Value))
            ids.Add(SelectedEmployeeId.Value);
        var settings = await context
            .EmployeeEpfSettings.AsNoTracking()
            .Where(x => ids.Contains(x.EmployeeId))
            .OrderByDescending(x => x.EffectiveFrom)
            .ToListAsync();
        EmployeeEpfSetting? CurrentFor(long id) =>
            settings.FirstOrDefault(s =>
                s.EmployeeId == id
                && s.EffectiveFrom <= today
                && (s.EffectiveTo == null || s.EffectiveTo >= today)
            );

        var branchNames = Branches.ToDictionary(x => x.Id, x => x.SiteName);
        var departmentNames = Departments.ToDictionary(x => x.Id, x => x.DepartmentName);
        EmployeeRow ToRow(Employee e) =>
            new()
            {
                Id = e.Id,
                Name = e.FullName ?? "",
                EmployeeNo = e.EmployeeNo,
                Branch = branchNames.GetValueOrDefault(e.BranchId) ?? "",
                Department = departmentNames.GetValueOrDefault(e.DepartmentId) ?? "",
                Current = CurrentFor(e.Id),
            };
        Rows = employees.Select(ToRow).ToList();

        if (SelectedEmployeeId.HasValue)
        {
            var chosen = await CompanyEmployees(company)
                .FirstOrDefaultAsync(x => x.Id == SelectedEmployeeId.Value);
            if (chosen != null)
            {
                Selected = ToRow(chosen);
                History = settings.Where(s => s.EmployeeId == chosen.Id).ToList();
                Current = Selected.Current;
            }
        }
    }

    // ------------------------------------------------------------ POST (all need the Edit right)
    private IActionResult Back(long? employeeId) =>
        RedirectToPage(
            new
            {
                BranchId,
                DepartmentId,
                Search,
                PageNumber,
                employee = employeeId,
            }
        );

    private async Task<string?> ValidateAsync(
        long employeeId,
        int? ownId,
        decimal? employeeRate,
        decimal? employerRate,
        DateTime effectiveFrom,
        DateTime? effectiveTo
    )
    {
        if (employeeRate is < 0 or > 1 || employerRate is < 0 or > 1)
            return Loc.T("Rates must be between 0 and 1 (for example 0.11 for 11%).");
        if (effectiveTo.HasValue && effectiveTo < effectiveFrom)
            return Loc.T("The end date cannot be before the start date.");

        var to = effectiveTo ?? DateTime.MaxValue.Date;
        var overlap = await context.EmployeeEpfSettings.AnyAsync(x =>
            x.EmployeeId == employeeId
            && x.Id != (ownId ?? 0)
            && x.EffectiveFrom <= to
            && (x.EffectiveTo == null || x.EffectiveTo >= effectiveFrom)
        );
        return overlap
            ? Loc.T("This employee already has an EPF setting covering those dates. End or change that one first.")
            : null;
    }

    private void Record(
        AuditAction action,
        EmployeeEpfSetting setting,
        EmployeeEpfSetting? before,
        string description
    )
    {
        if (audit == null)
            return;
        var changes = new List<AuditChange>();
        void Add(string field, object? oldValue, object? newValue)
        {
            if (before != null && Equals(oldValue, newValue))
                return;
            changes.Add(
                new AuditChange
                {
                    Field = field,
                    OldValue = oldValue,
                    NewValue = newValue,
                }
            );
        }
        Add("EmployeeId", before?.EmployeeId, setting.EmployeeId);
        Add("Exempt", before?.IsExempt, setting.IsExempt);
        Add("Malaysian or PR", before?.IsMalaysianOrPr, setting.IsMalaysianOrPr);
        Add("Above 60", before?.Age60Above, setting.Age60Above);
        Add("Employee rate", before?.EmployeeRateOverride, setting.EmployeeRateOverride);
        Add("Employer rate", before?.EmployerRateOverride, setting.EmployerRateOverride);
        Add(
            "Effective from",
            before?.EffectiveFrom.ToString("yyyy-MM-dd"),
            setting.EffectiveFrom.ToString("yyyy-MM-dd")
        );
        Add(
            "Effective to",
            before?.EffectiveTo?.ToString("yyyy-MM-dd"),
            setting.EffectiveTo?.ToString("yyyy-MM-dd")
        );
        if (changes.Count > 0)
            audit.RecordChanges(
                "EmployeeEpfSetting",
                action,
                setting.Id,
                description,
                "Employee EPF",
                changes
            );
    }

    public async Task<IActionResult> OnPostSaveAsync(
        long employeeId,
        bool isExempt,
        bool isMalaysianOrPr,
        bool Age60Above,
        decimal? employeeRate,
        decimal? employerRate,
        DateTime effectiveFrom,
        DateTime? effectiveTo,
        string? remarks
    )
    {
        if (!CanEdit)
            return Forbid();
        var company = companyContext.RequireCompanyId();
        if (!await CompanyEmployees(company).AnyAsync(x => x.Id == employeeId))
            return NotFound();

        var error = await ValidateAsync(
            employeeId,
            null,
            employeeRate,
            employerRate,
            effectiveFrom,
            effectiveTo
        );
        if (error != null)
        {
            TempData["Toast"] = error;
            return Back(employeeId);
        }

        var setting = new EmployeeEpfSetting
        {
            EmployeeId = employeeId,
            IsExempt = isExempt,
            IsMalaysianOrPr = isMalaysianOrPr,
            Age60Above = Age60Above,
            EmployeeRateOverride = employeeRate,
            EmployerRateOverride = employerRate,
            EffectiveFrom = effectiveFrom.Date,
            EffectiveTo = effectiveTo?.Date,
            Remarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim(),
            CreatedBy = User.FindFirstValue(ClaimTypes.Name),
            CreatedAt = DateTime.Now,
        };
        context.EmployeeEpfSettings.Add(setting);
        await context.SaveChangesAsync();
        Record(AuditAction.Create, setting, null, "Added an employee EPF setting");
        await context.SaveChangesAsync();
        TempData["Toast"] = Loc.T("EPF setting added. It applies to payroll runs for the covered months.");
        return Back(employeeId);
    }

    public async Task<IActionResult> OnPostUpdateAsync(
        int id,
        bool isExempt,
        bool isMalaysianOrPr,
        bool Age60Above,
        decimal? employeeRate,
        decimal? employerRate,
        DateTime effectiveFrom,
        DateTime? effectiveTo,
        string? remarks
    )
    {
        if (!CanEdit)
            return Forbid();
        var company = companyContext.RequireCompanyId();
        var row = await context.EmployeeEpfSettings.FirstOrDefaultAsync(x =>
            x.Id == id
            && context.Employees.Any(e =>
                e.Id == x.EmployeeId && e.CompanyId == company && e.DeletedAt == null
            )
        );
        if (row == null)
            return NotFound();

        var error = await ValidateAsync(
            row.EmployeeId,
            row.Id,
            employeeRate,
            employerRate,
            effectiveFrom,
            effectiveTo
        );
        if (error != null)
        {
            TempData["Toast"] = error;
            return Back(row.EmployeeId);
        }

        var before = new EmployeeEpfSetting
        {
            Id = row.Id,
            EmployeeId = row.EmployeeId,
            IsExempt = row.IsExempt,
            IsMalaysianOrPr = row.IsMalaysianOrPr,
            Age60Above = row.Age60Above,
            EmployeeRateOverride = row.EmployeeRateOverride,
            EmployerRateOverride = row.EmployerRateOverride,
            EffectiveFrom = row.EffectiveFrom,
            EffectiveTo = row.EffectiveTo,
        };
        row.IsExempt = isExempt;
        row.IsMalaysianOrPr = isMalaysianOrPr;
        row.Age60Above = Age60Above;
        row.EmployeeRateOverride = employeeRate;
        row.EmployerRateOverride = employerRate;
        row.EffectiveFrom = effectiveFrom.Date;
        row.EffectiveTo = effectiveTo?.Date;
        row.Remarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim();
        Record(AuditAction.Update, row, before, "Updated an employee EPF setting");
        await context.SaveChangesAsync();
        TempData["Toast"] =
            Loc.T("EPF setting updated. Payroll runs already calculated keep their figures until they are refreshed.");
        return Back(row.EmployeeId);
    }

    public async Task<IActionResult> OnPostEndAsync(int id, DateTime endDate)
    {
        if (!CanEdit)
            return Forbid();
        var company = companyContext.RequireCompanyId();
        var row = await context.EmployeeEpfSettings.FirstOrDefaultAsync(x =>
            x.Id == id && context.Employees.Any(e => e.Id == x.EmployeeId && e.CompanyId == company)
        );
        if (row == null)
            return NotFound();
        if (endDate.Date < row.EffectiveFrom)
        {
            TempData["Toast"] = Loc.T("The end date cannot be before the start date.");
            return Back(row.EmployeeId);
        }

        var before = new EmployeeEpfSetting
        {
            Id = row.Id,
            EmployeeId = row.EmployeeId,
            IsExempt = row.IsExempt,
            IsMalaysianOrPr = row.IsMalaysianOrPr,
            Age60Above = row.Age60Above,
            EmployeeRateOverride = row.EmployeeRateOverride,
            EmployerRateOverride = row.EmployerRateOverride,
            EffectiveFrom = row.EffectiveFrom,
            EffectiveTo = row.EffectiveTo,
        };
        row.EffectiveTo = endDate.Date;
        Record(AuditAction.Update, row, before, "Ended an employee EPF setting");
        await context.SaveChangesAsync();
        TempData["Toast"] = Loc.T("EPF setting ended.");
        return Back(row.EmployeeId);
    }
}
