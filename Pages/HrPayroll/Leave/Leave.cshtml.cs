using System.Security.Claims;
using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.HrPayroll.Leave;

public class LeaveModel : PageModel
{
    private readonly HrmsDbContext _context;

    public LeaveModel(HrmsDbContext context)
    {
        _context = context;
    }

    // Page Properties
    public string CurrentUserName { get; set; } = "";
    public List<LeaveApplication> MyLeaveApplications { get; set; } = new();
    public List<LeaveSummary> LeaveSummaries { get; set; } = new();

    // Form Binding Properties
    [BindProperty] public string LeaveType { get; set; } = "Annual Leave";
    [BindProperty] public string Duration { get; set; } = "Full day(s)";
    [BindProperty] public DateTime FromDate { get; set; } = DateTime.Today;
    [BindProperty] public DateTime ToDate { get; set; } = DateTime.Today;
    [BindProperty] public string Reason { get; set; } = "";
    [BindProperty] public IFormFile? Attachment { get; set; }


    // =====================================================
    // PAGE LOAD
    // =====================================================
    public async Task OnGetAsync()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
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
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
        {
            return Challenge();
        }

        // 1. Validate dates
        if (ToDate < FromDate)
        {
            ModelState.AddModelError("", "The To date cannot be earlier than the From date.");
        }

        // 2. Calculate number of days
        decimal days = (ToDate.Date - FromDate.Date).Days + 1;
        if (Duration == "Half day")
        {
            days -= 0.5m;
        }

        if (days <= 0)
        {
            ModelState.AddModelError("", "Invalid leave duration.");
        }

        // 3. Validate reason
        if (string.IsNullOrWhiteSpace(Reason))
        {
            ModelState.AddModelError("", "Please enter a reason for your leave.");
        }

        // 4. Medical Leave Attachment Check
        if ((LeaveType.Equals("Medical Leave", StringComparison.OrdinalIgnoreCase) || LeaveType.Equals("Medical", StringComparison.OrdinalIgnoreCase)) && (Attachment == null || Attachment.Length == 0))
        {
            ModelState.AddModelError("", "Supporting attachment (MC document) is required for Medical Leave.");
        }

        // 5. Check user & HR manager availability
        var user = await _context.Users.FirstOrDefaultAsync(x => x.Id == userId);
        if (user == null)
        {
            return Unauthorized();
        }

        var hrManager = await _context.Users.Where(x => x.IsActive).FirstOrDefaultAsync();
        if (hrManager == null)
        {
            ModelState.AddModelError("", "No HR manager is available to receive this application.");
        }

        // 6. Check Leave Balance
        await LoadLeaveSummaryAsync(userId);
        var currentLeaveSummary = LeaveSummaries.FirstOrDefault(s => s.LeaveType.Trim().Equals(LeaveType.Trim(), StringComparison.OrdinalIgnoreCase));

        if (currentLeaveSummary != null && !LeaveType.Equals("Unpaid Leave", StringComparison.OrdinalIgnoreCase))
        {
            if (days > currentLeaveSummary.Remaining)
            {
                ModelState.AddModelError("", $"Insufficient {LeaveType} balance. Remaining balance: {currentLeaveSummary.Remaining} day(s), requested: {days} day(s).");
            }
        }

        // 7. Process Attachment File Upload
        string? attachmentPath = null;
        if (Attachment != null && Attachment.Length > 0)
        {
            var extension = Path.GetExtension(Attachment.FileName).ToLowerInvariant();
            var allowedExtensions = new[] { ".pdf", ".jpg", ".jpeg", ".png" };

            if (!allowedExtensions.Contains(extension))
            {
                ModelState.AddModelError("", "Only PDF, JPG, and PNG files are allowed for attachments.");
            }
            else if (ModelState.IsValid)
            {
                var uploadsFolder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "leave");
                Directory.CreateDirectory(uploadsFolder);

                var fileName = $"{Guid.NewGuid()}{extension}";
                var fullPath = Path.Combine(uploadsFolder, fileName);

                using var stream = new FileStream(fullPath, FileMode.Create);
                await Attachment.CopyToAsync(stream);

                attachmentPath = $"/uploads/leave/{fileName}";
            }
        }

        // =====================================================
        // IF VALIDATION FAILS -> RELOAD DATA AND RETURN PAGE
        // =====================================================
        if (!ModelState.IsValid)
        {
            await LoadPageDataAsync(userId);
            return Page(); // Page() re-renders the view, displaying error alerts in the popup automatically
        }

        // =====================================================
        // CREATE & SAVE LEAVE APPLICATION
        // =====================================================
        var application = new LeaveApplication
        {
            UserId = user.Id,
            EmployeeName = user.FullName,
            EmployeeInitials = user.Initials ?? GetInitials(user.FullName),
            EmployeePosition = "",
            ApproverUserId = hrManager!.Id,
            LeaveType = LeaveType,
            Duration = Duration,
            FromDate = FromDate,
            ToDate = ToDate,
            Days = days,
            Reason = Reason.Trim(),
            Status = "Pending",
            AttachmentPath = attachmentPath,
            SubmittedAt = DateTime.Now
        };

        _context.LeaveApplications.Add(application);
        await _context.SaveChangesAsync();

        TempData["Success"] = "Leave application submitted successfully.";
        return RedirectToPage();
    }


    // =====================================================
    // HELPER - RELOAD ALL PAGE DATA FOR VIEW
    // =====================================================
    private async Task LoadPageDataAsync(string userId)
    {
        var user = await _context.Users.FirstOrDefaultAsync(x => x.Id == userId);
        if (user != null)
        {
            CurrentUserName = user.FullName;
        }

        await LoadLeaveSummaryAsync(userId);

        MyLeaveApplications = await _context.LeaveApplications
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.SubmittedAt)
            .ToListAsync();
    }


    // =====================================================
    // LEAVE SUMMARY CALCULATIONS
    // =====================================================
    private async Task LoadLeaveSummaryAsync(string userId)
    {
        var user = await _context.Users.FirstOrDefaultAsync(x => x.Id == userId);
        if (user == null)
        {
            LeaveSummaries = new List<LeaveSummary>();
            return;
        }

        var employee = await _context.Employees.FirstOrDefaultAsync(x => x.Email == user.Email);
        if (employee == null)
        {
            LeaveSummaries = new List<LeaveSummary>();
            return;
        }

        int currentYear = DateTime.Today.Year;

        var balances = await _context.LeaveBalances
            .Where(x => x.EmployeeID == employee.EmployeeID && x.Year == currentYear)
            .Join(
                _context.LeaveTypes,
                balance => balance.LeaveTypeID,
                leaveType => leaveType.LeaveTypeID,
                (balance, leaveType) => new
                {
                    balance.TotalDays,
                    balance.UsedDays,
                    leaveType.Name
                })
            .ToListAsync();

        LeaveSummaries = balances
            .Select(x => new LeaveSummary
            {
                LeaveType = x.Name,
                Entitlement = x.TotalDays,
                Remaining = x.TotalDays - (x.UsedDays ?? 0m),
                CssClass = GetLeaveCssClass(x.Name),
                ProgressCss = GetProgressCssClass(x.Name)
            })
            .ToList();
    }

    private static string GetInitials(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return "U";
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1) return parts[0][0].ToString().ToUpper();
        return $"{parts[0][0]}{parts[^1][0]}".ToUpper();
    }

    private string GetLeaveCssClass(string leaveType)
    {
        return leaveType.ToLower() switch
        {
            "annual leave" => "icon-purple",
            "medical" or "medical leave" or "medical (mc)" => "icon-green",
            "emergency" or "emergency leave" => "icon-orange",
            "unpaid leave" => "icon-blue",
            _ => "icon-blue"
        };
    }

    private string GetProgressCssClass(string leaveType)
    {
        return leaveType.ToLower() switch
        {
            "annual leave" => "progress-purple",
            "medical" or "medical leave" or "medical (mc)" => "progress-green",
            "emergency" or "emergency leave" => "progress-orange",
            "unpaid leave" => "progress-blue",
            _ => "progress-blue"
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
    public string CssClass { get; set; } = "";
    public string ProgressCss { get; set; } = "";
    public string Icon { get; set; } = "";

    public decimal Percentage
    {
        get
        {
            if (Entitlement == 0) return 0;
            return (Remaining / Entitlement) * 100;
        }
    }
}