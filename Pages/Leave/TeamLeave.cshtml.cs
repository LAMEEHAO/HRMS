using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Leave;

[Authorize]
public class TeamLeaveModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _currentCompanyContext;
    private readonly WorkingCalendarService _calendar;

    public TeamLeaveModel(HrmsDbContext context, ICurrentCompanyContext currentCompanyContext, WorkingCalendarService calendar)
    {
        _context = context;
        _calendar = calendar;
        _currentCompanyContext = currentCompanyContext;
    }

    public List<LeaveEntry> LeaveEntries { get; private set; } = new();

    public List<LeaveType> LeaveTypes { get; private set; } = new();

    public async Task OnGetAsync()
    {
        var companyId = _currentCompanyContext.RequireCompanyId();

        LeaveTypes = await _context
            .LeaveTypes.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync();

        await LoadTeamLeaveCalendarAsync(companyId);
    }

    private async Task LoadTeamLeaveCalendarAsync(long companyId)
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId))
            return;

        // The signed-in employee, only if they belong to the company currently selected.
        var me = await (
            from account in _context.Users.AsNoTracking()
            join employee in _context.Employees.AsNoTracking()
                on account.EmployeeId equals (long?)employee.Id
            where
                account.Id == accountId
                && employee.CompanyId == companyId
                && employee.DeletedAt == null
            select new { employee.CompanyId, employee.BranchId }
        ).FirstOrDefaultAsync();

        if (me == null)
            return;

        var branchId = me.BranchId;

        var employees = _context.Employees.AsNoTracking().Where(employee => employee.CompanyId == companyId
            && employee.BranchId == branchId && employee.DeletedAt == null && employee.IsActive);
        LeaveEntries = await LeaveCoverage.ReadAsync(_context, _calendar, companyId, employees, (date, leave) => new LeaveEntry
        {
            Date = date, EmployeeName = leave.EmployeeName,
            LeaveType = leave.LeaveType, ShortCode = GetLeaveShortCode(leave.LeaveType),
        }, HttpContext.RequestAborted);
    }

    private static string GetLeaveShortCode(string leaveType) =>
        leaveType switch
        {
            "Annual Leave" => "AL",
            "Medical Leave" or "Medical" => "MC",
            "Emergency Leave" or "Emergency" => "EL",
            "Unpaid Leave" or "Unpaid" => "UL",
            _ => "OL",
        };

    public class LeaveEntry
    {
        public DateTime Date { get; set; }
        public string EmployeeName { get; set; } = "";
        public string LeaveType { get; set; } = "";
        public string ShortCode { get; set; } = "";
    }
}