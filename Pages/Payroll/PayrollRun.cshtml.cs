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
        private readonly ICurrentCompanyContext _companyContext;
        private readonly INavigationPermissionService? _navigation;
        private bool _canManage;
        public List<PayrollErrorReport> Disputes { get; set; } = new();

        //for search panel
        public const int PageSize = 20;

        [BindProperty(SupportsGet = true)]
        public long? BranchId { get; set; }

        [BindProperty(SupportsGet = true)]
        public long? DepartmentId { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Search { get; set; }

        [BindProperty(SupportsGet = true)]
        public int PageNumber { get; set; } = 1;

        public List<BranchSite> Branches { get; private set; } = new();

        public List<Department> Departments { get; private set; } = new();

        public List<PayrollItem> DisplayedRecords { get; private set; } = new();
        public Dictionary<long, string> DepartmentNameByEmployeeId { get; private set; } = new();
        public int FilteredTotal { get; private set; }

        public int Pages => Math.Max(1, (int)Math.Ceiling(FilteredTotal / (double)PageSize));

        public PayrollRunModel(
            HrmsDbContext context,
            PayrollCalculationService payrollCalculationService,
            PayrollReviewService review,
            PayrollCarryOverService carry,
            ICurrentCompanyContext companyContext,
            INavigationPermissionService? navigation = null
        )
        {
            _context = context;
            _payrollCalculationService = payrollCalculationService;
            _review = review;
            _carry = carry;
            _companyContext = companyContext;
            _navigation = navigation;
        }

        public override async Task OnPageHandlerExecutionAsync(
            Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutingContext handlerContext,
            Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutionDelegate next
        )
        {
            if (_navigation?.IsDatabaseDriven == true)
            {
                var access = await _navigation.GetModuleAccessAsync(User, "payroll-run", HttpContext.RequestAborted);
                if (access == null)
                {
                    handlerContext.Result = Forbid();
                    return;
                }
                _canManage = access.IsSystemAccount || access.CanEdit;
            }
            else
            {
                _canManage = User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN");
            }
            await next();
        }

        // ------------------------------------------------------------
        // Employee payroll reports (problems employees reported on their own payroll)
        // ------------------------------------------------------------

        /// <summary>Pending reports first, then the most recent resolved ones, across ALL runs.</summary>
        public List<ReportRow> ReportRows { get; private set; } = new();

        public int PendingReportCount { get; private set; }

        /// <summary>Payroll item id -> the section codes an employee reported on it (pending reports only).</summary>
        public Dictionary<int, HashSet<string>> FlaggedByItem { get; private set; } = new();

        /// <summary>Employee id -> carry-over already added into the displayed run.</summary>
        public Dictionary<long, decimal> CarryOverIncluded { get; private set; } = new();

        /// <summary>Carry-overs waiting for the next run.</summary>
        public int PendingCarryOverCount { get; private set; }

        public HashSet<string> EditFlagged { get; private set; } = new();
        public List<PayrollErrorReport> EditReports { get; private set; } = new();

        public bool IsFlagged(PayrollItem record, params string[] codes) =>
            FlaggedByItem.TryGetValue(record.Id, out var set) && codes.Any(set.Contains);

        public sealed class ReportRow
        {
            public PayrollErrorReport Report { get; init; } = null!;
            public string EmployeeName { get; init; } = "";
            public string PayPeriod { get; init; } = "";
            public string RunStatus { get; init; } = "";
            public int? ItemId { get; init; }
            public List<string> SectionLabels { get; init; } = new();
            public string FirstSection { get; init; } = "OTHER";

            /// <summary>The payslip can still be edited: it belongs to the displayed run and that run is Calculated.</summary>
            public bool CanEdit { get; init; }

            /// <summary>The run has not reached the bank file yet, so it can still be corrected by recalculation.</summary>
            public bool RunOpen { get; init; }
        }

        private async Task LoadReportsAsync()
        {
            var companyId = _companyContext.CompanyId;
            var query = _context.PayrollErrorReports.AsNoTracking().AsQueryable();
            if (companyId is not null)
            {
                var staff = _context
                    .Employees.Where(e => e.CompanyId == companyId.Value)
                    .Select(e => e.Id);
                query = query.Where(r => staff.Contains(r.EmployeeId));
            }

            var reports = await query
                .OrderBy(r => r.Status == "Pending" ? 0 : 1)
                .ThenByDescending(r => r.Id)
                .Take(80)
                .ToListAsync();
            PendingReportCount = reports.Count(r => r.Status == "Pending");

            var runIds = reports.Select(r => r.PayrollRunId).Distinct().ToList();
            var runs = await _context
                .PayrollRuns.AsNoTracking()
                .Where(r => runIds.Contains(r.PayrollRunID))
                .ToDictionaryAsync(r => r.PayrollRunID);
            var itemIds = reports.Select(r => r.PayrollItemId).Distinct().ToList();
            var items = await _context
                .PayrollItems.AsNoTracking()
                .Where(i => itemIds.Contains(i.Id))
                .Select(i => new { i.Id, i.EmployeeName })
                .ToDictionaryAsync(i => i.Id, i => i.EmployeeName);

            FlaggedByItem = new();
            ReportRows = new();
            foreach (var report in reports)
            {
                var codes = report
                    .Sections.Split(
                        ',',
                        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                    )
                    .ToList();
                runs.TryGetValue(report.PayrollRunId, out var run);
                var status = run?.Status ?? "";
                if (report.Status == "Pending")
                {
                    if (!FlaggedByItem.TryGetValue(report.PayrollItemId, out var set))
                        FlaggedByItem[report.PayrollItemId] = set = new();
                    foreach (var code in codes)
                        set.Add(code);
                }

                ReportRows.Add(
                    new ReportRow
                    {
                        Report = report,
                        EmployeeName =
                            items.GetValueOrDefault(report.PayrollItemId)
                            ?? $"Employee {report.EmployeeId}",
                        PayPeriod = run?.PayPeriod ?? "",
                        RunStatus = status,
                        ItemId = report.PayrollItemId,
                        SectionLabels = codes.Select(PayrollReview.LabelFor).ToList(),
                        FirstSection = codes.FirstOrDefault() ?? "OTHER",
                        RunOpen = PayrollReview.OpenStatuses.Contains(status),
                        CanEdit =
                            report.Status == "Pending"
                            && CurrentBatch != null
                            && report.PayrollRunId == CurrentBatch.PayrollRunID
                            && CurrentBatch.Status == "Calculated",
                    }
                );
            }

            CarryOverIncluded = new();
            if (CurrentBatch != null)
            {
                var applied = await _context
                    .PayrollCarryOverItems.AsNoTracking()
                    .Where(x => x.TargetRunId == CurrentBatch.PayrollRunID && x.Status == "Applied")
                    .ToListAsync();
                CarryOverIncluded = applied
                    .GroupBy(x => x.EmployeeId)
                    .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
            }
            PendingCarryOverCount = await _context.PayrollCarryOverItems.CountAsync(x =>
                x.Status == "Pending"
            );
        }

        //Search Panel

        private async Task LoadRegisterFiltersAsync()
        {
            var companyId = _companyContext.RequireCompanyId();

            Branches = await _context
                .BranchSites.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.IsActive && x.DeletedAt == null)
                .OrderBy(x => x.SiteName)
                .ToListAsync();

            Departments = await _context
                .Departments.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.IsActive)
                .OrderBy(x => x.DepartmentName)
                .ToListAsync();

            // Reuse the department list loaded for the search dropdown.
            var departmentNames = Departments.ToDictionary(x => x.Id, x => x.DepartmentName);

            // Map each employee to their department name.
            var employeeDepartments = await _context
                .Employees.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.DeletedAt == null)
                .Select(x => new { EmployeeId = x.Id, x.DepartmentId })
                .ToListAsync();

            DepartmentNameByEmployeeId = employeeDepartments.ToDictionary(
                x => x.EmployeeId,
                x => departmentNames.TryGetValue(x.DepartmentId, out var name) ? name : "Unassigned"
            );

            // Keep the existing employee filters.
            var employeeQuery = _context
                .Employees.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.DeletedAt == null);

            if (BranchId.HasValue)
                employeeQuery = employeeQuery.Where(x => x.BranchId == BranchId.Value);

            if (DepartmentId.HasValue)
                employeeQuery = employeeQuery.Where(x => x.DepartmentId == DepartmentId.Value);

            var employeeIds = await employeeQuery.Select(x => x.Id).ToListAsync();

            var employeeIdSet = employeeIds.ToHashSet();

            IEnumerable<PayrollItem> query = Records.Where(x =>
                employeeIdSet.Contains(x.EmployeeId)
            );

            var term = Search?.Trim();

            if (!string.IsNullOrWhiteSpace(term))
            {
                query = query.Where(x =>
                    (x.EmployeeName ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (x.EmployeeNumber ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)
                );
            }

            var filteredRecords = query.ToList();

            FilteredTotal = filteredRecords.Count;

            PageNumber = Math.Clamp(PageNumber, 1, Pages);

            DisplayedRecords = filteredRecords
                .Skip((PageNumber - 1) * PageSize)
                .Take(PageSize)
                .ToList();
        }

        public PayrollRun? CurrentBatch { get; set; }

        public List<PayrollItem> Records { get; set; } = new();

        public List<string> ValidationErrors { get; set; } = new();

        [BindProperty]
        public EditRecordForm? EditForm { get; set; }

        public int ConfirmedCount { get; set; }
        public int PendingConfirmationCount { get; set; }
        public bool AllEmployeesConfirmed { get; set; }

        private bool IsHrOrAdmin() => _canManage;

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
            await LoadRegisterFiltersAsync();

            ComputeConfirmationStatus();
            RunValidationCheck();

            await LoadReportsAsync();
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

            var periodStartDate = DateOnly.FromDateTime(periodStart);
            var employees = await _context
                .Employees.Where(e =>
                    // Skip deleted employees and leavers whose last working day is before this period
                    e.DeletedAt == null
                    && (
                        e.IsActive
                        || (e.LastWorkingDate != null && e.LastWorkingDate >= periodStartDate)
                    )
                    // the salary history: the salary entered when the employee was created
                    && _context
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
            if (!IsHrOrAdmin())
            {
                return Forbid();
            }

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

        // How HR answers an employee's report:
        //   * Edit the payslip (PrepareEdit / UpdateRecord) - corrects THIS run; the report closes as Amended.
        //   * CarryOver - the correction is paid or deducted in the NEXT run. Always available, and the only
        //     way once the run is past Calculated or paid.
        //   * Corrected - the cause was fixed elsewhere (e.g. the salary record) and the run recalculated;
        //     only while the run has not reached the bank file.
        public async Task<IActionResult> OnPostResolveDisputeAsync(
            int reportId,
            string? resolution,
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
            remarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim();

            if (string.Equals(resolution, "CarryOver", StringComparison.OrdinalIgnoreCase))
            {
                var code = PayrollReview.Sections.FirstOrDefault(x => x.Code == section).Code;
                if (code == null || amount is null or 0)
                {
                    TempData["Toast"] =
                        "Choose the section and enter the amount to carry over (positive = pay the employee, negative = deduct).";
                    return RedirectToPage();
                }

                var description =
                    $"Carried over from payroll {run.PayPeriod} ({PayrollReview.LabelFor(code)}): "
                    + (remarks ?? report.Description);
                _context.PayrollCarryOverItems.Add(
                    new PayrollCarryOverItem
                    {
                        EmployeeId = report.EmployeeId,
                        SourceRunId = run.PayrollRunID,
                        SourceReportId = report.Id,
                        Section = code,
                        Description = description.Length > 500 ? description[..500] : description,
                        Amount = decimal.Round(amount.Value, 2),
                        CreatedBy = by,
                        CreatedAt = DateTime.Now,
                    }
                );
                report.Status = "CarriedOver";
                report.ResolutionType = "CarryOver";
                TempData["Toast"] =
                    $"Carried over RM {amount.Value:N2} ({PayrollReview.LabelFor(code)}). It will be added to the employee's next payroll run.";
            }
            else
            {
                if (!PayrollReview.OpenStatuses.Contains(run.Status ?? ""))
                {
                    TempData["Toast"] =
                        "This payroll is already past the point where it can be corrected. Carry the correction over to the next run instead.";
                    return RedirectToPage();
                }
                report.Status = "Amended";
                report.ResolutionType = "Amended";
                TempData["Toast"] = "Report marked as corrected.";
            }

            report.AdminRemarks = remarks;
            report.ResolvedAt = DateTime.Now;
            report.ResolvedBy = by;
            await _context.SaveChangesAsync(); // notifies the employee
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

            if (
                batch != null
                && batch.Status == "Validated"
                && await _context.PayrollErrorReports.AnyAsync(x =>
                    x.PayrollRunId == batch.PayrollRunID && x.Status == "Pending"
                )
            )
            {
                TempData["Toast"] =
                    "This run cannot be approved while employee reports are unresolved. Edit the payslip, carry the correction over to the next run, or reject the report.";
                return RedirectToPage();
            }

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

        public async Task<IActionResult> OnPostPrepareEditAsync(int recordId, int? reportId)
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
                    "This payroll record is locked (bank file already generated). Carry the correction over to the next run instead.";
                return RedirectToPage();
            }

            if (batch.Status != "Calculated")
            {
                TempData["Toast"] =
                    "Only a calculated payroll run can be edited. Carry the correction over to the next run instead.";
                return RedirectToPage();
            }

            CurrentBatch = batch;

            Records = await _context
                .PayrollItems.Where(x => x.PayrollRunId == batch.PayrollRunID)
                .ToListAsync();

            EditForm = new EditRecordForm
            {
                RecordId = record.Id,
                ReportId = reportId,
                EmployeeName = record.EmployeeName,
                BasicSalary = record.BasicSalary,
                Allowances = record.Allowance,
                Overtime = record.Overtime,
                Bonus = record.Bonus,
                UnpaidLeaveDeduction = record.UnpaidLeaveDeduction,
                EpfEmployee = record.EpfEmployee,
                SocsoEmployee = record.SocsoEmployee,
                EisEmployee = record.EisEmployee,
                Pcb = record.Pcb,
                OtherDeductions = record.OtherDeductions,
            };

            // What the employee reported on this payslip, so the form can highlight it.
            EditReports = await _context
                .PayrollErrorReports.AsNoTracking()
                .Where(x => x.PayrollItemId == record.Id && x.Status == "Pending")
                .ToListAsync();
            EditFlagged = EditReports
                .SelectMany(x =>
                    x.Sections.Split(
                        ',',
                        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                    )
                )
                .ToHashSet();

            await LoadReportsAsync();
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

            var f = EditForm;
            if (
                new[]
                {
                    f.BasicSalary,
                    f.Allowances,
                    f.Overtime,
                    f.Bonus,
                    f.UnpaidLeaveDeduction,
                    f.EpfEmployee,
                    f.SocsoEmployee,
                    f.EisEmployee,
                    f.Pcb,
                    f.OtherDeductions,
                }.Any(x => x < 0 || x > 999999999m)
            )
            {
                TempData["Toast"] = "Amounts cannot be negative.";
                return RedirectToPage();
            }

            // ========================================================
            // UPDATE THE LINES, THEN RECOMPUTE GROSS, DEDUCTIONS AND NET
            // (Before, the form posted no deductions, so saving set every deduction to 0.)
            // ========================================================

            record.BasicSalary = decimal.Round(f.BasicSalary, 2);
            record.Allowance = decimal.Round(f.Allowances, 2);
            record.Overtime = decimal.Round(f.Overtime, 2);
            record.Bonus = decimal.Round(f.Bonus, 2);
            record.UnpaidLeaveDeduction = decimal.Round(f.UnpaidLeaveDeduction, 2);
            record.EpfEmployee = decimal.Round(f.EpfEmployee, 2);
            record.SocsoEmployee = decimal.Round(f.SocsoEmployee, 2);
            record.EisEmployee = decimal.Round(f.EisEmployee, 2);
            record.Pcb = decimal.Round(f.Pcb, 2);
            record.OtherDeductions = decimal.Round(f.OtherDeductions, 2);

            record.GrossSalary =
                record.BasicSalary + record.Allowance + record.Overtime + record.Bonus;
            record.TotalDeductions =
                record.EpfEmployee
                + record.SocsoEmployee
                + record.EisEmployee
                + record.Pcb
                + record.OtherDeductions
                + record.UnpaidLeaveDeduction;
            record.NetSalary = record.GrossSalary - record.TotalDeductions;
            record.IsManuallyAdjusted = true;

            // The figures changed, so the employee's earlier confirmation no longer reflects what they'll be paid.
            record.EmployeeConfirmed = false;
            record.EmployeeConfirmedAt = null;

            // The report this edit answers is closed as Amended (and the employee is notified).
            var closed = false;
            if (f.ReportId is int reportId)
            {
                var report = await _context.PayrollErrorReports.FirstOrDefaultAsync(x =>
                    x.Id == reportId && x.PayrollItemId == record.Id && x.Status == "Pending"
                );
                if (report != null)
                {
                    report.Status = "Amended";
                    report.ResolutionType = "Amended";
                    report.AdminRemarks = string.IsNullOrWhiteSpace(f.Remarks)
                        ? "Your payslip was corrected."
                        : f.Remarks.Trim();
                    report.ResolvedAt = DateTime.Now;
                    report.ResolvedBy =
                        User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";
                    closed = true;
                }
            }

            var items = await _context
                .PayrollItems.Where(x => x.PayrollRunId == batch.PayrollRunID)
                .ToListAsync();
            UpdatePayrollRunTotals(batch, items);

            await _context.SaveChangesAsync();

            TempData["Toast"] =
                $"Updated payroll record for {record.EmployeeName}."
                + (closed ? " The employee's report was marked as corrected." : "");

            return RedirectToPage();
        }

        // ============================================================
        // LOAD CURRENT ACTIVE PAYROLL
        // ============================================================

        private async Task LoadCurrentBatchAsync()
        {
            CurrentBatch = await _context
                .PayrollRuns.AsNoTracking()
                .Where(x => x.Status != "Paid")
                .OrderByDescending(x => x.PayrollRunID)
                .FirstOrDefaultAsync();

            if (CurrentBatch == null)
            {
                Records = new List<PayrollItem>();
                Disputes = new List<PayrollErrorReport>();
                return;
            }

            Records = await _context
                .PayrollItems.AsNoTracking()
                .Where(x => x.PayrollRunId == CurrentBatch.PayrollRunID)
                .OrderBy(x => x.EmployeeName)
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

                payslip.EIS_Deduction = item.EisEmployee;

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

        /// <summary>The employee report this edit answers, if it was opened from one.</summary>
        public int? ReportId { get; set; }

        public string EmployeeName { get; set; } = string.Empty;
        public string? Remarks { get; set; }

        public decimal BasicSalary { get; set; }
        public decimal Allowances { get; set; }
        public decimal Overtime { get; set; }
        public decimal Bonus { get; set; }
        public decimal UnpaidLeaveDeduction { get; set; }
        public decimal EpfEmployee { get; set; }
        public decimal SocsoEmployee { get; set; }
        public decimal EisEmployee { get; set; }
        public decimal Pcb { get; set; }
        public decimal OtherDeductions { get; set; }
    }
}
