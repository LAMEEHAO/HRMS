using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class MyPayrollModel : PageModel
{
    private readonly HrmsDbContext _context;

    public MyPayrollModel(HrmsDbContext context)
    {
        _context = context;
    }

    public PayrollRun? CurrentBatch { get; set; }

    public PayrollItem? MyRecord { get; set; }

    public bool CanConfirm =>
        CurrentBatch != null
        && CurrentBatch.Status == "Calculated"
        && MyRecord != null
        && !MyRecord.EmployeeConfirmed;

    public async Task<IActionResult> OnGetAsync()
    {
        var employeeId = await GetCurrentEmployeeIdAsync();

        if (employeeId == null)
        {
            return Forbid();
        }

        // Only show the current active payroll run
        CurrentBatch = await _context
            .PayrollRuns.Where(x => x.Status == "Calculated")
            .OrderByDescending(x => x.PayrollRunID)
            .FirstOrDefaultAsync();

        if (CurrentBatch == null)
        {
            return Page();
        }

        MyRecord = await _context.PayrollItems.FirstOrDefaultAsync(x =>
            x.PayrollRunId == CurrentBatch.PayrollRunID && x.EmployeeId == employeeId.Value
        );

        return Page();
    }

    public async Task<IActionResult> OnPostConfirmAsync(int recordId)
    {
        var employeeId = await GetCurrentEmployeeIdAsync();

        if (employeeId == null)
        {
            return Forbid();
        }

        var record = await _context.PayrollItems.FirstOrDefaultAsync(x =>
            x.Id == recordId && x.EmployeeId == employeeId.Value
        );

        if (record == null)
        {
            return NotFound();
        }

        var batch = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
            x.PayrollRunID == record.PayrollRunId
        );

        if (batch == null)
        {
            return NotFound();
        }

        // Employee confirmation is only allowed
        // while the payroll is being prepared.
        if (batch.Status != "Calculated")
        {
            TempData["Toast"] = "This payroll is no longer available for confirmation.";

            return RedirectToPage();
        }

        // Prevent duplicate confirmation
        if (record.EmployeeConfirmed)
        {
            TempData["Toast"] = "You have already confirmed your payroll information.";

            return RedirectToPage();
        }

        record.EmployeeConfirmed = true;
        record.EmployeeConfirmedAt = DateTime.Now;

        await _context.SaveChangesAsync();

        TempData["Toast"] = "Your payroll information has been confirmed successfully.";

        return RedirectToPage();
    }

    private async Task<int?> GetCurrentEmployeeIdAsync()
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return null;
        }

        var employeeId = await _context
            .Users.Where(u => u.Id == userId)
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync();

        return employeeId.HasValue ? checked((int)employeeId.Value) : null;
    }

    public async Task<IActionResult> OnPostReportErrorAsync(int recordId, string description)
    {
        var employeeId = await GetCurrentEmployeeIdAsync();

        if (employeeId == null)
        {
            return Forbid();
        }

        // Validate the submitted description.
        description = description?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(description) || description.Length > 2000)
        {
            TempData["Toast"] =
                "Please enter a description of the payroll error (maximum 2000 characters).";

            return RedirectToPage();
        }

        // Only allow the employee to report their own payroll record.
        var record = await _context.PayrollItems.FirstOrDefaultAsync(x =>
            x.Id == recordId && x.EmployeeId == employeeId.Value
        );

        if (record == null)
        {
            return NotFound();
        }

        var batch = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
            x.PayrollRunID == record.PayrollRunId
        );

        if (batch == null)
        {
            return NotFound();
        }

        // Reports are accepted only before employee confirmation,
        // while the payroll run is available for confirmation.
        if (batch.Status != "Calculated" || record.EmployeeConfirmed)
        {
            TempData["Toast"] = "This payroll is no longer available for error reporting.";

            return RedirectToPage();
        }

        var report = new PayrollErrorReport
        {
            PayrollRunId = record.PayrollRunId,
            PayrollItemId = record.Id,
            EmployeeId = employeeId.Value,
            Description = description,
            ReportedAt = DateTime.Now,
            Status = "Pending",
        };

        _context.PayrollErrorReports.Add(report);

        await _context.SaveChangesAsync();

        TempData["Toast"] =
            "Your payroll error report has been submitted for administrator review.";

        return RedirectToPage();
    }
}
