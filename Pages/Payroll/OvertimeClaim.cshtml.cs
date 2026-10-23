using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Services;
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

    public OvertimeClaimModel(
        HrmsDbContext context,
        ApprovalFlowService approvals,
        INavigationPermissionService navigation,
        PayrollCalculationService payrollCalculation
    )
    {
        _context = context;
        _approvals = approvals;
        _navigation = navigation;
        _payrollCalculation = payrollCalculation;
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

        [Required]
        [Range(0.01, 24)]
        public decimal Hours { get; set; }

        [MaxLength(500)]
        public string? Reason { get; set; }
    }

    // =========================================================
    // GET
    // =========================================================

    public async Task<IActionResult> OnGetAsync()
    {
        var employeeId = await GetEmployeeIdAsync();

        if (employeeId == null)
        {
            TempData["ErrorMessage"] = "Your account is not linked to an employee record.";

            return Page();
        }

        await LoadPageDataAsync(employeeId.Value);

        return Page();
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
                "Your account is not linked to an employee record."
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
                "Overtime date cannot be in the future."
            );

            await LoadPageDataAsync(employeeId.Value);

            return Page();
        }

        // -----------------------------------------------------
        // Load employee
        // -----------------------------------------------------

        var employee = await _context.Employees.FirstOrDefaultAsync(e => e.Id == employeeId.Value);

        if (employee == null)
        {
            ModelState.AddModelError(string.Empty, "Employee record could not be found.");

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
                "An overtime claim already exists for this date and overtime type."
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
                "No valid salary record was found for this employee."
            );

            await LoadPageDataAsync(employeeId.Value);

            return Page();
        }

        // -----------------------------------------------------
        // Load Payroll Setup
        // -----------------------------------------------------

        var settings = await _context.PayrollSetup.FirstOrDefaultAsync();

        if (settings == null)
        {
            ModelState.AddModelError(string.Empty, "Payroll Setup has not been configured.");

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
                ModelState.AddModelError("Input.OvertimeType", "Invalid overtime type.");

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
            hourlyRate * Input.Hours * multiplier,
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

            Hours = Input.Hours,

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
            $"Overtime claim submitted successfully. Claim amount: RM {amount:N2}."
            + (followsFlow ? " It needs approval from more than one person, in order." : "");

        return RedirectToPage();
    }

    // =========================================================
    // HR / ADMIN: APPROVE OVERTIME CLAIM
    // =========================================================

    public async Task<IActionResult> OnPostApproveAsync(int id)
    {
        if (!IsApprover)
            return Forbid();

        var claim = await _context.EmployeeOvertimePay.FirstOrDefaultAsync(x =>
            x.EmployeeOvertimeID == id
        );

        if (claim == null)
            return NotFound();

        if (claim.Status != "Pending")
        {
            TempData["ErrorMessage"] = "Only pending overtime claims can be approved.";
            return RedirectToPage();
        }

        var myEmployeeId = await GetEmployeeIdAsync();
        if (myEmployeeId.HasValue && claim.EmployeeID == myEmployeeId.Value)
        {
            TempData["ErrorMessage"] = "You cannot approve your own overtime claim.";
            return RedirectToPage();
        }

        if (await _approvals.HasRequestAsync(ApprovalProcess.Overtime, claim.EmployeeOvertimeID))
        {
            TempData["ErrorMessage"] =
                "This overtime claim follows a multi-level approval flow. Decide it in My Approvals.";
            return RedirectToPage();
        }

        claim.Status = "Approved";
        claim.ApprovedAt = DateTime.UtcNow;
        claim.ApprovedBy = User.Identity?.Name ?? "System";

        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] =
            "Overtime claim approved. It will be included in the next payroll calculation.";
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
            x.EmployeeOvertimeID == id && x.EmployeeID == employeeId.Value
        );

        if (claim == null)
        {
            return NotFound();
        }

        if (claim.Status != "Pending")
        {
            TempData["ErrorMessage"] = "Only pending overtime claims can be cancelled.";

            return RedirectToPage();
        }

        claim.Status = "Cancelled";
        await _approvals.CancelAsync(ApprovalProcess.Overtime, claim.EmployeeOvertimeID); // ends its approval chain too

        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = "Overtime claim cancelled.";

        return RedirectToPage();
    }

    // =========================================================
    // LOAD PAGE
    // =========================================================

    private async Task LoadPageDataAsync(int? employeeId = null)
    {
        employeeId ??= await GetEmployeeIdAsync();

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
                .OrderByDescending(x => x.OvertimeDate)
                .ThenByDescending(x => x.EmployeeOvertimeID)
                .ToListAsync();
        }
        else
        {
            Claims = await _context
                .EmployeeOvertimePay.Where(x => x.EmployeeID == employeeId.Value)
                .OrderByDescending(x => x.OvertimeDate)
                .ThenByDescending(x => x.EmployeeOvertimeID)
                .ToListAsync();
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

        var settings = await _context.PayrollSetup.FirstOrDefaultAsync();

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

    private async Task<int?> GetEmployeeIdAsync()
    {
        var employeeIdClaim = User.FindFirst("employee_id")?.Value;

        if (int.TryParse(employeeIdClaim, out var employeeId))
        {
            return employeeId;
        }

        return null;
    }
}
