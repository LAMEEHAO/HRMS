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

    // Map storing calculated "Balance After" for each LeaveApplication ID
    public Dictionary<int, decimal?> BalanceAfterMap { get; set; } = new();


    // =========================================================
    // PAGE DATA
    // =========================================================

    public ApprovalSummary Summary { get; set; } = new();

    public List<LeaveHistory> LeaveHistories { get; set; } = new();

    public List<LeaveEntry> LeaveEntries { get; set; } = new();


    // =========================================================
    // PAGE LOAD
    // =========================================================

    public async Task OnGetAsync()
    {
        await LoadApprovalSummary();

        await LoadLeaveCalendar();

        // -----------------------------------------------------
        // LEAVE HISTORY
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
        }
    };


        // -----------------------------------------------------
        // LOAD PENDING APPLICATIONS
        // -----------------------------------------------------

        LeaveApplications = await _context.LeaveApplications
            .Where(x => x.Status == "Pending")
            .OrderByDescending(x => x.SubmittedAt)
            .ToListAsync();


        // -----------------------------------------------------
        // CALCULATE BALANCE AFTER FOR EACH APPLICATION
        // -----------------------------------------------------

        await LoadBalanceAfter();
    }

    // =========================================================
    // LOAD BALANCE AFTER FOR PENDING APPLICATIONS
    // =========================================================

    private async Task LoadBalanceAfter()
    {
        BalanceAfterMap.Clear();

        var currentYear = DateTime.Today.Year;

        // Load all balances for the current year.
        // We resolve employee and leave type matching in memory
        // so that case/spacing differences do not prevent matching.
        var balances = await _context.LeaveBalances
            .Include(b => b.Employee)
            .Include(b => b.LeaveType)
            .Where(b => b.Year == currentYear)
            .ToListAsync();


        foreach (var application in LeaveApplications)
        {
            var balance = FindMatchingBalance(
                balances,
                application
            );

            if (balance == null)
            {
                // No matching balance record was found.
                continue;
            }


            // Current remaining balance
            decimal currentRemaining =
                balance.TotalDays -
                (balance.UsedDays ?? 0);


            // Requested leave days
            decimal requestedDays =
                application.Days > 0
                    ? application.Days
                    : (decimal)(
                        application.ToDate.Date -
                        application.FromDate.Date
                    ).TotalDays + 1;


            // Balance after this application
            decimal balanceAfter =
                currentRemaining - requestedDays;


            BalanceAfterMap[application.Id] = balanceAfter;
        }
    }

    // =========================================================
    // FIND MATCHING LEAVE BALANCE
    // =========================================================

    private static LeaveBalance? FindMatchingBalance(
        List<LeaveBalance> balances,
        LeaveApplication application)
    {
        var employeeName =
            application.EmployeeName?
                .Trim() ?? "";

        var leaveType =
            NormalizeLeaveType(
                application.LeaveType
            );


        return balances.FirstOrDefault(b =>
        {
            // -----------------------------------------
            // EMPLOYEE MATCH
            // -----------------------------------------

            bool employeeMatches =
                b.Employee != null &&
                string.Equals(
                    b.Employee.FullName?.Trim(),
                    employeeName,
                    StringComparison.OrdinalIgnoreCase
                );


            // -----------------------------------------
            // LEAVE TYPE MATCH
            // -----------------------------------------

            bool leaveTypeMatches =
                b.LeaveType != null &&
                NormalizeLeaveType(
                    b.LeaveType.Name
                ) == leaveType;


            return employeeMatches &&
                   leaveTypeMatches;
        });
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

        var value =
            leaveType
                .Trim()
                .ToLowerInvariant();


        return value switch
        {
            "annual" =>
                "annual",

            "annual leave" =>
                "annual",

            "medical" =>
                "medical",

            "medical leave" =>
                "medical",

            "medical (mc)" =>
                "medical",

            "emergency" =>
                "emergency",

            "emergency leave" =>
                "emergency",

            "unpaid" =>
                "unpaid",

            "unpaid leave" =>
                "unpaid",

            "other" =>
                "other",

            "other leave" =>
                "other",

            "other leaves" =>
                "other",

            _ => value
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

    private async Task LoadApprovalSummary()
    {
        var today = DateTime.Today;

        // Define start and end of the current month
        var startOfMonth = new DateTime(today.Year, today.Month, 1);
        var startOfNextMonth = startOfMonth.AddMonths(1);

        // 1. Pending Approval Count
        var pendingApproval = await _context.LeaveApplications
            .CountAsync(x => x.Status == "Pending");

        // 2. Approved Applications in the Current Month (Status = "Approved" AND FromDate in current month)
        var approvedCurrMonth = await _context.LeaveApplications
            .CountAsync(x =>
                x.Status == "Approved" &&
                x.FromDate >= startOfMonth &&
                x.FromDate < startOfNextMonth);

        // 3. Employees On Leave Today
        var onLeaveToday = await _context.LeaveApplications
            .CountAsync(x =>
                x.Status == "Approved" &&
                x.FromDate.Date <= today &&
                x.ToDate.Date >= today);

        // 4. Average Approval Time (in days)
        var approvedApplications = await _context.LeaveApplications
            .Where(x => x.Status == "Approved" && x.ApprovedAt.HasValue)
            .Select(x => new
            {
                x.SubmittedAt,
                ApprovedAt = x.ApprovedAt ?? x.SubmittedAt
            })
            .ToListAsync();

        decimal averageApprovalTime = 0;

        if (approvedApplications.Any())
        {
            averageApprovalTime = (decimal)approvedApplications.Average(x => (x.ApprovedAt - x.SubmittedAt).TotalDays);
        }

        Summary = new ApprovalSummary
        {
            PendingApproval = pendingApproval,
            ApprovedCurrMonth = approvedCurrMonth,
            OnLeaveToday = onLeaveToday,
            AverageApprovalTime = averageApprovalTime
        };
    }


    // =========================================================
    // LOAD TEAM LEAVE CALENDAR FROM DATABASE
    // =========================================================

    private async Task LoadLeaveCalendar()
    {
        LeaveEntries = new List<LeaveEntry>();

        var approvedLeaves = await _context.LeaveApplications
            .Where(x => x.Status == "Approved")
            .OrderBy(x => x.FromDate)
            .ToListAsync();

        foreach (var leave in approvedLeaves)
        {
            var currentDate = leave.FromDate.Date;
            var endDate = leave.ToDate.Date;

            while (currentDate <= endDate)
            {
                LeaveEntries.Add(new LeaveEntry
                {
                    Date = currentDate,
                    EmployeeName = leave.EmployeeName,
                    LeaveType = leave.LeaveType,
                    ShortCode = GetLeaveShortCode(leave.LeaveType)
                });

                currentDate = currentDate.AddDays(1);
            }
        }
    }


    // =========================================================
    // APPROVE LEAVE APPLICATION & CHECK BALANCE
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


        // -----------------------------------------------------
        // LOAD CURRENT YEAR LEAVE BALANCES
        // -----------------------------------------------------

        var year = application.FromDate.Year;

        var balances = await _context.LeaveBalances
            .Include(b => b.Employee)
            .Include(b => b.LeaveType)
            .Where(b => b.Year == year)
            .ToListAsync();


        // -----------------------------------------------------
        // FIND APPLICANT'S BALANCE
        // -----------------------------------------------------

        var balance = FindMatchingBalance(
            balances,
            application
        );


        // -----------------------------------------------------
        // NO BALANCE RECORD
        // -----------------------------------------------------

        if (balance == null)
        {
            TempData["Error"] =
                $"Unable to approve {application.EmployeeName}'s leave. " +
                $"No leave balance was found for {application.LeaveType}.";

            return RedirectToPage();
        }


        // -----------------------------------------------------
        // CURRENT REMAINING BALANCE
        // -----------------------------------------------------

        decimal currentRemaining =
            balance.TotalDays -
            (balance.UsedDays ?? 0);


        // -----------------------------------------------------
        // REQUESTED DAYS
        // -----------------------------------------------------

        decimal requestedDays =
            application.Days > 0
                ? application.Days
                : (decimal)(
                    application.ToDate.Date -
                    application.FromDate.Date
                ).TotalDays + 1;


        // -----------------------------------------------------
        // CHECK SUFFICIENT BALANCE
        // -----------------------------------------------------

        if (requestedDays > currentRemaining)
        {
            TempData["Error"] =
                $"Insufficient {application.LeaveType} balance for " +
                $"{application.EmployeeName}. " +
                $"Available: {currentRemaining:0.#} day(s). " +
                $"Requested: {requestedDays:0.#} day(s).";

            return RedirectToPage();
        }


        // -----------------------------------------------------
        // SUFFICIENT BALANCE
        // -----------------------------------------------------

        balance.UsedDays =
            (balance.UsedDays ?? 0) +
            requestedDays;


        application.Status = "Approved";

        application.ApprovedAt = DateTime.Now;


        // -----------------------------------------------------
        // SAVE
        // -----------------------------------------------------

        await _context.SaveChangesAsync();


        TempData["Success"] =
            $"Leave application for {application.EmployeeName} approved successfully.";


        return RedirectToPage();
    }

    // =========================================================
    // REJECT LEAVE APPLICATION
    // =========================================================

    public async Task<IActionResult> OnPostRejectAsync(int id, string? comment)
    {
        var application = await _context.LeaveApplications
            .FirstOrDefaultAsync(x => x.Id == id && x.Status == "Pending");

        if (application == null)
        {
            return NotFound();
        }

        application.Status = "Rejected";
        application.ApproverComment = comment;
        application.ApprovedAt = DateTime.Now;

        await _context.SaveChangesAsync();

        TempData["Success"] = "Leave application rejected.";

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
            "Other Leaves" => "OL",
            "Other Leave" => "OL",
            _ => "LV"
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