using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class MyPayrollModel(HrmsDbContext context, PayrollCalculationService calculation)
    : PageModel
{
    public PayrollRun? CurrentBatch { get; set; }
    public PayrollItem? MyRecord { get; set; }

    // Carry-overs added into this run (already part of the figures above), and ones waiting for the next run.
    public List<PayrollCarryOverItem> CarryOvers { get; private set; } = new();
    public List<PayrollCarryOverItem> PendingCarryOvers { get; private set; } = new();

    // How the allowance / other deductions / unpaid leave figures were reached. Null when it
    // could not be worked out (the page then simply shows no breakdown).
    public PayrollBreakdown? Breakdown { get; set; }

    // The breakdown is rebuilt from the employee's current records. If HR adjusted the figure by
    // hand, or the underlying records changed after the run was calculated, it can differ from
    // the stored amount; the page warns when that happens.
    public bool AllowanceDiffers =>
        Breakdown != null && MyRecord != null && Breakdown.AllowanceTotal != MyRecord.Allowance;
    public bool DeductionsDiffer =>
        Breakdown != null
        && MyRecord != null
        && Breakdown.DeductionTotal != MyRecord.OtherDeductions;
    public bool UnpaidLeaveDiffers =>
        Breakdown != null
        && MyRecord != null
        && Breakdown.UnpaidLeaveTotal != MyRecord.UnpaidLeaveDeduction;
    public List<PayrollErrorReport> MyReports { get; set; } = new();

    // Before the bank file: corrected inside this run. After: carried over to the next run.
    public bool AmendableNow =>
        CurrentBatch != null && PayrollReview.OpenStatuses.Contains(CurrentBatch.Status ?? "");

    public async Task<IActionResult> OnGetAsync()
    {
        var employeeId = await GetCurrentEmployeeIdAsync();
        if (employeeId == null)
            return Forbid();

        var companyId = User.GetCompanyId();
        CurrentBatch = await context
            .PayrollRuns.Where(x => x.CompanyId == companyId)
            .Where(x =>
                context.PayrollItems.Any(item =>
                    item.PayrollRunId == x.PayrollRunID
                    && item.EmployeeId == employeeId.Value
                    && !item.IsExcluded
                )
            )
            .OrderByDescending(x => x.PayrollRunID)
            .FirstOrDefaultAsync();
        if (CurrentBatch == null)
            return Page();

        MyRecord = await context.PayrollItems.FirstOrDefaultAsync(x =>
            x.PayrollRunId == CurrentBatch.PayrollRunID && x.EmployeeId == employeeId.Value
        );
        if (MyRecord == null)
            return Page();

        if (MyRecord.EmployeeViewedAt == null) // stops further reminders
        {
            MyRecord.EmployeeViewedAt = DateTime.Now;
            await context.SaveChangesAsync();
        }
        MyReports = await context
            .PayrollErrorReports.AsNoTracking()
            .Where(x => x.PayrollItemId == MyRecord.Id)
            .OrderByDescending(x => x.Id)
            .ToListAsync();
        CarryOvers = await context
            .PayrollCarryOverItems.AsNoTracking()
            .Where(x =>
                x.EmployeeId == employeeId.Value
                && x.TargetRunId == CurrentBatch.PayrollRunID
                && x.Status == "Applied"
            )
            .OrderBy(x => x.CreatedAt)
            .ToListAsync();

        PendingCarryOvers = await context
            .PayrollCarryOverItems.AsNoTracking()
            .Where(x => x.EmployeeId == employeeId.Value && x.Status == "Pending")
            .OrderBy(x => x.CreatedAt)
            .ToListAsync();

        await LoadBreakdownAsync();
        return Page();
    }

    private async Task LoadBreakdownAsync()
    {
        if (CurrentBatch == null || MyRecord == null)
            return;

        // The breakdown is an explanation only: if it cannot be built, the page still works.
        try
        {
            if (
                !DateTime.TryParseExact(
                    CurrentBatch.PayPeriod + "-01",
                    "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None,
                    out var periodStart
                )
            )
                return;

            var setup = await PayrollSettings.LoadAsync(context, CurrentBatch.CompanyId);
            if (setup == null)
                return;

            var periodEnd = periodStart.AddMonths(1).AddDays(-1);
            Breakdown = await calculation.GetBreakdownAsync(
                MyRecord.EmployeeId,
                periodStart,
                periodEnd,
                setup,
                HttpContext.RequestAborted
            );
        }
        catch (Exception) when (!HttpContext.RequestAborted.IsCancellationRequested)
        {
            Breakdown = null;
        }
    }

    public async Task<IActionResult> OnPostReportErrorAsync(
        int recordId,
        string[]? sections,
        string? description
    )
    {
        var employeeId = await GetCurrentEmployeeIdAsync();
        if (employeeId == null)
            return Forbid();

        description = description?.Trim() ?? "";
        var valid = (sections ?? [])
            .Where(s => PayrollReview.Sections.Any(x => x.Code == s))
            .Distinct()
            .ToArray();
        if (valid.Length == 0 || description.Length == 0 || description.Length > 2000)
        {
            TempData["Toast"] = Loc.T(
                "Select at least one section and describe the issue (max 2000 characters)."
            );
            return RedirectToPage();
        }
        var companyId = User.GetCompanyId();
        var record = await context.PayrollItems.FirstOrDefaultAsync(x =>
            x.Id == recordId
            && x.EmployeeId == employeeId.Value
            && !x.IsExcluded
            && context.PayrollRuns.Any(run =>
                run.PayrollRunID == x.PayrollRunId && run.CompanyId == companyId
            )
        );
        if (record == null)
            return NotFound();
        if (
            await context.PayrollErrorReports.AnyAsync(x =>
                x.PayrollItemId == record.Id && x.Status == "Pending"
            )
        )
        {
            TempData["Toast"] = Loc.T(
                "You already have a report awaiting review for this payroll."
            );
            return RedirectToPage();
        }
        context.PayrollErrorReports.Add(
            new PayrollErrorReport
            {
                PayrollRunId = record.PayrollRunId,
                PayrollItemId = record.Id,
                EmployeeId = employeeId.Value,
                Sections = string.Join(",", valid),
                Description = description,
                ReportedAt = DateTime.Now,
                Status = "Pending",
            }
        );
        await context.SaveChangesAsync(); // emits the notification event to approvers
        TempData["Toast"] = Loc.T("Your report has been sent to payroll for review.");
        return RedirectToPage();
    }

    private async Task<long?> GetCurrentEmployeeIdAsync()
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return null;
        if (User.GetCompanyId() is not { } companyId)
            return null;
        return await context
            .Users.Where(u =>
                u.Id == userId
                && u.IsActive
                && u.DeletedAt == null
                && context.Employees.Any(e =>
                    e.Id == u.EmployeeId && e.CompanyId == companyId && e.DeletedAt == null
                )
            )
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync();
    }
}
