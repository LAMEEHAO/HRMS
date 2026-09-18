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


    //Entity list
    public string CurrentUserName { get; set; } = "";


    public List<LeaveApplication> MyLeaveApplications { get; set; } = new();


    // LEAVE SUMMARY

    public List<LeaveSummary> LeaveSummaries { get; set; } = new();


    //Leave Application Form Fields  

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
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
        {
            return;
        }

        var user = await _context.Users
            .FirstOrDefaultAsync(x => x.Id == userId);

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
    // SUBMIT LEAVE APPLICATION
    // =====================================================

    public async Task<IActionResult> OnPostAsync()
    {
        // -----------------------------------------------
        // Get logged-in user
        // -----------------------------------------------

        var userId = User.FindFirstValue(
            ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
        {
            return Challenge();
        }


        // -----------------------------------------------
        // Validate dates
        // -----------------------------------------------

        if (ToDate < FromDate)
        {
            ModelState.AddModelError(
                "",
                "The To date cannot be earlier than the From date.");

            return Page();
        }


        // -----------------------------------------------
        // Calculate number of days
        // -----------------------------------------------

        decimal days =
            (ToDate.Date - FromDate.Date).Days + 1;


        if (Duration == "Half day")
        {
            days = days - 0.5m;
        }


        if (days <= 0)
        {
            ModelState.AddModelError(
                "",
                "Invalid leave duration.");

            return Page();
        }


        // -----------------------------------------------
        // Validate reason
        // -----------------------------------------------

        if (string.IsNullOrWhiteSpace(Reason))
        {
            ModelState.AddModelError(
                "",
                "Please enter a reason for your leave.");

            return Page();
        }


        // -----------------------------------------------
        // Get current ApplicationUser
        // -----------------------------------------------

        var user = await _context.Users
            .FirstOrDefaultAsync(x => x.Id == userId);

        if (user == null)
        {
            return Unauthorized();
        }


        // -----------------------------------------------
        // Find HR manager
        // -----------------------------------------------

        var hrManager = await _context.Users
            .Where(x => x.IsActive)
            .FirstOrDefaultAsync();


        if (hrManager == null)
        {
            ModelState.AddModelError(
                "",
                "No HR manager is available to receive this application.");

            return Page();
        }


        // -----------------------------------------------
        // Attachment
        // -----------------------------------------------

        string? attachmentPath = null;

        if (Attachment != null &&
            Attachment.Length > 0)
        {
            var uploadsFolder =
                Path.Combine(
                    Directory.GetCurrentDirectory(),
                    "wwwroot",
                    "uploads",
                    "leave");

            Directory.CreateDirectory(uploadsFolder);


            var extension =
                Path.GetExtension(
                    Attachment.FileName)
                    .ToLowerInvariant();


            var allowedExtensions =
                new[] { ".pdf", ".jpg", ".jpeg" };


            if (!allowedExtensions.Contains(extension))
            {
                ModelState.AddModelError(
                    "",
                    "Only PDF and JPG files are allowed.");

                return Page();
            }


            var fileName =
                $"{Guid.NewGuid()}{extension}";


            var fullPath =
                Path.Combine(
                    uploadsFolder,
                    fileName);


            using var stream =
                new FileStream(
                    fullPath,
                    FileMode.Create);


            await Attachment.CopyToAsync(stream);


            attachmentPath =
                $"/uploads/leave/{fileName}";
        }


        // -----------------------------------------------
        // CREATE LEAVE APPLICATION
        // -----------------------------------------------

        var application =
            new LeaveApplication
            {
                UserId = user.Id,

                EmployeeName =
                    user.FullName,

                EmployeeInitials =
                    user.Initials,

                // We don't have a separate employee
                // position field yet.
                EmployeePosition =
                    "",

                ApproverUserId =
                    hrManager.Id,

                LeaveType =
                    LeaveType,

                Duration =
                    Duration,

                FromDate =
                    FromDate,

                ToDate =
                    ToDate,

                Days =
                    days,

                Reason =
                    Reason.Trim(),

                Status =
                    "Pending",

                AttachmentPath =
                    attachmentPath,

                SubmittedAt =
                    DateTime.Now
            };


        // -----------------------------------------------
        // INSERT INTO DATABASE
        // -----------------------------------------------

        _context.LeaveApplications.Add(application);

        await _context.SaveChangesAsync();


        // -----------------------------------------------
        // SUCCESS
        // -----------------------------------------------

        TempData["Success"] =
            "Leave application submitted successfully.";

        return RedirectToPage();
    }


    // =====================================================
    // LEAVE SUMMARY
    // =====================================================

    private async Task LoadLeaveSummaryAsync(string userId)
    {
        var user = await _context.Users
            .FirstOrDefaultAsync(x => x.Id == userId);

        if (user == null)
        {
            LeaveSummaries = new List<LeaveSummary>();
            return;
        }

        var employee = await _context.Employees
            .FirstOrDefaultAsync(x => x.Email == user.Email);

        if (employee == null)
        {
            LeaveSummaries = new List<LeaveSummary>();
            return;
        }

        int currentYear = DateTime.Today.Year;

        var balances = await _context.LeaveBalances
            .Where(x =>
                x.EmployeeID == employee.EmployeeID &&
                x.Year == currentYear)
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

    private string GetLeaveCssClass(string leaveType)
    {
        return leaveType.ToLower() switch
        {
            "annual leave" => "icon-purple",
            "medical" => "icon-green",
            "medical (mc)" => "icon-green",
            "emergency" => "icon-orange",
            "unpaid leave" => "icon-blue",
            _ => "icon-blue"
        };
    }

    private string GetProgressCssClass(string leaveType)
    {
        return leaveType.ToLower() switch
        {
            "annual leave" => "progress-purple",
            "medical" => "progress-green",
            "medical (mc)" => "progress-green",
            "emergency" => "progress-orange",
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
            if (Entitlement == 0)
            {
                return 0;
            }

            return (Remaining / Entitlement) * 100;
        }
    }
}
