using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Approval;

[Authorize]
public class LeaveApprovalsModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ILeaveBalanceService _leaveBalances;
    private readonly WorkingCalendarService _workingCalendar;
    private readonly ICurrentCompanyContext _currentCompanyContext;
    private readonly ApprovalFlowService _approvals;
    private readonly LeaveYearService _years;
    private readonly INavigationPermissionService? _navigation;
    private readonly IWebHostEnvironment? _environment;

    // Application id -> the approver being covered, when the signed-in user decides as their backup.
    public Dictionary<int, string> DecidingAsBackup { get; private set; } = new();

    public LeaveApprovalsModel(
        HrmsDbContext context,
        ILeaveBalanceService leaveBalances,
        WorkingCalendarService workingCalendar,
        ICurrentCompanyContext currentCompanyContext,
        ApprovalFlowService approvals,
        LeaveYearService years,
        INavigationPermissionService? navigation = null,
        IWebHostEnvironment? environment = null
    )
    {
        _context = context;
        _leaveBalances = leaveBalances;
        _workingCalendar = workingCalendar;
        _currentCompanyContext = currentCompanyContext;
        _approvals = approvals;
        _years = years;
        _navigation = navigation;
        _environment = environment;
    }

    // Leave that matches an approval flow (Approval Setup) is decided here level by level through
    // the same approval engine My Approvals uses: only the current level's approver can act, and
    // the leave is approved (balance updated) only when the last level approves. Leave with no
    // matching flow keeps the single-step approve / reject below.
    private Task<bool> LeaveAccessAsync(bool approval) => PayrollPageAccess.HasAsync(
        _navigation, User, "leave-approval", access => !approval || access.CanApprove,
        HttpContext.RequestAborted, "HR_MANAGER", "SUPER_ADMIN", "SYSTEM_DEVELOPER");

    public async Task<IActionResult> OnGetAttachmentAsync(int id)
    {
        if (!await LeaveAccessAsync(approval: false)) return Forbid();
        if (_environment == null) return NotFound();
        var companyId = _currentCompanyContext.RequireCompanyId();
        var companyUserIds = CompanyUserIds(companyId);
        var path = await _context.LeaveApplications.AsNoTracking()
            .Where(x => x.Id == id && (x.CompanyId == companyId || x.CompanyId == null && companyUserIds.Contains(x.UserId)))
            .Select(x => x.AttachmentPath).SingleOrDefaultAsync(HttpContext.RequestAborted);
        var fullPath = LeaveAttachments.Resolve(_environment, companyId, path);
        if (fullPath == null || !System.IO.File.Exists(fullPath)) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(fullPath, ClaimReceipts.ContentType(path), Path.GetFileName(fullPath));
    }

    private async Task<string?> BlockedDecisionAsync(LeaveApplication application)
    {
        if (
            long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var me)
            && application.UserId == me.ToString()
        )
            return Loc.T("You cannot decide your own leave application.");

        return null;
    }

    // Approval flow request of each pending application that follows a flow, keyed by application id.
    public Dictionary<long, ApprovalFlowRequest> FlowRequests { get; private set; } = new();

    // Applications whose current approval level the signed-in user may decide.
    public HashSet<int> CanDecide { get; private set; } = new();

    // Applications where the signed-in user already decided an earlier level (so cannot decide this one).
    public HashSet<int> DecidedEarlier { get; private set; } = new();

    private async Task LoadFlowsAsync(long companyId)
    {
        CanDecide = new HashSet<int>();
        DecidedEarlier = new HashSet<int>();
        DecidingAsBackup = new Dictionary<int, string>();

        FlowRequests = await _approvals.GetRequestsAsync(
            companyId,
            ApprovalProcess.Leave,
            LeaveApplications.Select(a => (long)a.Id).ToList()
        );

        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return;

        var me = await _approvals.GetContextAsync(userId, HttpContext.RequestAborted, companyId);

        foreach (var application in LeaveApplications)
        {
            if (!FlowRequests.TryGetValue(application.Id, out var request))
                continue;

            var step = request.Steps.FirstOrDefault(s => s.LevelOrder == request.CurrentLevel);

            if (step == null)
                continue;

            if (ApprovalFlowService.DecidedEarlierLevel(request, step, userId))
            {
                DecidedEarlier.Add(application.Id);
            }
            else if (ApprovalFlowService.CanAct(me, request, step))
            {
                CanDecide.Add(application.Id);

                if (
                    step.AssignedUserId is long assignedUserId
                    && me.BackupForUserIds?.Contains(assignedUserId) == true
                )
                {
                    DecidingAsBackup[application.Id] = step.AssignedLabel;
                }
            }
        }
    }

    // Decides the application through its approval flow. Returns null when the application does
    // not follow a flow, so the caller falls back to the single-step decision.
    private async Task<IActionResult?> TryDecideViaFlowAsync(
        LeaveApplication application,
        bool approve,
        string? comment
    )
    {
        var companyId = _currentCompanyContext.RequireCompanyId();
        var requests = await _approvals.GetRequestsAsync(
            companyId,
            ApprovalProcess.Leave,
            new long[] { application.Id }
        );
        if (!requests.TryGetValue(application.Id, out var request))
            return null;

        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();

        if (request.Status != ApprovalStatuses.Pending)
        {
            TempData["Error"] = Loc.T(
                "The approval flow for this leave has already ended. Refresh the page."
            );
            return RedirectToPage();
        }

        var result = await _approvals.DecideAsync(companyId, request.Id, userId, approve, comment);
        TempData[result.Success ? "Success" : "Error"] = result.Message;
        return RedirectToPage();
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

    // Branch selector for the Leave Approvals calendar. Null means "All branches": every
    // approved leave of the current company. A value narrows the calendar to that branch.
    [BindProperty(SupportsGet = true)]
    public long? SelectedBranchId { get; set; }

    public string SelectedBranchName =>
        SelectedBranchId.HasValue
            ? Branches.FirstOrDefault(b => b.Id == SelectedBranchId.Value)?.SiteName
                ?? Loc.T("Selected branch")
            : Loc.T("All branches");

    public List<BranchSite> Branches { get; set; } = new();

    // =========================================================
    // PAGE LOAD
    // =========================================================

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LeaveAccessAsync(approval: false)) return Forbid();
        var companyId = _currentCompanyContext.RequireCompanyId();

        // Only active branches of the current company can be selected.
        Branches = await _context
            .BranchSites.AsNoTracking()
            .Where(b => b.CompanyId == companyId && b.IsActive && b.DeletedAt == null)
            .OrderBy(b => b.SiteName)
            .ToListAsync();

        // Reject a branch ID that is not in the current company's branch list.
        if (SelectedBranchId.HasValue && !Branches.Any(b => b.Id == SelectedBranchId.Value))
        {
            SelectedBranchId = null;
        }

        // Applicants who belong to the current company. Everything below is limited to them.
        var companyUserIds = CompanyUserIds(companyId);

        await LoadApprovalSummary(companyId, companyUserIds);

        await LoadLeaveCalendar(companyId, SelectedBranchId);

        // -----------------------------------------------------
        // LOAD PENDING APPLICATIONS (current company only)
        // -----------------------------------------------------

        LeaveApplications = await _context
            .LeaveApplications.AsNoTracking().Where(x =>
                x.Status == "Pending" && companyUserIds.Contains(x.UserId) && (x.CompanyId == null || x.CompanyId == companyId)
            )
            .OrderByDescending(x => x.SubmittedAt)
            .ToListAsync();

        await FillMissingPositionsAsync(LeaveApplications);

        LeaveTypes = await _context
            .LeaveTypes.Where(x => x.CompanyId == companyId && x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync();

        // -----------------------------------------------------
        // CALCULATE BALANCE AFTER FOR EACH APPLICATION
        // -----------------------------------------------------

        await LoadFlowsAsync(companyId);

        await LoadBalanceAfter(companyId);
        return Page();
    }

    // Applications submitted before the position was stored have an empty EmployeePosition.
    // Fill it in from the employee's current position so the page never shows a blank.
    private async Task FillMissingPositionsAsync(IEnumerable<LeaveApplication> applications)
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
            where missingUserIds.Contains(account.Id.ToString())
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

    // Account ids (as strings, matching LeaveApplication.UserId) of employees in the company.
    private IQueryable<string> CompanyUserIds(long companyId) =>
        from account in _context.Users.AsNoTracking()
        join employee in _context.Employees.AsNoTracking()
            on account.EmployeeId equals (long?)employee.Id
        where employee.CompanyId == companyId
        select account.Id.ToString();

    private async Task EnsureBalancesForApplicantAsync(LeaveApplication application)
    {
        if (!long.TryParse(application.UserId, out var userId))
            return;

        var employeeId = await _context
            .Users.Where(u => u.Id == userId)
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync();

        if (employeeId == null)
            return;

        var companyId = await _context
            .Employees.Where(e => e.Id == employeeId.Value)
            .Select(e => (long?)e.CompanyId)
            .FirstOrDefaultAsync();

        if (companyId == null)
            return;

        var periods = await _years.SplitAsync(companyId.Value, application.FromDate, application.ToDate, HttpContext.RequestAborted);
        foreach (var year in periods.Select(part => part.Period.Label).Distinct())
            await _leaveBalances.EnsureBalancesAsync(employeeId.Value, year);
    }

    // =========================================================
    // LOAD BALANCE AFTER FOR PENDING APPLICATIONS
    // =========================================================
    private async Task LoadBalanceAfter(long companyId)
    {
        BalanceAfterMap.Clear();

        var applicants = LeaveApplications.Select(a => a.UserId).Distinct().ToList();
        var employeeByApplicant = await _context.Users.AsNoTracking()
            .Where(u => applicants.Contains(u.Id.ToString()) && u.EmployeeId.HasValue)
            .ToDictionaryAsync(u => u.Id.ToString(), u => u.EmployeeId!.Value);

        var years = new List<int>();

        foreach (var application in LeaveApplications)
        {
            var period = await _years.GetPeriodAsync(companyId, application.FromDate);

            years.Add(period.Label);
        }

        years = years.Distinct().ToList();
        var balances = await _context
            .LeaveBalances.Include(b => b.Employee)
            .Include(b => b.LeaveType)
            .Where(b =>
                years.Contains(b.Year) && b.Employee != null && b.Employee.CompanyId == companyId
            )
            .ToListAsync();

        foreach (var application in LeaveApplications)
        {
            var period = await _years.GetPeriodAsync(companyId, application.FromDate);

            if (!employeeByApplicant.TryGetValue(application.UserId, out var employeeId)) continue;
            var balance = FindMatchingBalance(balances, employeeId, application, period.Label);
            if (balance == null)
                continue;

            decimal currentRemaining = balance.TotalDays - (balance.UsedDays);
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
        List<LeaveBalance> balances, long employeeId, LeaveApplication application, int year)
    {
        var leaveType = NormalizeLeaveType(application.LeaveType);
        return balances.FirstOrDefault(balance => balance.EmployeeID == employeeId && balance.Year == year
            && balance.LeaveType != null && NormalizeLeaveType(balance.LeaveType.Name) == leaveType);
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

    private async Task LoadApprovalSummary(long companyId, IQueryable<string> companyUserIds)
    {
        var today = DateTime.Today;

        // Define start and end of the current month
        var startOfMonth = new DateTime(today.Year, today.Month, 1);
        var startOfNextMonth = startOfMonth.AddMonths(1);

        var companyLeaves = _context.LeaveApplications
            .Where(row => (row.CompanyId == null || row.CompanyId == companyId) && companyUserIds.Contains(row.UserId));
        var approvedLeaves = companyLeaves.Where(row => row.Status == "Approved");

        var pendingApproval = await companyLeaves.CountAsync(row => row.Status == "Pending");
        var approvedCurrMonth = await approvedLeaves.CountAsync(row =>
            row.FromDate >= startOfMonth && row.FromDate < startOfNextMonth);
        var tomorrow = today.AddDays(1);
        var onLeaveToday = await approvedLeaves.CountAsync(row => row.FromDate < tomorrow && row.ToDate >= today);

        // Split the elapsed time into whole days and time-of-day milliseconds to avoid overflow
        // even if an old approval took more than the 24 days DATEDIFF(millisecond) can represent.
        var averageApprovalTime = await approvedLeaves.Where(row => row.ApprovedAt.HasValue)
            .Select(row => (double?)(EF.Functions.DateDiffDay(row.SubmittedAt, row.ApprovedAt!.Value)
                + EF.Functions.DateDiffMillisecond(row.SubmittedAt.TimeOfDay, row.ApprovedAt.Value.TimeOfDay) / 86_400_000.0))
            .AverageAsync(HttpContext.RequestAborted) ?? 0;

        Summary = new ApprovalSummary
        {
            PendingApproval = pendingApproval,
            ApprovedCurrMonth = approvedCurrMonth,
            OnLeaveToday = onLeaveToday,
            AverageApprovalTime = (decimal)averageApprovalTime,
        };
    }

    // =========================================================
    // LOAD LEAVE CALENDAR — CURRENT COMPANY, OPTIONALLY NARROWED TO ONE BRANCH
    // =========================================================

    private async Task LoadLeaveCalendar(long companyId, long? branchId)
    {
        LeaveEntries = new List<LeaveEntry>();

        // Accounts linked to active employees of this company only (never another company),
        // limited to one branch of the company when a branch is selected.
        var employees = _context
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.DeletedAt == null);

        if (branchId.HasValue)
            employees = employees.Where(e => e.BranchId == branchId.Value);

        var calendarUserIds =
            from account in _context.Users.AsNoTracking()
            join employee in employees on account.EmployeeId equals (long?)employee.Id
            select account.Id.ToString();
        var today = DateTime.Today;
        var start = new DateTime(today.Year, today.Month, 1);
        var next = start.AddMonths(1);
        var approvedLeaves = await _context.LeaveApplications.AsNoTracking()
            .Where(row => row.Status == "Approved" && calendarUserIds.Contains(row.UserId)
                && (row.CompanyId == null || row.CompanyId == companyId)
                && row.FromDate < next && row.ToDate >= start)
            .OrderBy(row => row.FromDate)
            .Select(row => new { row.FromDate, row.ToDate, row.EmployeeName, row.LeaveType })
            .ToListAsync(HttpContext.RequestAborted);

        foreach (var leave in approvedLeaves)
        {
            var currentDate = leave.FromDate < start ? start : leave.FromDate.Date;
            var endDate = leave.ToDate >= next ? next.AddDays(-1) : leave.ToDate.Date;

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
        if (!await LeaveAccessAsync(approval: false)) return Forbid();
        var companyId = _currentCompanyContext.RequireCompanyId();
        var companyUserIds = CompanyUserIds(companyId);

        var application = await _context.LeaveApplications.FirstOrDefaultAsync(x =>
            x.Id == id && x.Status == "Pending" && companyUserIds.Contains(x.UserId) && (x.CompanyId == null || x.CompanyId == companyId)
        );

        if (application == null)
        {
            return NotFound();
        }

        var viaFlow = await TryDecideViaFlowAsync(application, true, null);
        if (viaFlow != null)
            return viaFlow;
        if (!await LeaveAccessAsync(approval: true)) return Forbid();

        var blocked = await BlockedDecisionAsync(application);
        if (blocked != null)
        {
            TempData["Error"] = blocked;
            return RedirectToPage();
        }

        var applicantEmployeeId = await _context
            .Users.Where(u => u.Id.ToString() == application.UserId)
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync();

        if (!applicantEmployeeId.HasValue)
        {
            TempData["Error"] = Loc.T(
                "Unable to determine the employee for this leave application."
            );
            return RedirectToPage();
        }

        var applicantEmployee = await _context.Employees.FirstOrDefaultAsync(e =>
            e.Id == applicantEmployeeId.Value && e.CompanyId == companyId
        );

        if (applicantEmployee == null)
        {
            TempData["Error"] = Loc.T(
                "Unable to determine the employee's company for this leave application."
            );
            return RedirectToPage();
        }

        await EnsureBalancesForApplicantAsync(application);
        var decisionError = await LeaveApprovalOutcomeHandler.ApplyApprovedLeaveAsync(
            _context, _workingCalendar, _years, application, applicantEmployee, HttpContext.RequestAborted);
        if (decisionError != null)
        {
            TempData["Error"] = decisionError;
            return RedirectToPage();
        }

        try { await _context.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException)
        {
            TempData["Error"] = Loc.T("The leave application or balance changed. Refresh and review it again.");
            return RedirectToPage();
        }

        TempData["Success"] = Loc.T(
            "Leave application for {0} approved successfully.",
            application.EmployeeName
        );

        return RedirectToPage();
    }

    // =========================================================
    // REJECT LEAVE APPLICATION
    // =========================================================

    public async Task<IActionResult> OnPostRejectAsync(int id, string? comment)
    {
        if (!await LeaveAccessAsync(approval: false)) return Forbid();
        var companyId = _currentCompanyContext.RequireCompanyId();
        var companyUserIds = CompanyUserIds(companyId);

        var application = await _context.LeaveApplications.FirstOrDefaultAsync(x =>
            x.Id == id && x.Status == "Pending" && companyUserIds.Contains(x.UserId) && (x.CompanyId == null || x.CompanyId == companyId)
        );

        if (application == null)
        {
            return NotFound();
        }

        var viaFlow = await TryDecideViaFlowAsync(application, false, comment);
        if (viaFlow != null)
            return viaFlow;
        if (!await LeaveAccessAsync(approval: true)) return Forbid();

        var blocked = await BlockedDecisionAsync(application);
        if (blocked != null)
        {
            TempData["Error"] = blocked;
            return RedirectToPage();
        }

        application.Status = "Rejected";
        application.ApproverComment = comment;
        application.ApprovedAt = DateTime.Now;

        try { await _context.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException)
        {
            TempData["Error"] = Loc.T("The leave application or balance changed. Refresh and review it again.");
            return RedirectToPage();
        }

        TempData["Success"] = Loc.T("Leave application rejected.");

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
