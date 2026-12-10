using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

public class OvertimeClaimModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ApprovalFlowService _approvals;
    private readonly INavigationPermissionService _navigation;
    private readonly PayrollCalculationService _payrollCalculation;
    private readonly WorkingCalendarService _calendarService;

    public OvertimeClaimModel(
        HrmsDbContext context,
        ApprovalFlowService approvals,
        INavigationPermissionService navigation,
        PayrollCalculationService payrollCalculation,
        WorkingCalendarService calendarService
    )
    {
        _context = context;
        _approvals = approvals;
        _navigation = navigation;
        _payrollCalculation = payrollCalculation;
        _calendarService = calendarService;
    }

    private bool _isApprover;

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext handlerContext,
        PageHandlerExecutionDelegate next
    )
    {
        // HR_MANAGER / SUPER_ADMIN, or the Approve / Edit right on the Overtime Approval module.
        _isApprover = await PayrollPageAccess.HasAsync(
            _navigation,
            User,
            "overtime-approval",
            a => a.CanApprove || a.CanEdit,
            HttpContext.RequestAborted,
            "HR_MANAGER",
            "SUPER_ADMIN"
        );
        await next();
    }

    // =========================================================
    // PAGE DATA
    // =========================================================

    public List<EmployeeOvertimePay> Claims { get; set; } = new();

    public bool IsApprover => _isApprover;

    public decimal CurrentBasicSalary { get; set; }

    public decimal NormalOtRate { get; set; }

    public decimal RestDayOtRate { get; set; }

    public decimal PublicHolidayOtRate { get; set; }
    public long? CurrentEmployeeId { get; set; }

    // Approval chain per claim (only claims that matched an approval flow have one).
    public Dictionary<long, ApprovalFlowRequest> Approvals { get; set; } = new();

    // =========================================================
    // INPUT MODEL
    // =========================================================

    [BindProperty]
    public OvertimeInput Input { get; set; } = new();

    public class OvertimeInput
    {
        [Required]
        [DataType(DataType.Date)]
        public DateTime OvertimeDate { get; set; } = DateTime.Today;

        [Required]
        public string OvertimeType { get; set; } = "Normal";

        [Required(ErrorMessage = "Start time is required.")]
        [DataType(DataType.Time)]
        public TimeOnly? StartTime { get; set; }

        [Required(ErrorMessage = "End time is required.")]
        [DataType(DataType.Time)]
        public TimeOnly? EndTime { get; set; }

        [MaxLength(500)]
        public string? Reason { get; set; }
    }

    // =========================================================
    // GET
    // =========================================================

    public async Task<IActionResult> OnGetAsync()
    {
        var employeeId = await GetEmployeeIdAsync();

        if (employeeId == null && !IsApprover)
        {
            TempData["ErrorMessage"] = Loc.T("Your account is not linked to an employee record.");
            return Page();
        }

        await LoadPageDataAsync(employeeId);

        return Page();
    }

    // =========================================================
    // DAY TYPE LOOKUP (used by the form to lock / auto-select the overtime type)
    // =========================================================

    public async Task<IActionResult> OnGetDayTypeAsync(DateTime date)
    {
        var employeeId = await GetEmployeeIdAsync();
        if (employeeId == null)
            return new JsonResult(new { overtimeType = (string?)null });

        var result = await ResolveOvertimeTypeAsync(employeeId.Value, date);
        return new JsonResult(
            new { overtimeType = result?.Type, description = result?.Description }
        );
    }

    /// <summary>
    /// The only overtime type that fits this date for this employee:
    /// Public Holiday (a holiday that employee observes) > Rest Day (not a working day
    /// in their shift / company calendar) > Normal (a working day).
    /// </summary>
    // Returns one entry per date in the range: "Normal", "Rest Day" or "Public Holiday".
    private async Task<Dictionary<DateTime, string>?> ClassifyDatesAsync(
        long employeeId,
        DateTime start,
        DateTime end
    )
    {
        var ct = HttpContext.RequestAborted;

        var employee = await _context
            .Employees.AsNoTracking()
            .Where(e => e.Id == employeeId)
            .Select(e => new
            {
                e.Id,
                e.CompanyId,
                e.DepartmentId,
            })
            .FirstOrDefaultAsync(ct);
        if (employee == null)
            return null;

        var pattern = await _calendarService.ResolveEmployeePatternAsync(
            employee.CompanyId,
            employee.Id,
            employee.DepartmentId,
            ct
        );

        var holidays = new HashSet<DateTime>();
        if (pattern.ObservePublicHolidays)
        {
            var companyState = await _context
                .Companies.AsNoTracking()
                .Where(c => c.Id == employee.CompanyId)
                .Select(c => c.State)
                .FirstOrDefaultAsync(ct);

            holidays = await _calendarService.GetHolidayDatesAsync(
                employee.CompanyId,
                companyState,
                start.Date,
                end.Date,
                ct,
                pattern.BranchId
            );
        }

        var result = new Dictionary<DateTime, string>();
        for (var d = start.Date; d <= end.Date; d = d.AddDays(1))
        {
            // A date that is both a rest day and a holiday counts as a rest day.
            result[d] =
                !pattern.IsWorkingWeekday(d.DayOfWeek) ? "Rest Day"
                : holidays.Contains(d) ? "Public Holiday"
                : "Normal";
        }
        return result;
    }

    private async Task<(string Type, string Description)?> ResolveOvertimeTypeAsync(
        long employeeId,
        DateTime date
    )
    {
        var map = await ClassifyDatesAsync(employeeId, date.Date, date.Date);
        if (map == null || !map.TryGetValue(date.Date, out var type))
            return null;

        return (
            type,
            type switch
            {
                "Rest Day" => Loc.T("This date is a rest day for you."),
                "Public Holiday" => Loc.T("This date is a public holiday for you."),
                _ => Loc.T("This date is a normal working day for you."),
            }
        );
    }

    // Used by the mini calendar: the day type of every date in one month.
    public async Task<IActionResult> OnGetMonthDayTypesAsync(int year, int month)
    {
        var employeeId = await GetEmployeeIdAsync();
        if (employeeId == null || year < 2000 || year > 2100 || month < 1 || month > 12)
            return new JsonResult(new { days = new Dictionary<string, string>() });

        var start = new DateTime(year, month, 1);
        var map = await ClassifyDatesAsync(employeeId.Value, start, start.AddMonths(1).AddDays(-1));

        return new JsonResult(
            new
            {
                days = (map ?? new Dictionary<DateTime, string>()).ToDictionary(
                    x => x.Key.ToString("yyyy-MM-dd"),
                    x => x.Value
                ),
            }
        );
    }

    // =========================================================
    // SUBMIT OVERTIME CLAIM
    // =========================================================

    public async Task<IActionResult> OnPostSubmitAsync()
    {
        var employeeId = await GetEmployeeIdAsync();

        if (employeeId == null)
        {
            ModelState.AddModelError(
                string.Empty,
                Loc.T("Your account is not linked to an employee record.")
            );

            await LoadPageDataAsync();

            return Page();
        }

        if (!ModelState.IsValid)
        {
            await LoadPageDataAsync(employeeId.Value);

            return Page();
        }

        // -----------------------------------------------------
        // Prevent overtime claims for future dates
        // -----------------------------------------------------

        if (Input.OvertimeDate.Date > DateTime.Today)
        {
            ModelState.AddModelError(
                "Input.OvertimeDate",
                Loc.T("Overtime date cannot be in the future.")
            );

            await LoadPageDataAsync(employeeId.Value);

            return Page();
        }

        // -----------------------------------------------------
        // Validate the time range and calculate the hours
        // -----------------------------------------------------

        var startTime = Input.StartTime!.Value;
        var endTime = Input.EndTime!.Value;

        if (endTime <= startTime)
        {
            ModelState.AddModelError(
                "Input.EndTime",
                Loc.T("End time must be later than start time (same day).")
            );

            await LoadPageDataAsync(employeeId.Value);

            return Page();
        }

        // Today's claim cannot include time that hasn't happened yet.
        if (
            Input.OvertimeDate.Date == DateTime.Today
            && endTime > TimeOnly.FromDateTime(DateTime.Now)
        )
        {
            ModelState.AddModelError("Input.EndTime", Loc.T("End time cannot be in the future."));

            await LoadPageDataAsync(employeeId.Value);

            return Page();
        }

        decimal hours = Math.Round(
            (decimal)(endTime - startTime).TotalHours,
            2,
            MidpointRounding.AwayFromZero
        );
        // -----------------------------------------------------
        // Load employee
        // -----------------------------------------------------

        var employee = await _context.Employees.FirstOrDefaultAsync(e => e.Id == employeeId.Value);

        if (employee == null)
        {
            ModelState.AddModelError(string.Empty, Loc.T("Employee record could not be found."));

            await LoadPageDataAsync(employeeId.Value);

            return Page();
        }

        // -----------------------------------------------------
        // Prevent duplicate pending/approved claim
        // -----------------------------------------------------

        var duplicateExists = await _context.EmployeeOvertimePay.AnyAsync(x =>
            x.EmployeeID == employeeId.Value
            && x.OvertimeDate.Date == Input.OvertimeDate.Date
            && x.OvertimeType == Input.OvertimeType
            && x.Status != "Rejected"
            && x.Status != "Cancelled"
        );

        if (duplicateExists)
        {
            ModelState.AddModelError(
                string.Empty,
                Loc.T("An overtime claim already exists for this date and overtime type.")
            );

            await LoadPageDataAsync(employeeId.Value);

            return Page();
        }
        // -----------------------------------------------------
        // Overtime type must match the kind of day this is for the employee
        // -----------------------------------------------------

        var dayType = await ResolveOvertimeTypeAsync(employeeId.Value, Input.OvertimeDate);

        if (dayType != null && dayType.Value.Type != Input.OvertimeType)
        {
            ModelState.AddModelError(
                "Input.OvertimeType",
                Loc.T(
                    "{0} Please choose \"{1}\".",
                    dayType.Value.Description,
                    Loc.T(dayType.Value.Type)
                )
            );

            await LoadPageDataAsync(employeeId.Value);

            return Page();
        }
        // -----------------------------------------------------
        // Load current employee salary
        // -----------------------------------------------------

        if (employeeId == null)
        {
            return Page();
        }

        var salary = await EmployeeSalaryLookup.GetEffectiveAsync(
            _context,
            employeeId.Value,
            Input.OvertimeDate,
            Input.OvertimeDate
        );

        if (salary == null || salary.BasicSalary <= 0)
        {
            ModelState.AddModelError(
                string.Empty,
                Loc.T("No valid salary record was found for this employee.")
            );

            await LoadPageDataAsync(employeeId.Value);

            return Page();
        }

        // -----------------------------------------------------
        // Load Payroll Setup
        // -----------------------------------------------------

        var settings = await PayrollSettings.LoadAsync(_context, User.GetCompanyId());

        if (settings == null)
        {
            ModelState.AddModelError(string.Empty, Loc.T("Payroll Setup has not been configured."));

            await LoadPageDataAsync(employeeId.Value);

            return Page();
        }

        // -----------------------------------------------------
        // Determine OT multiplier
        // -----------------------------------------------------

        decimal multiplier;
        switch (Input.OvertimeType)
        {
            case "Normal":
                multiplier = settings.OtRateNormalDay ?? 1.50m;
                break;

            case "Rest Day":
                multiplier = settings.OtRateRestDay ?? 2.00m;
                break;

            case "Public Holiday":
                multiplier = settings.OtRatePublicHoliday ?? 3.00m;
                break;

            default:
                ModelState.AddModelError("Input.OvertimeType", Loc.T("Invalid overtime type."));

                await LoadPageDataAsync(employeeId.Value);

                return Page();
        }
        // -----------------------------------------------------
        // Calculate hourly rate
        // -----------------------------------------------------
        // Same ordinary-rate calculation payroll uses (Ordinary Rate basis + working hours per
        // day in Payroll Setup), for the month the overtime was worked, so the claim amount
        // matches what payroll pays.
        var otMonthStart = new DateTime(Input.OvertimeDate.Year, Input.OvertimeDate.Month, 1);
        var otMonthEnd = otMonthStart.AddMonths(1).AddDays(-1);

        decimal hourlyRate = await _payrollCalculation.CalculateHourlyRateAsync(
            employeeId.Value,
            salary.BasicSalary,
            settings,
            otMonthStart,
            otMonthEnd,
            HttpContext.RequestAborted
        );

        // -----------------------------------------------------
        // Calculate OT amount
        // -----------------------------------------------------

        decimal amount = Math.Round(
            hourlyRate * hours * multiplier,
            2,
            MidpointRounding.AwayFromZero
        );

        // -----------------------------------------------------
        // Create claim
        // -----------------------------------------------------

        var claim = new EmployeeOvertimePay
        {
            EmployeeID = employeeId.Value,

            OvertimeDate = Input.OvertimeDate.Date,

            OvertimeType = Input.OvertimeType,

            Hours = hours,

            HourlyRate = Math.Round(hourlyRate, 2, MidpointRounding.AwayFromZero),

            RateMultiplier = multiplier,

            Amount = amount,

            Status = "Pending",

            Reason = string.IsNullOrWhiteSpace(Input.Reason) ? null : Input.Reason.Trim(),

            CreatedAt = DateTime.UtcNow,

            CreatedBy = User.Identity?.Name,
        };

        // The claim and its approval chain are saved together. A claim that matches no approval
        // flow keeps the normal single-step approval.
        var applicantUserId = long.TryParse(
            User.FindFirstValue(ClaimTypes.NameIdentifier),
            out var uid
        )
            ? uid
            : 0L;
        var followsFlow = false;

        await _context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var transaction = await _context.Database.BeginTransactionAsync();

                _context.EmployeeOvertimePay.Add(claim);
                await _context.SaveChangesAsync();

                var request = await _approvals.StartAsync(
                    new ApprovalStartInput(
                        employee.CompanyId,
                        ApprovalProcess.Overtime,
                        claim.EmployeeOvertimeID,
                        applicantUserId,
                        employee.Id,
                        claim.OvertimeType,
                        claim.Amount,
                        $"{claim.OvertimeType} overtime {claim.Hours:0.##}h on "
                            + $"{claim.OvertimeDate:dd/MM/yyyy} (RM {claim.Amount:N2})"
                    )
                );
                followsFlow = request != null;
                if (request != null)
                    await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            });

        TempData["SuccessMessage"] =
            Loc.T(
                "Overtime claim submitted successfully. Claim amount: RM {0}.",
                amount.ToString("N2")
            )
            + (followsFlow ? Loc.T(" It needs approval from more than one person, in order.") : "");

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostApplyApprovalRulesAsync()
    {
        if (!IsApprover || User.GetCompanyId() is not long companyId || companyId <= 0)
            return Forbid();
        var applied = 0;
        await _context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var tx = await _context.Database.BeginTransactionAsync(
                    System.Data.IsolationLevel.Serializable,
                    HttpContext.RequestAborted
                );
                applied = await ApplyFlowsToPendingClaimsAsync(companyId);
                await tx.CommitAsync(HttpContext.RequestAborted);
            });
        TempData["SuccessMessage"] = Loc.T(
            "Approval rules applied to {0} pending claim(s). Existing approval chains were preserved.",
            applied
        );
        return RedirectToPage();
    }

    // Explicit, authorized POST only. StartAsync audits each new approval request.
    private async Task<int> ApplyFlowsToPendingClaimsAsync(long companyId)
    {
        var ct = HttpContext.RequestAborted;

        // Cheap exit when the company has no active overtime flow.
        var hasFlow = await _context
            .ApprovalFlows.AsNoTracking()
            .AnyAsync(
                f =>
                    f.CompanyId == companyId
                    && f.ProcessCode == ApprovalProcess.Overtime
                    && f.IsActive
                    && f.Levels.Any(),
                ct
            );
        if (!hasFlow)
            return 0;

        var pending = await _context
            .EmployeeOvertimePay.AsNoTracking()
            .Where(x =>
                x.Status == "Pending"
                && _context.Employees.Any(e => e.Id == x.EmployeeID && e.CompanyId == companyId)
                && !_context.ApprovalFlowRequests.Any(r =>
                    r.ProcessCode == ApprovalProcess.Overtime && r.EntityId == x.EmployeeOvertimeID
                )
            )
            .ToListAsync(ct);

        if (pending.Count == 0)
            return 0;

        var applied = 0;
        foreach (var claim in pending)
        {
            var applicantUserId = await _context
                .Users.AsNoTracking()
                .Where(u => u.EmployeeId == claim.EmployeeID && u.IsActive && u.DeletedAt == null)
                .OrderBy(u => u.Id)
                .Select(u => u.Id)
                .FirstOrDefaultAsync(ct);

            var request = await _approvals.StartAsync(
                new ApprovalStartInput(
                    companyId,
                    ApprovalProcess.Overtime,
                    claim.EmployeeOvertimeID,
                    applicantUserId,
                    claim.EmployeeID,
                    claim.OvertimeType,
                    claim.Amount,
                    $"{claim.OvertimeType} overtime {claim.Hours:0.##}h on "
                        + $"{claim.OvertimeDate:dd/MM/yyyy} (RM {claim.Amount:N2})"
                ),
                ct
            );
            if (request != null)
                applied++;
        }

        if (applied > 0)
            await _context.SaveChangesAsync(ct);

        return applied;
    }

    // =========================================================
    // HR / ADMIN: APPROVE OVERTIME CLAIM
    // =========================================================
    public async Task<IActionResult> OnPostApproveAsync(int id)
    {
        if (!IsApprover)
            return Forbid();

        if (User.GetCompanyId() is not long companyId || companyId <= 0)
            return Forbid();

        var claim = await (
            from overtime in _context.EmployeeOvertimePay
            join employee in _context.Employees on overtime.EmployeeID equals employee.Id
            where
                overtime.EmployeeOvertimeID == id
                && employee.CompanyId == companyId
                && employee.DeletedAt == null
            select overtime
        ).FirstOrDefaultAsync();

        if (claim == null)
            return NotFound();

        if (claim.Status != "Pending")
        {
            TempData["ErrorMessage"] = Loc.T("Only pending overtime claims can be approved.");
            return RedirectToPage();
        }

        var myEmployeeId = await GetEmployeeIdAsync();

        if (myEmployeeId.HasValue && claim.EmployeeID == myEmployeeId.Value)
        {
            TempData["ErrorMessage"] = Loc.T("You cannot approve your own overtime claim.");
            return RedirectToPage();
        }

        if (await _approvals.HasRequestAsync(ApprovalProcess.Overtime, claim.EmployeeOvertimeID))
        {
            TempData["ErrorMessage"] = Loc.T(
                "This overtime claim follows a multi-level approval flow. Decide it in My Approvals."
            );
            return RedirectToPage();
        }

        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();

        claim.Status = "Approved";
        claim.DecidedAt = DateTime.UtcNow;
        claim.DecidedBy = userId;
        claim.Comment = null;

        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = Loc.T(
            "Overtime claim approved. It will be included in the next payroll calculation."
        );

        return RedirectToPage();
    }

    // =========================================================
    // CANCEL CLAIM
    // =========================================================

    public async Task<IActionResult> OnPostCancelAsync(int id)
    {
        var employeeId = await GetEmployeeIdAsync();

        if (employeeId == null)
        {
            return Forbid();
        }

        var claim = await _context.EmployeeOvertimePay.FirstOrDefaultAsync(x =>
            x.EmployeeOvertimeID == id
            && x.EmployeeID == employeeId.Value
            && _context.Employees.Any(e =>
                e.Id == x.EmployeeID && e.CompanyId == User.GetCompanyId()
            )
        );

        if (claim == null)
        {
            return NotFound();
        }

        if (claim.Status != "Pending")
        {
            TempData["ErrorMessage"] = Loc.T("Only pending overtime claims can be cancelled.");

            return RedirectToPage();
        }

        claim.Status = "Cancelled";
        await _approvals.CancelAsync(ApprovalProcess.Overtime, claim.EmployeeOvertimeID); // ends its approval chain too

        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = Loc.T("Overtime claim cancelled.");

        return RedirectToPage();
    }

    // =========================================================
    // LOAD PAGE
    // =========================================================

    private async Task LoadPageDataAsync(long? employeeId = null)
    {
        employeeId ??= await GetEmployeeIdAsync();
        CurrentEmployeeId = employeeId;

        if (employeeId == null && !IsApprover)
        {
            return;
        }

        // -----------------------------------------------------
        // Claims
        // -----------------------------------------------------

        if (IsApprover)
        {
            Claims = await _context
                .EmployeeOvertimePay.Include(x => x.Employee)
                .Where(x =>
                    _context.Employees.Any(e =>
                        e.Id == x.EmployeeID && e.CompanyId == User.GetCompanyId()
                    )
                )
                .OrderByDescending(x => x.OvertimeDate)
                .ThenByDescending(x => x.EmployeeOvertimeID)
                .ToListAsync();
        }
        else
        {
            Claims = await _context
                .EmployeeOvertimePay.Where(x =>
                    x.EmployeeID == employeeId.Value
                    && _context.Employees.Any(e =>
                        e.Id == x.EmployeeID && e.CompanyId == User.GetCompanyId()
                    )
                )
                .OrderByDescending(x => x.OvertimeDate)
                .ThenByDescending(x => x.EmployeeOvertimeID)
                .ToListAsync();
        }
        // -----------------------------------------------------
        // Approval chains for the listed claims
        // -----------------------------------------------------

        if (employeeId != null && Claims.Count > 0)
        {
            var companyId = User.GetCompanyId();

            if (companyId.HasValue)
            {
                Approvals = await _approvals.GetRequestsAsync(
                    companyId.Value,
                    ApprovalProcess.Overtime,
                    Claims.Select(c => (long)c.EmployeeOvertimeID).ToList(),
                    HttpContext.RequestAborted
                );
            }
        }
        // -----------------------------------------------------
        // Salary
        // -----------------------------------------------------

        if (employeeId == null)
        {
            return;
        }

        var salary = await EmployeeSalaryLookup.GetEffectiveAsync(
            _context,
            employeeId.Value,
            DateTime.Today,
            DateTime.Today
        );

        CurrentBasicSalary = salary?.BasicSalary ?? 0m;

        // -----------------------------------------------------
        // Payroll Setup
        // -----------------------------------------------------

        var settings = await PayrollSettings.LoadAsync(_context, User.GetCompanyId());

        if (settings != null)
        {
            NormalOtRate = settings.OtRateNormalDay ?? 1.50m;
            RestDayOtRate = settings.OtRateRestDay ?? 2.00m;
            PublicHolidayOtRate = settings.OtRatePublicHoliday ?? 3.00m;
        }
    }

    // =========================================================
    // GET EMPLOYEE ID FROM LOGGED-IN USER
    // =========================================================

    private async Task<long?> GetEmployeeIdAsync()
    {
        if (
            !long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            || User.GetCompanyId() is not long companyId
        )
        {
            return null;
        }

        return await (
            from user in _context.Users.AsNoTracking()
            join employee in _context.Employees.AsNoTracking()
                on user.EmployeeId equals (long?)employee.Id
            where
                user.Id == userId
                && user.IsActive
                && user.DeletedAt == null
                && employee.DeletedAt == null
                && employee.CompanyId == companyId
            select (long?)employee.Id
        ).SingleOrDefaultAsync();
    }
}
