using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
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

    public LeaveModel(
        HrmsDbContext context,
        WorkingCalendarService workingCalendar,
        ILeaveBalanceService leaveBalances
    )
    {
        _context = context;
        _workingCalendar = workingCalendar;
        _leaveBalances = leaveBalances;
    }

    // =====================================================
    // PAGE PROPERTIES
    // =====================================================

    public string CurrentUserName { get; set; } = "";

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

        var employee = await _context.Employees.FirstOrDefaultAsync(x => x.Id == user.EmployeeId);

        if (employee == null)
        {
            ModelState.AddModelError("", "Your employee record could not be found.");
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
            ModelState.AddModelError("", "The To date cannot be earlier than the From date.");
        }

        // =====================================================
        // 2. CALCULATE NUMBER OF DAYS
        // =====================================================

        decimal days = 0m;

        if (employee != null)
        {
            try
            {
                days = await _workingCalendar.CalculateLeaveDaysAsync(
                    employee.CompanyId,
                    FromDate,
                    ToDate,
                    Duration.Equals("Half day", StringComparison.OrdinalIgnoreCase),
                    HttpContext.RequestAborted
                );

                if (days <= 0)
                {
                    ModelState.AddModelError(
                        "",
                        "The selected date range contains no company working days. Weekends and public holidays do not count as leave days."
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
            ModelState.AddModelError("", "Please enter a reason for your leave.");
        }

        // =====================================================
        // 4. MEDICAL LEAVE ATTACHMENT CHECK
        // =====================================================

        if (
            (
                LeaveType.Equals("Medical Leave", StringComparison.OrdinalIgnoreCase)
                || LeaveType.Equals("Medical", StringComparison.OrdinalIgnoreCase)
            ) && (Attachment == null || Attachment.Length == 0)
        )
        {
            ModelState.AddModelError(
                "",
                "Supporting attachment (MC document) is required for Medical Leave."
            );
        }

        // =====================================================
        // 5. CHECK USER & HR MANAGER
        // =====================================================

        var hrManager = await _context.Users.Where(x => x.IsActive).FirstOrDefaultAsync();

        if (hrManager == null)
        {
            ModelState.AddModelError("", "No HR manager is available to receive this application.");
        }

        // =====================================================
        // 6. CHECK LEAVE BALANCE
        // =====================================================

        await LoadLeaveSummaryAsync(userId);

        var selectedLeaveType = await _context.LeaveTypes.FirstOrDefaultAsync(x =>
            x.IsActive && x.Name == LeaveType
        );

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
                    $"Insufficient {LeaveType} balance. "
                        + $"Remaining balance: {currentLeaveSummary.Remaining} day(s), "
                        + $"requested: {days} day(s)."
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
                    "Only PDF, JPG, and PNG files are allowed for attachments."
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

            EmployeePosition = "",

            ApproverUserId = hrManager!.Id.ToString(),

            LeaveType = LeaveType,

            Duration = Duration,

            FromDate = FromDate,

            ToDate = ToDate,

            Days = days,

            Reason = Reason.Trim(),

            Status = "Pending",

            AttachmentPath = attachmentPath,

            SubmittedAt = DateTime.Now,
        };

        _context.LeaveApplications.Add(application);

        await _context.SaveChangesAsync();

        TempData["Success"] = "Leave application submitted successfully.";

        return RedirectToPage();
    }

    // =====================================================
    // LOAD ALL PAGE DATA
    // =====================================================

    private async Task LoadPageDataAsync(long userId)
    {
        var user = await _context.Users.FirstOrDefaultAsync(x => x.Id == userId);

        if (user != null)
        {
            var employee = await _context.Employees.FirstOrDefaultAsync(x =>
                x.Id == user.EmployeeId
            );

            int currentYear = DateTime.Today.Year;

            // Create missing balances without replacing existing balances.
            await _leaveBalances.EnsureBalancesAsync(employee.Id, currentYear);

            CurrentUserName = employee?.FullName ?? user.Email;
        }

        await LoadLeaveSummaryAsync(userId);

        var userIdText = userId.ToString();

        MyLeaveApplications = await _context
            .LeaveApplications.Where(x => x.UserId == userIdText)
            .OrderByDescending(x => x.SubmittedAt)
            .ToListAsync();

        // =====================================================
        // LOAD ACTIVE LEAVE TYPES
        // =====================================================

        LeaveTypes = await _context
            .LeaveTypes.Where(x => x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync();
    }

    // =====================================================
    // LOAD ACTUAL LEAVE BALANCES
    // =====================================================
    private async Task LoadLeaveSummaryAsync(long userId)
    {
        var user = await _context.Users.FirstOrDefaultAsync(x => x.Id == userId);

        if (user == null || user.EmployeeId == null)
        {
            LeaveSummaries = new List<LeaveSummary>();
            UnpaidLeaveSummaries = new List<LeaveSummary>();
            OtherLeaveSummaries = new List<LeaveSummary>();
            return;
        }

        var employee = await _context.Employees.FirstOrDefaultAsync(x => x.Id == user.EmployeeId);

        if (employee == null)
        {
            LeaveSummaries = new List<LeaveSummary>();
            UnpaidLeaveSummaries = new List<LeaveSummary>();
            OtherLeaveSummaries = new List<LeaveSummary>();
            return;
        }

        int currentYear = DateTime.Today.Year;

        // =========================================================
        // 1. GET ALL ACTIVE LEAVE TYPES
        // =========================================================

        var activeLeaveTypes = await _context
            .LeaveTypes.Where(x => x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync();

        // =========================================================
        // 2. GET EMPLOYEE BALANCES
        // =========================================================

        var balances = await _context
            .LeaveBalances.Where(x => x.EmployeeID == employee.Id && x.Year == currentYear)
            .ToListAsync();

        // =========================================================
        // 3. CREATE SUMMARY FOR EACH LEAVE TYPE
        // =========================================================

        LeaveSummaries = activeLeaveTypes
            .Select(type =>
            {
                var balance = balances.FirstOrDefault(b => b.LeaveTypeID == type.LeaveTypeID);

                decimal totalDays = balance?.TotalDays ?? 0m;
                decimal usedDays = balance?.UsedDays ?? 0m;
                decimal remaining = totalDays - usedDays;

                if (remaining < 0)
                {
                    remaining = 0;
                }

                return new LeaveSummary
                {
                    LeaveType = type.Name,

                    Entitlement = totalDays,

                    Remaining = remaining,

                    IsPaid = type.IsPaid,

                    CssClass = GetLeaveCssClass(type.Name),

                    ProgressCss = GetProgressCssClass(type.Name),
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

        OtherLeaveSummaries = LeaveSummaries
            .Where(x => x.IsPaid && !IsStandardLeaveType(x.LeaveType))
            .ToList();
    }

    private static bool IsStandardLeaveType(string leaveType)
    {
        return leaveType.Equals("Annual Leave", StringComparison.OrdinalIgnoreCase)
            || leaveType.Equals("Medical Leave", StringComparison.OrdinalIgnoreCase)
            || leaveType.Equals("Medical", StringComparison.OrdinalIgnoreCase)
            || leaveType.Equals("Medical (MC)", StringComparison.OrdinalIgnoreCase)
            || leaveType.Equals("Emergency Leave", StringComparison.OrdinalIgnoreCase)
            || leaveType.Equals("Emergency", StringComparison.OrdinalIgnoreCase);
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

    // =====================================================
    // LEAVE CARD ICON CSS
    // =====================================================

    private string GetLeaveCssClass(string leaveType)
    {
        return leaveType.ToLower() switch
        {
            "annual leave" => "icon-purple",

            "medical" or "medical leave" or "medical (mc)" => "icon-green",

            "emergency" or "emergency leave" => "icon-orange",

            "unpaid leave" => "icon-blue",

            _ => "icon-blue",
        };
    }

    // =====================================================
    // LEAVE CARD PROGRESS CSS
    // =====================================================

    private string GetProgressCssClass(string leaveType)
    {
        return leaveType.ToLower() switch
        {
            "annual leave" => "progress-purple",

            "medical" or "medical leave" or "medical (mc)" => "progress-green",

            "emergency" or "emergency leave" => "progress-orange",

            "unpaid leave" => "progress-blue",

            _ => "progress-blue",
        };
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
