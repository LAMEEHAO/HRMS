using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll
{
    [Authorize]
    public class HistoryModel : PageModel
    {
        private readonly HrmsDbContext _context;
        private readonly IWebHostEnvironment _environment;
        private readonly INavigationPermissionService _navigation;

        public HistoryModel(
            HrmsDbContext context,
            IWebHostEnvironment environment,
            INavigationPermissionService navigation
        )
        {
            _context = context;
            _environment = environment;
            _navigation = navigation;
        }

        // Audit history is append-only, including development UI.
        public bool CanDeleteTestRuns => false;

        public List<PayrollRun> CompletedRuns { get; set; } = new();
        public PayrollRun? SelectedRun { get; set; }
        public List<PayrollItem> SelectedRunItems { get; set; } = new();
        public List<PayrollAuditLog> AuditLogs { get; set; } = new();
        public bool CanViewEmployeeBreakdown { get; private set; }

        // Explicit query-bound properties make run selection independent of handler argument binding.
        [BindProperty(SupportsGet = true)]
        public int? SelectedRunId { get; set; }

        [BindProperty(SupportsGet = true)]
        public bool CloseDetails { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            // Employee-level payroll amounts require the module's Sensitive grant.
            // Fail closed if database-driven permissions are unavailable.
            if (_navigation.IsDatabaseDriven)
            {
                var access = await _navigation.GetModuleAccessAsync(
                    User,
                    "payroll-records",
                    HttpContext.RequestAborted
                );
                CanViewEmployeeBreakdown = access?.CanViewSensitive == true;
            }

            CompletedRuns = await _context
                .PayrollRuns.AsNoTracking()
                .Where(x => x.Status == "Paid")
                .OrderByDescending(x => x.PayPeriod)
                .ThenByDescending(x => x.PayDate)
                .ToListAsync();

            // Closing the detail panel intentionally leaves no run selected.
            // Otherwise, use the clicked run ID, or default to the latest paid run.
            int? runId = SelectedRunId;
            if (!CloseDetails && !runId.HasValue && CompletedRuns.Count > 0)
            {
                runId = CompletedRuns[0].PayrollRunID;
            }

            if (runId.HasValue)
            {
                SelectedRun = await _context
                    .PayrollRuns.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.PayrollRunID == runId.Value && x.Status == "Paid");

                if (SelectedRun != null)
                {
                    if (CanViewEmployeeBreakdown)
                    {
                        SelectedRunItems = await _context
                            .PayrollItems.AsNoTracking()
                            .Where(x => x.PayrollRunId == SelectedRun.PayrollRunID)
                            .OrderBy(x => x.EmployeeName)
                            .ToListAsync();
                    }

                    AuditLogs = await _context
                        .PayrollAuditLogs.AsNoTracking()
                        .Where(x => x.PayrollRunId == SelectedRun.PayrollRunID)
                        .OrderByDescending(x => x.ModifiedAt)
                        .ToListAsync();
                }
            }

            return Page();
        }

        public async Task<IActionResult> OnPostDeletePayrollRunAsync(int payrollRunId)
        {
            // SUPER_ADMIN / HR_MANAGER, or the Delete right on the Payroll Records module.
            if (
                !await PayrollPageAccess.HasAsync(
                    _navigation,
                    User,
                    "payroll-records",
                    a => a.CanDelete,
                    HttpContext.RequestAborted,
                    "SUPER_ADMIN",
                    "HR_MANAGER"
                )
            )
            {
                return Forbid();
            }

            var strategy = _context.Database.CreateExecutionStrategy();

            try
            {
                await strategy.ExecuteAsync(async () =>
                {
                    await using var transaction = await _context.Database.BeginTransactionAsync();

                    var payrollRun = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
                        x.PayrollRunID == payrollRunId
                    );

                    if (payrollRun == null)
                    {
                        throw new InvalidOperationException(
                            $"Payroll run {payrollRunId} was not found."
                        );
                    }

                    // Protect payroll records that have already been finalized.
                    if (payrollRun.Status is "Paid" or "Bank File Sent")
                    {
                        throw new InvalidOperationException(
                            "Paid or submitted payroll runs cannot be deleted."
                        );
                    }

                    await _context
                        .EmployeeOvertimePay.Where(x => x.PayrollRunID == payrollRunId)
                        .ExecuteDeleteAsync();

                    await _context
                        .PayrollItems.Where(x => x.PayrollRunId == payrollRunId)
                        .ExecuteDeleteAsync();

                    await _context
                        .Payslips.Where(x => x.PayrollRunID == payrollRunId)
                        .ExecuteDeleteAsync();

                    await _context
                        .PayrollRuns.Where(x => x.PayrollRunID == payrollRunId)
                        .ExecuteDeleteAsync();

                    await transaction.CommitAsync();
                });

                TempData["SuccessMessage"] =
                    "Payroll run and associated records deleted successfully.";

                return RedirectToPage();
            }
            catch (InvalidOperationException ex)
            {
                TempData["ErrorMessage"] = ex.Message;
                return RedirectToPage();
            }
        }
    }
}
