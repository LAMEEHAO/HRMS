using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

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
        INavigationPermissionService? navigation = null)
    {
        _context = context;
        _companyContext = companyContext;
        _navigation = navigation;
    }

    // =====================================================
    // PAGE DATA
    // =====================================================

    public List<LeaveApplication> LeaveApplications { get; set; } = new();

    public int TotalRecords => LeaveApplications.Count;

    public decimal TotalLeaveDays => LeaveApplications
        .Where(x => string.Equals(x.Status, "Approved", StringComparison.OrdinalIgnoreCase))
        .Sum(x => x.Days);

    public string CurrentCompanyName { get; set; } = "";

    // =====================================================
    // FILTERS
    // =====================================================

    [BindProperty(SupportsGet = true)]
    public int SelectedYear { get; set; } = DateTime.Today.Year;

    // 0 = all months
    [BindProperty(SupportsGet = true)]
    public int SelectedMonth { get; set; } = 0;

    public List<int> AvailableYears { get; set; } = new();

    // =====================================================
    // GET
    // =====================================================

    public async Task<IActionResult> OnGetAsync()
    {
        var allowed = await PayrollPageAccess.HasAsync(
            _navigation,
            User,
            "leave-records",
            _ => true,
            HttpContext.RequestAborted,
            "HR_MANAGER",
            "SUPER_ADMIN",
            "SYSTEM_DEVELOPER");
        if (!allowed)
        {
            return Forbid();
        }

        var companyId = _companyContext.RequireCompanyId();

        // -------------------------------------------------
        // LOAD CURRENT COMPANY
        // -------------------------------------------------

        var company = await _context
            .Companies.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == companyId);

        if (company == null)
        {
            return NotFound(Loc.T("The current company could not be found."));
        }

        CurrentCompanyName = company.CompanyName;

        // -------------------------------------------------
        // AVAILABLE YEARS
        //
        // Get years directly from existing leave records.
        // No additional table is required.
        // -------------------------------------------------

        AvailableYears = await (
            from leave in _context.LeaveApplications.AsNoTracking()
            join user in _context.Users.AsNoTracking() on leave.UserId equals user.Id.ToString()
            join employee in _context.Employees.AsNoTracking() on user.EmployeeId equals employee.Id
            where
                employee.CompanyId == companyId
                && (leave.CompanyId == null || leave.CompanyId == companyId)
                && (leave.Status == "Approved" || leave.Status == "Rejected")
            select leave.FromDate.Year
        )
            .Distinct()
            .OrderByDescending(x => x)
            .ToListAsync();

        // Always make sure the current year is available.
        if (!AvailableYears.Contains(DateTime.Today.Year))
        {
            AvailableYears.Insert(0, DateTime.Today.Year);
        }

        // If an invalid year was supplied, use current year.
        if (SelectedYear < 1)
        {
            SelectedYear = DateTime.Today.Year;
        }

        // Validate month.
        if (SelectedMonth < 0 || SelectedMonth > 12)
        {
            SelectedMonth = 0;
        }

        // -------------------------------------------------
        // GET LEAVE APPLICATIONS
        //
        // IMPORTANT:
        // This uses the SAME LeaveApplication records
        // already used by MyLeave.
        //
        // No new LeaveRecord table is used.
        // -------------------------------------------------

        var query =
            from leave in _context.LeaveApplications.AsNoTracking()

            join user in _context.Users.AsNoTracking() on leave.UserId equals user.Id.ToString()

            join employee in _context.Employees.AsNoTracking() on user.EmployeeId equals employee.Id

            where
                employee.CompanyId == companyId && (leave.CompanyId == null || leave.CompanyId == companyId)
                && (leave.Status == "Approved" || leave.Status == "Rejected")

            select leave;
        // -------------------------------------------------
        // YEAR FILTER
        //
        // Same basic logic as MyLeave:
        // FromDate determines the displayed year.
        // -------------------------------------------------

        query = query.Where(x => x.FromDate.Year == SelectedYear);

        // -------------------------------------------------
        // MONTH FILTER
        //
        // 0 = All Months
        // 1 = January
        // 2 = February
        // etc.
        // -------------------------------------------------

        if (SelectedMonth > 0)
        {
            query = query.Where(x => x.FromDate.Month == SelectedMonth);
        }

        // -------------------------------------------------
        // LOAD RESULTS
        // -------------------------------------------------

        LeaveApplications = await query
            .OrderByDescending(x => x.FromDate)
            .ThenByDescending(x => x.SubmittedAt)
            .ToListAsync();

        await FillMissingPositionsAsync(LeaveApplications, companyId);

        return Page();
    }

    // Applications submitted before the position was stored have an empty EmployeePosition.
    // Fill it in from the employee's current position so the page never shows a blank.
    private async Task FillMissingPositionsAsync(IEnumerable<LeaveApplication> applications, long companyId)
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
