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
/// Employee Tabung Haji enrolment. Employees listed here with an enrolment covering a pay period
/// have Tabung Haji deducted in that period's payroll (see PayrollCalculationService). Users with
/// the Edit right can enrol and end enrolments; everyone else sees them read-only.
/// </summary>
[Authorize]
public class EmployeeTabungHajiModel(
    HrmsDbContext context,
    ICurrentCompanyContext companyContext,
    INavigationPermissionService? navigation = null,
    IHrmsAuditWriter? audit = null
) : PageModel
{
    public const int PageSize = 20;

    // ------------------------------------------------------------ access
    public bool CanView { get; private set; }

    public bool CanEdit { get; private set; }

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext handlerContext,
        PageHandlerExecutionDelegate next
    )
    {
        if (navigation?.IsDatabaseDriven != true)
        {
            CanView = CanEdit =
                User.Identity?.IsAuthenticated == true
                && (User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN"));
        }
        else
        {
            // An Employee Tabung Haji module if one has been set up, otherwise Payroll Setup
            // (Tabung Haji is configured there too).
            var ct = HttpContext.RequestAborted;
            var access =
                await navigation.GetModuleAccessAsync(User, "employee-tabung-haji", ct)
                ?? await navigation.GetModuleAccessAsync(User, "payroll-setup", ct);
            CanView = access != null;
            CanEdit = access != null && (access.IsSystemAccount || access.CanEdit);
        }

        await next();
    }

    // ------------------------------------------------------------ filters (kept in the URL)
    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty(SupportsGet = true, Name = "employee")]
    public long? SelectedEmployeeId { get; set; }

    // ------------------------------------------------------------ view data
    public bool TabungHajiEnabled { get; private set; }
    public PayrollSetup? Setup { get; private set; }
    public List<EmployeeRow> Rows { get; private set; } = new();
    public int Total { get; private set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
    public EmployeeRow? Selected { get; private set; }
    public List<EmployeeTabungHajiSetting> History { get; private set; } = new();
    public EmployeeTabungHajiSetting? Current { get; private set; }

    public sealed class EmployeeRow
    {
        public long Id { get; init; }
        public string Name { get; init; } = "";
        public string? EmployeeNo { get; init; }
        public EmployeeTabungHajiSetting? Current { get; init; }
    }

    private static bool CoversToday(EmployeeTabungHajiSetting s)
    {
        var today = DateTime.Today;
        return s.EffectiveFrom <= today && (s.EffectiveTo == null || s.EffectiveTo >= today);
    }

    /// <summary>One-line description of an enrolment, falling back to the company defaults.</summary>
    public string Describe(EmployeeTabungHajiSetting? s)
    {
        if (s == null)
            return Loc.T("Not enrolled");

        var method = TabungHajiMethods.IsValid(s.Method)
            ? s.Method!
            : (Setup?.TabungHajiMethod ?? TabungHajiMethods.FixedAmount);

        if (method == TabungHajiMethods.PercentageOfBasic)
        {
            var pct = s.Percentage ?? Setup?.TabungHajiPercentage ?? 0m;
            return Loc.T("{0}% of basic salary", pct.ToString("0.####"))
                + (s.Percentage == null ? Loc.T(" (company default)") : "");
        }

        var amount = s.FixedAmount ?? Setup?.TabungHajiFixedAmount ?? 0m;
        return Loc.T("RM {0} per month", amount.ToString("N2")) + (s.FixedAmount == null ? Loc.T(" (company default)") : "");
    }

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

        Setup = await PayrollSettings.LoadAsync(context, company);
        TabungHajiEnabled = Setup?.TabungHajiEnabled == true;

        var query = CompanyEmployees(company);
        var term = Search?.Trim();
        if (!string.IsNullOrEmpty(term))
            query = query.Where(x => x.FullName!.Contains(term) || x.EmployeeNo!.Contains(term));

        Total = await query.CountAsync();
        PageNumber = Math.Clamp(PageNumber, 1, Pages);

        var employees = await query
            .OrderBy(x => x.FullName)
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .Select(x => new
            {
                x.Id,
                x.FullName,
                x.EmployeeNo,
            })
            .ToListAsync();

        var ids = employees.Select(x => x.Id).ToList();
        var settings = await context
            .EmployeeTabungHajiSettings.AsNoTracking()
            .Where(x => ids.Contains(x.EmployeeId))
            .ToListAsync();

        Rows = employees
            .Select(e => new EmployeeRow
            {
                Id = e.Id,
                Name = e.FullName ?? "",
                EmployeeNo = e.EmployeeNo,
                Current = settings
                    .Where(s => s.EmployeeId == e.Id && CoversToday(s))
                    .OrderByDescending(s => s.EffectiveFrom)
                    .FirstOrDefault(),
            })
            .ToList();

        if (SelectedEmployeeId.HasValue)
        {
            var e = await CompanyEmployees(company)
                .Where(x => x.Id == SelectedEmployeeId.Value)
                .Select(x => new
                {
                    x.Id,
                    x.FullName,
                    x.EmployeeNo,
                })
                .FirstOrDefaultAsync();
            if (e != null)
            {
                History = await context
                    .EmployeeTabungHajiSettings.AsNoTracking()
                    .Where(x => x.EmployeeId == e.Id)
                    .OrderByDescending(x => x.EffectiveFrom)
                    .ToListAsync();
                Current = History.FirstOrDefault(CoversToday);
                Selected = new EmployeeRow
                {
                    Id = e.Id,
                    Name = e.FullName ?? "",
                    EmployeeNo = e.EmployeeNo,
                    Current = Current,
                };
            }
        }
    }

    private IActionResult Back(long employeeId) =>
        RedirectToPage(
            new
            {
                employee = employeeId,
                Search,
                PageNumber,
            }
        );

    private void Record(
        AuditAction action,
        EmployeeTabungHajiSetting setting,
        EmployeeTabungHajiSetting? before,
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
        Add("Method", before?.Method, setting.Method);
        Add("Fixed amount", before?.FixedAmount, setting.FixedAmount);
        Add("Percentage", before?.Percentage, setting.Percentage);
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
                "EmployeeTabungHajiSetting",
                action,
                setting.Id,
                description,
                "Employee Tabung Haji",
                changes
            );
        Add("Enabled", before?.Enabled, setting.Enabled);
        Add("Remarks", before?.Remarks, setting.Remarks);
    }

    public async Task<IActionResult> OnPostToggleEnabledAsync(long employeeId, bool enabled)
    {
        if (!CanEdit)
            return Forbid();

        var company = companyContext.RequireCompanyId();

        // Confirm that the employee belongs to the current company.
        var employee = await CompanyEmployees(company)
            .Where(x => x.Id == employeeId)
            .Select(x => new { x.Id, x.FullName })
            .FirstOrDefaultAsync();

        if (employee == null)
            return NotFound();

        var today = DateTime.Today;

        // Find the employee's current enrolment, including one that is currently disabled.
        var current = await context
            .EmployeeTabungHajiSettings.Where(x =>
                x.EmployeeId == employeeId
                && x.EffectiveFrom <= today
                && (x.EffectiveTo == null || x.EffectiveTo >= today)
            )
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync();

        if (current != null)
        {
            if (current.Enabled == enabled)
            {
                TempData["Toast"] = enabled
                    ? Loc.T("{0} already has Tabung Haji enabled.", employee.FullName)
                    : Loc.T("{0} already has Tabung Haji disabled.", employee.FullName);

                return RedirectToPage(new { Search, PageNumber });
            }

            var before = new EmployeeTabungHajiSetting
            {
                Id = current.Id,
                EmployeeId = current.EmployeeId,
                Enabled = current.Enabled,
                Method = current.Method,
                FixedAmount = current.FixedAmount,
                Percentage = current.Percentage,
                EffectiveFrom = current.EffectiveFrom,
                EffectiveTo = current.EffectiveTo,
                Remarks = current.Remarks,
            };

            current.Enabled = enabled;

            Record(
                AuditAction.Update,
                current,
                before,
                enabled
                    ? "Enabled Tabung Haji deduction for an employee"
                    : "Disabled Tabung Haji deduction for an employee"
            );

            await context.SaveChangesAsync();
        }
        else if (enabled)
        {
            // No current enrolment exists. Create one using company defaults.
            // New enrolments are enabled only when the user explicitly switches them on.
            var setting = new EmployeeTabungHajiSetting
            {
                EmployeeId = employeeId,
                Enabled = true,
                Method = null,
                FixedAmount = null,
                Percentage = null,
                EffectiveFrom = today,
                EffectiveTo = null,
                CreatedBy = User.FindFirstValue(ClaimTypes.Name),
                CreatedAt = DateTime.Now,
                Remarks = "Enabled using employee list toggle.",
            };

            context.EmployeeTabungHajiSettings.Add(setting);
            await context.SaveChangesAsync();

            Record(
                AuditAction.Create,
                setting,
                null,
                "Enabled Tabung Haji deduction for an employee"
            );

            await context.SaveChangesAsync();
        }

        TempData["Toast"] = enabled
            ? Loc.T("Tabung Haji enabled for {0}.", employee.FullName)
            : Loc.T("Tabung Haji disabled for {0}.", employee.FullName);

        return RedirectToPage(new { Search, PageNumber });
    }

    // ------------------------------------------------------------ POST
    public async Task<IActionResult> OnPostSaveAsync(
        long employeeId,
        string? method,
        decimal? fixedAmount,
        decimal? percentage,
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

        method = string.IsNullOrWhiteSpace(method) ? null : method.Trim();

        string? error = null;
        if (effectiveFrom == default)
            error = Loc.T("Enter the date the deduction starts.");
        else if (effectiveTo.HasValue && effectiveTo.Value.Date < effectiveFrom.Date)
            error = Loc.T("The end date cannot be before the start date.");
        else if (method != null && !TabungHajiMethods.IsValid(method))
            error = Loc.T("Select a valid calculation method.");
        else if (fixedAmount is < 0)
            error = Loc.T("The fixed amount cannot be negative.");
        else if (percentage is < 0 or > 100)
            error = Loc.T("The percentage must be between 0 and 100.");

        if (error == null)
        {
            var from = effectiveFrom.Date;
            var to = effectiveTo?.Date ?? DateTime.MaxValue.Date;
            var overlap = await context.EmployeeTabungHajiSettings.AnyAsync(x =>
                x.EmployeeId == employeeId
                && x.EffectiveFrom <= to
                && (x.EffectiveTo == null || x.EffectiveTo >= from)
            );
            if (overlap)
                error = Loc.T("That period overlaps an existing enrolment. End the existing one first.");
        }

        if (error != null)
        {
            TempData["Toast"] = error;
            return Back(employeeId);
        }

        var setting = new EmployeeTabungHajiSetting
        {
            EmployeeId = employeeId,
            Enabled = true,
            Method = method,
            FixedAmount = fixedAmount.HasValue ? decimal.Round(fixedAmount.Value, 2) : null,
            Percentage = percentage.HasValue ? decimal.Round(percentage.Value, 4) : null,
            EffectiveFrom = effectiveFrom.Date,
            EffectiveTo = effectiveTo?.Date,
            Remarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim(),
            CreatedBy = User.FindFirstValue(ClaimTypes.Name),
            CreatedAt = DateTime.Now,
        };
        context.EmployeeTabungHajiSettings.Add(setting);
        await context.SaveChangesAsync();
        Record(AuditAction.Create, setting, null, "Enrolled an employee in Tabung Haji");
        await context.SaveChangesAsync();

        TempData["Toast"] =
            Loc.T("Employee enrolled. The deduction applies to payroll runs for the covered months.");
        return Back(employeeId);
    }

    public async Task<IActionResult> OnPostEndAsync(int id, DateTime endDate)
    {
        if (!CanEdit)
            return Forbid();

        var company = companyContext.RequireCompanyId();
        var row = await context.EmployeeTabungHajiSettings.FirstOrDefaultAsync(x =>
            x.Id == id
            && context.Employees.Any(e =>
                e.Id == x.EmployeeId && e.CompanyId == company && e.DeletedAt == null
            )
        );
        if (row == null)
            return NotFound();

        if (endDate == default || endDate.Date < row.EffectiveFrom)
        {
            TempData["Toast"] = Loc.T("The end date cannot be before the start date.");
            return Back(row.EmployeeId);
        }

        var before = new EmployeeTabungHajiSetting
        {
            Id = row.Id,
            EmployeeId = row.EmployeeId,
            Method = row.Method,
            FixedAmount = row.FixedAmount,
            Percentage = row.Percentage,
            EffectiveFrom = row.EffectiveFrom,
            EffectiveTo = row.EffectiveTo,
        };
        row.EffectiveTo = endDate.Date;
        Record(AuditAction.Update, row, before, "Ended an employee Tabung Haji enrolment");
        await context.SaveChangesAsync();

        TempData["Toast"] =
            Loc.T("Enrolment ended. Payroll runs already calculated keep their figures until they are refreshed.");
        return Back(row.EmployeeId);
    }
}
