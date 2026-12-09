using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Leave.MyLeave;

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

        if (employee != null && user != null)
        {
            await _leaveBalances.EnsureBalancesAsync(employee.Id, FromDate.Year);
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

        if (employee != null)
        {
            try
            {
                days = await _workingCalendar.CalculateLeaveDaysForEmployeeAsync(
                    employee.Id,
                    FromDate,
                    ToDate,
                    Duration.Equals("Half day", StringComparison.OrdinalIgnoreCase),
                    HttpContext.RequestAborted
                );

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

        var selectedLeaveType = await _context
            .LeaveTypes.AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.IsActive
                && x.Name == LeaveType
                && (employee == null || x.CompanyId == null || x.CompanyId == employee.CompanyId)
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

        var hrManager = await _context.Users.Where(x => x.IsActive).FirstOrDefaultAsync();

        if (hrManager == null)
        {
            ModelState.AddModelError(
                "",
                Loc.T("No HR manager is available to receive this application.")
            );
        }

        // =====================================================
        // 6. CHECK LEAVE BALANCE
        // =====================================================

        await LoadLeaveSummaryAsync(userId, FromDate.Year);

        var currentLeaveSummary = LeaveSummaries.FirstOrDefault(s =>
            s.LeaveType.Trim().Equals(LeaveType.Trim(), StringComparison.OrdinalIgnoreCase)
        );

        // Only paid leave needs a balance check.
        // Unpaid leave does not require an available leave balance.
        if (currentLeaveSummary != null && selectedLeaveType != null && selectedLeaveType.IsPaid)
        {
            if (days > currentLeaveSummary.Remaining)
            {
                ModelState.AddModelError(
                    "",
                    Loc.T(
                        "Insufficient {0} balance. Remaining balance: {1} day(s), requested: {2} day(s).",
                        Loc.T(LeaveType),
                        currentLeaveSummary.Remaining,
                        days
                    )
                );
            }
        }

        // =====================================================
        // 7. PROCESS ATTACHMENT
        // =====================================================

        string? attachmentPath = null;

        if (Attachment != null && Attachment.Length > 0)
        {
            var extension = Path.GetExtension(Attachment.FileName).ToLowerInvariant();

            var allowedExtensions = new[] { ".pdf", ".jpg", ".jpeg", ".png" };

            if (!allowedExtensions.Contains(extension))
            {
                ModelState.AddModelError(
                    "",
                    Loc.T("Only PDF, JPG, and PNG files are allowed for attachments.")
                );
            }
            else if (ModelState.IsValid)
            {
                var uploadsFolder = Path.Combine(
                    Directory.GetCurrentDirectory(),
                    "wwwroot",
                    "uploads",
                    "leave"
                );

                Directory.CreateDirectory(uploadsFolder);

                var fileName = $"{Guid.NewGuid()}{extension}";

                var fullPath = Path.Combine(uploadsFolder, fileName);

                using var stream = new FileStream(fullPath, FileMode.Create);

                await Attachment.CopyToAsync(stream);

                attachmentPath = $"/uploads/leave/{fileName}";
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

            ApproverUserId = hrManager!.Id.ToString(),

            LeaveType = LeaveType,

            Duration = Duration,

            FromDate = FromDate,

            ToDate = ToDate,

            Days = days,

            CompanyId = employee?.CompanyId,

            Reason = Reason.Trim(),

            Status = "Pending",

            AttachmentPath = attachmentPath,

            SubmittedAt = DateTime.Now,
        };

        // The application and its approval chain are saved together, so a leave request that needs
        // several approvers can never end up without them. A request that matches no approval flow
        // keeps the normal single-step approval on the Leave Approvals page.
        var applicantUserId = user.Id;
        var applicantEmployeeId = employee!.Id;
        var approvalCompanyId = employee.CompanyId;
        var followsFlow = false;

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
                followsFlow = request != null;
                if (request != null)
                    await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            });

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
                CarryWindow = await _carry.GetAsync(employee.CompanyId, employee.Id);
                // Create missing balances without replacing existing balances.
                await _leaveBalances.EnsureBalancesAsync(employee.Id, DateTime.Today.Year);

                await LoadShiftAsync(employee);
            }

            CurrentUserName = employee?.FullName ?? user.Email;
            CurrentUserPosition = employee?.Position.PositionTitle;
        }

        await LoadLeaveSummaryAsync(userId);

        var userIdText = userId.ToString();

        // Only leave applied for in the employee's current company. Rows saved before the
        // company was recorded (CompanyId null) belong to the employee's current company.
        MyLeaveApplications = companyId.HasValue
            ? await _context
                .LeaveApplications.Where(x =>
                    x.UserId == userIdText
                    && (x.CompanyId == null || x.CompanyId == companyId.Value)
                )
                .OrderByDescending(x => x.SubmittedAt)
                .ToListAsync()
            : new List<LeaveApplication>();

        // Only active leave types belonging to this employee's company.
        LeaveTypes = companyId.HasValue
            ? await _context
                .LeaveTypes.Where(x =>
                    (x.CompanyId == null || x.CompanyId == companyId.Value) && x.IsActive
                )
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

        int balanceYear = year ?? DateTime.Today.Year;

        // =========================================================
        // 1. GET ALL ACTIVE LEAVE TYPES
        // =========================================================

        var activeLeaveTypes = await _context
            .LeaveTypes.AsNoTracking()
            .Where(x => (x.CompanyId == null || x.CompanyId == employee.CompanyId) && x.IsActive)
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
