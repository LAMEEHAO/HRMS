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
        private readonly INavigationPermissionService? _navigation;
        private readonly ICurrentCompanyContext _currentCompanyContext;

        public HistoryModel(
            HrmsDbContext context,
            IWebHostEnvironment environment,
            ICurrentCompanyContext currentCompanyContext,
            INavigationPermissionService? navigation = null
        )
        {
            _context = context;
            _environment = environment;
            _currentCompanyContext = currentCompanyContext;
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
            // Always require a valid current company.
            var companyId = _currentCompanyContext.RequireCompanyId();

            // Employee-level payroll amounts require the module's Sensitive grant.
            // Fail closed if database-driven permissions are unavailable.
            if (_navigation?.IsDatabaseDriven == true)
            {
                var access = await _navigation.GetModuleAccessAsync(
                    User,
                    "payroll-records",
                    HttpContext.RequestAborted
                );
                if (access == null) return Forbid();
                CanViewEmployeeBreakdown = access.IsSystemAccount || access.CanViewSensitive;
            }

            if (User.GetCompanyId() is not { } companyId) return Forbid();

            CompletedRuns = await _context
                .PayrollRuns.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.Status == "Paid")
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
                    .FirstOrDefaultAsync(x =>
                        x.PayrollRunID == runId.Value
                        && x.CompanyId == companyId
                        && x.Status == "Paid"
                    );

                if (SelectedRun != null)
                {
                    ProcessedByName =
                        await ResolveDisplayNameAsync(SelectedRun.CreatedBy) ?? "System";
                    ApprovedByName = await ResolveDisplayNameAsync(SelectedRun.ApprovedBy) ?? "N/A";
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

        public string ProcessedByName { get; private set; } = "System";

        // Preserve fail-closed behaviour for old bookmarked/form endpoints. No payroll deletion is supported.
        public Task<IActionResult> OnPostDeleteTestRunAsync(int id) =>
            Task.FromResult<IActionResult>(Forbid());

        public Task<IActionResult> OnPostDeletePayrollRunAsync(int payrollRunId) =>
            Task.FromResult<IActionResult>(Forbid());

        public string ApprovedByName { get; private set; } = "N/A";

        private async Task<string?> ResolveDisplayNameAsync(string? stored)
        {
            if (string.IsNullOrWhiteSpace(stored))
                return null;

            var name = await (
                from u in _context.Users.AsNoTracking()
                join e in _context.Employees.AsNoTracking() on u.EmployeeId equals (long?)e.Id
                where u.Email == stored
                select e.FullName
            ).FirstOrDefaultAsync();

            return string.IsNullOrWhiteSpace(name) ? stored : name;
        }
    }
}
