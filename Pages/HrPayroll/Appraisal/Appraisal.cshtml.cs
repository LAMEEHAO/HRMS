using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using HQHRMS.Data;
using HQHRMS.Models;

namespace HQHRMS.Pages.HrPayroll.Appraisal;

public class AppraisalModel : PageModel
{
    private readonly HrmsDbContext _context;

    public AppraisalModel(HrmsDbContext context)
    {
        _context = context;
    }

    public string UserId { get; set; } = "";
    public string CycleName { get; set; } = "Annual Appraisal 2025";
    public string CyclePeriod { get; set; } = "Jan – Dec 2025";
    public string FinalizeDate { get; set; } = "30 Jun 2026";

    public List<EmployeeAppraisal> Employees { get; set; } = new();

    public int CompletedCount =>
        Employees.Count(x => x.Status == "Completed");

    public int InProgressCount =>
        Employees.Count(x => x.Status == "In Progress");

    public int NotStartedCount =>
        Employees.Count(x => x.Status == "Not Started");

    public int TotalCount =>
        Employees.Count;

    public int CompletionPercentage
    {
        get
        {
            if (TotalCount == 0)
                return 0;

            return (int)Math.Round(
                (double)CompletedCount / TotalCount * 100
            );
        }
    }

    public async Task<IActionResult> OnPostSendReminderAsync()
    {
        // Find employees who have not completed
        // their appraisal.
        var employeesToRemind = Employees
            .Where(x => x.Status != "Completed")
            .ToList();

        // Create notification for each employee
        foreach (var employee in employeesToRemind)
        {
            // This part requires the employee's
            // ApplicationUser ID.
            var notification = new Notification
            {
                UserId = employee.UserId,

                Title = "Appraisal Reminder",

                Message =
                    "Please complete your Annual Appraisal 2025 " +
                    "before the finalization date.",

                CreatedAt = DateTime.Now,

                IsRead = false
            };

            _context.Notifications.Add(notification);
        }

        await _context.SaveChangesAsync();


        TempData["ReminderMessage"] =
            $"Reminder sent to {employeesToRemind.Count} employees.";


        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostStartMidYearCycleAsync()
    {
        // Change the current cycle
        CycleName = "Mid-Year Appraisal 2026";
        CyclePeriod = "Jul – Dec 2026";
        FinalizeDate = "31 Dec 2026";

        // Load the current employees
        OnGet();

        // Reset all employees for the new cycle
        foreach (var employee in Employees)
        {
            employee.Status = "Not Started";
            employee.ComponentsCompleted = 0;
            employee.TotalComponents = 5;
            employee.KpiScore = null;
        }

        TempData["CycleMessage"] =
            "Mid-Year 2026 appraisal cycle has been started successfully.";

        return RedirectToPage();
    }

    public void OnGet()
    {
        // Normally this data would come from your database.
        Employees = new List<EmployeeAppraisal>
            {
                new EmployeeAppraisal
                {
                    Initials = "KW",
                    Name = "Kelvin Wong",
                    Position = "Property Manager",
                    Location = "Emerald Condo",
                    KpiScore = 88.5,
                    ComponentsCompleted = 4,
                    TotalComponents = 5,
                    Status = "In Progress"
                },

                new EmployeeAppraisal
                {
                    Initials = "AB",
                    Name = "Ahmad Bin Ali",
                    Position = "Building Executive",
                    Location = "Vista Residence",
                    KpiScore = 91.2,
                    ComponentsCompleted = 5,
                    TotalComponents = 5,
                    Status = "Completed"
                },

                new EmployeeAppraisal
                {
                    Initials = "JL",
                    Name = "Jason Lee",
                    Position = "Technician",
                    Location = "Bayu Heights",
                    KpiScore = 82.4,
                    ComponentsCompleted = 5,
                    TotalComponents = 5,
                    Status = "Completed"
                },

                new EmployeeAppraisal
                {
                    Initials = "NA",
                    Name = "Nurul Aisyah",
                    Position = "HR Executive",
                    Location = "HQ",
                    KpiScore = null,
                    ComponentsCompleted = 0,
                    TotalComponents = 5,
                    Status = "Not Started"
                },

                new EmployeeAppraisal
                {
                    Initials = "Ka",
                    Name = "Kumar a/l Raj",
                    Position = "Security Guard",
                    Location = "Palm Residency",
                    KpiScore = 78.9,
                    ComponentsCompleted = 3,
                    TotalComponents = 5,
                    Status = "In Progress"
                }
            };
    }

    public class EmployeeAppraisal
    {
        public string UserId { get; set; } = "";

        public string Initials { get; set; } = "";

        public string Name { get; set; } = "";

        public string Position { get; set; } = "";

        public string Location { get; set; } = "";

        public double? KpiScore { get; set; }

        public int ComponentsCompleted { get; set; }

        public int TotalComponents { get; set; }

        public string Status { get; set; } = "";
    }
}
