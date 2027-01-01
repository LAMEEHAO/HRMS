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

    // Application id -> the approver being covered, when the signed-in user decides as their backup.
    public Dictionary<int, string> DecidingAsBackup { get; private set; } = new();

    public LeaveApprovalsModel(
        HrmsDbContext context,
        ILeaveBalanceService leaveBalances,
        WorkingCalendarService workingCalendar,
        ICurrentCompanyContext currentCompanyContext,
        ApprovalFlowService approvals,
        LeaveYearService years
    )
    {
        _context = context;
        _leaveBalances = leaveBalances;
        _workingCalendar = workingCalendar;
        _currentCompanyContext = currentCompanyContext;
        _approvals = approvals;
        _years = years;
    }

    // Leave that matches an approval flow (Approval Setup) is decided here level by level through
    // the same approval engine My Approvals uses: only the current level's approver can act, and
    // the leave is approved (balance updated) only when the last level approves. Leave with no
    // matching flow keeps the single-step approve / reject below.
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

    public sealed record CancellationRow(ApprovalFlowRequest Request, LeaveApplication Application);

    public List<CancellationRow> CancellationRows { get; private set; } = new();
    public HashSet<long> CancellationCanDecide { get; private set; } = new();
    public HashSet<long> CancellationDecidedEarlier { get; private set; } = new();
    public Dictionary<long, string> CancellationAsBackup { get; private set; } = new();

    private async Task LoadCancellationsAsync(long companyId, List<string> companyUserIds)
    {
        var ct = HttpContext.RequestAborted;
        CancellationRows = new();
        CancellationCanDecide = new();
        CancellationDecidedEarlier = new();
        CancellationAsBackup = new();

        var requests = await _context
            .ApprovalFlowRequests.AsNoTracking()
            .Include(r => r.Steps)
            .Where(r =>
                r.CompanyId == companyId
                && r.ProcessCode == ApprovalProcess.LeaveCancellation
                && r.Status == ApprovalStatuses.Pending
            )
            .OrderBy(r => r.SubmittedAt)
            .ToListAsync(ct);
        if (requests.Count == 0)
            return;

        var ids = requests.Select(r => (int)r.EntityId).ToList();
        var applications = await _context
            .LeaveApplications.AsNoTracking()
            .Where(a =>
                ids.Contains(a.Id) && a.Status == "Approved" && companyUserIds.Contains(a.UserId)
            )
            .ToDictionaryAsync(a => a.Id, ct);
        await FillMissingPositionsAsync(applications.Values);

        ApproverContext? me = null;
        if (long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            me = await _approvals.GetContextAsync(userId, ct, companyId);

        foreach (var request in requests)
        {
            if (!applications.TryGetValue((int)request.EntityId, out var application))
                continue;

            request.Steps = request.Steps.OrderBy(s => s.LevelOrder).ToList();
            CancellationRows.Add(new CancellationRow(request, application));

            var step = request.Steps.FirstOrDefault(s => s.LevelOrder == request.CurrentLevel);
            if (step == null || me == null)
                continue;

            if (ApprovalFlowService.DecidedEarlierLevel(request, step, userId))
                CancellationDecidedEarlier.Add(request.Id);
            else if (ApprovalFlowService.CanAct(me, request, step))
            {
                CancellationCanDecide.Add(request.Id);
                if (
                    step.AssignedUserId is long assigned
                    && me.BackupForUserIds?.Contains(assigned) == true
                )
                    CancellationAsBackup[request.Id] = step.AssignedLabel;
            }
        }
    }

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

    public Dictionary<int, List<(int Year, decimal Remaining)>> BalancesAfter { get; } = new();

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

    public sealed record LeaveYearTag(int Label, string Relation, DateTime From, DateTime To);

    // Application id -> leave year(s) its dates fall in.
    public Dictionary<int, List<LeaveYearTag>> LeaveYearTags { get; } = new();
    public int CurrentLeaveLabel { get; private set; }
    public string SelectedBranchName =>
        SelectedBranchId.HasValue
            ? Branches.FirstOrDefault(b => b.Id == SelectedBranchId.Value)?.SiteName
                ?? Loc.T("Selected branch")
            : Loc.T("All branches");

    public List<BranchSite> Branches { get; set; } = new();

    // =========================================================
    // PAGE LOAD
    // =========================================================

    public bool CanApproveLeave { get; private set; }

    private Task<bool> HasAccessAsync(bool decide) =>
        PayrollPageAccess.HasAsync(
            HttpContext.RequestServices?.GetService<INavigationPermissionService>(),
            User,
            "leave-approval",
            access =>
                (access.IsSystemAccount || access.DataScope is "COMPANY" or "ORGANIZATION")
                && (!decide || access.CanApprove),
            HttpContext.RequestAborted,
            "HR_MANAGER",
            "SUPER_ADMIN",
            "SYSTEM_DEVELOPER"
        );

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await HasAccessAsync(false))
            return Forbid();
        CanApproveLeave = await HasAccessAsync(true);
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
        var companyUserIds = await GetCompanyUserIdsAsync(companyId);

        await LoadApprovalSummary(companyId, companyUserIds);

        await LoadLeaveCalendar(companyId, SelectedBranchId);

        // -----------------------------------------------------
        // LOAD PENDING APPLICATIONS (current company only)
        // -----------------------------------------------------

        LeaveApplications = await _context
            .LeaveApplications.AsNoTracking()
            .Where(x =>
                x.Status == "Pending"
                && companyUserIds.Contains(x.UserId)
                && (x.CompanyId == null || x.CompanyId == companyId)
            )
            .OrderByDescending(x => x.SubmittedAt)
            .ToListAsync();

        await FillMissingPositionsAsync(LeaveApplications);

        LeaveTypes = await _context
            .LeaveTypes.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync();

        // -----------------------------------------------------
        // CALCULATE BALANCE AFTER FOR EACH APPLICATION
        // -----------------------------------------------------

        await LoadFlowsAsync(companyId);

        await LoadCancellationsAsync(companyId, companyUserIds);

        await LoadLeaveYearTagsAsync(companyId);

        await LoadBalanceAfter(companyId);
        return Page();
    }

    // Applications submitted before the position was stored have an empty EmployeePosition.
    // Fill it in from the employee's current position so the page never shows a blank.
    public Task<IActionResult> OnPostApproveCancellationAsync(long requestId, string? comment) =>
        DecideCancellationAsync(requestId, true, comment);

    public Task<IActionResult> OnPostRejectCancellationAsync(long requestId, string? comment) =>
        DecideCancellationAsync(requestId, false, comment);

    private async Task<IActionResult> DecideCancellationAsync(
        long requestId,
        bool approve,
        string? comment
    )
    {
        if (!await HasAccessAsync(true))
            return Forbid();
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();

        var companyId = _currentCompanyContext.RequireCompanyId();
        var request = await _context
            .ApprovalFlowRequests.AsNoTracking()
            .FirstOrDefaultAsync(r =>
                r.Id == requestId
                && r.CompanyId == companyId
                && r.ProcessCode == ApprovalProcess.LeaveCancellation
            );
        if (request == null)
            return NotFound();

        // The leave must belong to this company, like every other decision on this page.
        var applicationId = (int)request.EntityId;
        var companyUserIds = await GetCompanyUserIdsAsync(companyId);
        var belongs = await _context.LeaveApplications.AnyAsync(a =>
            a.Id == applicationId && companyUserIds.Contains(a.UserId)
        );
        if (!belongs)
            return NotFound();

        var result = await _approvals.DecideAsync(companyId, requestId, userId, approve, comment);
        TempData[result.Success ? "Success" : "Error"] = result.Message;
        return RedirectToPage();
    }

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
    private async Task<List<string>> GetCompanyUserIdsAsync(long companyId)
    {
        return await (
            from account in _context.Users.AsNoTracking()
            join employee in _context.Employees.AsNoTracking()
                on account.EmployeeId equals (long?)employee.Id
            where employee.CompanyId == companyId && employee.DeletedAt == null
            select account.Id.ToString()
        ).ToListAsync();
    }

    private async Task LoadLeaveYearTagsAsync(long companyId)
    {
        var ct = HttpContext.RequestAborted;
        var current = await _years.GetPeriodAsync(companyId, DateTime.Today, ct);
        CurrentLeaveLabel = current.Label;
        var nextStart = current.End.Date.AddDays(1);

        foreach (var application in LeaveApplications)
        {
            var parts = await _years.SplitAsync(
                companyId,
                application.FromDate,
                application.ToDate,
                ct
            );
            LeaveYearTags[application.Id] = parts
                .Select(p => new LeaveYearTag(
                    p.Period.Label,
                    p.Period.End.Date < current.Start.Date ? "Previous"
                        : p.Period.Start.Date == nextStart ? "Next"
                        : p.Period.Start.Date > nextStart ? "Later"
                        : "Current",
                    p.From,
                    p.To
                ))
                .ToList();
        }
    }

    private async Task LoadBalanceAfter(long companyId)
    {
        var ct = HttpContext.RequestAborted;
        var applicantIds = LeaveApplications
            .Select(application => application.UserId)
            .Distinct()
            .ToArray();
        if (applicantIds.Length == 0)
            return;
        var employees = await (
            from account in _context.Users.AsNoTracking()
            join employee in _context.Employees.AsNoTracking()
                on account.EmployeeId equals (long?)employee.Id
            where
                applicantIds.Contains(account.Id.ToString())
                && employee.CompanyId == companyId
                && employee.IsActive
                && employee.DeletedAt == null
            select new { UserId = account.Id.ToString(), EmployeeId = employee.Id }
        ).ToDictionaryAsync(row => row.UserId, row => row.EmployeeId, ct);

        var employeeIds = employees.Values.Distinct().ToArray();
        var balances = await _context
            .LeaveBalances.AsNoTracking()
            .Include(row => row.LeaveType)
            .Where(row => employeeIds.Contains(row.EmployeeID))
            .ToListAsync(ct);
        foreach (var leave in LeaveApplications)
        {
            if (!employees.TryGetValue(leave.UserId, out var employeeId))
                continue;
            Dictionary<int, decimal> requested;
            try
            {
                requested = await _years.WorkingDaysByYearAsync(
                    _workingCalendar,
                    companyId,
                    employeeId,
                    leave.FromDate,
                    leave.ToDate,
                    leave.Duration.Equals("Half day", StringComparison.OrdinalIgnoreCase),
                    ct
                );
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            var after = new List<(int Year, decimal Remaining)>();
            foreach (var (year, days) in requested.OrderBy(pair => pair.Key))
            {
                var balance = balances.FirstOrDefault(row =>
                    row.EmployeeID == employeeId
                    && row.Year == year
                    && string.Equals(
                        row.LeaveType?.Name,
                        leave.LeaveType,
                        StringComparison.OrdinalIgnoreCase
                    )
                );
                if (balance != null)
                    after.Add((year, balance.TotalDays - balance.UsedDays - days));
            }
            if (after.Count == requested.Count && after.Count > 0)
                BalancesAfter[leave.Id] = after;
        }
    }

    // =========================================================
    // FIND MATCHING LEAVE BALANCE
    // =========================================================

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

    // =========================================================
    // LOAD APPROVAL SUMMARY
    // =========================================================

    private async Task LoadApprovalSummary(long companyId, List<string> companyUserIds)
    {
        var today = DateTime.Today;

        // Define start and end of the current month
        var startOfMonth = new DateTime(today.Year, today.Month, 1);
        var startOfNextMonth = startOfMonth.AddMonths(1);

        // 1. Pending Approval Count
        var pendingApproval = await _context.LeaveApplications.CountAsync(x =>
            x.Status == "Pending"
            && companyUserIds.Contains(x.UserId)
            && (x.CompanyId == null || x.CompanyId == companyId)
        );

        // 2. Approved Applications in the Current Month (Status = "Approved" AND FromDate in current month)
        var approvedCurrMonth = await _context.LeaveApplications.CountAsync(x =>
            x.Status == "Approved"
            && companyUserIds.Contains(x.UserId)
            && (x.CompanyId == null || x.CompanyId == companyId)
            && x.FromDate >= startOfMonth
            && x.FromDate < startOfNextMonth
        );

        // 3. Employees On Leave Today
        var onLeaveToday = await _context.LeaveApplications.CountAsync(x =>
            x.Status == "Approved"
            && companyUserIds.Contains(x.UserId)
            && (x.CompanyId == null || x.CompanyId == companyId)
            && x.FromDate.Date <= today
            && x.ToDate.Date >= today
        );

        // 4. Average Approval Time (in days)
        var approvedApplications = await _context
            .LeaveApplications.Where(x =>
                x.Status == "Approved"
                && x.ApprovedAt.HasValue
                && companyUserIds.Contains(x.UserId)
                && (x.CompanyId == null || x.CompanyId == companyId)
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

        LeaveEntries = await LeaveCoverage.ReadAsync(
            _context,
            _workingCalendar,
            companyId,
            employees,
            (date, leave) =>
                new LeaveEntry
                {
                    Date = date,
                    EmployeeName = leave.EmployeeName,
                    LeaveType = leave.LeaveType,
                    ShortCode = GetLeaveShortCode(leave.LeaveType),
                },
            HttpContext.RequestAborted
        );
    }

    // =========================================================
    // APPROVE LEAVE APPLICATION & CHECK BALANCE
    // =========================================================

    public async Task<IActionResult> OnPostApproveAsync(int id)
    {
        if (!await HasAccessAsync(true))
            return Forbid();
        var companyId = _currentCompanyContext.RequireCompanyId();
        var application = await FindApplicationAsync(companyId, id, true);
        if (application == null)
            return NotFound();
        var viaFlow = await TryDecideViaFlowAsync(application, true, null);
        if (viaFlow != null)
            return viaFlow;

        var blocked = await BlockedDecisionAsync(application);
        if (blocked != null)
            return DecisionError(blocked);
        var employee = await (
            from account in _context.Users
            join person in _context.Employees on account.EmployeeId equals (long?)person.Id
            where
                account.Id.ToString() == application.UserId
                && person.CompanyId == companyId
                && person.DeletedAt == null
                && person.IsActive
            select person
        ).SingleOrDefaultAsync(HttpContext.RequestAborted);
        if (employee == null)
            return NotFound();

        var ct = HttpContext.RequestAborted;
        foreach (
            var part in await _years.SplitAsync(
                companyId,
                application.FromDate,
                application.ToDate,
                ct
            )
        )
            await _leaveBalances.EnsureBalancesAsync(employee.Id, part.Period.Label, ct);
        var error = await LeaveRequestBalances.ApplyAsync(
            _context,
            _years,
            _workingCalendar,
            application,
            employee,
            ct
        );
        if (error != null)
            return DecisionError(error);

        application.Status = "Approved";
        application.ApprovedAt = DateTime.Now;
        return await SaveDecisionAsync(Loc.T("Leave application approved successfully."));
    }

    private async Task<LeaveApplication?> FindApplicationAsync(long companyId, int id, bool pending)
    {
        var users = await GetCompanyUserIdsAsync(companyId);
        return await _context.LeaveApplications.FirstOrDefaultAsync(
            row =>
                row.Id == id
                && (!pending || row.Status == "Pending")
                && users.Contains(row.UserId)
                && (row.CompanyId == null || row.CompanyId == companyId),
            HttpContext.RequestAborted
        );
    }

    public async Task<IActionResult> OnGetAttachmentAsync(
        int id,
        [FromServices] IWebHostEnvironment env
    )
    {
        if (!await HasAccessAsync(false))
            return Forbid();
        var companyId = _currentCompanyContext.RequireCompanyId();
        var application = await FindApplicationAsync(companyId, id, false);
        var file = LeaveAttachments.Resolve(env, companyId, application?.AttachmentPath);
        if (file == null || !System.IO.File.Exists(file))
            return NotFound();
        return PhysicalFile(file, ClaimReceipts.ContentType(file), Path.GetFileName(file));
    }

    private IActionResult DecisionError(string message)
    {
        TempData["Error"] = message;
        return RedirectToPage();
    }

    private async Task<IActionResult> SaveDecisionAsync(string success)
    {
        try
        {
            await _context.SaveChangesAsync(HttpContext.RequestAborted);
        }
        catch (DbUpdateConcurrencyException)
        {
            return DecisionError(
                Loc.T("This request or its balance changed. Refresh and try again.")
            );
        }
        TempData["Success"] = success;
        return RedirectToPage();
    }

    // =========================================================
    // REJECT LEAVE APPLICATION
    // =========================================================

    public async Task<IActionResult> OnPostRejectAsync(int id, string? comment)
    {
        if (!await HasAccessAsync(true))
            return Forbid();
        var companyId = _currentCompanyContext.RequireCompanyId();
        var application = await FindApplicationAsync(companyId, id, true);

        if (application == null)
        {
            return NotFound();
        }

        var viaFlow = await TryDecideViaFlowAsync(application, false, comment);
        if (viaFlow != null)
            return viaFlow;

        var blocked = await BlockedDecisionAsync(application);
        if (blocked != null)
        {
            TempData["Error"] = blocked;
            return RedirectToPage();
        }

        if (string.IsNullOrWhiteSpace(comment))
            return DecisionError(Loc.T("Enter a reason when rejecting."));
        if (comment.Trim().Length > 1000)
            return DecisionError(Loc.T("The rejection reason must be at most 1000 characters."));

        application.Status = "Rejected";
        application.ApproverComment = comment.Trim();
        application.ApprovedAt = DateTime.Now;

        return await SaveDecisionAsync(Loc.T("Leave application rejected."));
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