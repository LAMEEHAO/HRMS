using System.Security.Claims;
using System.Text;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsLogin.Pages.Payroll
{
    [Authorize]
    public class PayrollRunModel : PageModel
    {
        private readonly HrmsDbContext _context;
        private readonly PayrollCalculationService _payrollCalculationService;
        private readonly PayrollReviewService _review;
        private readonly PayrollCarryOverService _carry;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly INavigationPermissionService? _navigation;
        private readonly IHrmsAuditWriter _audit;
        private IQueryable<PayrollRun> CompanyPayrollRuns =>
            _context.PayrollRuns.Where(run => run.CompanyId == _companyContext.RequireCompanyId());

        private IQueryable<PayrollItem> CompanyPayrollItems =>
            from item in _context.PayrollItems
            join run in CompanyPayrollRuns on item.PayrollRunId equals run.PayrollRunID
            select item;

        private IQueryable<PayrollErrorReport> CompanyPayrollErrorReports =>
            from report in _context.PayrollErrorReports
            join run in CompanyPayrollRuns on report.PayrollRunId equals run.PayrollRunID
            select report;

        private bool _canManage;
        public bool CanApprovePayroll { get; private set; }
        public bool CanManagePayroll => _canManage;
        public bool CanExportBankFile { get; private set; }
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

        /// <summary>Pay periods ("yyyy-MM") that already have a run, so the form can disable them.</summary>
        public List<string> ExistingPeriods { get; private set; } = new();
        public int DefaultMonth => DateTime.Today.Month;
        public int DefaultYear => DateTime.Today.Year;
        public int Pages => Math.Max(1, (int)Math.Ceiling(FilteredTotal / (double)PageSize));

        public PayrollRunModel(
            HrmsDbContext context,
            PayrollCalculationService payrollCalculationService,
            PayrollReviewService review,
            PayrollCarryOverService carry,
            ICurrentCompanyContext companyContext,
            IHrmsAuditWriter audit,
            INavigationPermissionService? navigation = null
        )
        {
            _context = context;
            _payrollCalculationService = payrollCalculationService;
            _review = review;
            _carry = carry;
            _companyContext = companyContext;
            _navigation = navigation;
            _audit = audit;
        }

        public override async Task OnPageHandlerExecutionAsync(
            Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutingContext handlerContext,
            Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutionDelegate next
        )
        {
            if (_navigation?.IsDatabaseDriven == true)
            {
                var access = await _navigation.GetModuleAccessAsync(
                    User,
                    "payroll-run",
                    HttpContext.RequestAborted
                );
                if (access == null)
                {
                    handlerContext.Result = Forbid();
                    return;
                }
                _canManage = access.IsSystemAccount || access.CanEdit;
                CanApprovePayroll = access.IsSystemAccount || access.CanApprove;
                CanExportBankFile = access.IsSystemAccount || access.CanExport || access.CanApprove;
            }
            else
            {
                _canManage = User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN");
                if (!_canManage)
                {
                    handlerContext.Result = Forbid();
                    return;
                }
                CanApprovePayroll = _canManage;
                CanExportBankFile = _canManage;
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
            var query = CompanyPayrollErrorReports.AsNoTracking().AsQueryable();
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
            var runs = await CompanyPayrollRuns
                .AsNoTracking()
                .Where(r => runIds.Contains(r.PayrollRunID))
                .ToDictionaryAsync(r => r.PayrollRunID);
            var itemIds = reports.Select(r => r.PayrollItemId).Distinct().ToList();
            var items = await CompanyPayrollItems
                .AsNoTracking()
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
                            ?? Loc.T("Employee {0}", report.EmployeeId),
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

            var companyId = _companyContext.RequireCompanyId();
            ExistingPeriods = await CompanyPayrollRuns
                .AsNoTracking()
                .Where(x => x.CompanyId == companyId)
                .Select(x => x.PayPeriod)
                .ToListAsync();
        }

        // ============================================================
        // STEP 1: CALCULATE
        // ============================================================

        public async Task<IActionResult> OnPostCalculateBatchAsync(int? month, int? year)
        {
            var companyId = _companyContext.RequireCompanyId();

            if (!IsHrOrAdmin())
            {
                TempData["Toast"] = Loc.T("You don't have access to do this.");
                return RedirectToPage();
            }

            // ============================================================
            // DETERMINE PAYROLL PERIOD (chosen by the user; defaults to this month)
            // ============================================================
            var m = month ?? DateTime.Today.Month;
            var y = year ?? DateTime.Today.Year;

            if (m < 1 || m > 12 || y < 2000 || y > 2100)
            {
                TempData["Toast"] = "Choose a valid month and year (2000 to 2100).";
                return RedirectToPage();
            }

            var periodStart = new DateTime(y, m, 1);
            var periodEnd = periodStart.AddMonths(1).AddDays(-1);
            var period = periodStart.ToString("yyyy-MM");

            var pcbSnapshots = new List<(PayrollItem Item, EmployeePcbHistory? History)>();

            // ============================================================
            // ONE RUN PER PAY PERIOD
            // ============================================================
            var periodTaken = await CompanyPayrollRuns.AnyAsync(x =>
                x.CompanyId == companyId && x.PayPeriod == period
            );
            if (periodTaken)
            {
                TempData["Toast"] = Loc.T(
                    "A payroll run already exists for {0} and cannot be recalculated. Please delete the existing run first if you wish to recalculate.",
                    periodStart.ToString("MMMM yyyy")
                );
                return RedirectToPage();
            }

            // The page only shows one unfinished run, so don't allow a second to start.
            var openRun = await CompanyPayrollRuns
                .Where(x => x.CompanyId == companyId && x.Status != "Paid")
                .Select(x => x.PayPeriod)
                .FirstOrDefaultAsync();
            if (openRun != null)
            {
                TempData["Toast"] =
                    $"Finish the payroll run for {openRun} before starting another.";
                return RedirectToPage();
            }

            var laterRuns = await CompanyPayrollRuns
                .Where(x => x.CompanyId == companyId && string.Compare(x.PayPeriod, period) > 0)
                .Select(x => x.PayPeriod)
                .ToListAsync();

            var earlierMissing =
                !await CompanyPayrollRuns.AnyAsync(x =>
                    x.CompanyId == companyId
                    && x.PayPeriod.StartsWith(y + "-")
                    && string.Compare(x.PayPeriod, period) < 0
                )
                && m > 1;

            var warning = "";
            if (laterRuns.Count > 0)
                warning +=
                    $" Later runs exist ({string.Join(", ", laterRuns)}); their PCB was not recalculated.";
            if (earlierMissing)
                warning +=
                    $" No earlier {y} run exists, so year-to-date PCB figures may be incomplete unless brought-forward values are set in the PCB profile.";

            // ============================================================
            // LOAD EMPLOYEES WITH VALID SALARY
            // ============================================================

            var periodStartDate = DateOnly.FromDateTime(periodStart);
            var periodEndDate = DateOnly.FromDateTime(periodEnd);

            var employees = await _context
                .Employees.Where(e =>
                    e.CompanyId == companyId
                    && e.DeletedAt == null
                    // Had joined by the end of the period
                    && e.DateOfJoining <= periodEndDate
                    // Still employed at some point in the period. With no last working date, the
                    // employee must currently be active; with one, it must not be before the period.
                    && (
                        (e.LastWorkingDate == null && e.IsActive)
                        || (e.LastWorkingDate != null && e.LastWorkingDate >= periodStartDate)
                    )
                    && _context
                        .Set<EmployeeSalaryHistory>()
                        .Any(h =>
                            h.EmployeeId == e.Id
                            && h.BasicSalary > 0
                            && h.EffectiveFrom <= periodEndDate
                            && (h.EffectiveTo == null || h.EffectiveTo >= periodStartDate)
                        )
                )
                .ToListAsync();

            if (!employees.Any())
            {
                TempData["Toast"] = Loc.T(
                    "No employees with valid salary records were found. Payroll cannot be calculated."
                );

                return RedirectToPage();
            }

            // ============================================================
            // LOAD PAYROLL SETUP
            // ============================================================

            var setup = await PayrollSettings.LoadAsync(_context, companyId);

            if (setup == null)
            {
                TempData["Toast"] = Loc.T("Payroll Setup has not been configured.");

                return RedirectToPage();
            }

            // ============================================================
            // CREATE PAYROLL RUN
            // ============================================================

            var runInputs = await _payrollCalculationService.LoadRunInputsAsync(
                employees.Select(row => row.Id).ToArray(),
                periodStart,
                periodEnd,
                null,
                HttpContext.RequestAborted
            );

            var payrollRun = new PayrollRun
            {
                CompanyId = companyId,
                PayPeriod = period,
                Status = "Calculated",
                CreatedAt = DateTime.Now,
                CreatedBy = User.FindFirstValue(ClaimTypes.Email) ?? await CurrentUserNameAsync(),
            };

            _context.PayrollRuns.Add(payrollRun);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                TempData["Toast"] =
                    $"A payroll run for {periodStart:MMMM yyyy} was just created. Refresh the page.";
                return RedirectToPage();
            }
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
                        setup,
                        cancellationToken: default,
                        payrollRunId: null,
                        inputs: runInputs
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

                        // Tax
                        TaxableAllowance = result.TaxableAllowance,
                        NonTaxableAllowance = result.NonTaxableAllowance,
                        TaxableDeductions = result.TaxableDeductions,
                        NonTaxableDeductions = result.NonTaxableDeductions,
                        TaxablePay = result.TaxablePay,
                    };

                    payrollItems.Add(payrollItem);
                    pcbSnapshots.Add((payrollItem, result.PcbHistory));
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
                    Loc.T("Payroll calculation failed.")
                    + " "
                    + string.Join(" | ", calculationErrors.Take(3));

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
            await SavePcbSnapshotsAsync(payrollRun.PayrollRunID, pcbSnapshots);
            // ============================================================
            // UPDATE PAYROLL RUN TOTALS
            // ============================================================

            UpdatePayrollRunTotals(payrollRun, payrollItems);

            // ============================================================
            // SAVE EVERYTHING
            // ============================================================

            await _context.SaveChangesAsync();

            TempData["Toast"] =
                Loc.T(
                    "Payroll batch {0} calculated successfully, including approved overtime and approved unpaid leave.",
                    periodStart.ToString("MMMM yyyy")
                ) + warning;

            return RedirectToPage();
        }

        // ============================================================
        // REFRESH PAYROLL ITEMS
        // Recalculate only employees who have NOT confirmed their payslip
        // ============================================================
        // Recalculates every non-adjusted, non-excluded item of a Calculated run.
        private async Task<(int Refreshed, int Skipped, List<string> Errors)> RefreshRunAsync(
            PayrollRun batch
        )
        {
            var errors = new List<string>();
            var setup = await PayrollSettings.LoadAsync(_context, batch.CompanyId);
            if (setup == null)
            {
                errors.Add(Loc.T("Payroll Setup has not been configured."));
                return (0, 0, errors);
            }

            var periodStart = DateTime.ParseExact(batch.PayPeriod + "-01", "yyyy-MM-dd", null);
            var periodEnd = periodStart.AddMonths(1).AddDays(-1);

            var items = await CompanyPayrollItems
                .Where(x => x.PayrollRunId == batch.PayrollRunID)
                .ToListAsync();

            var runInputs = await _payrollCalculationService.LoadRunInputsAsync(
                items
                    .Where(row => !row.IsManuallyAdjusted && !row.IsExcluded)
                    .Select(row => row.EmployeeId)
                    .Distinct()
                    .ToArray(),
                periodStart,
                periodEnd,
                batch.PayrollRunID,
                HttpContext.RequestAborted
            );

            var refreshed = 0;
            var skipped = 0;
            var recalculated = new List<PayrollItem>();

            var pcbSnapshots = new List<(PayrollItem Item, EmployeePcbHistory? History)>();

            foreach (var item in items)
            {
                if (item.IsManuallyAdjusted || item.IsExcluded)
                {
                    skipped++;
                    continue;
                }

                try
                {
                    var result = await _payrollCalculationService.CalculateAsync(
                        item.EmployeeId,
                        periodStart,
                        periodEnd,
                        setup,
                        cancellationToken: default,
                        payrollRunId: batch.PayrollRunID,
                        inputs: runInputs
                    );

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
                    item.TaxableAllowance = result.TaxableAllowance;
                    item.NonTaxableAllowance = result.NonTaxableAllowance;
                    item.TaxableDeductions = result.TaxableDeductions;
                    item.NonTaxableDeductions = result.NonTaxableDeductions;
                    item.TaxablePay = result.TaxablePay;
                    pcbSnapshots.Add((item, result.PcbHistory));

                    refreshed++;
                    recalculated.Add(item);
                }
                catch (Exception ex)
                {
                    errors.Add($"{item.EmployeeId} - {item.EmployeeName}: {ex.Message}");
                }
            }

            // Nothing is saved if any employee failed, same as before.
            if (errors.Count > 0)
                return (refreshed, skipped, errors);

            await _payrollCalculationService.LockApprovedItemsAsync(
                batch.PayrollRunID,
                recalculated.Select(x => x.EmployeeId).ToList(),
                periodStart,
                periodEnd
            );
            await _carry.ApplyAsync(batch, recalculated);
            await SavePcbSnapshotsAsync(batch.PayrollRunID, pcbSnapshots);
            UpdatePayrollRunTotals(batch, items);
            await _context.SaveChangesAsync();

            return (refreshed, skipped, errors);
        }

        private async Task SavePcbSnapshotsAsync(
            int runId,
            IEnumerable<(PayrollItem Item, EmployeePcbHistory? History)> snapshots
        )
        {
            var histories = new List<EmployeePcbHistory>();
            foreach (var (item, history) in snapshots)
            {
                if (history is null)
                    continue;

                history.MtdPaid = item.Pcb;
                histories.Add(history);
            }
            await _payrollCalculationService.SavePcbHistoriesAsync(runId, histories, default);
        }

        public async Task<IActionResult> OnPostRefreshBatchAsync(int batchId)
        {
            if (!IsHrOrAdmin())
            {
                TempData["Toast"] = Loc.T("You don't have access to do this.");
                return RedirectToPage();
            }

            var batch = await CompanyPayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == batchId
            );
            if (batch == null)
                return NotFound();
            if (batch.Status != "Calculated")
            {
                TempData["Toast"] = Loc.T(
                    "Payroll can only be refreshed while it is in Calculated status."
                );
                return RedirectToPage();
            }

            var (refreshed, skipped, errors) = await RefreshRunAsync(batch);
            TempData["Toast"] =
                errors.Count > 0
                    ? Loc.T("Refresh completed with errors:")
                        + " "
                        + string.Join(" | ", errors.Take(3))
                    : Loc.T(
                        "Payroll refreshed. {0} recalculated, {1} manually adjusted or excluded left unchanged.",
                        refreshed,
                        skipped
                    );
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostSendRemindersAsync(int batchId)
        {
            if (!IsHrOrAdmin())
            {
                TempData["Toast"] = Loc.T("You don't have access to do this.");
                return RedirectToPage();
            }
            var sent = await _review.SendRemindersAsync(batchId);
            TempData["Toast"] = sent switch
            {
                < 0 => Loc.T("Reminders can only be sent before the bank file is generated."),
                0 => Loc.T(
                    "No reminders sent: everyone has reviewed their payroll or was reminded recently."
                ),
                _ => Loc.T("Reminder sent to {0} employee(s).", sent),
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
            {
                TempData["Toast"] = Loc.T("You don't have access to do this.");
                return RedirectToPage();
            }
            var report = await CompanyPayrollErrorReports.FirstOrDefaultAsync(x =>
                x.Id == reportId && x.Status == "Pending"
            );
            var run =
                report == null
                    ? null
                    : await CompanyPayrollRuns.FirstOrDefaultAsync(x =>
                        x.PayrollRunID == report.PayrollRunId
                    );
            if (report == null || run == null)
            {
                TempData["Toast"] = Loc.T("Report not found or already handled.");
                return RedirectToPage();
            }

            var by = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";
            remarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim();

            if (string.Equals(resolution, "CarryOver", StringComparison.OrdinalIgnoreCase))
            {
                var code = PayrollReview.Sections.FirstOrDefault(x => x.Code == section).Code;
                if (code == null || amount is null or 0)
                {
                    TempData["Toast"] = Loc.T(
                        "Choose the section and enter the amount to carry over (positive = pay the employee, negative = deduct)."
                    );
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
                TempData["Toast"] = Loc.T(
                    "Carried over RM {0} ({1}). It will be added to the employee's next payroll run.",
                    amount.Value.ToString("N2"),
                    Loc.T(PayrollReview.LabelFor(code))
                );
            }
            else
            {
                if (!PayrollReview.OpenStatuses.Contains(run.Status ?? ""))
                {
                    TempData["Toast"] = Loc.T(
                        "This payroll is already past the point where it can be corrected. Carry the correction over to the next run instead."
                    );
                    return RedirectToPage();
                }
                report.Status = "Amended";
                report.ResolutionType = "Amended";
                TempData["Toast"] = Loc.T("Report marked as corrected.");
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
            {
                TempData["Toast"] = Loc.T("You don't have access to do this.");
                return RedirectToPage();
            }
            var report = await CompanyPayrollErrorReports.FirstOrDefaultAsync(x =>
                x.Id == reportId && x.Status == "Pending"
            );
            if (report == null || string.IsNullOrWhiteSpace(remarks))
            {
                TempData["Toast"] = Loc.T("Remarks are required to reject a report.");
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
        // STEP 2: APPROVE
        // ============================================================
        public async Task<IActionResult> OnPostApproveBatchAsync(int batchId)
        {
            if (!CanApprovePayroll)
            {
                TempData["Toast"] = Loc.T("You don't have access to do this.");
                return RedirectToPage();
            }
            CurrentBatch = await CompanyPayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == batchId
            );

            if (CurrentBatch == null)
            {
                TempData["Toast"] = Loc.T("Payroll run not found.");
                return RedirectToPage();
            }

            if (CurrentBatch.Status is not ("Calculated" or "Validated"))
            {
                TempData["Toast"] = Loc.T(
                    "Only a Calculated or previously Validated payroll run can be approved."
                );
                return RedirectToPage();
            }

            Records = await CompanyPayrollItems
                .Where(x => x.PayrollRunId == batchId && !x.IsExcluded)
                .ToListAsync();

            if (Records.Count == 0)
            {
                TempData["Toast"] = Loc.T(
                    "Cannot approve this payroll run because it has no payroll items."
                );
                return RedirectToPage();
            }

            // Same checks the old Validate step ran (the warnings are shown again on the page).
            RunValidationCheck();
            if (ValidationErrors.Count > 0)
            {
                TempData["Toast"] = Loc.T(
                    "Payroll validation failed. Review the listed errors and correct the payroll items."
                );
                return RedirectToPage();
            }

            // Problems employees reported must be handled by HR first (edit, carry over or reject).
            if (
                await CompanyPayrollErrorReports.AnyAsync(x =>
                    x.PayrollRunId == batchId && x.Status == "Pending"
                )
            )
            {
                TempData["Toast"] = Loc.T(
                    "This run cannot be approved while employee reports are unresolved. Edit the payslip, carry the correction over to the next run, or reject the report."
                );
                return RedirectToPage();
            }

            CurrentBatch.Status = "Approved";
            CurrentBatch.ApprovedBy = await CurrentUserNameAsync();
            CurrentBatch.ApprovedAt = DateTime.Now;

            await _context.SaveChangesAsync();

            TempData["Toast"] = Loc.T(
                "Payroll validated and approved. It is locked for processing."
            );
            return RedirectToPage();
        }

        // ============================================================
        // STEP 3: GENERATE BANK FILE
        // ============================================================

        public async Task<IActionResult> OnPostGenerateBankFileAsync(int batchId)
        {
            if (!IsHrOrAdmin())
            {
                TempData["Toast"] = Loc.T("You don't have access to do this.");
                return RedirectToPage();
            }

            var batch = await CompanyPayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == batchId
            );

            if (batch == null)
                return RedirectToPage();

            if (batch.Status != "Approved")
            {
                return RedirectToPage();
            }

            var records = await CompanyPayrollItems
                .Where(x => x.PayrollRunId == batchId && !x.IsExcluded)
                .ToListAsync();

            if (!records.Any())
            {
                TempData["Toast"] = Loc.T(
                    "Cannot generate bank file because no payroll items exist."
                );

                return RedirectToPage();
            }

            batch.Status = "Bank File Generated";

            await _context.SaveChangesAsync();

            TempData["Toast"] = Loc.T("Bank file generated successfully.");

            return RedirectToPage();
        }

        // ============================================================
        // STEP 4B: DOWNLOAD BANK FILE
        // ============================================================
        public async Task<IActionResult> OnGetDownloadBankFileAsync(int batchId)
        {
            if (
                !await PayrollPageAccess.HasAsync(
                    _navigation,
                    User,
                    "payroll-run",
                    a => a.CanExport || a.CanApprove,
                    HttpContext.RequestAborted,
                    "HR_MANAGER",
                    "SUPER_ADMIN"
                )
            )
                return Forbid();
            var batch = await CompanyPayrollRuns
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.PayrollRunID == batchId);

            if (batch == null)
                return NotFound();

            // Available once the bank file has been generated, and after sending / payment.
            if (batch.Status is not ("Bank File Generated" or "Bank File Sent" or "Paid"))
                return BadRequest(
                    Loc.T("The bank file has not been generated for this payroll run yet.")
                );

            var companyId = _companyContext.RequireCompanyId();

            var records = await (
                from item in CompanyPayrollItems.AsNoTracking()
                join emp in _context.Employees.AsNoTracking() on item.EmployeeId equals emp.Id
                where item.PayrollRunId == batchId && !item.IsExcluded && emp.CompanyId == companyId
                orderby item.EmployeeNumber
                select item
            ).ToListAsync();

            if (!records.Any())
                return NotFound(Loc.T("No payroll items were found for this payroll run."));

            static string SanitizeBankField(string? value)
            {
                if (string.IsNullOrEmpty(value))
                    return string.Empty;
                return value
                    .Replace("\r\n", " ")
                    .Replace('\r', ' ')
                    .Replace('\n', ' ')
                    .Replace('|', ' ')
                    .Trim();
            }

            var sb = new StringBuilder();
            sb.AppendLine($"HEADER|HQHRMS|{batch.PayPeriod}|{DateTime.Now:yyyyMMddHHmmss}");
            foreach (var r in records)
                sb.AppendLine(
                    $"PAYMENT|{SanitizeBankField(r.EmployeeNumber)}|{SanitizeBankField(r.EmployeeName)}|{r.NetSalary:F2}"
                );
            sb.AppendLine($"FOOTER|COUNT={records.Count}|TOTAL={records.Sum(r => r.NetSalary):F2}");

            return File(
                Encoding.UTF8.GetBytes(sb.ToString()),
                "text/plain",
                $"PAYROLL_BANK_FILE_{batch.PayPeriod}.txt"
            );
        }

        // ============================================================
        // STEP 5: MARK BANK FILE SENT
        // ============================================================

        public async Task<IActionResult> OnPostMarkBankFileSentAsync(int batchId)
        {
            if (!IsHrOrAdmin())
            {
                TempData["Toast"] = Loc.T("You don't have access to do this.");
                return RedirectToPage();
            }

            var batch = await CompanyPayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == batchId
            );

            if (batch != null && batch.Status == "Bank File Generated")
            {
                batch.Status = "Bank File Sent";

                await _context.SaveChangesAsync();

                TempData["Toast"] = Loc.T(
                    "Bank file marked as uploaded to corporate banking portal."
                );
            }

            return RedirectToPage();
        }

        // The stage each status goes back to. "Paid" is deliberately missing.
        private static readonly Dictionary<string, string> PreviousStatus = new()
        {
            ["Validated"] = "Calculated",
            ["Approved"] = "Calculated",
            ["Bank File Generated"] = "Approved",
            ["Bank File Sent"] = "Bank File Generated",
        };

        public bool CanRevertCurrentRun =>
            CanApprovePayroll
            && CurrentBatch != null
            && PreviousStatus.ContainsKey(CurrentBatch.Status ?? "");

        public string? RevertTargetStatus =>
            CurrentBatch != null && PreviousStatus.TryGetValue(CurrentBatch.Status ?? "", out var t)
                ? t
                : null;

        public async Task<IActionResult> OnPostRevertStatusAsync(
            int batchId,
            string? fromStatus,
            string? reason
        )
        {
            if (!CanApprovePayroll)
            {
                TempData["Toast"] = Loc.T("You don't have access to do this.");
                return RedirectToPage();
            }

            var batch = await CompanyPayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == batchId
            );
            if (batch == null)
                return NotFound();

            if (batch.Status == "Paid")
            {
                TempData["Toast"] = Loc.T(
                    "A paid payroll run cannot be reverted. Use Recalculate paid payroll to carry differences into the next run."
                );
                return RedirectToPage();
            }

            // Stops a double click or a stale page from stepping back twice.
            if (!string.Equals(batch.Status, fromStatus, StringComparison.Ordinal))
            {
                TempData["Toast"] = Loc.T(
                    "The payroll run status changed. Refresh the page and try again."
                );
                return RedirectToPage();
            }

            if (!PreviousStatus.TryGetValue(batch.Status ?? "", out var target))
            {
                TempData["Toast"] = Loc.T(
                    "This payroll run cannot be reverted from its current status."
                );
                return RedirectToPage();
            }

            var from = batch.Status!;
            batch.Status = target;

            // Going back to Calculated means it has to be approved again.
            if (target == "Calculated")
            {
                batch.ApprovedBy = null;
                batch.ApprovedAt = null;
            }

            var note = string.IsNullOrWhiteSpace(reason) ? "" : $" Reason: {reason.Trim()}";

            _audit.RecordChanges(
                "PayrollRun",
                AuditAction.Update,
                batch.PayrollRunID,
                $"Reverted payroll run {batch.PayPeriod} from {from} to {target}.{note}",
                "Payroll Run",
                new List<AuditChange>
                {
                    new()
                    {
                        Field = "Status",
                        OldValue = from,
                        NewValue = target,
                    },
                }
            );
            await _context.SaveChangesAsync();

            TempData["Toast"] = Loc.T("Payroll run reverted from {0} to {1}.", from, target);
            return RedirectToPage();
        }

        // ============================================================
        // STEP 6: MARK PAID + CREATE PAYSLIPS
        // ============================================================

        public async Task<IActionResult> OnPostMarkPaidAsync(int batchId, CancellationToken ct)
        {
            if (!IsHrOrAdmin())
            {
                TempData["Toast"] = Loc.T("You don't have access to do this.");
                return RedirectToPage();
            }

            if (!await CompanyPayrollRuns.AnyAsync(run => run.PayrollRunID == batchId, ct))
                return RedirectToPage();

            return await PayslipWriteLock.RunAsync<IActionResult>(_context, batchId, async token =>
            {
                var batch = await CompanyPayrollRuns.FirstOrDefaultAsync(x =>
                    x.PayrollRunID == batchId, token
                );

                if (batch == null)
                    return RedirectToPage();

                if (batch.Status != "Bank File Sent")
                    return RedirectToPage();

                // Create/update payslips from the final payroll items
                await PublishPayslipsAsync(batch.PayrollRunID, token);

                batch.Status = "Paid";
                batch.PayDate = DateTime.Now;

                var excludedEmployees = await CompanyPayrollItems
                    .Where(item => item.PayrollRunId == batch.PayrollRunID && item.IsExcluded)
                    .Select(item => item.EmployeeId)
                    .ToListAsync(token);
                var bonuses = await _context
                    .EmployeeBonuses.Where(x =>
                        x.CompanyId == batch.CompanyId && x.PayrollRunID == batch.PayrollRunID
                    )
                    .ToListAsync(token);
                foreach (var bonus in bonuses)
                {
                    if (excludedEmployees.Contains(bonus.EmployeeId))
                        bonus.PayrollRunID = null;
                    else if (bonus.ApprovedAt != null && bonus.RejectedAt == null)
                        bonus.PaidAt = DateTime.Now;
                }

                if (excludedEmployees.Count != 0)
                {
                    var overtime = await _context
                        .EmployeeOvertimePay.Where(x =>
                            x.PayrollRunID == batch.PayrollRunID
                            && excludedEmployees.Contains(x.EmployeeID)
                        )
                        .ToListAsync(token);
                    foreach (var claim in overtime)
                        claim.PayrollRunID = null;

                    var carryOvers = await _context
                        .PayrollCarryOverItems.Where(x =>
                            x.TargetRunId == batch.PayrollRunID
                            && x.Status == "Applied"
                            && excludedEmployees.Contains(x.EmployeeId)
                        )
                        .ToListAsync(token);
                    foreach (var item in carryOvers)
                    {
                        item.TargetRunId = null;
                        item.AppliedAt = null;
                        item.Status = "Pending";
                    }
                }

                await _context.SaveChangesAsync(token);

                TempData["Toast"] = Loc.T(
                    "Payroll finalized! Funds marked as Paid and payslips published."
                );

                return RedirectToPage();
            }, ct) ?? StatusCode(StatusCodes.Status409Conflict);
        }

        // ============================================================
        // RECORD EDIT - LOAD
        // ============================================================

        public async Task<IActionResult> OnPostPrepareEditAsync(int recordId, int? reportId)
        {
            if (!IsHrOrAdmin())
            {
                TempData["Toast"] = Loc.T("You don't have access to do this.");
                return RedirectToPage();
            }
            var record = await CompanyPayrollItems.FirstOrDefaultAsync(x => x.Id == recordId);

            if (record == null)
            {
                TempData["Toast"] = Loc.T("Payroll record could not be found.");
                return RedirectToPage();
            }

            var batch = await CompanyPayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == record.PayrollRunId
            );

            if (batch == null)
                return RedirectToPage();

            if (!PayrollReview.OpenStatuses.Contains(batch.Status ?? ""))
            {
                TempData["Toast"] = Loc.T(
                    "This payroll record is locked (bank file already generated). Carry the correction over to the next run instead."
                );
                return RedirectToPage();
            }

            if (batch.Status != "Calculated")
            {
                TempData["Toast"] = Loc.T(
                    "Only a calculated payroll run can be edited. Carry the correction over to the next run instead."
                );
                return RedirectToPage();
            }

            CurrentBatch = batch;

            Records = await CompanyPayrollItems
                .Where(x => x.PayrollRunId == batch.PayrollRunID)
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
            EditReports = await CompanyPayrollErrorReports
                .AsNoTracking()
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
                TempData["Toast"] = Loc.T("You don't have access to do this.");
                return RedirectToPage();
            }
            if (EditForm == null)
            {
                TempData["Toast"] = Loc.T("No payroll record was selected.");

                return RedirectToPage();
            }

            var record = await CompanyPayrollItems.FirstOrDefaultAsync(x =>
                x.Id == EditForm.RecordId
            );

            if (record == null)
            {
                TempData["Toast"] = Loc.T("Payroll record could not be found.");

                return RedirectToPage();
            }

            var batch = await CompanyPayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == record.PayrollRunId
            );

            if (batch == null)
                return RedirectToPage();

            if (batch.Status != "Calculated")
            {
                TempData["Toast"] = Loc.T("Only a calculated payroll run can be edited.");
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
                TempData["Toast"] = Loc.T("Amounts cannot be negative.");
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

            var editMonth = DateTime.ParseExact(batch.PayPeriod + "-01", "yyyy-MM-dd", null);
            var ledger = await _context
                .Set<EmployeePcbHistory>()
                .FirstOrDefaultAsync(h =>
                    h.EmployeeId == record.EmployeeId
                    && (h.PayrollRunId == batch.PayrollRunID || h.PayrollRunId == null)
                    && h.TaxYear == editMonth.Year
                    && h.TaxMonth == editMonth.Month
                );
            if (ledger != null)
            {
                ledger.MtdPaid = record.Pcb;
                ledger.Notes = "PCB edited manually";
            }

            // The report this edit answers is closed as Amended (and the employee is notified).
            var closed = false;
            if (f.ReportId is int reportId)
            {
                var report = await CompanyPayrollErrorReports.FirstOrDefaultAsync(x =>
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

            var items = await CompanyPayrollItems
                .Where(x => x.PayrollRunId == batch.PayrollRunID)
                .ToListAsync();
            UpdatePayrollRunTotals(batch, items);

            await _context.SaveChangesAsync();

            TempData["Toast"] =
                Loc.T("Updated payroll record for {0}.", record.EmployeeName)
                + (closed ? Loc.T(" The employee's report was marked as corrected.") : "");

            return RedirectToPage();
        }

        // ============================================================
        // LOAD CURRENT ACTIVE PAYROLL
        // ============================================================
        private async Task LoadCurrentBatchAsync()
        {
            var companyId = _companyContext.RequireCompanyId();

            CurrentBatch = await CompanyPayrollRuns
                .AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.Status != "Paid")
                .OrderByDescending(x => x.PayrollRunID)
                .FirstOrDefaultAsync();

            if (CurrentBatch == null)
            {
                Records = new List<PayrollItem>();
                Disputes = new List<PayrollErrorReport>();
                return;
            }

            Records = await CompanyPayrollItems
                .AsNoTracking()
                .Where(x => x.PayrollRunId == CurrentBatch.PayrollRunID)
                .OrderBy(x => x.EmployeeName)
                .ToListAsync();

            Disputes = await CompanyPayrollErrorReports
                .AsNoTracking()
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

            foreach (var r in Records.Where(record => !record.IsExcluded))
            {
                if (r.BasicSalary <= 0)
                {
                    ValidationErrors.Add(
                        Loc.T(
                            "[Error] Employee {0} does not have a valid basic salary.",
                            r.EmployeeId
                        )
                    );
                }

                if (r.GrossSalary <= 0)
                {
                    ValidationErrors.Add(
                        Loc.T(
                            "[Error] Employee {0} has zero or negative gross salary.",
                            r.EmployeeId
                        )
                    );
                }

                if (r.TotalDeductions < 0)
                {
                    ValidationErrors.Add(
                        Loc.T("[Error] Employee {0} has invalid deductions.", r.EmployeeId)
                    );
                }

                if (r.NetSalary < 0)
                {
                    ValidationErrors.Add(
                        Loc.T(
                            "[Error] Employee {0} has negative net pay (RM {1}).",
                            r.EmployeeId,
                            r.NetSalary.ToString("N2")
                        )
                    );
                }

                if (r.NetSalary == 0)
                {
                    ValidationErrors.Add(
                        Loc.T("[Error] Employee {0} has zero net pay.", r.EmployeeId)
                    );
                }
            }
        }

        // ============================================================
        // UPDATE PAYROLL RUN TOTALS
        // ============================================================

        private void UpdatePayrollRunTotals(PayrollRun batch, IEnumerable<PayrollItem> items)
        {
            var itemList = items.Where(item => !item.IsExcluded).ToList();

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

        private async Task PublishPayslipsAsync(int payrollRunId, CancellationToken ct)
        {
            var items = await CompanyPayrollItems
                .Where(x => x.PayrollRunId == payrollRunId && !x.IsExcluded)
                .ToListAsync(ct);

            var existingPayslips = (
                await _context.Payslips
                    .Where(x => x.PayrollRunID == payrollRunId && x.EmployeeID.HasValue)
                    .OrderBy(x => x.PayslipID)
                    .ToListAsync(ct)
            )
                .GroupBy(x => x.EmployeeID!.Value)
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var item in items)
            {
                if (!existingPayslips.TryGetValue(item.EmployeeId, out var payslip))
                {
                    payslip = new Payslip
                    {
                        PayrollRunID = payrollRunId,
                        EmployeeID = item.EmployeeId,
                    };

                    _context.Payslips.Add(payslip);
                    existingPayslips[item.EmployeeId] = payslip;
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

                payslip.TaxableAllowance = item.TaxableAllowance;
                payslip.NonTaxableAllowance = item.NonTaxableAllowance;
                payslip.TaxableDeductions = item.TaxableDeductions;
                payslip.NonTaxableDeductions = item.NonTaxableDeductions;
                payslip.OtherDeductions = item.OtherDeductions;
                payslip.TaxablePay = item.TaxablePay;
            }
        }

        //PDF GENERATION
        /*      public async Task<IActionResult> OnGetDownloadBankPdfAsync(int batchId)
              {
                  if (
                      !await PayrollPageAccess.HasAsync(
                          _navigation,
                          User,
                          "payroll-run",
                          a => a.CanExport || a.CanApprove,
                          HttpContext.RequestAborted,
                          "HR_MANAGER",
                          "SUPER_ADMIN"
                      )
                  )
                      return Forbid();
                  var batch = await CompanyPayrollRuns
                      .AsNoTracking()
                      .FirstOrDefaultAsync(x => x.PayrollRunID == batchId);
                  if (batch == null)
                      return NotFound();
      
                  if (batch.Status is not ("Bank File Generated" or "Bank File Sent" or "Paid"))
                      return BadRequest(
                          Loc.T("The bank file has not been generated for this payroll run yet.")
                      );
      
                  var companyId = _companyContext.RequireCompanyId();
      
                  var companyName =
                      await _context
                          .Companies.AsNoTracking()
                          .Where(c => c.Id == companyId)
                          .Select(c => c.CompanyName)
                          .FirstOrDefaultAsync()
                      ?? "";
                  var items = await (
                      from item in CompanyPayrollItems.AsNoTracking()
                      join emp in _context.Employees.AsNoTracking() on item.EmployeeId equals emp.Id
                      where item.PayrollRunId == batchId && !item.IsExcluded && emp.CompanyId == companyId
                      orderby item.EmployeeName
                      select new
                      {
                          item.EmployeeId,
                          item.EmployeeNumber,
                          item.EmployeeName,
                          item.NetSalary,
                      }
                  ).ToListAsync();
      
                  if (items.Count == 0)
                      return NotFound(Loc.T("No payroll items were found for this payroll run."));
      
                  var employeeIds = items.Select(i => i.EmployeeId).Distinct().ToList();
                  var today = DateOnly.FromDateTime(DateTime.Today);
      
                  // Current, non-deleted account per employee: the primary one wins, then the latest start date.
                  var accounts = await _context
                      .Set<EmployeeBankAccount>()
                      .AsNoTracking()
                      .Where(a =>
                          employeeIds.Contains(a.EmployeeId)
                          && a.DeletedAt == null
                          && (a.ValidFrom == null || a.ValidFrom <= today)
                          && (a.ValidUntil == null || a.ValidUntil >= today)
                      )
                      .ToListAsync();
      
                  var accountByEmployee = accounts
                      .GroupBy(a => a.EmployeeId)
                      .ToDictionary(
                          g => g.Key,
                          g =>
                              g.OrderByDescending(a => a.IsPrimary)
                                  .ThenByDescending(a => a.ValidFrom)
                                  .First()
                      );
      
                  var bankIds = accounts
                      .Where(a => a.BankNameId.HasValue)
                      .Select(a => a.BankNameId!.Value)
                      .Distinct()
                      .ToList();
      
                  var bankNames = await _context
                      .Set<ReferenceValue>()
                      .AsNoTracking()
                      .Where(r => bankIds.Contains(r.Id))
                      .ToDictionaryAsync(r => r.Id, r => r.ValueName);
                  var rows = items
                      .Select(i =>
                      {
                          accountByEmployee.TryGetValue(i.EmployeeId, out var acct);
                          return new
                          {
                              i.EmployeeNumber,
                              i.EmployeeName,
                              i.NetSalary,
                              BankName = acct?.BankNameId is long id
                              && bankNames.TryGetValue(id, out var n)
                                  ? n
                                  : "",
                              BankAccountNo = string.IsNullOrWhiteSpace(acct?.AccountNumberLast4)
                                  ? ""
                                  : "****" + acct!.AccountNumberLast4,
                          };
                      })
                      .ToList();
      
                  if (rows.Count == 0)
                      return NotFound(Loc.T("No payroll items were found for this payroll run."));
      
                  var total = rows.Sum(r => r.NetSalary);
                  var printedBy = await CurrentUserNameAsync();
                  var preparedByName = await ResolveDisplayNameAsync(batch.CreatedBy);
                  var approvedByName = await ResolveDisplayNameAsync(batch.ApprovedBy);
      
                  QuestPDF.Settings.License = LicenseType.Community; // remove if the project already sets this at startup
      
                  var pdf = Document
                      .Create(document =>
                      {
                          document.Page(page =>
                          {
                              page.Size(PageSizes.A4);
                              page.Margin(30);
                              page.DefaultTextStyle(x =>
                                  x.FontSize(9).FontFamily(HrmsLogin.Services.PdfFonts.Families)
                              );
      
                              page.Header()
                                  .Column(col =>
                                  {
                                      col.Item().Text(companyName).Bold().FontSize(14);
                                      col.Item()
                                          .Text(Loc.T("Salary Bank Payment List"))
                                          .FontSize(11)
                                          .FontColor(Colors.Grey.Darken2);
                                      col.Item()
                                          .PaddingTop(8)
                                          .Border(0.5f)
                                          .Padding(6)
                                          .Row(row =>
                                          {
                                              row.RelativeItem()
                                                  .Column(c =>
                                                  {
                                                      c.Item()
                                                          .Text(Loc.T("PAY PERIOD"))
                                                          .FontSize(7)
                                                          .FontColor(Colors.Grey.Darken1);
                                                      c.Item().Text(batch.PayPeriod).Bold();
                                                  });
                                              row.RelativeItem()
                                                  .Column(c =>
                                                  {
                                                      c.Item()
                                                          .Text(Loc.T("RUN REFERENCE"))
                                                          .FontSize(7)
                                                          .FontColor(Colors.Grey.Darken1);
                                                      c.Item().Text($"PR-{batch.PayrollRunID}").Bold();
                                                  });
                                              row.RelativeItem()
                                                  .Column(c =>
                                                  {
                                                      c.Item()
                                                          .Text(Loc.T("NO. OF PAYMENTS"))
                                                          .FontSize(7)
                                                          .FontColor(Colors.Grey.Darken1);
                                                      c.Item().Text(rows.Count.ToString()).Bold();
                                                  });
                                              row.RelativeItem()
                                                  .Column(c =>
                                                  {
                                                      c.Item()
                                                          .Text(Loc.T("TOTAL (RM)"))
                                                          .FontSize(7)
                                                          .FontColor(Colors.Grey.Darken1);
                                                      c.Item().Text(total.ToString("N2")).Bold();
                                                  });
                                          });
                                      col.Item().Height(8);
                                  });
      
                              page.Content()
                                  .Column(col =>
                                  {
                                      col.Item()
                                          .Table(table =>
                                          {
                                              table.ColumnsDefinition(c =>
                                              {
                                                  c.ConstantColumn(28); // No.
                                                  c.ConstantColumn(60); // Emp No.
                                                  c.RelativeColumn(3); // Name
                                                  c.RelativeColumn(2); // Bank
                                                  c.RelativeColumn(2); // Account
                                                  c.ConstantColumn(75); // Net pay
                                              });
      
                                              table.Header(h =>
                                              {
                                                  h.Cell().Element(HeaderCell).Text(Loc.T("No.")).Bold();
                                                  h.Cell()
                                                      .Element(HeaderCell)
                                                      .Text(Loc.T("Emp No."))
                                                      .Bold();
                                                  h.Cell()
                                                      .Element(HeaderCell)
                                                      .Text(Loc.T("Employee name"))
                                                      .Bold();
                                                  h.Cell().Element(HeaderCell).Text(Loc.T("Bank")).Bold();
                                                  h.Cell()
                                                      .Element(HeaderCell)
                                                      .Text(Loc.T("Account no."))
                                                      .Bold();
                                                  h.Cell()
                                                      .Element(HeaderCell)
                                                      .AlignRight()
                                                      .Text(Loc.T("Net pay (RM)"))
                                                      .Bold();
                                              });
      
                                              var n = 0;
                                              foreach (var r in rows)
                                              {
                                                  n++;
                                                  var missing = string.IsNullOrWhiteSpace(
                                                      r.BankAccountNo
                                                  );
      
                                                  table.Cell().Element(BodyCell).Text(n.ToString());
                                                  table
                                                      .Cell()
                                                      .Element(BodyCell)
                                                      .Text(r.EmployeeNumber ?? "");
                                                  table
                                                      .Cell()
                                                      .Element(BodyCell)
                                                      .Text(r.EmployeeName ?? "");
                                                  table
                                                      .Cell()
                                                      .Element(BodyCell)
                                                      .Text(
                                                          string.IsNullOrWhiteSpace(r.BankName)
                                                              ? "-"
                                                              : r.BankName
                                                      );
                                                  if (missing)
                                                      table
                                                          .Cell()
                                                          .Element(BodyCell)
                                                          .Text(Loc.T("MISSING"))
                                                          .Bold()
                                                          .FontColor(Colors.Red.Darken2);
                                                  else
                                                      table
                                                          .Cell()
                                                          .Element(BodyCell)
                                                          .Text(r.BankAccountNo);
                                                  table
                                                      .Cell()
                                                      .Element(BodyCell)
                                                      .AlignRight()
                                                      .Text(r.NetSalary.ToString("N2"));
                                              }
      
                                              table
                                                  .Cell()
                                                  .ColumnSpan(5)
                                                  .Element(TotalCell)
                                                  .AlignRight()
                                                  .Text(Loc.T("TOTAL ({0} payments)", rows.Count))
                                                  .Bold();
                                              table
                                                  .Cell()
                                                  .Element(TotalCell)
                                                  .AlignRight()
                                                  .Text(total.ToString("N2"))
                                                  .Bold();
                                          });
      
                                      col.Item()
                                          .PaddingTop(45)
                                          .ShowEntire()
                                          .Row(row =>
                                          {
                                              row.RelativeItem()
                                                  .Column(c =>
                                                  {
                                                      c.Item()
                                                          .BorderTop(0.5f)
                                                          .PaddingTop(3)
                                                          .AlignCenter()
                                                          .Text(Loc.T("Prepared by"));
                                                      c.Item().AlignCenter().Text(preparedByName);
                                                  });
                                              row.ConstantItem(24);
                                              row.RelativeItem()
                                                  .Column(c =>
                                                  {
                                                      c.Item()
                                                          .BorderTop(0.5f)
                                                          .PaddingTop(3)
                                                          .AlignCenter()
                                                          .Text(Loc.T("Approved by"));
                                                      c.Item().AlignCenter().Text(approvedByName);
                                                      c.Item()
                                                          .AlignCenter()
                                                          .Text(
                                                              batch.ApprovedAt?.ToString("dd MMM yyyy")
                                                                  ?? ""
                                                          );
                                                  });
                                              row.ConstantItem(24);
                                              row.RelativeItem()
                                                  .Column(c =>
                                                  {
                                                      c.Item()
                                                          .BorderTop(0.5f)
                                                          .PaddingTop(3)
                                                          .AlignCenter()
                                                          .Text(Loc.T("Bank authorised signatory"));
                                                  });
                                          });
                                  });
      
                              page.Footer()
                                  .Row(row =>
                                  {
                                      row.RelativeItem()
                                          .Text(
                                              Loc.T(
                                                  "Printed {0} by {1}. Confidential: contains bank account details.",
                                                  DateTime.Now.ToString("dd MMM yyyy HH:mm"),
                                                  printedBy
                                              )
                                          )
                                          .FontSize(7)
                                          .FontColor(Colors.Grey.Darken1);
                                      row.AutoItem()
                                          .Text(t =>
                                          {
                                              t.DefaultTextStyle(x => x.FontSize(8));
                                              t.Span(Loc.T("Page") + " ");
                                              t.CurrentPageNumber();
                                              t.Span(" " + Loc.T("of") + " ");
                                              t.TotalPages();
                                          });
                                  });
                          });
                      })
                      .GeneratePdf();
      
                  return File(pdf, "application/pdf", $"PAYROLL_BANK_LIST_{batch.PayPeriod}.pdf");
              }
      */
        private const string RecalcMarker = "Recalculation of paid payroll";

        public async Task<IActionResult> OnPostRecalculatePaidAsync(int batchId, string? reason)
        {
            if (!CanApprovePayroll)
            {
                TempData["Toast"] = Loc.T("You don't have access to do this.");
                return RedirectToPage();
            }
            if (string.IsNullOrWhiteSpace(reason))
            {
                TempData["Toast"] = Loc.T("Enter a reason for the recalculation.");
                return RedirectToPage();
            }

            var batch = await CompanyPayrollRuns.FirstOrDefaultAsync(x =>
                x.PayrollRunID == batchId
            );
            if (batch == null)
                return NotFound();
            if (batch.Status != "Paid")
            {
                TempData["Toast"] = Loc.T(
                    "Only a paid payroll run can be recalculated this way. Use Refresh for an open run."
                );
                return RedirectToPage();
            }

            var ct = HttpContext.RequestAborted;
            var setup = await PayrollSettings.LoadAsync(_context, batch.CompanyId);
            if (setup == null)
            {
                TempData["Toast"] = Loc.T("Payroll Setup has not been configured.");
                return RedirectToPage();
            }

            var periodStart = DateTime.ParseExact(batch.PayPeriod + "-01", "yyyy-MM-dd", null);
            var periodEnd = periodStart.AddMonths(1).AddDays(-1);

            // Manually adjusted and excluded items were decided by HR, so they are left alone.
            var items = await CompanyPayrollItems
                .Where(x =>
                    x.PayrollRunId == batch.PayrollRunID && !x.IsExcluded && !x.IsManuallyAdjusted
                )
                .ToListAsync(ct);
            if (items.Count == 0)
            {
                TempData["Toast"] = Loc.T("Nothing to recalculate.");
                return RedirectToPage();
            }

            // Differences already carried over by an earlier recalculation of this run.
            var already = (
                await _context
                    .PayrollCarryOverItems.Where(x =>
                        x.SourceRunId == batch.PayrollRunID
                        && x.Description.StartsWith(RecalcMarker)
                        && (x.Status == "Pending" || x.Status == "Applied")
                    )
                    .ToListAsync(ct)
            )
                .GroupBy(x => (x.EmployeeId, x.Section))
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

            var inputs = await _payrollCalculationService.LoadRunInputsAsync(
                items.Select(x => x.EmployeeId).Distinct().ToArray(),
                periodStart,
                periodEnd,
                batch.PayrollRunID,
                ct
            );

            var by = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";
            var errors = new List<string>();
            var created = 0;
            decimal netTotal = 0m;
            var recalculated = new List<long>();

            foreach (var item in items)
            {
                PayrollCalculationResult r;
                try
                {
                    r = await _payrollCalculationService.CalculateAsync(
                        item.EmployeeId,
                        periodStart,
                        periodEnd,
                        setup,
                        ct,
                        batch.PayrollRunID,
                        inputs
                    );
                }
                catch (Exception ex)
                {
                    errors.Add($"{item.EmployeeId} - {item.EmployeeName}: {ex.Message}");
                    continue;
                }
                recalculated.Add(item.EmployeeId);

                // Effect on the employee's net pay: earnings up = pay more, deductions up = pay less.
                var changes = new (string Code, decimal Delta)[]
                {
                    ("BASIC", r.BasicSalary - item.BasicSalary),
                    ("ALLOWANCE", r.Allowance - item.Allowance),
                    ("OVERTIME", r.Overtime - item.Overtime),
                    ("BONUS", r.Bonus - item.Bonus),
                    ("UNPAID_LEAVE", -(r.UnpaidLeaveDeduction - item.UnpaidLeaveDeduction)),
                    ("EPF", -(r.EpfEmployee - item.EpfEmployee)),
                    ("SOCSO", -(r.SocsoEmployee - item.SocsoEmployee)),
                    ("EIS", -(r.EisEmployee - item.EisEmployee)),
                    ("PCB", -(r.Pcb - item.Pcb)),
                    ("OTHER_DED", -(r.OtherDeductions - item.OtherDeductions)),
                };

                foreach (var (code, delta) in changes)
                {
                    var amount = decimal.Round(
                        delta - already.GetValueOrDefault((item.EmployeeId, code)),
                        2
                    );
                    if (amount == 0m)
                        continue;

                    var text =
                        $"{RecalcMarker} {batch.PayPeriod} ({PayrollReview.LabelFor(code)}): {reason.Trim()}";
                    _context.PayrollCarryOverItems.Add(
                        new PayrollCarryOverItem
                        {
                            EmployeeId = item.EmployeeId,
                            SourceRunId = batch.PayrollRunID,
                            Section = code,
                            Description = text.Length > 500 ? text[..500] : text,
                            Amount = amount,
                            CreatedBy = by,
                            CreatedAt = DateTime.Now,
                        }
                    );
                    netTotal += amount;
                    created++;
                }
            }

            if (errors.Count > 0)
            {
                _context.ChangeTracker.Clear(); // nothing is saved if any employee failed
                TempData["Toast"] =
                    Loc.T("Recalculation failed.") + " " + string.Join(" | ", errors.Take(3));
                return RedirectToPage();
            }

            // Overtime or bonuses approved after the run are now counted, so lock them to this run.
            // Otherwise the next run would pay them a second time.
            await _payrollCalculationService.LockApprovedItemsAsync(
                batch.PayrollRunID,
                recalculated,
                periodStart,
                periodEnd
            );

            await _context.SaveChangesAsync(ct);

            TempData["Toast"] =
                created == 0
                    ? Loc.T("Recalculated: no differences from what was paid.")
                    : Loc.T(
                        "Recalculated: {0} adjustment(s) totalling RM {1} will be included in the next payroll run.",
                        created,
                        netTotal.ToString("N2")
                    );
            return RedirectToPage();
        }

        private static IContainer HeaderCell(IContainer c) =>
            c.Background(Colors.Grey.Lighten3).Border(0.5f).Padding(4);

        private static IContainer BodyCell(IContainer c) => c.Border(0.5f).Padding(4);

        private static IContainer TotalCell(IContainer c) =>
            c.Background(Colors.Grey.Lighten4).Border(0.5f).Padding(4);

        // Turns a stored login (email) into the employee's full name. Falls back to the stored text.
        private async Task<string> ResolveDisplayNameAsync(string? stored)
        {
            if (string.IsNullOrWhiteSpace(stored))
                return "";

            var name = await (
                from u in _context.Users.AsNoTracking()
                join e in _context.Employees.AsNoTracking() on u.EmployeeId equals (long?)e.Id
                where u.Email == stored
                select e.FullName
            ).FirstOrDefaultAsync();

            return string.IsNullOrWhiteSpace(name) ? stored : name;
        }

        // The signed-in user's full name (falls back to their email).
        private async Task<string> CurrentUserNameAsync()
        {
            if (long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return await ApprovalHandlerSupport.ActorNameAsync(
                    _context,
                    userId,
                    HttpContext.RequestAborted
                );

            return User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";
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
