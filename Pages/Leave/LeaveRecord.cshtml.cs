using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Leave;

[Authorize]
public class LeaveRecordModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _companyContext;
    private readonly INavigationPermissionService? _navigation;

    public LeaveRecordModel(
        HrmsDbContext context,
        ICurrentCompanyContext companyContext,
        INavigationPermissionService? navigation = null
    )
    {
        _context = context;
        _companyContext = companyContext;
        _navigation = navigation;
    }

    public sealed record EmployeeOption(long Id, string Label);

    public List<LeaveApplication> LeaveApplications { get; set; } = new();
    public int TotalRecords => LeaveApplications.Count;

    public decimal TotalLeaveDays =>
        LeaveApplications
            .Where(x => string.Equals(x.Status, "Approved", StringComparison.OrdinalIgnoreCase))
            .Sum(x => x.Days);

    public string CurrentCompanyName { get; set; } = "";

    [BindProperty(SupportsGet = true)]
    public int SelectedYear { get; set; } = DateTime.Today.Year;

    // 0 = all months
    [BindProperty(SupportsGet = true)]
    public int SelectedMonth { get; set; } = 0;

    // null = all employees
    [BindProperty(SupportsGet = true)]
    public long? SelectedEmployeeId { get; set; }

    public List<int> AvailableYears { get; set; } = new();
    public List<EmployeeOption> Employees { get; set; } = new();

    public async Task<IActionResult> OnGetAsync()
    {
        var failure = await LoadAsync();
        return failure ?? Page();
    }

    public async Task<IActionResult> OnGetPdfAsync()
    {
        var failure = await LoadAsync();
        if (failure != null)
            return failure;

        var period =
            SelectedMonth == 0
                ? SelectedYear.ToString()
                : new DateTime(SelectedYear, SelectedMonth, 1).ToString(
                    "MMMM yyyy",
                    System.Globalization.CultureInfo.CurrentUICulture
                );

        var employeeLabel = SelectedEmployeeId is long id
            ? Employees.FirstOrDefault(e => e.Id == id)?.Label ?? "-"
            : "All employees";

        var bytes = LeaveRecordPdf.Render(
            CurrentCompanyName,
            period,
            employeeLabel,
            LeaveApplications,
            TotalLeaveDays
        );

        var name = $"LeaveRecords-{SelectedYear}";
        if (SelectedMonth > 0)
            name += $"-{SelectedMonth:00}";
        if (SelectedEmployeeId is long empId)
            name += $"-emp{empId}";

        return File(bytes, "application/pdf", name + ".pdf");
    }

    /// <summary>Shared by the page and the PDF. Returns a failure result, or null when loaded.</summary>
    private async Task<IActionResult?> LoadAsync()
    {
        var allowed = await PayrollPageAccess.HasAsync(
            _navigation,
            User,
            "leave-records",
            _ => true,
            HttpContext.RequestAborted,
            "HR_MANAGER",
            "SUPER_ADMIN",
            "SYSTEM_DEVELOPER"
        );
        if (!allowed)
            return Forbid();

        var companyId = _companyContext.RequireCompanyId();

        var company = await _context
            .Companies.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == companyId);
        if (company == null)
            return NotFound(Loc.T("The current company could not be found."));

        CurrentCompanyName = company.CompanyName;

        // Base query: approved / rejected records of this company.
        var baseQuery =
            from leave in _context.LeaveApplications.AsNoTracking()
            join user in _context.Users.AsNoTracking() on leave.UserId equals user.Id.ToString()
            join employee in _context.Employees.AsNoTracking() on user.EmployeeId equals employee.Id
            where
                employee.CompanyId == companyId
                && (leave.CompanyId == null || leave.CompanyId == companyId)
                && (leave.Status == "Approved" || leave.Status == "Rejected")
            select new
            {
                leave,
                EmployeeId = employee.Id,
                employee.FullName,
                employee.EmployeeNo,
            };

        // Available years
        AvailableYears = await baseQuery
            .Select(x => x.leave.FromDate.Year)
            .Distinct()
            .OrderByDescending(x => x)
            .ToListAsync();
        if (!AvailableYears.Contains(DateTime.Today.Year))
            AvailableYears.Insert(0, DateTime.Today.Year);

        // Employees who have records
        var people = await baseQuery
            .Select(x => new
            {
                x.EmployeeId,
                x.FullName,
                x.EmployeeNo,
            })
            .Distinct()
            .ToListAsync();
        Employees = people
            .Select(p => new EmployeeOption(
                p.EmployeeId,
                string.IsNullOrWhiteSpace(p.EmployeeNo)
                    ? (p.FullName ?? "")
                    : $"{p.FullName} ({p.EmployeeNo})"
            ))
            .OrderBy(e => e.Label)
            .ToList();

        if (SelectedYear < 1)
            SelectedYear = DateTime.Today.Year;
        if (SelectedMonth < 0 || SelectedMonth > 12)
            SelectedMonth = 0;
        // Ignore an employee id that isn't in this company's records.
        if (SelectedEmployeeId is long sel && !Employees.Any(e => e.Id == sel))
            SelectedEmployeeId = null;

        var year = SelectedYear;
        var month = SelectedMonth;
        var employeeId = SelectedEmployeeId;

        var query = baseQuery.Where(x => x.leave.FromDate.Year == year);
        if (month > 0)
            query = query.Where(x => x.leave.FromDate.Month == month);
        if (employeeId != null)
            query = query.Where(x => x.EmployeeId == employeeId);

        LeaveApplications = await query
            .OrderByDescending(x => x.leave.FromDate)
            .ThenByDescending(x => x.leave.SubmittedAt)
            .Select(x => x.leave)
            .ToListAsync();

        await FillMissingPositionsAsync(LeaveApplications, companyId);
        return null;
    }

    private async Task FillMissingPositionsAsync(
        IEnumerable<LeaveApplication> applications,
        long companyId
    )
    {
        var missingUserIds = applications
            .Where(x => string.IsNullOrWhiteSpace(x.EmployeePosition))
            .Select(x => x.UserId)
            .Distinct()
            .ToList();

        if (missingUserIds.Count == 0)
            return;

        var titles = await (
            from account in _context.Users.AsNoTracking()
            join employee in _context.Employees.AsNoTracking()
                on account.EmployeeId equals (long?)employee.Id
            join position in _context.Positions.AsNoTracking()
                on employee.PositionId equals position.Id
            where employee.CompanyId == companyId && missingUserIds.Contains(account.Id.ToString())
            select new { UserId = account.Id.ToString(), position.PositionTitle }
        ).ToListAsync();

        var lookup = titles
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.First().PositionTitle);

        foreach (var application in applications)
        {
            if (
                string.IsNullOrWhiteSpace(application.EmployeePosition)
                && lookup.TryGetValue(application.UserId, out var title)
            )
            {
                application.EmployeePosition = title;
            }
        }
    }
}
