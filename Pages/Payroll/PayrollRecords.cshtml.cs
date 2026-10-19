using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll
{
    [Authorize(Roles = "HR_MANAGER,SUPER_ADMIN")]
    public class HistoryModel : PageModel
    {
        private readonly HrmsDbContext _context;
        private readonly IWebHostEnvironment _environment;

        public HistoryModel(HrmsDbContext context, IWebHostEnvironment environment)
        {
            _context = context;
            _environment = environment;
        }

        // Never expose audit-destructive cleanup through the application, even for test data.
        public bool CanDeleteTestRuns => false; // Audit history is append-only, including development UI.

        // List of completed runs
        public List<PayrollRun> CompletedRuns { get; set; } = new();

        // Selected run for detail drawer/modal view
        public PayrollRun? SelectedRun { get; set; }

        public List<PayrollItem> SelectedRunItems { get; set; } = new();

        public List<PayrollAuditLog> AuditLogs { get; set; } = new();

        public async Task<IActionResult> OnGetAsync(int? selectedRunId)
        {
            CompletedRuns = await _context
                .PayrollRuns.Where(x => x.Status == "Paid")
                .OrderByDescending(x => x.PayPeriod)
                .ThenByDescending(x => x.PayDate)
                .ToListAsync();

            // Select the run the user clicked.
            // If none was specified, select the latest paid run.
            int? runId = selectedRunId;

            if (!runId.HasValue && CompletedRuns.Count > 0)
            {
                runId = CompletedRuns[0].PayrollRunID;
            }

            if (runId.HasValue)
            {
                SelectedRun = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
                    x.PayrollRunID == runId.Value && x.Status == "Paid"
                );

                if (SelectedRun != null)
                {
                    SelectedRunItems = await _context
                        .PayrollItems.Where(x => x.PayrollRunId == SelectedRun.PayrollRunID)
                        .OrderBy(x => x.EmployeeName)
                        .ToListAsync();

                    AuditLogs = await _context
                        .PayrollAuditLogs.Where(x => x.PayrollRunId == SelectedRun.PayrollRunID)
                        .OrderByDescending(x => x.ModifiedAt)
                        .ToListAsync();
                }
            }

            return Page();
        }

        public Task<IActionResult> OnPostDeleteTestRunAsync(int id) => Task.FromResult<IActionResult>(Forbid());
    }
}
