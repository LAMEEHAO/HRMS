using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Leave.MyLeave;

[Authorize]
public class LeaveModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly WorkingCalendarService _workingCalendar;
    private readonly ILeaveBalanceService _leaveBalances;
    private readonly ICurrentCompanyContext _currentCompany;
    private readonly ApprovalFlowService _approvals;
    private readonly LeaveCarryElectionService _carry;
    private readonly LeaveYearService _years;

    public LeaveModel(
        HrmsDbContext context,
        WorkingCalendarService workingCalendar,
        ILeaveBalanceService leaveBalances,
        ICurrentCompanyContext currentCompany,
        ApprovalFlowService approvals,
        LeaveCarryElectionService carry,
        LeaveYearService years
    )
    {
        _context = context;
        _workingCalendar = workingCalendar;
        _leaveBalances = leaveBalances;
        _currentCompany = currentCompany;
        _approvals = approvals;
        _carry = carry;
        _years = years;
    }

    // =====================================================
    // CURRENT EMPLOYEE (always inside the current company)
    // =====================================================

    // The signed-in account's employee, only when that employee belongs to the company currently
    // selected. Everything on this page (applications, balances, leave types, shift) is limited
    // to that company.
    private async Task<Employee?> GetCurrentEmployeeAsync(UserAccount? user)
    {
        if (user?.EmployeeId == null)
            return null;

        var companyId = _currentCompany.RequireCompanyId();

        return await _context
            .Employees.Include(x => x.Position)
            .FirstOrDefaultAsync(x =>
                x.Id == user.EmployeeId.Value && x.CompanyId == companyId && x.DeletedAt == null
            );
    }

    // =====================================================
    // SHIFT (drives how leave days are counted and deducted)
    // =====================================================
    public LeaveCarryElectionService.Window? CarryWindow { get; private set; }
    public string ShiftName { get; private set; } = "";

    public string ShiftSummary { get; private set; } = "";

    // JSON for the apply-leave form: working weekdays, holiday dates and rest day/holiday factors.
    public string ShiftJson { get; private set; } = "null";
    public Dictionary<int, ApprovalFlowRequest> PendingCancellations { get; private set; } = new();
    public Dictionary<int, ApprovalFlowRequest> RejectedCancellations { get; private set; } = new();
    public LeaveYearService.Period? CurrentLeavePeriod { get; private set; }

    private async Task LoadShiftAsync(Employee employee)
    {
        var pattern = await _workingCalendar.GetEmployeePatternAsync(employee.Id);

        var weekOrder = new[]
        {
            DayOfWeek.Monday,
            DayOfWeek.Tuesday,
            DayOfWeek.Wednesday,
            DayOfWeek.Thursday,
            DayOfWeek.Friday,
            DayOfWeek.Saturday,
            DayOfWeek.Sunday,
        };
        string Short(DayOfWeek d) => Loc.T(d.ToString()[..3]);
        var working = weekOrder.Where(pattern.IsWorkingWeekday).ToList();
        var rest = weekOrder.Where(d => !pattern.IsWorkingWeekday(d)).ToList();

        ShiftName = pattern.Source;
        ShiftSummary =
            Loc.T(
                "Working: {0}",
                working.Count == 0 ? Loc.T("none") : string.Join(", ", working.Select(Short))
            )
            + " · "
            + Loc.T(
                "Rest: {0}",
                rest.Count == 0 ? Loc.T("none") : string.Join(", ", rest.Select(Short))
            )
            + (pattern.ObservePublicHolidays ? " · " + Loc.T("Public holidays observed") : "");

        // Show the working time when every working day has the same start and end.
        var distinctTimes = working
            .Select(d => pattern.WorkingTimes.TryGetValue(d, out var t) ? t : null)
            .Distinct()
            .ToList();
        if (distinctTimes.Count == 1 && distinctTimes[0] != null)
            ShiftSummary += $" · {distinctTimes[0]}";

        // Holidays for this year and next, so the form can preview days without a round trip.
        var holidays = new List<string>();
        if (pattern.ObservePublicHolidays)
        {
            var state = await _context
                .Companies.AsNoTracking()
                .Where(c => c.Id == employee.CompanyId)
                .Select(c => c.State)
                .FirstOrDefaultAsync();
            var dates = await _workingCalendar.GetHolidayDatesAsync(
                employee.CompanyId,
                state,
                new DateTime(DateTime.Today.Year, 1, 1),
                new DateTime(DateTime.Today.Year + 1, 12, 31)
            );
            holidays = dates.OrderBy(d => d).Select(d => d.ToString("yyyy-MM-dd")).ToList();
        }

        ShiftJson = JsonSerializer.Serialize(
            new
            {
                working = working.Select(d => (int)d).ToArray(),
                holidays,
                restFactor = pattern.RestDayDeductionDays,
                holidayFactor = pattern.HolidayDeductionDays,
            }
        );
    }

    // =====================================================
    // PAGE PROPERTIES
    // =====================================================

    public string CurrentUserName { get; set; } = "";
    public string CurrentUserPosition { get; set; } = "";
    public List<LeaveApplication> MyLeaveApplications { get; set; } = new();

    public List<LeaveSummary> LeaveSummaries { get; set; } = new();
    public DateTime LeaveYearStart { get; private set; } = new(DateTime.Today.Year, 1, 1);
    public DateTime LeaveYearEnd { get; private set; } = new(DateTime.Today.Year, 12, 31);
    public int LeaveYearLabel { get; private set; } = DateTime.Today.Year;
    public List<LeaveType> LeaveTypes { get; set; } = new();
    public List<LeaveSummary> UnpaidLeaveSummaries { get; set; } = new();

    public List<LeaveSummary> OtherLeaveSummaries { get; set; } = new();

    // =====================================================
    // FORM BINDING PROPERTIES
    // =====================================================

    [BindProperty]
    public string LeaveType { get; set; } = "Annual Leave";

    [BindProperty]
    public string Duration { get; set; } = "Full day(s)";

    [BindProperty]
    public DateTime FromDate { get; set; } = DateTime.Today;

    [BindProperty]
    public DateTime ToDate { get; set; } = DateTime.Today;

    [BindProperty]
    public string Reason { get; set; } = "";

    [BindProperty]
    public IFormFile? Attachment { get; set; }

    // =====================================================
    // PAGE LOAD
    // =====================================================

    [BindProperty(SupportsGet = true, Name = "apply")]
    public bool OpenApplication { get; set; }

    public async Task OnGetAsync()
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return;
        }

        await LoadPageDataAsync(userId);
    }

    // =====================================================
    // SUBMIT LEAVE APPLICATION
    // =====================================================

    public async Task<IActionResult> OnPostAsync()
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Challenge();
        }

        var user = await _context.Users.FirstOrDefaultAsync(x => x.Id == userId);

        if (user == null)
        {
            return Unauthorized();
        }

        var employee = await GetCurrentEmployeeAsync(user);

        if (employee == null)
        {
            ModelState.AddModelError(
                "",
                Loc.T("Your employee record could not be found in the current company.")
            );
        }

        // =====================================================
        // 1. VALIDATE DATES
        // =====================================================

        if (ToDate < FromDate)
        {
            ModelState.AddModelError(
                "",
                Loc.T("The To date cannot be earlier than the From date.")
            );
        }

        // =====================================================
        // 2. CALCULATE NUMBER OF DAYS
        // =====================================================

        decimal days = 0m;
        var quantities = new Dictionary<int, decimal>();

        if (employee != null && ModelState.IsValid)
        {
            try
            {
                quantities = await _years.WorkingDaysByYearAsync(
                    _workingCalendar,
                    employee.CompanyId,
                    employee.Id,
                    FromDate,
                    ToDate,
                    Duration.Equals("Half day", StringComparison.OrdinalIgnoreCase),
                    HttpContext.RequestAborted
                );
                days = quantities.Values.Sum();

                if (days <= 0)
                {
                    ModelState.AddModelError(
                        "",
                        Loc.T(
                            "The selected date range contains no working days for your shift. Rest days and public holidays do not count as leave days."
                        )
                    );
                }
            }
            catch (InvalidOperationException ex)
            {
                ModelState.AddModelError("", ex.Message);
            }
        }
        // =====================================================
        // 3. VALIDATE REASON
        // =====================================================

        if (string.IsNullOrWhiteSpace(Reason))
        {
            ModelState.AddModelError("", Loc.T("Please enter a reason for your leave."));
        }

        var selectedLeaveType = employee is null
            ? null
            : await LeaveRequestBalances.FindTypeAsync(
                _context,
                employee.CompanyId,
                LeaveType,
                true,
                HttpContext.RequestAborted
            );

        if (selectedLeaveType == null)
            ModelState.AddModelError("", Loc.T("Select a valid leave type."));
        // =====================================================
        // 4. NOTICE AND SUPPORTING DOCUMENT (set on the leave type)
        // =====================================================

        if (selectedLeaveType != null)
        {
            if (selectedLeaveType.MinNoticeDays > 0)
            {
                var earliest = DateTime.Today.AddDays(selectedLeaveType.MinNoticeDays);
                if (FromDate.Date < earliest)
                {
                    ModelState.AddModelError(
                        "",
                        Loc.T(
                            "{0} needs at least {1} day(s) notice. The earliest start date is {2}.",
                            Loc.T(selectedLeaveType.Name),
                            selectedLeaveType.MinNoticeDays,
                            earliest.ToString("dd MMM yyyy")
                        )
                    );
                }
            }

            if (
                selectedLeaveType.RequiresAttachment
                && (Attachment == null || Attachment.Length == 0)
            )
            {
                ModelState.AddModelError(
                    "",
                    Loc.T(
                        "A supporting document is required for {0}.",
                        Loc.T(selectedLeaveType.Name)
                    )
                );
            }
        }

        // =====================================================
        // 5. CHECK USER & HR MANAGER
        // =====================================================

        var today = DateOnly.FromDateTime(DateTime.Today);
        var hrManagerId = employee is null
            ? null
            : await ApprovalRoles
                .ForCompany(_context, employee.CompanyId)
                .Where(role =>
                    (
                        role.Role.RoleCode == ApprovalFlowService.FallbackRoleCode
                        || role.Role.RoleCode == "SYSTEM_DEVELOPER"
                    )
                    && role.Role.IsActive
                    && role.Role.DeletedAt == null
                    && role.User.IsActive
                    && role.User.DeletedAt == null
                    && role.User.LockedAt == null
                    && role.UserId != userId
                    && role.ValidFrom <= today
                    && (role.ValidUntil == null || role.ValidUntil >= today)
                )
                .OrderBy(role => role.Role.RoleCode == ApprovalFlowService.FallbackRoleCode ? 0 : 1)
                .ThenBy(role => role.UserId)
                .Select(role => (long?)role.UserId)
                .FirstOrDefaultAsync(HttpContext.RequestAborted);

        var upload = await ClaimReceipts.ReadAsync(Attachment);
        if (upload.Error is not null)
            ModelState.AddModelError(nameof(Attachment), Loc.T(upload.Error));
        if (employee != null && selectedLeaveType != null && ModelState.IsValid)
        {
            foreach (var (year, requested) in quantities)
            {
                await _leaveBalances.EnsureBalancesAsync(
                    employee.Id,
                    year,
                    HttpContext.RequestAborted
                );
                var balances = await _leaveBalances.GetBalancesAsync(
                    employee.Id,
                    year,
                    HttpContext.RequestAborted
                );
                var balance = balances.FirstOrDefault(row =>
                    row.LeaveTypeId == selectedLeaveType.LeaveTypeID
                );
                var limited = selectedLeaveType.IsPaid || selectedLeaveType.DefaultDays > 0;
                if (limited && (balance == null || requested > balance.RemainingDays))
                    ModelState.AddModelError(
                        "",
                        Loc.T(
                            "Insufficient {0} balance for leave year {1}.",
                            selectedLeaveType.Name,
                            year
                        )
                    );
            }
        }

        // =====================================================
        // IF VALIDATION FAILS
        // =====================================================

        if (!ModelState.IsValid)
        {
            await LoadPageDataAsync(userId);
            return Page();
        }

        // =====================================================
        // CREATE LEAVE APPLICATION
        // =====================================================

        var application = new LeaveApplication
        {
            UserId = user.Id.ToString(),

            EmployeeName = employee?.FullName ?? user.Email,

            EmployeeInitials = GetInitials(employee?.FullName ?? user.Email),

            EmployeePosition = employee?.Position?.PositionTitle ?? "",

            ApproverUserId = hrManagerId?.ToString() ?? "",

            LeaveType = LeaveType,

            Duration = Duration,

            FromDate = FromDate,

            ToDate = ToDate,

            Days = days,

            CompanyId = employee?.CompanyId,

            Reason = Reason.Trim(),

            Status = "Pending",

            AttachmentPath = null,

            SubmittedAt = DateTime.Now,
        };

        // The application and its approval chain are saved together. A request that matches no
        // approval flow gets a default one-level approval by the HR Manager (or System Developer
        // when nobody holds HR Manager).
        var applicantUserId = user.Id;
        var applicantEmployeeId = employee!.Id;
        var approvalCompanyId = employee.CompanyId;
        var followsFlow = false;

        string? attachmentPath = null;
        try
        {
            await _context
                .Database.CreateExecutionStrategy()
                .ExecuteAsync(async () =>
                {
                    _context.ChangeTracker.Clear();
                    await using var transaction = await _context.Database.BeginTransactionAsync();

                    _context.LeaveApplications.Add(application);
                    await _context.SaveChangesAsync();

                    var request = await _approvals.StartAsync(
                        new ApprovalStartInput(
                            approvalCompanyId,
                            ApprovalProcess.Leave,
                            application.Id,
                            applicantUserId,
                            applicantEmployeeId,
                            application.LeaveType,
                            application.Days,
                            $"{application.LeaveType}: {application.Days:0.#} day(s), "
                                + $"{application.FromDate:dd/MM/yyyy} - {application.ToDate:dd/MM/yyyy}"
                        )
                    );
                    followsFlow = request?.FlowId != null;
                    if (request?.FlowId == null && hrManagerId == null)
                        throw new NoLeaveApproverException();
                    if (upload.Bytes != null && upload.Ext != null)
                    {
                        attachmentPath ??= await ClaimReceipts.SavePrivateAsync(
                            HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>(),
                            "leave",
                            approvalCompanyId,
                            upload.Bytes,
                            upload.Ext
                        );
                        application.AttachmentPath = attachmentPath;
                    }
                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();
                });
        }
        catch (NoLeaveApproverException)
        {
            _context.ChangeTracker.Clear();
            ModelState.AddModelError(
                "",
                Loc.T(
                    "No approver (HR Manager or System Developer) is available to receive this application."
                )
            );
            await LoadPageDataAsync(userId);
            return Page();
        }

        TempData["Success"] = followsFlow
            ? Loc.T(
                "Leave application submitted. It needs approval from more than one person, in order."
            )
            : Loc.T("Leave application submitted successfully.");

        return RedirectToPage();
    }

    // =====================================================
    // LOAD ALL PAGE DATA
    // =====================================================
    public async Task<IActionResult> OnPostCancelAsync(
        int id,
        [FromServices] IHrmsAuditWriter audit,
        CancellationToken ct
    )
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Challenge();
        var user = await _context.Users.SingleOrDefaultAsync(
            x => x.Id == userId && x.IsActive && x.DeletedAt == null && x.LockedAt == null,
            ct
        );
        var employee = await GetCurrentEmployeeAsync(user);
        if (employee is not { IsActive: true })
            return Forbid();

        try
        {
            return await _context
                .Database.CreateExecutionStrategy()
                .ExecuteAsync<IActionResult>(async () =>
                {
                    await using var tx =
                        _context.Database.CurrentTransaction == null
                            ? await _context.Database.BeginTransactionAsync(
                                System.Data.IsolationLevel.Serializable,
                                ct
                            )
                            : null;
                    var application = await _context.LeaveApplications.SingleOrDefaultAsync(
                        a =>
                            a.Id == id
                            && a.UserId == userId.ToString()
                            && (a.CompanyId == null || a.CompanyId == employee.CompanyId),
                        ct
                    );
                    if (application == null)
                        return NotFound();
                    if (application.Status == "Cancelled")
                        return RedirectToPage();
                    if (application.Status is not ("Pending" or "Approved"))
                        return BadRequest();

                    var priorStatus = application.Status;
                    if (priorStatus == "Approved")
                    {
                        if (
                            await _approvals.HasPendingRequestAsync(
                                ApprovalProcess.LeaveCancellation,
                                id,
                                ct
                            )
                        )
                        {
                            TempData["LeaveCancellationError"] = Loc.T(
                                "A cancellation request for this leave is already waiting for approval."
                            );
                            return RedirectToPage();
                        }

                        var approverId = await OriginalApproverAsync(application, ct);
                        await _approvals.StartAsync(
                            new ApprovalStartInput(
                                employee.CompanyId,
                                ApprovalProcess.LeaveCancellation,
                                id,
                                userId,
                                employee.Id,
                                application.LeaveType,
                                application.Days,
                                $"Cancel approved {application.LeaveType}: {application.FromDate:dd/MM/yyyy} - {application.ToDate:dd/MM/yyyy}",
                                approverId
                            ),
                            ct
                        );

                        audit.Record(
                            "LeaveApplication",
                            AuditAction.Update,
                            id,
                            "Cancellation of approved leave requested.",
                            new { companyId = employee.CompanyId, requestedApprover = approverId }
                        );
                        await _context.SaveChangesAsync(ct);
                        if (tx != null)
                            await tx.CommitAsync(ct);
                        TempData["LeaveCancellationSuccess"] = Loc.T(
                            "Cancellation requested. It needs approval from the person who approved this leave."
                        );
                        return RedirectToPage();
                    }
                    await _approvals.CancelAsync(ApprovalProcess.Leave, id, ct); // pending leave: cancel straight away

                    application.Status = "Cancelled";
                    audit.Record(
                        "LeaveApplication",
                        AuditAction.Update,
                        id,
                        "Leave application cancelled.",
                        new
                        {
                            companyId = employee.CompanyId,
                            before = new { Status = priorStatus },
                            after = new { application.Status },
                        }
                    );
                    await _context.SaveChangesAsync(ct);
                    if (tx != null)
                        await tx.CommitAsync(ct);
                    TempData["LeaveCancellationSuccess"] = Loc.T("Leave cancelled.");
                    return RedirectToPage();
                });
        }
        catch (DbUpdateConcurrencyException)
        {
            TempData["LeaveCancellationError"] = Loc.T(
                "The leave request changed. Refresh the page and try again."
            );
            return RedirectToPage();
        }
    }

    public async Task<IActionResult> OnPostElectCarryAsync(int leaveTypeId, string? choice)
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Challenge();
        var user = await _context.Users.FirstOrDefaultAsync(x => x.Id == userId);
        var employee = await GetCurrentEmployeeAsync(user);
        if (employee == null)
            return Forbid();

        var result = await _carry.ElectAsync(
            employee.CompanyId,
            employee.Id,
            userId,
            leaveTypeId,
            choice
        );
        TempData["CarryOk"] = result.Ok;
        TempData["CarryMessage"] = result.Message;
        return RedirectToPage();
    }

    private sealed class NoLeaveApproverException : Exception;

    private async Task LoadPageDataAsync(long userId)
    {
        var user = await _context.Users.FirstOrDefaultAsync(x => x.Id == userId);

        long? companyId = null;

        if (user != null)
        {
            var employee = await GetCurrentEmployeeAsync(user);

            if (employee != null)
            {
                companyId = employee.CompanyId;
                var period = await _years.GetPeriodAsync(employee.CompanyId, DateTime.Today);
                LeaveYearLabel = period.Label;
                LeaveYearStart = period.Start;
                LeaveYearEnd = period.End;
                await _leaveBalances.EnsureBalancesAsync(employee.Id, period.Label);
                CarryWindow = await _carry.GetAsync(employee.CompanyId, employee.Id);

                await LoadShiftAsync(employee);
            }

            CurrentUserName = employee?.FullName ?? user.Email;
            CurrentUserPosition = employee?.Position?.PositionTitle;
        }

        await LoadLeaveSummaryAsync(userId);

        var userIdText = userId.ToString();

        // Only leave applied for in the employee's current company. Rows saved before the
        // company was recorded (CompanyId null) belong to the employee's current company.
        if (companyId.HasValue)
        {
            CurrentLeavePeriod = await _years.GetPeriodAsync(companyId.Value, DateTime.Today);

            MyLeaveApplications = await _context
                .LeaveApplications.Where(x =>
                    x.UserId == userIdText
                    && (x.CompanyId == null || x.CompanyId == companyId.Value)
                    && x.FromDate <= CurrentLeavePeriod.End
                    && x.ToDate >= CurrentLeavePeriod.Start
                )
                .OrderByDescending(x => x.SubmittedAt)
                .ToListAsync();
        }
        else
        {
            MyLeaveApplications = new List<LeaveApplication>();
        }

        PendingCancellations = new();
        if (companyId.HasValue && MyLeaveApplications.Count > 0)
        {
            var requests = await _approvals.GetRequestsAsync(
                companyId.Value,
                ApprovalProcess.LeaveCancellation,
                MyLeaveApplications.Select(a => (long)a.Id).ToList()
            );
            PendingCancellations = requests
                .Where(kv => kv.Value.Status == ApprovalStatuses.Pending)
                .ToDictionary(kv => (int)kv.Key, kv => kv.Value);
        }

        // Only active leave types belonging to this employee's company.
        LeaveTypes = companyId.HasValue
            ? await _context
                .LeaveTypes.Where(x => x.CompanyId == companyId.Value && x.IsActive)
                .OrderBy(x => x.Name)
                .ToListAsync()
            : new List<LeaveType>();
    }

    // =====================================================
    // LOAD ACTUAL LEAVE BALANCES
    // =====================================================
    private async Task LoadLeaveSummaryAsync(long userId, int? year = null)
    {
        var user = await _context.Users.FirstOrDefaultAsync(x => x.Id == userId);

        if (user == null || user.EmployeeId == null)
        {
            LeaveSummaries = new List<LeaveSummary>();
            UnpaidLeaveSummaries = new List<LeaveSummary>();
            OtherLeaveSummaries = new List<LeaveSummary>();
            return;
        }

        var employee = await GetCurrentEmployeeAsync(user);

        if (employee == null)
        {
            LeaveSummaries = new List<LeaveSummary>();
            UnpaidLeaveSummaries = new List<LeaveSummary>();
            OtherLeaveSummaries = new List<LeaveSummary>();
            return;
        }

        int balanceYear =
            year ?? (await _years.GetPeriodAsync(employee.CompanyId, DateTime.Today)).Label;

        // =========================================================
        // 1. GET ALL ACTIVE LEAVE TYPES
        // =========================================================

        var activeLeaveTypes = await _context
            .LeaveTypes.AsNoTracking()
            .Where(x => x.CompanyId == employee.CompanyId && x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync();

        // =========================================================
        // 2. GET EMPLOYEE BALANCES
        // =========================================================

        var balances = await _leaveBalances.GetBalancesAsync(employee.Id, balanceYear);

        // =========================================================
        // 3. CREATE SUMMARY FOR EACH LEAVE TYPE
        // =========================================================

        LeaveSummaries = activeLeaveTypes
            .Select(type =>
            {
                var balance = balances.FirstOrDefault(b => b.LeaveTypeId == type.LeaveTypeID);

                decimal totalDays = balance?.TotalDays ?? 0m;
                decimal remaining = balance?.RemainingDays ?? totalDays;

                if (remaining < 0m)
                    remaining = 0m;

                return new LeaveSummary
                {
                    LeaveType = type.Name,

                    Entitlement = totalDays,

                    Remaining = remaining,

                    IsPaid = type.IsPaid,

                    IsStandardLeave = type.IsStandardLeave,

                    ColorCode = type.ColorCode,
                };
            })
            .ToList();

        // =========================================================
        // 4. GROUP ALL UNPAID LEAVE TYPES
        // =========================================================

        UnpaidLeaveSummaries = LeaveSummaries.Where(x => !x.IsPaid).ToList();

        // =========================================================
        // 5. GROUP OTHER PAID LEAVE TYPES
        // =========================================================

        OtherLeaveSummaries = LeaveSummaries.Where(x => x.IsPaid && !x.IsStandardLeave).ToList();
    }

    // =====================================================
    // GET INITIALS
    // =====================================================
    private static string GetInitials(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return "U";
        }

        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 1)
        {
            return parts[0][0].ToString().ToUpper();
        }

        return $"{parts[0][0]}{parts[^1][0]}".ToUpper();
    }

    private async Task<long?> OriginalApproverAsync(
        LeaveApplication application,
        CancellationToken ct
    )
    {
        var request = await _context
            .ApprovalFlowRequests.AsNoTracking()
            .Include(r => r.Steps)
            .Where(r =>
                r.ProcessCode == ApprovalProcess.Leave
                && r.EntityId == application.Id
                && r.Status == ApprovalStatuses.Approved
            )
            .OrderByDescending(r => r.Id)
            .FirstOrDefaultAsync(ct);

        // With several levels, the last level's approver is the one who completed the approval.
        var last = request
            ?.Steps.Where(s => s.Status == ApprovalStatuses.Approved && s.DecidedByUserId != null)
            .OrderByDescending(s => s.LevelOrder)
            .FirstOrDefault();
        if (last?.DecidedByUserId is long id)
            return id;

        // Older leave with no approval record: use the approver recorded on the application.
        return long.TryParse(application.ApproverUserId, out var legacy) ? legacy : null;
    }
}

// =========================================================
// LEAVE SUMMARY CLASS
// =========================================================

public class LeaveSummary
{
    public decimal Remaining { get; set; }
    public decimal Entitlement { get; set; }
    public string LeaveType { get; set; } = "";
    public bool IsPaid { get; set; }
    public bool IsStandardLeave { get; set; }
    public string? ColorCode { get; set; }
    public string CssClass { get; set; } = "";
    public string ProgressCss { get; set; } = "";
    public string Icon { get; set; } = "";
    public decimal Percentage
    {
        get
        {
            if (Entitlement <= 0)
                return 0;
            var percentage = (Remaining / Entitlement) * 100;
            if (percentage > 100)
                percentage = 100;
            if (percentage < 0)
                percentage = 0;
            return percentage;
        }
    }
}
