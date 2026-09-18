using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.HrPayroll.Approval;

public class LeaveApprovalsModel : PageModel
{
    private readonly HrmsDbContext _context;

    public LeaveApprovalsModel(HrmsDbContext context)
    {
        _context = context;
    }

    // =========================================================
    // DATABASE LEAVE APPLICATIONS
    // =========================================================

    public List<LeaveApplication> LeaveApplications { get; set; } = new();


    // =========================================================
    // EXISTING PAGE DATA
    // =========================================================

    public int PendingApprovalCount { get; set; }

    public int ApprovedThisMonthCount { get; set; }

    public int OnLeaveTodayCount { get; set; }

    public double AverageApprovalDays { get; set; }

    //
    public ApprovalSummary Summary { get; set; } = new();

    public List<PendingLeaveRequest> PendingRequests { get; set; } = new();

    public List<ApproveSummary> ApproveSummaries { get; set; } = new();

    public List<LeaveHistory> LeaveHistories { get; set; } = new();

    public List<LeaveEntry> LeaveEntries { get; set; } = new();


    // =========================================================
    // PAGE LOAD
    // =========================================================

    public async Task OnGetAsync()
    {
        var today = DateTime.Today;

        PendingApprovalCount = await _context.LeaveApplications.CountAsync(x => x.Status == "Pending");

        OnLeaveTodayCount = await _context.LeaveApplications.CountAsync(x =>
        x.Status == "Approved" &&
        x.FromDate.Date <= today &&
        x.ToDate.Date >= today);

        await LoadApprovalSummary();

        LoadPendingRequests();

        LoadLeaveCalendar();


        // -----------------------------------------------------
        // Existing leave history
        // -----------------------------------------------------

        LeaveHistories = new List<LeaveHistory>
        {
            new LeaveHistory
            {
                Dates = "02 – 03 Jun 2026",
                Type = "Annual Leave",
                Days = 2,
                Reason = "Family matters",
                Status = "Approved",
                ApproverNote = "Building Manager"
            },

            new LeaveHistory
            {
                Dates = "14 May 2026",
                Type = "Medical (MC)",
                Days = 1,
                Reason = "Clinic visit — MC attached",
                Status = "Approved",
                ApproverNote = "Building Manager"
            },

            new LeaveHistory
            {
                Dates = "28 – 30 Apr 2026",
                Type = "Annual Leave",
                Days = 3,
                Reason = "Personal trip",
                Status = "Rejected",
                ApproverNote = "Peak audit period — please re-plan"
            },

            new LeaveHistory
            {
                Dates = "10 Mar 2026",
                Type = "Emergency",
                Days = 1,
                Reason = "Family emergency",
                Status = "Approved",
                ApproverNote = "Building Manager"
            }
        };


        // -----------------------------------------------------
        // DATABASE
        // -----------------------------------------------------
        // Get pending leave applications submitted by employees.
        //
        // We use ToList() here because this page already has
        // an existing OnGet(). We should NOT add another
        // OnGetAsync(), because both would represent the same
        // Razor Page GET handler.
        // -----------------------------------------------------

        LeaveApplications = await _context.LeaveApplications
       .Where(x => x.Status == "Pending")
       .OrderByDescending(x => x.SubmittedAt)
       .ToListAsync();
    }


    // =========================================================
    // LOAD APPROVAL SUMMARY
    // =========================================================

    private async Task LoadApprovalSummary()
    {
        var today = DateTime.Today;

        // ==========================================
        // PENDING APPROVAL
        // ==========================================

        var pendingApproval = await _context.LeaveApplications
            .CountAsync(x => x.Status == "Pending");


        // ==========================================
        // APPROVED IN JUNE 2026
        // ==========================================

        var juneStart = new DateTime(2026, 6, 1);
        var julyStart = juneStart.AddMonths(1);

        var approvedJune = await _context.LeaveApplications
            .CountAsync(x =>
                x.Status == "Approved" &&
                x.ApprovedAt.HasValue &&
                x.ApprovedAt.Value >= juneStart &&
                x.ApprovedAt.Value < julyStart);


        // ==========================================
        // ON LEAVE TODAY
        // ==========================================

        var onLeaveToday = await _context.LeaveApplications
            .CountAsync(x =>
                x.Status == "Approved" &&
                x.FromDate.Date <= today &&
                x.ToDate.Date >= today);


        // ==========================================
        // AVERAGE APPROVAL TIME
        // ==========================================

        var approvedApplications =
            await _context.LeaveApplications
                .Where(x =>
                    x.Status == "Approved" &&
                    x.ApprovedAt.HasValue)
                .Select(x => new
                {
                    x.SubmittedAt,
                    ApprovedAt = x.ApprovedAt ?? x.SubmittedAt
                })
                .ToListAsync();


        decimal averageApprovalTime = 0;

        if (approvedApplications.Any())
        {
            averageApprovalTime = (decimal)
                approvedApplications.Average(x =>
                    (x.ApprovedAt - x.SubmittedAt).TotalDays);
        }


        // ==========================================
        // CREATE SUMMARY
        // ==========================================

        Summary = new ApprovalSummary
        {
            PendingApproval = pendingApproval,

            ApprovedJune = approvedJune,

            OnLeaveToday = onLeaveToday,

            AverageApprovalTime = averageApprovalTime
        };
    }


    // =========================================================
    // LOAD PENDING REQUESTS
    // =========================================================

    private void LoadPendingRequests()
    {
        PendingRequests = new List<PendingLeaveRequest>
        {
            new PendingLeaveRequest
            {
                EmployeeName = "Jason Lee",
                Initials = "JL",
                Position = "Technician",
                LeaveType = "Annual Leave",
                LeaveTypeClass = "annual",
                Dates = "16 – 18 Jun 2026",
                Days = 3,
                Reason = "Family trip",
                BalanceAfter = "6.5 d",
                Status = "Approved"
            },

            new PendingLeaveRequest
            {
                EmployeeName = "Nurul Aisyah",
                Initials = "NA",
                Position = "HR Executive",
                LeaveType = "Medical (MC)",
                LeaveTypeClass = "medical",
                Dates = "12 Jun 2026",
                Days = 1,
                Reason = "MC attached (Klinik Mediviron)",
                BalanceAfter = "10 d",
                Status = "Rejected"
            },

            new PendingLeaveRequest
            {
                EmployeeName = "Kumar a/l Raj",
                Initials = "Ka",
                Position = "Security Guard",
                LeaveType = "Emergency",
                LeaveTypeClass = "emergency",
                Dates = "13 Jun 2026",
                Days = 1,
                Reason = "Family emergency",
                BalanceAfter = "1 d",
                Status = "Rejected"
            }
        };
    }


    // =========================================================
    // LOAD TEAM LEAVE CALENDAR
    // =========================================================

    private void LoadLeaveCalendar()
    {
        LeaveEntries = new List<LeaveEntry>
        {
            new LeaveEntry
            {
                Date = new DateTime(2026, 6, 2),
                EmployeeName = "Ahmad",
                LeaveType = "Annual Leave",
                ShortCode = "AL"
            },

            new LeaveEntry
            {
                Date = new DateTime(2026, 6, 3),
                EmployeeName = "Ahmad",
                LeaveType = "Annual Leave",
                ShortCode = "AL"
            },

            new LeaveEntry
            {
                Date = new DateTime(2026, 6, 11),
                EmployeeName = "Siva",
                LeaveType = "Medical",
                ShortCode = "MC"
            },

            new LeaveEntry
            {
                Date = new DateTime(2026, 6, 12),
                EmployeeName = "Nurul",
                LeaveType = "Medical",
                ShortCode = "MC"
            },

            new LeaveEntry
            {
                Date = new DateTime(2026, 6, 13),
                EmployeeName = "Kumar",
                LeaveType = "Emergency",
                ShortCode = "EL"
            },

            new LeaveEntry
            {
                Date = new DateTime(2026, 6, 16),
                EmployeeName = "Jason",
                LeaveType = "Annual Leave",
                ShortCode = "AL"
            },

            new LeaveEntry
            {
                Date = new DateTime(2026, 6, 17),
                EmployeeName = "Jason",
                LeaveType = "Annual Leave",
                ShortCode = "AL"
            },

            new LeaveEntry
            {
                Date = new DateTime(2026, 6, 18),
                EmployeeName = "Jason",
                LeaveType = "Annual Leave",
                ShortCode = "AL"
            },

            new LeaveEntry
            {
                Date = new DateTime(2026, 6, 23),
                EmployeeName = "Siti",
                LeaveType = "Annual Leave",
                ShortCode = "AL"
            },

            new LeaveEntry
            {
                Date = new DateTime(2026, 6, 24),
                EmployeeName = "Siti",
                LeaveType = "Annual Leave",
                ShortCode = "AL"
            }
        };
    }

    // =========================================================
    // APPROVE LEAVE APPLICATION
    // =========================================================

    public async Task<IActionResult> OnPostApproveAsync(int id)
    {
        var application = await _context.LeaveApplications
            .FirstOrDefaultAsync(x =>
                x.Id == id &&
                x.Status == "Pending");

        if (application == null)
        {
            return NotFound();
        }

        application.Status = "Approved";

        application.ApprovedAt = DateTime.Now;

        await _context.SaveChangesAsync();

        TempData["Success"] =
            "Leave application approved.";

        return RedirectToPage();
    }


    // =========================================================
    // REJECT LEAVE APPLICATION
    // =========================================================

    public async Task<IActionResult> OnPostRejectAsync(
        int id,
        string comment)
    {
        var application = await _context.LeaveApplications
            .FirstOrDefaultAsync(x =>
                x.Id == id &&
                x.Status == "Pending");

        if (application == null)
        {
            return NotFound();
        }

        application.Status = "Rejected";

        application.ApproverComment = comment;

        application.ApprovedAt = DateTime.Now;

        await _context.SaveChangesAsync();

        TempData["Success"] =
            "Leave application rejected.";

        return RedirectToPage();
    }


    // =========================================================
    // HELPER - GET LEAVE TYPE CSS CLASS
    // =========================================================

    private static string GetLeaveTypeClass(string leaveType)
    {
        return leaveType switch
        {
            "Annual Leave" => "annual",
            "Medical Leave" => "medical",
            "Emergency Leave" => "emergency",
            _ => "annual"
        };
    }


    // =========================================================
    // HELPER - FORMAT LEAVE DATES
    // =========================================================

    private static string FormatDates(
        DateTime from,
        DateTime to)
    {
        if (from.Date == to.Date)
        {
            return from.ToString("dd MMM yyyy");
        }

        return $"{from:dd} – {to:dd MMM yyyy}";
    }


    // =========================================================
    // CLASS - APPROVAL SUMMARY
    // =========================================================

    public class ApprovalSummary
    {
        public int PendingApproval { get; set; }

        public int ApprovedJune { get; set; }

        public int OnLeaveToday { get; set; }

        public decimal AverageApprovalTime { get; set; }
    }


    // =========================================================
    // CLASS - PENDING LEAVE REQUEST
    // =========================================================

    public class PendingLeaveRequest
    {
        public string EmployeeName { get; set; } = "";

        public string Initials { get; set; } = "";

        public string Position { get; set; } = "";

        public string LeaveType { get; set; } = "";

        public string LeaveTypeClass { get; set; } = "";

        public string Dates { get; set; } = "";

        public decimal Days { get; set; }

        public string Reason { get; set; } = "";

        public string BalanceAfter { get; set; } = "";

        public string Status { get; set; } = "";
    }


    // =========================================================
    // CLASS - LEAVE SUMMARY
    // =========================================================

    public class ApproveSummary
    {
        public string Category { get; set; } = "";

        public string CssClass { get; set; } = "";

        public string Icon { get; set; } = "";
    }


    // =========================================================
    // CLASS - LEAVE HISTORY
    // =========================================================

    public class LeaveHistory
    {
        public string Dates { get; set; } = "";

        public string Type { get; set; } = "";

        public decimal Days { get; set; }

        public string Reason { get; set; } = "";

        public string Status { get; set; } = "";

        public string ApproverNote { get; set; } = "";
    }


    // =========================================================
    // CLASS - LEAVE CALENDAR ENTRY
    // =========================================================

    public class LeaveEntry
    {
        public DateTime Date { get; set; }

        public string EmployeeName { get; set; } = "";

        public string LeaveType { get; set; } = "";

        public string ShortCode { get; set; } = "";
    }
}
