using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll
{
    [Authorize(Roles = "HR_MANAGER,SUPER_ADMIN")]
    public class HistoryModel : PageModel
    {
        private readonly HrmsDbContext _context;

        public HistoryModel(HrmsDbContext context)
        {
            _context = context;
        }

        // List of completed runs
        public List<PayrollRun> CompletedRuns { get; set; } = new();

        // Selected run for detail drawer/modal view
        public PayrollRun? SelectedRun { get; set; }

        public List<PayrollItem> SelectedRunItems { get; set; } = new();

        public List<PayrollAuditLog> AuditLogs { get; set; } = new();

        public async Task<IActionResult> OnGetAsync(int? selectedRunId)
        {
            // Fetch all completed/paid payroll runs ordered by period descending
            CompletedRuns = await _context.PayrollRuns
                .Where(x => x.Status == "Paid")
                .OrderByDescending(x => x.PayPeriod)
                .ThenByDescending(x => x.PayDate)
                .ToListAsync();

            if (selectedRunId.HasValue)
            {
                SelectedRun = await _context.PayrollRuns
                    .FirstOrDefaultAsync(x => x.PayrollRunID == selectedRunId.Value && x.Status == "Paid");

                if (SelectedRun != null)
                {
                    SelectedRunItems = await _context.PayrollItems
                        .Where(x => x.PayrollRunId == SelectedRun.PayrollRunID)
                        .OrderBy(x => x.EmployeeName)
                        .ToListAsync();

                    AuditLogs = await _context.PayrollAuditLogs
                        .Where(x => x.PayrollRunId == SelectedRun.PayrollRunID)
                        .OrderByDescending(x => x.ModifiedAt)
                        .ToListAsync();
                }
            }

            return Page();
        }
    }
}