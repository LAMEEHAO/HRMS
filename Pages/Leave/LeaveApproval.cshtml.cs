using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Approval;

public class LeaveApprovalsModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ILeaveBalanceService _leaveBalances;
    private readonly WorkingCalendarService _workingCalendar;
    private readonly ICurrentCompanyContext _currentCompanyContext;

    public LeaveApprovalsModel(
        HrmsDbContext context,
        ILeaveBalanceService leaveBalances,
        WorkingCalendarService workingCalendar,
        ICurrentCompanyContext currentCompanyContext
    )
    {
        _context = context;
        _leaveBalances = leaveBalances;
        _workingCalendar = workingCalendar;
        _currentCompanyContext = currentCompanyContext;
    }

    // =========================================================
    // DATABASE LEAVE APPLICATIONS
    // =========================================================

    public List<LeaveApplication> LeaveApplications { get; set; } = new();

    // Map storing calculated "Balance After" for each LeaveApplication ID
    public Dictionary<int, decimal?> BalanceAfterMap { get; set; } = new();

    public List<LeaveType> LeaveTypes { get; set; } = new();

    // =========================================================
    // PAGE DATA
    // =========================================================

    public ApprovalSummary Summary { get; set; } = new();

    public List<LeaveHistory> LeaveHistories { get; set; } = new();

    public List<LeaveEntry> LeaveEntries { get; set; } = new();

    // Branch selector for the Leave Approvals calendar.
    [BindProperty(SupportsGet = true)]
    public long? SelectedBranchId { get; set; }

    public List<BranchSite> Branches { get; set; } = new();

    // =========================================================
    // PAGE LOAD
    // =========================================================

    public async Task OnGetAsync()
    {
        var companyId = _currentCompanyContext.RequireCompanyId();

        // Only active branches of the current company can be selected.
        Branches = await _context
            .BranchSites.AsNoTracking()
            .Where(b => b.CompanyId == companyId && b.IsActive && b.DeletedAt == null)
            .OrderBy(b => b.SiteName)
            .ToListAsync();

        // Default to the logged-in employee's own branch on first load.
        if (!SelectedBranchId.HasValue)
        {
            SelectedBranchId = await GetLoggedInEmployeeBranchIdAsync(companyId);
        }

        // Reject a branch ID that is not in the current company's branch list.
        if (SelectedBranchId.HasValue && !Branches.Any(b => b.Id == SelectedBranchId.Value))
        {
            SelectedBranchId = null;
        }

        // Applicants who belong to the current company. Everything below is limited to them.
        var companyUserIds = await GetCompanyUserIdsAsync(companyId);

        await LoadApprovalSummary(companyUserIds);

        await LoadLeaveCalendar(companyId, SelectedBranchId);

        // -----------------------------------------------------
        // LOAD PENDING APPLICATIONS (current company only)
        // -----------------------------------------------------

        LeaveApplications = await _context
            .LeaveApplications.Where(x =>
                x.Status == "Pending" && companyUserIds.Contains(x.UserId)
            )
            .OrderByDescending(x => x.SubmittedAt)
            .ToListAsync();

        LeaveTypes = await _context
            .LeaveTypes.Where(x => x.CompanyId == companyId && x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync();

        // -----------------------------------------------------
        // CALCULATE BALANCE AFTER FOR EACH APPLICATION
        // -----------------------------------------------------

        await LoadBalanceAfter(companyId);
    }

    // Account ids (as strings, matching LeaveApplication.UserId) of employees in the company.
    private async Task<List<string>> GetCompanyUserIdsAsync(long companyId)
    {
        return await (
            from account in _context.Users.AsNoTracking()
            join employee in _context.Employees.AsNoTracking()
                on account.EmployeeId equals (long?)employee.Id
            where employee.CompanyId == companyId
            select account.Id.ToString()
        ).ToListAsync();
    }

    // Branch of the logged-in employee, only when that employee belongs to the given company.
    private async Task<long?> GetLoggedInEmployeeBranchIdAsync(long companyId)
    {
        var accountIdText = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

        if (!long.TryParse(accountIdText, out var accountId))
            return null;

        return await (
            from account in _context.Users.AsNoTracking()
            join employee in _context.Employees.AsNoTracking()
                on account.EmployeeId equals (long?)employee.Id
            where
                account.Id == accountId
                && employee.CompanyId == companyId
                && employee.DeletedAt == null
            select (long?)employee.BranchId
        ).FirstOrDefaultAsync();
    }

    private async Task EnsureBalancesForApplicantAsync(LeaveApplication application)
    {
        if (!long.TryParse(application.UserId, out var userId))
            return;

        var employeeId = await _context
            .Users.Where(u => u.Id == userId)
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync();

        if (employeeId != null)
            await _leaveBalances.EnsureBalancesAsync(employeeId.Value, application.FromDate.Year);
    }

    // =========================================================
    // LOAD BALANCE AFTER FOR PENDING APPLICATIONS
    // =========================================================
    private async Task LoadBalanceAfter(long companyId)
    {
        BalanceAfterMap.Clear();

        // Make sure every applicant has balance rows BEFORE we load them
        foreach (var application in LeaveApplications)
            await EnsureBalancesForApplicantAsync(application);

        var years = LeaveApplications.Select(a => a.FromDate.Year).Distinct().ToList();

        var balances = await _context
            .LeaveBalances.Include(b => b.Employee)
            .Include(b => b.LeaveType)
            .Where(b =>
                years.Contains(b.Year) && b.Employee != null && b.Employee.CompanyId == companyId
            )
            .ToListAsync();

        foreach (var application in LeaveApplications)
        {
            var balance = FindMatchingBalance(balances, application);
            if (balance == null)
                continue;

            decimal currentRemaining = balance.TotalDays - (balance.UsedDays ?? 0);
            decimal requestedDays =
                application.Days > 0
                    ? application.Days
                    : (decimal)(application.ToDate.Date - application.FromDate.Date).TotalDays + 1;

            BalanceAfterMap[application.Id] = currentRemaining - requestedDays;
        }
    }

    // =========================================================
    // FIND MATCHING LEAVE BALANCE
    // =========================================================

    private static LeaveBalance? FindMatchingBalance(
        List<LeaveBalance> balances,
        LeaveApplication application
    )
    {
        var employeeName = application.EmployeeName?.Trim() ?? "";

        var leaveType = NormalizeLeaveType(application.LeaveType);

        return balances.FirstOrDefault(b =>
        {
            // -----------------------------------------
            // EMPLOYEE MATCH
            // -----------------------------------------

            bool employeeMatches =
                b.Employee != null
                && string.Equals(
                    b.Employee.FullName?.Trim(),
                    employeeName,
                    StringComparison.OrdinalIgnoreCase
                );

            // -----------------------------------------
            // LEAVE TYPE MATCH
            // -----------------------------------------

            bool leaveTypeMatches =
                b.LeaveType != null && NormalizeLeaveType(b.LeaveType.Name) == leaveType;

            return employeeMatches && leaveTypeMatches && b.Year == application.FromDate.Year;
        });
    }

    // =========================================================
    // NORMALIZE LEAVE TYPE
    // =========================================================

    private static string NormalizeLeaveType(string? leaveType)
    {
        if (string.IsNullOrWhiteSpace(leaveType))
        {
            return "";
        }

        var value = leaveType.Trim().ToLowerInvariant();

        return value switch
        {
            "annual" => "annual",

            "annual leave" => "annual",

            "medical" => "medical",

            "medical leave" => "medical",

            "medical (mc)" => "medical",

            "emergency" => "emergency",

            "emergency leave" => "emergency",

            "unpaid" => "unpaid",

            "unpaid leave" => "unpaid",

            "other" => "other",

            "other leave" => "other",

            "other leaves" => "other",

            _ => value,
        };
    }

    // =========================================================
    // HELPER - GET BALANCE AFTER FOR RAZOR VIEW
    // =========================================================

    public decimal? GetBalanceAfter(int applicationId)
    {
        return BalanceAfterMap.TryGetValue(applicationId, out var balance) ? balance : null;
    }

    // =========================================================
    // LOAD APPROVAL SUMMARY
    // =========================================================

    private async Task LoadApprovalSummary(List<string> companyUserIds)
    {
        var today = DateTime.Today;

        // Define start and end of the current month
        var startOfMonth = new DateTime(today.Year, today.Month, 1);
        var startOfNextMonth = startOfMonth.AddMonths(1);

        // 1. Pending Approval Count
        var pendingApproval = await _context.LeaveApplications.CountAsync(x =>
            x.Status == "Pending" && companyUserIds.Contains(x.UserId)
        );

        // 2. Approved Applications in the Current Month (Status = "Approved" AND FromDate in current month)
        var approvedCurrMonth = await _context.LeaveApplications.CountAsync(x =>
            x.Status == "Approved"
            && companyUserIds.Contains(x.UserId)
            && x.FromDate >= startOfMonth
            && x.FromDate < startOfNextMonth
        );

        // 3. Employees On Leave Today
        var onLeaveToday = await _context.LeaveApplications.CountAsync(x =>
            x.Status == "Approved"
            && companyUserIds.Contains(x.UserId)
            && x.FromDate.Date <= today
            && x.ToDate.Date >= today
        );

        // 4. Average Approval Time (in days)
        var approvedApplications = await _context
            .LeaveApplications.Where(x =>
                x.Status == "Approved" && x.ApprovedAt.HasValue && companyUserIds.Contains(x.UserId)
            )
            .Select(x => new { x.SubmittedAt, ApprovedAt = x.ApprovedAt ?? x.SubmittedAt })
            .ToListAsync();

        decimal averageApprovalTime = 0;

        if (approvedApplications.Any())
        {
            averageApprovalTime = (decimal)
                approvedApplications.Average(x => (x.ApprovedAt - x.SubmittedAt).TotalDays);
        }

        Summary = new ApprovalSummary
        {
            PendingApproval = pendingApproval,
            ApprovedCurrMonth = approvedCurrMonth,
            OnLeaveToday = onLeaveToday,
            AverageApprovalTime = averageApprovalTime,
        };
    }

    // =========================================================
    // LOAD TEAM LEAVE CALENDAR — SELECTED BRANCH OF THE CURRENT COMPANY
    // =========================================================

    private async Task LoadLeaveCalendar(long companyId, long? branchId)
    {
        LeaveEntries = new List<LeaveEntry>();

        // No branch selected: show nothing rather than every company's leave.
        if (!branchId.HasValue)
            return;

        // Accounts linked to active employees of this company AND this branch.
        var branchUserIds = await (
            from account in _context.Users.AsNoTracking()
            join employee in _context.Employees.AsNoTracking()
                on account.EmployeeId equals (long?)employee.Id
            where
                employee.CompanyId == companyId
                && employee.BranchId == branchId.Value
                && employee.DeletedAt == null
            select account.Id.ToString()
        ).ToListAsync();

        if (branchUserIds.Count == 0)
            return;

        var approvedLeaves = await _context
            .LeaveApplications.AsNoTracking()
            .Where(x => x.Status == "Approved" && branchUserIds.Contains(x.UserId))
            .OrderBy(x => x.FromDate)
            .ToListAsync();

        foreach (var leave in approvedLeaves)
        {
            var currentDate = leave.FromDate.Date;
            var endDate = leave.ToDate.Date;

            while (currentDate <= endDate)
            {
                LeaveEntries.Add(
                    new LeaveEntry
                    {
                        Date = currentDate,
                        EmployeeName = leave.EmployeeName,
                        LeaveType = leave.LeaveType,
                        ShortCode = GetLeaveShortCode(leave.LeaveType),
                    }
                );

                currentDate = currentDate.AddDays(1);
            }
        }
    }

    // =========================================================
    // APPROVE LEAVE APPLICATION & CHECK BALANCE
    // =========================================================

    public async Task<IActionResult> OnPostApproveAsync(int id)
    {
        var companyId = _currentCompanyContext.RequireCompanyId();
        var companyUserIds = await GetCompanyUserIdsAsync(companyId);

        var application = await _context.LeaveApplications.FirstOrDefaultAsync(x =>
            x.Id == id && x.Status == "Pending" && companyUserIds.Contains(x.UserId)
        );

        if (application == null)
        {
            return NotFound();
        }

        // Ensure balance records exist for applicant before checking/deducting
        await EnsureBalancesForApplicantAsync(application);

        // -----------------------------------------------------
        // LOAD CURRENT YEAR LEAVE BALANCES
        // -----------------------------------------------------

        var year = application.FromDate.Year;

        var balances = await _context
            .LeaveBalances.Include(b => b.Employee)
            .Include(b => b.LeaveType)
            .Where(b => b.Year == year && b.Employee != null && b.Employee.CompanyId == companyId)
            .ToListAsync();

        // -----------------------------------------------------
        // FIND APPLICANT'S BALANCE
        // -----------------------------------------------------
        var applicantEmployeeId = await _context
            .Users.Where(u => u.Id.ToString() == application.UserId)
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync();

        if (!applicantEmployeeId.HasValue)
        {
            TempData["Error"] = "Unable to determine the employee for this leave application.";
            return RedirectToPage();
        }

        var applicantEmployee = await _context.Employees.FirstOrDefaultAsync(e =>
            e.Id == applicantEmployeeId.Value
        );
        var leaveType = await _context.LeaveTypes.FirstOrDefaultAsync(t =>
            t.CompanyId == companyId && t.IsActive && t.Name == application.LeaveType
        );

        var isUnpaidLeave = leaveType != null && !leaveType.IsPaid;

        var balance =
            leaveType == null
                ? null
                : await _context.LeaveBalances.FirstOrDefaultAsync(b =>
                    b.EmployeeID == applicantEmployee.Id
                    && b.LeaveTypeID == leaveType.LeaveTypeID
                    && b.Year == application.FromDate.Year
                );

        // Unpaid leave does not consume a paid leave entitlement.
        // Paid leave still requires a balance record.
        if (balance == null && !isUnpaidLeave)
        {
            TempData["Error"] =
                $"Unable to approve {application.EmployeeName}'s leave. "
                + $"No leave balance was found for {application.LeaveType}.";

            return RedirectToPage();
        }

        // -----------------------------------------------------
        // CURRENT REMAINING BALANCE
        // -----------------------------------------------------

        decimal currentRemaining =
            balance == null ? decimal.MaxValue : balance.TotalDays - (balance.UsedDays ?? 0);

        // -----------------------------------------------------
        // REQUESTED DAYS
        // -----------------------------------------------------

        if (applicantEmployee == null)
        {
            TempData["Error"] =
                "Unable to determine the employee's company for this leave application.";
            return RedirectToPage();
        }

        decimal requestedDays;
        try
        {
            requestedDays = await _workingCalendar.CalculateEmployeeLeaveDaysAsync(
                applicantEmployee.CompanyId,
                applicantEmployee.Id,
                application.FromDate,
                application.ToDate,
                application.Duration.Equals("Half day", StringComparison.OrdinalIgnoreCase),
                HttpContext.RequestAborted
            );
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToPage();
        }

        if (requestedDays <= 0)
        {
            TempData["Error"] = TempData["Error"] =
                "This leave contains no working days in the employee's assigned schedule. Rest days and applicable public holidays are excluded.";
            return RedirectToPage();
        }

        // Refresh the stored Days value before approval so the balance and
        // payroll always use the current company working calendar.
        application.Days = requestedDays;

        // -----------------------------------------------------
        // CHECK SUFFICIENT BALANCE
        // -----------------------------------------------------

        if (!isUnpaidLeave && requestedDays > currentRemaining)
        {
            TempData["Error"] =
                $"Insufficient {application.LeaveType} balance for "
                + $"{application.EmployeeName}. "
                + $"Available: {currentRemaining:0.#} day(s). "
                + $"Requested: {requestedDays:0.#} day(s).";

            return RedirectToPage();
        }

        // -----------------------------------------------------
        // SUFFICIENT BALANCE
        // -----------------------------------------------------

        if (!isUnpaidLeave && balance != null)
            balance.UsedDays = (balance.UsedDays ?? 0) + requestedDays;

        application.Status = "Approved";

        application.ApprovedAt = DateTime.Now;

        // -----------------------------------------------------
        // SAVE
        // -----------------------------------------------------
        var usedBefore = balance?.UsedDays;
        if (!isUnpaidLeave && balance != null)
            balance.UsedDays = (balance.UsedDays ?? 0) + requestedDays;

        TempData["Error"] =
            $"BalanceID={balance?.BalanceID}, Emp={balance?.EmployeeID}, Type={balance?.LeaveTypeID}, "
            + $"Year={balance?.Year}, Unpaid={isUnpaidLeave}, Req={requestedDays}, "
            + $"Used {usedBefore}->{balance?.UsedDays}, "
            + $"State={(balance == null ? "none" : _context.Entry(balance).State.ToString())}";
        await _context.SaveChangesAsync();

        return RedirectToPage();
    }

    // =========================================================
    // REJECT LEAVE APPLICATION
    // =========================================================

    public async Task<IActionResult> OnPostRejectAsync(int id, string? comment)
    {
        var companyUserIds = await GetCompanyUserIdsAsync(
            _currentCompanyContext.RequireCompanyId()
        );

        var application = await _context.LeaveApplications.FirstOrDefaultAsync(x =>
            x.Id == id && x.Status == "Pending" && companyUserIds.Contains(x.UserId)
        );

        if (application == null)
        {
            return NotFound();
        }

        application.Status = "Rejected";
        application.ApproverComment = comment;
        application.ApprovedAt = DateTime.Now;

        await _context.SaveChangesAsync();

        TempData["Success"] = "Leave application rejected.";

        return RedirectToPage();
    }

    // =========================================================
    // HELPERS & VIEW MODELS
    // =========================================================

    private static string GetLeaveShortCode(string leaveType)
    {
        return leaveType switch
        {
            "Annual Leave" => "AL",
            "Medical Leave" => "MC",
            "Medical" => "MC",
            "Emergency Leave" => "EL",
            "Emergency" => "EL",
            "Unpaid Leave" => "UL",
            "Unpaid" => "UL",
            "Other Leaves" => "OL",
            "Other Leave" => "OL",
            _ => "OL",
        };
    }

    public class ApprovalSummary
    {
        public int PendingApproval { get; set; }
        public int ApprovedCurrMonth { get; set; }
        public int OnLeaveToday { get; set; }
        public decimal AverageApprovalTime { get; set; }
    }

    public class LeaveHistory
    {
        public string Dates { get; set; } = "";
        public string Type { get; set; } = "";
        public decimal Days { get; set; }
        public string Reason { get; set; } = "";
        public string Status { get; set; } = "";
        public string ApproverNote { get; set; } = "";
    }

    public class LeaveEntry
    {
        public DateTime Date { get; set; }
        public string EmployeeName { get; set; } = "";
        public string LeaveType { get; set; } = "";
        public string ShortCode { get; set; } = "";
    }
}
