using System.Security.Claims;
using System.Text;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll
{
    public class PayrollRunModel : PageModel
    {
        private readonly HrmsDbContext _context;
        private readonly PayrollCalculationService _payrollCalculationService;
        private readonly PayrollReviewService _review;
        private readonly PayrollCarryOverService _carry;
        public List<PayrollErrorReport> Disputes { get; set; } = new();

        public PayrollRunModel(
            HrmsDbContext context,
            PayrollCalculationService payrollCalculationService,
            PayrollReviewService review,
            PayrollCarryOverService carry
        )
        {
            _context = context;
            _payrollCalculationService = payrollCalculationService;
            _review = review;
            _carry = carry;
        }

        public PayrollRun? CurrentBatch { get; set; }

        public List<PayrollItem> Records { get; set; } = new();

        public List<string> ValidationErrors { get; set; } = new();

        [BindProperty]
        public EditRecordForm? EditForm { get; set; }

        public int ConfirmedCount { get; set; }
        public int PendingConfirmationCount { get; set; }
        public bool AllEmployeesConfirmed { get; set; }

        private bool IsHrOrAdmin() => User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN");

        private void ComputeConfirmationStatus()
        {
            ConfirmedCount = Records.Count(x => x.EmployeeViewedAt != null); // "viewed"
            PendingConfirmationCount = Records.Count - ConfirmedCount;
            AllEmployeesConfirmed = true; // employees no longer approve payroll
        }

        public static readonly List<string> Stages = new()
        {
            "Calculated",
            "Validated",
            "Approved",
            "Bank File Generated",
            "Bank File Sent",
            "Paid",
        };

        // ============================================================
        // LOAD PAGE
        // ============================================================

        public async Task OnGetAsync()
        {
            await LoadCurrentBatchAsync();

            ComputeConfirmationStatus();

            RunValidationCheck();
        }

        // ============================================================
        // STEP 1: CALCULATE
        // ============================================================

        public async Task<IActionResult> OnPostCalculateBatchAsync()
        {
            if (!IsHrOrAdmin())
            {
                return Forbid();
            }

            // ============================================================
            // DETERMINE PAYROLL PERIOD
            // ============================================================

            var periodStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

            var periodEnd = periodStart.AddMonths(1).AddDays(-1);

            var period = periodStart.ToString("yyyy-MM");

            // ============================================================
            // PREVENT DUPLICATE ACTIVE PAYROLL RUN
            // ============================================================

            // Prevent more than one payroll run for the same pay period
            var existingPayroll = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
                x.PayPeriod == period
            );

            if (existingPayroll != null)
            {
                TempData["Toast"] =
                    $"A payroll run already exists for {period}. and cannot be recalculated. Please delete the existing run first if you wish to recalculate.";
                //+ $"Payroll Run #{existingPayroll.PayrollRunID} is currently '{existingPayroll.Status}'.";

                return RedirectToPage();
            }
            // ============================================================
            // LOAD EMPLOYEES WITH VALID SALARY
            // ============================================================

            var employees = await _context
                .Employees.Where(e =>
                    // the salary history: the salary entered when the employee was created
                    _context
                        .Set<EmployeeSalaryHistory>()
                        .Any(h =>
                            h.EmployeeId == e.Id
                            && h.BasicSalary > 0
                            && h.EffectiveFrom <= DateOnly.FromDateTime(periodEnd)
                            && (
                                h.EffectiveTo == null
                                || h.EffectiveTo >= DateOnly.FromDateTime(periodStart)
                            )
                        )
                )
                .ToListAsync();

            if (!employees.Any())
            {
                TempData["Toast"] =
                    "No employees with valid salary records were found. Payroll cannot be calculated.";

                return RedirectToPage();
            }

            // ============================================================
            // LOAD PAYROLL SETUP
            // ============================================================

            var setup = await _context.PayrollSetup.FirstOrDefaultAsync();

            if (setup == null)
            {
                TempData["Toast"] = "Payroll Setup has not been configured.";

                return RedirectToPage();
            }

            // ============================================================
            // CREATE PAYROLL RUN
            // ============================================================

            var payrollRun = new PayrollRun
            {
                PayPeriod = period,
                Status = "Calculated",
                CreatedAt = DateTime.Now,
                CreatedBy = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System",
            };

            _context.PayrollRuns.Add(payrollRun);

            // Save first so PayrollRunID is generated.
            await _context.SaveChangesAsync();

            // ============================================================
            // CALCULATE EACH EMPLOYEE
            // ============================================================

            var payrollItems = new List<PayrollItem>();
            var calculationErrors = new List<string>();

            foreach (var employee in employees)
            {
                try
                {
                    var result = await _payrollCalculationService.CalculateAsync(
                        employee.Id,
                        periodStart,
                        periodEnd,
                        setup
                    );

                    var payrollItem = new PayrollItem
                    {
                        PayrollRunId = payrollRun.PayrollRunID,

                        // Employee identification
                        EmployeeId = employee.Id,
                        EmployeeName = employee.FullName,

                        // IMPORTANT:
                        // If your Employee model uses a different property
                        // name for the employee number, change this line.
                        EmployeeNumber = employee.EmployeeNo,

                        // Salary
                        BasicSalary = result.BasicSalary,
                        Allowance = result.Allowance,
                        Overtime = result.Overtime,
                        Bonus = result.Bonus,

                        // Unpaid leave
                        UnpaidLeaveDays = result.UnpaidLeaveDays,
                        UnpaidLeaveDeduction = result.UnpaidLeaveDeduction,

                        // Gross
                        GrossSalary = result.GrossSalary,

                        // Employee statutory deductions
                        EpfEmployee = result.EpfEmployee,
                        SocsoEmployee = result.SocsoEmployee,
                        EisEmployee = result.EisEmployee,
                        Pcb = result.Pcb,

                        // Other deductions
                        OtherDeductions = result.OtherDeductions,
                        TotalDeductions = result.TotalDeductions,

                        // Net
                        NetSalary = result.NetSalary,

                        // Employer contributions
                        EpfEmployer = result.EpfEmployer,
                        SocsoEmployer = result.SocsoEmployer,
                        EisEmployer = result.EisEmployer,
                        TotalEmployerContribution = result.TotalEmployerContribution,

                        // Employee confirmation
                        EmployeeConfirmed = false,
                        EmployeeConfirmedAt = null,
                    };

                    payrollItems.Add(payrollItem);
                }
                catch (Exception ex)
                {
                    calculationErrors.Add($"{employee.Id} - {employee.FullName}: {ex.Message}");
                }
            }

            // ============================================================
            // IF ANY EMPLOYEE FAILED, DELETE THE NEW PAYROLL RUN
            // ============================================================

            if (calculationErrors.Any())
            {
                _context.PayrollRuns.Remove(payrollRun);

                await _context.SaveChangesAsync();

                TempData["Toast"] =
                    "Payroll calculation failed. " + string.Join(" | ", calculationErrors.Take(3));

                return RedirectToPage();
            }

            // ============================================================
            // SAVE PAYROLL ITEMS
            // ============================================================

            _context.PayrollItems.AddRange(payrollItems);

            // ============================================================
            // LOCK APPROVED OVERTIME AND BONUSES TO THIS PAYROLL RUN
            // Only for the employees in this run, using the same rule the calculation used.
            // ============================================================

            await _payrollCalculationService.LockApprovedItemsAsync(
                payrollRun.PayrollRunID,
                payrollItems.Select(x => x.EmployeeId).ToList(),
                periodStart,
                periodEnd
            );
            await _carry.ApplyAsync(payrollRun, payrollItems);
            // ============================================================
            // UPDATE PAYROLL RUN TOTALS
            // ============================================================

            UpdatePayrollRunTotals(payrollRun, payrollItems);

            // ============================================================
            // SAVE EVERYTHING
            // ============================================================

            await _context.SaveChangesAsync();

            TempData["Toast"] =
                "Payroll batch calculated successfully, including approved overtime and approved unpaid leave.";

            return RedirectToPage();
        }

        // ============================================================
        // REFRESH PAYROLL ITEMS
        // Recalculate only employees who have NOT confirmed their payslip
        // ============================================================

        public async Task<IActionResult> OnPostRefreshBatchAsync(int batchId)
        {
            var batch = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == batchId
            );

            if (batch == null)
            {
                return NotFound();
            }

            // Refresh is only allowed while payroll is still being prepared.
            if (batch.Status != "Calculated")
            {
                TempData["Toast"] =
                    "Payroll can only be refreshed while it is in Calculated status.";

                return RedirectToPage();
            }

            var periodStart = DateTime.ParseExact(batch.PayPeriod + "-01", "yyyy-MM-dd", null);

            var periodEnd = periodStart.AddMonths(1).AddDays(-1);

            var setup = await _context.PayrollSetup.FirstOrDefaultAsync();

            if (setup == null)
            {
                TempData["Toast"] = "Payroll Setup has not been configured.";
                return RedirectToPage();
            }

            var items = await _context
                .PayrollItems.Where(x => x.PayrollRunId == batchId)
                .ToListAsync();

            var refreshedCount = 0;
            var skippedConfirmedCount = 0;
            var errors = new List<string>();
            var recalculated = new List<PayrollItem>();
            foreach (var item in items)
            {
                if (item.IsManuallyAdjusted || item.IsExcluded)
                {
                    skippedConfirmedCount++;
                    continue;
                }
                try
                {
                    // payrollRunId: this run's own locked overtime/bonuses must be counted again
                    // (before this, a refresh silently dropped all overtime to 0).
                    var result = await _payrollCalculationService.CalculateAsync(
                        item.EmployeeId,
                        periodStart,
                        periodEnd,
                        setup,
                        payrollRunId: batchId
                    );

                    // Recalculate the payroll item
                    item.BasicSalary = result.BasicSalary;
                    item.Allowance = result.Allowance;
                    item.Overtime = result.Overtime;
                    item.Bonus = result.Bonus;

                    item.UnpaidLeaveDays = result.UnpaidLeaveDays;
                    item.UnpaidLeaveDeduction = result.UnpaidLeaveDeduction;

                    item.GrossSalary = result.GrossSalary;

                    item.EpfEmployee = result.EpfEmployee;
                    item.SocsoEmployee = result.SocsoEmployee;
                    item.EisEmployee = result.EisEmployee;
                    item.Pcb = result.Pcb;

                    item.OtherDeductions = result.OtherDeductions;
                    item.TotalDeductions = result.TotalDeductions;

                    item.NetSalary = result.NetSalary;

                    item.EpfEmployer = result.EpfEmployer;
                    item.SocsoEmployer = result.SocsoEmployer;
                    item.EisEmployer = result.EisEmployer;
                    item.TotalEmployerContribution = result.TotalEmployerContribution;

                    refreshedCount++;
                    recalculated.Add(item);
                }
                catch (Exception ex)
                {
                    errors.Add($"{item.EmployeeId} - {item.EmployeeName}: {ex.Message}");
                }
            }

            if (errors.Any())
            {
                TempData["Toast"] =
                    "Refresh completed with errors: " + string.Join(" | ", errors.Take(3));

                return RedirectToPage();
            }

            // overtime / bonuses approved since the run was created are picked up and locked now
            await _payrollCalculationService.LockApprovedItemsAsync(
                batchId,
                recalculated.Select(x => x.EmployeeId).ToList(),
                periodStart,
                periodEnd
            );

            // re-adds carry-overs lost by recalculation
            await _carry.ApplyAsync(batch, recalculated);

            // Recalculate payroll batch totals
            UpdatePayrollRunTotals(batch, items);

            await _context.SaveChangesAsync();

            TempData["Toast"] =
                $"Payroll refreshed. {refreshedCount} employee(s) recalculated. "
                + $"{skippedConfirmedCount} confirmed employee(s) were left unchanged.";

            return RedirectToPage();
        }

        // ============================================================
        // STEP 2: VALIDATE
        // ============================================================

        public async Task<IActionResult> OnPostValidateBatchAsync(int batchId)
        {
            if (!IsHrOrAdmin())
            {
                return Forbid();
            }

            CurrentBatch = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == batchId
            );

            if (CurrentBatch == null)
            {
                TempData["Toast"] = "Payroll run not found.";
                return RedirectToPage();
            }

            if (CurrentBatch.Status != "Calculated")
            {
                TempData["Toast"] = "Only a Calculated payroll run can be validated.";
                return RedirectToPage();
            }

            Records = await _context
                .PayrollItems.Where(x => x.PayrollRunId == batchId)
                .ToListAsync();

            if (Records.Count == 0)
            {
                TempData["Toast"] =
                    "Cannot validate this payroll run because it has no payroll items.";
                return RedirectToPage();
            }

            RunValidationCheck();
            if (ValidationErrors.Count > 0)
            {
                TempData["Toast"] =
                    "Payroll validation failed. Review the listed errors and correct the payroll items.";
                return RedirectToPage();
            }

            CurrentBatch.Status = "Validated";
            await _context.SaveChangesAsync();

            TempData["Toast"] = "Payroll run validated successfully.";
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostSendRemindersAsync(int batchId)
        {
            if (!IsHrOrAdmin())
                return Forbid();
            var sent = await _review.SendRemindersAsync(batchId);
            TempData["Toast"] = sent switch
            {
                < 0 => "Reminders can only be sent before the bank file is generated.",
                0 =>
                    "No reminders sent: everyone has reviewed their payroll or was reminded recently.",
                _ => $"Reminder sent to {sent} employee(s).",
            };
            return RedirectToPage();
        }

        // Before bank file: the admin has corrected the figures (Adjust Payslip), mark it Amended.
        // After bank file: record a carry-over (section + signed amount) for the next run.
        public async Task<IActionResult> OnPostResolveDisputeAsync(
            int reportId,
            string? remarks,
            string? section,
            decimal? amount
        )
        {
            if (!IsHrOrAdmin())
                return Forbid();
            var report = await _context.PayrollErrorReports.FirstOrDefaultAsync(x =>
                x.Id == reportId && x.Status == "Pending"
            );
            var run =
                report == null
                    ? null
                    : await _context.PayrollRuns.FirstOrDefaultAsync(x =>
                        x.PayrollRunID == report.PayrollRunId
                    );
            if (report == null || run == null)
            {
                TempData["Toast"] = "Report not found or already handled.";
                return RedirectToPage();
            }

            var by = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";
            if (PayrollReview.OpenStatuses.Contains(run.Status ?? ""))
            {
                report.Status = "Amended";
                report.ResolutionType = "Amended";
            }
            else
            {
                if (amount is null or 0 || string.IsNullOrWhiteSpace(section))
                {
                    TempData["Toast"] =
                        "Enter the section and the amount to carry over (negative = deduct).";
                    return RedirectToPage();
                }
                _context.PayrollCarryOverItems.Add(
                    new PayrollCarryOverItem
                    {
                        EmployeeId = report.EmployeeId,
                        SourceRunId = run.PayrollRunID,
                        SourceReportId = report.Id,
                        Section = section.Trim()[..Math.Min(30, section.Trim().Length)],
                        Description =
                            $"Carried over from payroll {run.PayPeriod}: "
                            + (remarks?.Trim() ?? report.Description),
                        Amount = amount.Value,
                        CreatedBy = by,
                        CreatedAt = DateTime.Now,
                    }
                );
                report.Status = "CarriedOver";
                report.ResolutionType = "CarryOver";
            }
            report.AdminRemarks = remarks?.Trim();
            report.ResolvedAt = DateTime.Now;
            report.ResolvedBy = by;
            await _context.SaveChangesAsync(); // notifies the employee
            TempData["Toast"] = "Report resolved.";
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostRejectDisputeAsync(int reportId, string? remarks)
        {
            if (!IsHrOrAdmin())
                return Forbid();
            var report = await _context.PayrollErrorReports.FirstOrDefaultAsync(x =>
                x.Id == reportId && x.Status == "Pending"
            );
            if (report == null || string.IsNullOrWhiteSpace(remarks))
            {
                TempData["Toast"] = "Remarks are required to reject a report.";
                return RedirectToPage();
            }
            report.Status = "Rejected";
            report.AdminRemarks = remarks.Trim();
            report.ResolvedAt = DateTime.Now;
            report.ResolvedBy =
                User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";
            await _context.SaveChangesAsync();
            return RedirectToPage();
        }

        // ============================================================
        // STEP 3: APPROVE
        // ============================================================

        public async Task<IActionResult> OnPostApproveBatchAsync(int batchId)
        {
            if (!IsHrOrAdmin())
            {
                return Forbid();
            }

            var batch = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == batchId
            );

            if (batch != null && batch.Status == "Validated")
            {
                batch.Status = "Approved";

                batch.ApprovedBy =
                    User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";

                batch.ApprovedAt = DateTime.Now;

                await _context.SaveChangesAsync();

                TempData["Toast"] = "Payroll run approved and locked for processing.";
            }

            return RedirectToPage();
        }

        // ============================================================
        // STEP 4: GENERATE BANK FILE
        // ============================================================

        public async Task<IActionResult> OnPostGenerateBankFileAsync(int batchId)
        {
            if (!IsHrOrAdmin())
            {
                return Forbid();
            }

            var batch = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == batchId
            );

            if (batch == null)
                return RedirectToPage();

            if (batch.Status != "Approved")
            {
                return RedirectToPage();
            }

            var records = await _context
                .PayrollItems.Where(x => x.PayrollRunId == batchId)
                .ToListAsync();

            if (!records.Any())
            {
                TempData["Toast"] = "Cannot generate bank file because no payroll items exist.";

                return RedirectToPage();
            }

            batch.Status = "Bank File Generated";

            await _context.SaveChangesAsync();

            TempData["Toast"] = "Bank file generated successfully.";

            return RedirectToPage();
        }

        // ============================================================
        // STEP 4B: DOWNLOAD BANK FILE
        // ============================================================

        public async Task<IActionResult> OnGetDownloadBankFileAsync(int batchId)
        {
            if (!IsHrOrAdmin())
            {
                return Forbid();
            }

            var batch = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == batchId
            );

            if (batch == null)
                return NotFound();

            var records = await _context
                .PayrollItems.Where(x => x.PayrollRunId == batchId)
                .ToListAsync();

            if (!records.Any())
            {
                return NotFound("No payroll items were found for this payroll run.");
            }

            var sb = new StringBuilder();

            sb.AppendLine($"HEADER|HQHRMS|{batch.PayPeriod}|{DateTime.Now:yyyyMMddHHmmss}");

            foreach (var r in records)
            {
                sb.AppendLine($"PAYMENT|{r.EmployeeNumber}|{r.EmployeeName}|{r.NetSalary:F2}");
            }

            sb.AppendLine($"FOOTER|COUNT={records.Count}|TOTAL={records.Sum(r => r.NetSalary):F2}");

            byte[] fileBytes = Encoding.UTF8.GetBytes(sb.ToString());

            string fileName = $"PAYROLL_BANK_FILE_{batch.PayPeriod}.txt";

            return File(fileBytes, "text/plain", fileName);
        }

        // ============================================================
        // STEP 5: MARK BANK FILE SENT
        // ============================================================

        public async Task<IActionResult> OnPostMarkBankFileSentAsync(int batchId)
        {
            if (!IsHrOrAdmin())
            {
                return Forbid();
            }

            var batch = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == batchId
            );

            if (batch != null && batch.Status == "Bank File Generated")
            {
                batch.Status = "Bank File Sent";

                await _context.SaveChangesAsync();

                TempData["Toast"] = "Bank file marked as uploaded to corporate banking portal.";
            }

            return RedirectToPage();
        }

        // ============================================================
        // STEP 6: MARK PAID + CREATE PAYSLIPS
        // ============================================================

        public async Task<IActionResult> OnPostMarkPaidAsync(int batchId)
        {
            if (!IsHrOrAdmin())
            {
                return Forbid();
            }

            var batch = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == batchId
            );

            if (batch == null)
                return RedirectToPage();

            if (batch.Status != "Bank File Sent")
                return RedirectToPage();

            // Create/update payslips from the final payroll items
            await PublishPayslipsAsync(batch.PayrollRunID);

            batch.Status = "Paid";
            batch.PayDate = DateTime.Now;

            // The bonuses in this run have now been paid out.
            var paidBonuses = await _context
                .EmployeeBonuses.Where(x =>
                    x.PayrollRunID == batch.PayrollRunID && x.Status == "Approved"
                )
                .ToListAsync();
            foreach (var bonus in paidBonuses)
            {
                bonus.Status = "Paid";
                bonus.PaidAt = DateTime.Now;
            }

            await _context.SaveChangesAsync();

            TempData["Toast"] = "Payroll finalized! Funds marked as Paid and payslips published.";

            return RedirectToPage();
        }

        // ============================================================
        // RECORD EDIT - LOAD
        // ============================================================

        public async Task<IActionResult> OnPostPrepareEditAsync(int recordId)
        {
            if (!IsHrOrAdmin())
            {
                return Forbid();
            }

            var record = await _context.PayrollItems.FirstOrDefaultAsync(x => x.Id == recordId);

            if (record == null)
            {
                TempData["Toast"] = "Payroll record could not be found.";
                return RedirectToPage();
            }

            var batch = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == record.PayrollRunId
            );

            if (batch == null)
                return RedirectToPage();

            if (!PayrollReview.OpenStatuses.Contains(batch.Status ?? ""))
            {
                TempData["Toast"] =
                    "This payroll record is locked (bank file already generated). Use a carry-over instead.";
                return RedirectToPage();
            }

            if (batch.Status != "Calculated")
            {
                TempData["Toast"] = "Only a calculated payroll run can be edited.";
                return RedirectToPage();
            }

            CurrentBatch = batch;

            Records = await _context
                .PayrollItems.Where(x => x.PayrollRunId == batch.PayrollRunID)
                .ToListAsync();

            EditForm = new EditRecordForm
            {
                RecordId = record.Id,

                // Use the actual EmployeeName stored
                // in PayrollItem.
                EmployeeName = record.EmployeeName,

                Allowances = record.Allowance,

                Deductions = record.TotalDeductions,
            };

            return Page();
        }

        // ============================================================
        // RECORD EDIT - SAVE
        // ============================================================

        public async Task<IActionResult> OnPostUpdateRecordAsync()
        {
            if (!IsHrOrAdmin())
            {
                return Forbid();
            }

            if (EditForm == null)
            {
                TempData["Toast"] = "No payroll record was selected.";

                return RedirectToPage();
            }

            var record = await _context.PayrollItems.FirstOrDefaultAsync(x =>
                x.Id == EditForm.RecordId
            );

            if (record == null)
            {
                TempData["Toast"] = "Payroll record could not be found.";

                return RedirectToPage();
            }

            var batch = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == record.PayrollRunId
            );

            if (batch == null)
                return RedirectToPage();

            if (batch.Status != "Calculated")
            {
                TempData["Toast"] = "Only a calculated payroll run can be edited.";
                return RedirectToPage();
            }

            // ========================================================
            // UPDATE ALLOWANCE
            // ========================================================

            record.Allowance = EditForm.Allowances;

            // The figures changed, so the employee's earlier confirmation
            // (if any) no longer reflects what they'll actually be paid.
            record.EmployeeConfirmed = false;
            record.EmployeeConfirmedAt = null;

            // ========================================================
            // RECALCULATE GROSS AUTOMATICALLY
            // ========================================================

            record.GrossSalary =
                record.BasicSalary + record.Allowance + record.Overtime + record.Bonus;

            // ========================================================
            // UPDATE TOTAL DEDUCTIONS
            // ========================================================

            record.TotalDeductions = EditForm.Deductions;

            // ========================================================
            // RECALCULATE NET AUTOMATICALLY
            // ========================================================

            record.NetSalary = record.GrossSalary - record.TotalDeductions;
            record.IsManuallyAdjusted = true;
            var reopened = batch.Status != "Calculated";
            if (reopened)
            {
                batch.Status = "Calculated";
                batch.ApprovedBy = null;
                batch.ApprovedAt = null;
            } // forces re-validate + re-approve
            // final toast:
            TempData["Toast"] =
                $"Updated payroll record for {record.EmployeeName}."
                + (
                    reopened
                        ? " The run was returned to Calculated: validate and approve it again."
                        : ""
                );
            // Refresh PayrollRun totals
            var items = await _context
                .PayrollItems.Where(x => x.PayrollRunId == batch.PayrollRunID)
                .ToListAsync();

            UpdatePayrollRunTotals(batch, items);

            await _context.SaveChangesAsync();

            TempData["Toast"] = $"Updated payroll record for {record.EmployeeName}.";

            return RedirectToPage();
        }

        // ============================================================
        // LOAD CURRENT ACTIVE PAYROLL
        // ============================================================

        private async Task LoadCurrentBatchAsync()
        {
            CurrentBatch = await _context
                .PayrollRuns.Where(x => x.Status != "Paid")
                .OrderByDescending(x => x.PayrollRunID)
                .FirstOrDefaultAsync();

            if (CurrentBatch == null)
            {
                Records = new List<PayrollItem>();
                return;
            }

            Records = await _context
                .PayrollItems.Where(x => x.PayrollRunId == CurrentBatch.PayrollRunID)
                .ToListAsync();

            Disputes = await _context
                .PayrollErrorReports.AsNoTracking()
                .Where(x => x.PayrollRunId == CurrentBatch.PayrollRunID)
                .OrderBy(x => x.Status == "Pending" ? 0 : 1)
                .ThenByDescending(x => x.Id)
                .ToListAsync();
        }

        // ============================================================
        // VALIDATION
        // ============================================================

        private void RunValidationCheck()
        {
            ValidationErrors.Clear();

            if (CurrentBatch == null)
                return;

            foreach (var r in Records)
            {
                if (r.BasicSalary <= 0)
                {
                    ValidationErrors.Add(
                        $"[Error] Employee {r.EmployeeId} does not have a valid basic salary."
                    );
                }

                if (r.GrossSalary <= 0)
                {
                    ValidationErrors.Add(
                        $"[Error] Employee {r.EmployeeId} has zero or negative gross salary."
                    );
                }

                if (r.TotalDeductions < 0)
                {
                    ValidationErrors.Add(
                        $"[Error] Employee {r.EmployeeId} has invalid deductions."
                    );
                }

                if (r.NetSalary < 0)
                {
                    ValidationErrors.Add(
                        $"[Error] Employee {r.EmployeeId} has negative net pay "
                            + $"(RM {r.NetSalary:N2})."
                    );
                }

                if (r.NetSalary == 0)
                {
                    ValidationErrors.Add($"[Error] Employee {r.EmployeeId} has zero net pay.");
                }
            }
        }

        // ============================================================
        // UPDATE PAYROLL RUN TOTALS
        // ============================================================

        private void UpdatePayrollRunTotals(PayrollRun batch, IEnumerable<PayrollItem> items)
        {
            var itemList = items.ToList();

            batch.EmployeeCount = itemList.Count;

            batch.TotalGross = itemList.Sum(x => x.GrossSalary);

            batch.TotalEmployeeDeductions = itemList.Sum(x => x.TotalDeductions);

            batch.TotalNetPayout = itemList.Sum(x => x.NetSalary);

            batch.TotalEpfEmployee = itemList.Sum(x => x.EpfEmployee);

            batch.TotalEpfEmployer = itemList.Sum(x => x.EpfEmployer);

            batch.TotalSocsoEmployee = itemList.Sum(x => x.SocsoEmployee);

            batch.TotalSocsoEmployer = itemList.Sum(x => x.SocsoEmployer);

            batch.TotalEisEmployee = itemList.Sum(x => x.EisEmployee);

            batch.TotalEisEmployer = itemList.Sum(x => x.EisEmployer);

            batch.TotalPcb = itemList.Sum(x => x.Pcb);

            batch.TotalEmployerContributions = itemList.Sum(x => x.TotalEmployerContribution);
        }

        // ============================================================
        // CREATE / UPDATE PAYSLIPS
        // ============================================================

        private async Task PublishPayslipsAsync(int payrollRunId)
        {
            var items = await _context
                .PayrollItems.Where(x => x.PayrollRunId == payrollRunId)
                .ToListAsync();

            foreach (var item in items)
            {
                var payslip = await _context.Payslips.FirstOrDefaultAsync(x =>
                    x.PayrollRunID == payrollRunId && x.EmployeeID == item.EmployeeId
                );

                if (payslip == null)
                {
                    payslip = new Payslip
                    {
                        PayrollRunID = payrollRunId,
                        EmployeeID = item.EmployeeId,
                    };

                    _context.Payslips.Add(payslip);
                }

                payslip.BasicSalary = item.BasicSalary;

                payslip.Allowances = item.Allowance;

                payslip.Overtime = item.Overtime;

                payslip.Bonus = item.Bonus;

                payslip.UnpaidLeaveDays = item.UnpaidLeaveDays;
                payslip.UnpaidLeaveDeduction = item.UnpaidLeaveDeduction;

                payslip.GrossPay = item.GrossSalary;

                payslip.EPF_Deduction = item.EpfEmployee;

                payslip.SOCSO_Deduction = item.SocsoEmployee;

                payslip.PCB_Deduction = item.Pcb;

                payslip.TotalDeductions = item.TotalDeductions;

                payslip.NetPay = item.NetSalary;
            }
        }
    }

    // ================================================================
    // EDIT FORM
    // ================================================================

    public class EditRecordForm
    {
        public int RecordId { get; set; }

        public string EmployeeName { get; set; } = string.Empty;

        public decimal Allowances { get; set; }

        public decimal Deductions { get; set; }

        public decimal EpfEmployee { get; set; }
        public decimal SocsoEmployee { get; set; }
        public decimal EisEmployee { get; set; }
    }
}
