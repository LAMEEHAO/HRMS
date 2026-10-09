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

        // Never expose this new destructive convenience action against HRMS/live data.
        // The existing SqlServerFixture creates disposable databases with this prefix.
        public bool CanDeleteTestRuns => _environment.IsDevelopment()
            && _context.Database.GetDbConnection().Database.StartsWith("HRMS_Tests_", StringComparison.OrdinalIgnoreCase)
            && (User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN"));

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

        public async Task<IActionResult> OnPostDeleteTestRunAsync(int id)
        {
            if (!CanDeleteTestRuns) return Forbid();
            return await _context.Database.CreateExecutionStrategy().ExecuteAsync<IActionResult>(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var transaction = await _context.Database.BeginTransactionAsync();

                try
                {
                    var run = await _context.PayrollRuns.FirstOrDefaultAsync(x => x.PayrollRunID == id);

                    if (run == null)
                    {
                        TempData["Error"] = "Payroll run was not found.";
                        return RedirectToPage();
                    }

                    // Remove payslips belonging to this payroll run.
                    var payslips = await _context
                        .Payslips.Where(x => x.PayrollRunID == id)
                        .ToListAsync();

                    _context.Payslips.RemoveRange(payslips);

                    // Remove validation audit records for this run.
                    var auditLogs = await _context
                        .PayrollAuditLogs.Where(x => x.PayrollRunId == id)
                        .ToListAsync();

                    _context.PayrollAuditLogs.RemoveRange(auditLogs);

                    // Remove employee payroll calculation records.
                    var payrollItems = await _context
                        .PayrollItems.Where(x => x.PayrollRunId == id)
                        .ToListAsync();

                    _context.PayrollItems.RemoveRange(payrollItems);

                    // Finally, remove the payroll run itself.
                    _context.PayrollRuns.Remove(run);

                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();

                    TempData["Success"] = $"Test payroll run {run.PayPeriod} (ID {id}) was deleted.";

                    return RedirectToPage();
                }
                catch (DbUpdateException)
                {
                    await transaction.RollbackAsync();

                    TempData["Error"] =
                        "The payroll run could not be deleted because another "
                        + "table still references it. Check the database foreign keys "
                        + "before deleting additional related records.";

                return RedirectToPage(new { selectedRunId = id });
            }
            catch
            {
                await transaction.RollbackAsync();

                TempData["Error"] = "An unexpected error occurred. The deletion was rolled back.";

                return RedirectToPage(new { selectedRunId = id });
            }
            });
        }
    }
}
