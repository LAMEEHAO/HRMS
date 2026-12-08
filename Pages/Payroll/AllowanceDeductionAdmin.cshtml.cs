using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class AllowanceDeductionAdminModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly INavigationPermissionService? _navigation;
    private readonly ICurrentCompanyContext _companyContext;

    public AllowanceDeductionAdminModel(
        HrmsDbContext context,
        ICurrentCompanyContext companyContext,
        INavigationPermissionService? navigation = null
    )
    {
        _context = context;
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
            var access = await _navigation.GetModuleAccessAsync(User, "allowance-deduction-admin", HttpContext.RequestAborted)
                ?? await _navigation.GetModuleAccessAsync(User, "allowances-deductions", HttpContext.RequestAborted);
            var handler = handlerContext.HandlerMethod?.MethodInfo.Name;
            var allowed = access != null && (!HttpMethods.IsPost(Request.Method) || access.IsSystemAccount ||
                handler switch
                {
                    "OnPostAddAllowanceAsync" or "OnPostAddDeductionAsync" or "OnPostBulkAddAsync" => access.CanCreate,
                    "OnPostDeactivateAllowanceAsync" or "OnPostDeactivateDeductionAsync" or "OnPostDeactivateGeneralAsync" => access.CanDelete,
                    "OnPostUpdateAllowanceAsync" or "OnPostUpdateDeductionAsync" or "OnPostSyncGeneralAsync" => access.CanEdit,
                    "OnPostSaveGeneralAsync" => (await Request.ReadFormAsync(HttpContext.RequestAborted))["id"].ToString() is "" or "0"
                        ? access.CanCreate : access.CanEdit,
                    _ => false
                });
            if (!allowed)
            {
                handlerContext.Result = Forbid();
                return;
            }
        }
        else if (!User.IsInRole("HR_MANAGER") && !User.IsInRole("SUPER_ADMIN"))
        {
            handlerContext.Result = Forbid();
            return;
        }
        await next();
    }

    // ============================================================
    // EMPLOYEE LIST
    // ============================================================

    public List<EmployeeSummary> Employees { get; set; } = new();

    // ============================================================
    // EMPLOYEE DEPARTMENT
    // ============================================================
    public List<DepartmentOption> DepartmentOptions { get; set; } = new();
    public int ActiveEmployeeCount { get; set; }

    public class DepartmentOption
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int EmployeeCount { get; set; }
    }

    // ============================================================
    // GENERAL ALLOWANCES / DEDUCTIONS
    // ============================================================

    public List<GeneralItemRow> GeneralItems { get; set; } = new();

    public class GeneralItemRow
    {
        public int Id { get; set; }
        public string ItemType { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Frequency { get; set; } = string.Empty;
        public string EffectiveFrom { get; set; } = string.Empty;
        public string? EffectiveTo { get; set; }
        public bool IsTaxable { get; set; }
        public string? Reason { get; set; }
        public string Scope { get; set; } = "All";
        public List<long> DepartmentIds { get; set; } = new();
        public string AppliesTo { get; set; } = string.Empty;
        public bool IsActive { get; set; }

        /// <summary>Employees that currently receive this item.</summary>
        public int LinkedCount { get; set; }
    }

    // ============================================================
    // PAGE LOAD
    // ============================================================

    private IQueryable<Employee> CompanyEmployees =>
        _context.Employees.Where(e => e.CompanyId == _companyContext.RequireCompanyId() && e.DeletedAt == null);

    public async Task OnGetAsync()
    {
        var today = DateTime.Today;

        var employees = await CompanyEmployees.AsNoTracking()
            .OrderBy(x => x.Id)
            .Where(x => x.DeletedAt == null)
            .ToListAsync();

        var employeeIds = employees.Select(x => x.Id).ToList();

        var allowances = await _context
            .EmployeeAllowance.AsNoTracking()
            .Where(x =>
                employeeIds.Contains(x.EmployeeID)
                && x.IsActive
                && x.EffectiveFrom <= today
                && (x.EffectiveTo == null || x.EffectiveTo >= today)
            )
            .ToListAsync();

        var deductions = await _context
            .EmployeeDeduction.AsNoTracking()
            .Where(x =>
                employeeIds.Contains(x.EmployeeID)
                && x.IsActive
                && x.EffectiveFrom <= today
                && (x.EffectiveTo == null || x.EffectiveTo >= today)
            )
            .ToListAsync();

        Employees = employees
            .Select(employee => new EmployeeSummary
            {
                EmployeeID = employee.Id,

                EmployeeNumber = employee.EmployeeNo ?? string.Empty,

                EmployeeName = employee.FullName ?? string.Empty,

                TotalAllowances = allowances
                    .Where(x => x.EmployeeID == employee.Id)
                    .Where(x => x.Frequency == "Monthly")
                    .Sum(x => x.Amount),

                TotalDeductions = deductions
                    .Where(x => x.EmployeeID == employee.Id)
                    .Where(x => x.Frequency == "Monthly")
                    .Sum(x => x.Amount),
            })
            .ToList();
        var companyId = _companyContext.RequireCompanyId();

        var counts = await CompanyEmployees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.DeletedAt == null && e.IsActive)
            .GroupBy(e => e.DepartmentId)
            .Select(g => new { DepartmentId = g.Key, Count = g.Count() })
            .ToListAsync();

        ActiveEmployeeCount = counts.Sum(x => x.Count);

        var departments = await _context
            .Departments.AsNoTracking()
            .Where(d => d.CompanyId == companyId && d.IsActive)
            .OrderBy(d => d.DepartmentName)
            .ToListAsync();

        DepartmentOptions = departments
            .Select(d => new DepartmentOption
            {
                Id = d.Id,
                Name = d.DepartmentName,
                EmployeeCount = counts.FirstOrDefault(c => c.DepartmentId == d.Id)?.Count ?? 0,
            })
            .ToList();

        await LoadGeneralItemsAsync(
            companyId,
            departments.ToDictionary(d => d.Id, d => d.DepartmentName)
        );
    }

    private async Task LoadGeneralItemsAsync(
        long companyId,
        Dictionary<long, string> departmentNames
    )
    {
        var items = await _context
            .GeneralPayrollItems.AsNoTracking()
            .Where(g => g.CompanyId == companyId)
            .OrderByDescending(g => g.IsActive)
            .ThenBy(g => g.ItemType)
            .ThenBy(g => g.Name)
            .ToListAsync();

        // How many employees currently receive each item.
        var allowanceCounts = await _context
            .EmployeeAllowance.AsNoTracking()
            .Where(x => x.GeneralPayrollItemID != null && x.IsActive)
            .GroupBy(x => x.GeneralPayrollItemID!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToListAsync();

        var deductionCounts = await _context
            .EmployeeDeduction.AsNoTracking()
            .Where(x => x.GeneralPayrollItemID != null && x.IsActive)
            .GroupBy(x => x.GeneralPayrollItemID!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToListAsync();

        GeneralItems = items
            .Select(item =>
            {
                var ids = ParseDepartmentIds(item.DepartmentIds);
                var linked =
                    item.ItemType == GeneralPayrollItemTypes.Allowance
                        ? allowanceCounts.FirstOrDefault(c => c.Id == item.Id)?.Count ?? 0
                        : deductionCounts.FirstOrDefault(c => c.Id == item.Id)?.Count ?? 0;

                return new GeneralItemRow
                {
                    Id = item.Id,
                    ItemType = item.ItemType,
                    Name = item.Name,
                    Amount = item.Amount,
                    Frequency = item.Frequency,
                    EffectiveFrom = item.EffectiveFrom.ToString("yyyy-MM-dd"),
                    EffectiveTo = item.EffectiveTo?.ToString("yyyy-MM-dd"),
                    IsTaxable = item.IsTaxable,
                    Reason = item.Reason,
                    Scope = item.Scope,
                    DepartmentIds = ids,
                    AppliesTo =
                        item.Scope == "Departments"
                            ? string.Join(
                                ", ",
                                ids.Select(id =>
                                        departmentNames.TryGetValue(id, out var n) ? n : null
                                    )
                                    .Where(n => n != null)
                            )
                            : "All active employees",
                    IsActive = item.IsActive,
                    LinkedCount = linked,
                };
            })
            .ToList();
    }

    // ============================================================
    // LOAD EMPLOYEE DETAILS FOR MODAL
    // ============================================================

    public async Task<IActionResult> OnGetEmployeeDetailsAsync(long id)
    {
        var employee = await CompanyEmployees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);

        if (employee == null)
        {
            return NotFound();
        }

        var today = DateTime.Today;

        var allowances = await _context
            .EmployeeAllowance.AsNoTracking()
            .Where(x =>
                x.EmployeeID == id
                && x.IsActive
                && x.EffectiveFrom <= today
                && (x.EffectiveTo == null || x.EffectiveTo >= today)
            )
            .OrderBy(x => x.AllowanceName)
            .Select(x => new AllowanceDto
            {
                Id = x.EmployeeAllowanceID,
                Name = x.AllowanceName,
                Amount = x.Amount,
                Frequency = x.Frequency,
                EffectiveFrom = x.EffectiveFrom.ToString("yyyy-MM-dd"),
                EffectiveTo = x.EffectiveTo.HasValue
                    ? x.EffectiveTo.Value.ToString("yyyy-MM-dd")
                    : null,
                IsTaxable = x.IsTaxable,
                GeneralItemId = x.GeneralPayrollItemID,
            })
            .ToListAsync();

        var deductions = await _context
            .EmployeeDeduction.AsNoTracking()
            .Where(x =>
                x.EmployeeID == id
                && x.IsActive
                && x.EffectiveFrom <= today
                && (x.EffectiveTo == null || x.EffectiveTo >= today)
            )
            .OrderBy(x => x.DeductionName)
            .Select(x => new DeductionDto
            {
                Id = x.EmployeeDeductionID,
                Name = x.DeductionName,
                Amount = x.Amount,
                Frequency = x.Frequency,
                EffectiveFrom = x.EffectiveFrom.ToString("yyyy-MM-dd"),
                EffectiveTo = x.EffectiveTo.HasValue
                    ? x.EffectiveTo.Value.ToString("yyyy-MM-dd")
                    : null,
                IsTaxable = x.IsTaxable,
                GeneralItemId = x.GeneralPayrollItemID,
            })
            .ToListAsync();

        return new JsonResult(
            new
            {
                employeeId = employee.Id,
                employeeNumber = employee.EmployeeNo,
                employeeName = employee.FullName,
                allowances,
                deductions,
            }
        );
    }

    // ============================================================
    // ADD ALLOWANCE
    // ============================================================

    public async Task<IActionResult> OnPostAddAllowanceAsync(
        long employeeId,
        string allowanceName,
        decimal amount,
        string frequency,
        DateTime effectiveFrom,
        DateTime? effectiveTo,
        bool isTaxable
    )
    {
        if (employeeId <= 0)
        {
            return RedirectWithError(Loc.T("Invalid employee."));
        }

        if (string.IsNullOrWhiteSpace(allowanceName))
        {
            return RedirectWithError(Loc.T("Allowance name is required."));
        }

        if (amount <= 0)
        {
            return RedirectWithError(Loc.T("Allowance amount must be greater than zero."));
        }

        if (!IsValidFrequency(frequency))
        {
            return RedirectWithError(Loc.T("Invalid allowance frequency."));
        }

        if (effectiveTo.HasValue && effectiveTo.Value.Date < effectiveFrom.Date)
        {
            return RedirectWithError(
                Loc.T("Allowance effective end date cannot be earlier than the start date.")
            );
        }

        var employeeExists = await CompanyEmployees.AnyAsync(x => x.Id == employeeId);

        if (!employeeExists)
        {
            return RedirectWithError(Loc.T("Employee could not be found."));
        }

        var allowance = new EmployeeAllowance
        {
            EmployeeID = employeeId,
            AllowanceName = allowanceName.Trim(),
            Amount = amount,
            Frequency = frequency,
            EffectiveFrom = effectiveFrom.Date,
            EffectiveTo = effectiveTo?.Date,
            IsActive = true,
            IsTaxable = isTaxable,

            CreatedBy = CurrentUserName(),
            CreatedAt = DateTime.UtcNow,
        };

        _context.EmployeeAllowance.Add(allowance);

        await _context.SaveChangesAsync();

        TempData["Success"] = Loc.T("Allowance added successfully.");

        return RedirectToPage();
    }

    // ============================================================
    // UPDATE ALLOWANCE
    // ============================================================

    public async Task<IActionResult> OnPostUpdateAllowanceAsync(
        int allowanceId,
        string allowanceName,
        decimal amount,
        string frequency,
        DateTime effectiveFrom,
        DateTime? effectiveTo,
        bool isTaxable
    )
    {
        var allowance = await _context.EmployeeAllowance.FirstOrDefaultAsync(x =>
            x.EmployeeAllowanceID == allowanceId && CompanyEmployees.Any(e => e.Id == x.EmployeeID)
        );

        if (allowance == null)
        {
            return RedirectWithError(Loc.T("Allowance could not be found."));
        }

        if (allowance.GeneralPayrollItemID != null)
        {
            return RedirectWithError(GeneralManagedMessage("allowance"));
        }

        if (string.IsNullOrWhiteSpace(allowanceName))
        {
            return RedirectWithError(Loc.T("Allowance name is required."));
        }

        if (amount <= 0)
        {
            return RedirectWithError(Loc.T("Allowance amount must be greater than zero."));
        }

        if (!IsValidFrequency(frequency))
        {
            return RedirectWithError(Loc.T("Invalid allowance frequency."));
        }

        if (effectiveTo.HasValue && effectiveTo.Value.Date < effectiveFrom.Date)
        {
            return RedirectWithError(
                Loc.T("Allowance effective end date cannot be earlier than the start date.")
            );
        }

        allowance.AllowanceName = allowanceName.Trim();
        allowance.Amount = amount;
        allowance.Frequency = frequency;
        allowance.EffectiveFrom = effectiveFrom.Date;
        allowance.EffectiveTo = effectiveTo?.Date;
        allowance.IsTaxable = isTaxable;

        allowance.UpdatedBy = CurrentUserName();
        allowance.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        TempData["Success"] = Loc.T("Allowance updated successfully.");

        return RedirectToPage();
    }

    // ============================================================
    // DEACTIVATE ALLOWANCE
    // ============================================================

    public async Task<IActionResult> OnPostDeactivateAllowanceAsync(int allowanceId)
    {
        var allowance = await _context.EmployeeAllowance.FirstOrDefaultAsync(x =>
            x.EmployeeAllowanceID == allowanceId && CompanyEmployees.Any(e => e.Id == x.EmployeeID)
        );

        if (allowance == null)
        {
            return RedirectWithError(Loc.T("Allowance could not be found."));
        }

        if (allowance.GeneralPayrollItemID != null)
        {
            return RedirectWithError(GeneralManagedMessage("allowance"));
        }

        allowance.IsActive = false;
        allowance.EffectiveTo = DateTime.Today;

        allowance.UpdatedBy = CurrentUserName();
        allowance.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        TempData["Success"] = Loc.T("Allowance deactivated successfully.");

        return RedirectToPage();
    }

    // ============================================================
    // ADD DEDUCTION
    // ============================================================

    public async Task<IActionResult> OnPostAddDeductionAsync(
        long employeeId,
        string deductionName,
        decimal amount,
        string frequency,
        DateTime effectiveFrom,
        DateTime? effectiveTo,
        string? reason,
        bool isTaxable
    )
    {
        if (employeeId <= 0)
        {
            return RedirectWithError(Loc.T("Invalid employee."));
        }

        if (string.IsNullOrWhiteSpace(deductionName))
        {
            return RedirectWithError(Loc.T("Deduction name is required."));
        }

        if (amount <= 0)
        {
            return RedirectWithError(Loc.T("Deduction amount must be greater than zero."));
        }

        if (!IsValidFrequency(frequency))
        {
            return RedirectWithError(Loc.T("Invalid deduction frequency."));
        }

        if (effectiveTo.HasValue && effectiveTo.Value.Date < effectiveFrom.Date)
        {
            return RedirectWithError(
                Loc.T("Deduction effective end date cannot be earlier than the start date.")
            );
        }

        var employeeExists = await CompanyEmployees.AnyAsync(x => x.Id == employeeId);

        if (!employeeExists)
        {
            return RedirectWithError(Loc.T("Employee could not be found."));
        }

        var deduction = new EmployeeDeduction
        {
            EmployeeID = employeeId,

            DeductionName = deductionName.Trim(),

            Amount = amount,

            Frequency = frequency,

            EffectiveFrom = effectiveFrom.Date,

            EffectiveTo = effectiveTo?.Date,

            IsActive = true,

            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),

            CreatedBy = CurrentUserName(),

            CreatedAt = DateTime.UtcNow,

            IsTaxable = isTaxable,
        };

        _context.EmployeeDeduction.Add(deduction);

        await _context.SaveChangesAsync();

        TempData["Success"] = Loc.T("Deduction added successfully.");

        return RedirectToPage();
    }

    // ============================================================
    // UPDATE DEDUCTION
    // ============================================================

    public async Task<IActionResult> OnPostUpdateDeductionAsync(
        int deductionId,
        string deductionName,
        decimal amount,
        string frequency,
        DateTime effectiveFrom,
        DateTime? effectiveTo,
        string? reason,
        bool isTaxable
    )
    {
        var deduction = await _context.EmployeeDeduction.FirstOrDefaultAsync(x =>
            x.EmployeeDeductionID == deductionId && CompanyEmployees.Any(e => e.Id == x.EmployeeID)
        );

        if (deduction == null)
        {
            return RedirectWithError(Loc.T("Deduction could not be found."));
        }

        if (deduction.GeneralPayrollItemID != null)
        {
            return RedirectWithError(GeneralManagedMessage("deduction"));
        }

        if (string.IsNullOrWhiteSpace(deductionName))
        {
            return RedirectWithError(Loc.T("Deduction name is required."));
        }

        if (amount <= 0)
        {
            return RedirectWithError(Loc.T("Deduction amount must be greater than zero."));
        }

        if (!IsValidFrequency(frequency))
        {
            return RedirectWithError(Loc.T("Invalid deduction frequency."));
        }

        if (effectiveTo.HasValue && effectiveTo.Value.Date < effectiveFrom.Date)
        {
            return RedirectWithError(
                Loc.T("Deduction effective end date cannot be earlier than the start date.")
            );
        }

        deduction.DeductionName = deductionName.Trim();

        deduction.Amount = amount;

        deduction.Frequency = frequency;

        deduction.EffectiveFrom = effectiveFrom.Date;

        deduction.EffectiveTo = effectiveTo?.Date;

        deduction.Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        deduction.IsTaxable = isTaxable;

        deduction.UpdatedBy = CurrentUserName();

        deduction.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        TempData["Success"] = Loc.T("Deduction updated successfully.");

        return RedirectToPage();
    }

    // ============================================================
    // DEACTIVATE DEDUCTION
    // ============================================================

    public async Task<IActionResult> OnPostDeactivateDeductionAsync(int deductionId)
    {
        var deduction = await _context.EmployeeDeduction.FirstOrDefaultAsync(x =>
            x.EmployeeDeductionID == deductionId && CompanyEmployees.Any(e => e.Id == x.EmployeeID)
        );

        if (deduction == null)
        {
            return RedirectWithError(Loc.T("Deduction could not be found."));
        }

        if (deduction.GeneralPayrollItemID != null)
        {
            return RedirectWithError(GeneralManagedMessage("deduction"));
        }

        deduction.IsActive = false;

        deduction.EffectiveTo = DateTime.Today;

        deduction.UpdatedBy = CurrentUserName();

        deduction.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        TempData["Success"] = Loc.T("Deduction deactivated successfully.");

        return RedirectToPage();
    }

    // ============================================================
    // BULK ADD (all employees, or selected departments)
    // Adds one separate row per employee. For a single definition that is edited once and
    // applies to everyone, use the General items section instead.
    // ============================================================

    public async Task<IActionResult> OnPostBulkAddAsync(
        string itemType,
        string itemName,
        decimal amount,
        string frequency,
        DateTime effectiveFrom,
        DateTime? effectiveTo,
        bool isTaxable,
        string? reason,
        string scope,
        List<long>? departmentIds
    )
    {
        var isAllowance = itemType == "Allowance";
        if (!isAllowance && itemType != "Deduction")
            return RedirectWithError(Loc.T("Choose Allowance or Deduction."));

        var label = isAllowance ? "Allowance" : "Deduction";

        if (string.IsNullOrWhiteSpace(itemName))
            return RedirectWithError(Loc.T("{0} name is required.", Loc.T(label)));

        if (amount <= 0)
            return RedirectWithError(Loc.T("{0} amount must be greater than zero.", Loc.T(label)));

        if (!IsValidFrequency(frequency))
            return RedirectWithError(Loc.T("Invalid {0} frequency.", Loc.T(label).ToLower()));

        if (effectiveFrom == default)
            return RedirectWithError(Loc.T("Enter the effective from date."));

        if (effectiveTo.HasValue && effectiveTo.Value.Date < effectiveFrom.Date)
            return RedirectWithError(Loc.T("The end date cannot be earlier than the start date."));

        if (scope != "All" && scope != "Departments")
            return RedirectWithError(Loc.T("Choose who this applies to."));

        var selectedDepartments = (departmentIds ?? new()).Distinct().ToList();
        if (scope == "Departments" && selectedDepartments.Count == 0)
            return RedirectWithError(Loc.T("Select at least one department."));

        // Active employees of the current company only.
        var companyId = _companyContext.RequireCompanyId();
        var query = CompanyEmployees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.DeletedAt == null && e.IsActive);

        if (scope == "Departments")
            query = query.Where(e => selectedDepartments.Contains(e.DepartmentId));

        var employeeIds = await query.Select(e => e.Id).ToListAsync();
        if (employeeIds.Count == 0)
            return RedirectWithError(Loc.T("No active employees match the selection."));

        var name = itemName.Trim();
        var nameLower = name.ToLower();
        var from = effectiveFrom.Date;
        var to = effectiveTo?.Date ?? DateTime.MaxValue.Date;
        var user = CurrentUserName();
        var now = DateTime.UtcNow;

        // Skip employees who already have an active item with the same name in that period,
        // so running this twice does not create duplicates.
        HashSet<long> alreadyHave;
        if (isAllowance)
        {
            alreadyHave = (
                await _context
                    .EmployeeAllowance.Where(x =>
                        employeeIds.Contains(x.EmployeeID)
                        && x.IsActive
                        && x.AllowanceName.ToLower() == nameLower
                        && x.EffectiveFrom <= to
                        && (x.EffectiveTo == null || x.EffectiveTo >= from)
                    )
                    .Select(x => x.EmployeeID)
                    .ToListAsync()
            ).ToHashSet();
        }
        else
        {
            alreadyHave = (
                await _context
                    .EmployeeDeduction.Where(x =>
                        employeeIds.Contains(x.EmployeeID)
                        && x.IsActive
                        && x.DeductionName.ToLower() == nameLower
                        && x.EffectiveFrom <= to
                        && (x.EffectiveTo == null || x.EffectiveTo >= from)
                    )
                    .Select(x => x.EmployeeID)
                    .ToListAsync()
            ).ToHashSet();
        }

        var targets = employeeIds.Where(id => !alreadyHave.Contains(id)).ToList();

        foreach (var employeeId in targets)
        {
            if (isAllowance)
            {
                _context.EmployeeAllowance.Add(
                    new EmployeeAllowance
                    {
                        EmployeeID = employeeId,
                        AllowanceName = name,
                        Amount = amount,
                        Frequency = frequency,
                        EffectiveFrom = from,
                        EffectiveTo = effectiveTo?.Date,
                        IsActive = true,
                        IsTaxable = isTaxable,
                        CreatedBy = user,
                        CreatedAt = now,
                    }
                );
            }
            else
            {
                _context.EmployeeDeduction.Add(
                    new EmployeeDeduction
                    {
                        EmployeeID = employeeId,
                        DeductionName = name,
                        Amount = amount,
                        Frequency = frequency,
                        EffectiveFrom = from,
                        EffectiveTo = effectiveTo?.Date,
                        IsActive = true,
                        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
                        IsTaxable = isTaxable,
                        CreatedBy = user,
                        CreatedAt = now,
                    }
                );
            }
        }

        await _context.SaveChangesAsync(); // one save: all rows or none

        var skipped = employeeIds.Count - targets.Count;
        TempData["Success"] =
            Loc.T("{0} \"{1}\" added for {2} employee(s).", Loc.T(label), name, targets.Count)
            + (skipped > 0 ? Loc.T(" {0} already had it and were skipped.", skipped) : "");

        return RedirectToPage();
    }

    // ============================================================
    // GENERAL ALLOWANCES / DEDUCTIONS
    // One definition, edited once, applied to every employee it covers.
    // ============================================================

    public async Task<IActionResult> OnPostSaveGeneralAsync(
        int? id,
        string itemType,
        string itemName,
        decimal amount,
        string frequency,
        DateTime effectiveFrom,
        DateTime? effectiveTo,
        bool isTaxable,
        string? reason,
        string scope,
        List<long>? departmentIds
    )
    {
        if (!GeneralPayrollItemTypes.IsValid(itemType))
            return RedirectWithError(Loc.T("Choose Allowance or Deduction."));

        var isAllowance = itemType == GeneralPayrollItemTypes.Allowance;
        var label = isAllowance ? "Allowance" : "Deduction";

        if (string.IsNullOrWhiteSpace(itemName))
            return RedirectWithError(Loc.T("{0} name is required.", Loc.T(label)));

        if (itemName.Trim().Length > 100)
            return RedirectWithError(Loc.T("{0} name must be 100 characters or fewer.", Loc.T(label)));

        if (amount <= 0)
            return RedirectWithError(Loc.T("{0} amount must be greater than zero.", Loc.T(label)));

        if (!IsValidFrequency(frequency))
            return RedirectWithError(Loc.T("Invalid {0} frequency.", Loc.T(label).ToLower()));

        if (effectiveFrom == default)
            return RedirectWithError(Loc.T("Enter the effective from date."));

        if (effectiveTo.HasValue && effectiveTo.Value.Date < effectiveFrom.Date)
            return RedirectWithError(Loc.T("The end date cannot be earlier than the start date."));

        if (scope != "All" && scope != "Departments")
            return RedirectWithError(Loc.T("Choose who this applies to."));

        var selectedDepartments = (departmentIds ?? new()).Distinct().ToList();
        if (scope == "Departments" && selectedDepartments.Count == 0)
            return RedirectWithError(Loc.T("Select at least one department."));

        var companyId = _companyContext.RequireCompanyId();
        var user = CurrentUserName();
        var now = DateTime.UtcNow;
        var isNew = !(id is > 0);

        GeneralPayrollItem item;
        if (isNew)
        {
            item = new GeneralPayrollItem
            {
                CompanyId = companyId,
                ItemType = itemType,
                IsActive = true,
                CreatedBy = user,
                CreatedAt = now,
            };
            _context.GeneralPayrollItems.Add(item);
        }
        else
        {
            var existing = await _context.GeneralPayrollItems.FirstOrDefaultAsync(x =>
                x.Id == id && x.CompanyId == companyId
            );

            if (existing == null)
                return RedirectWithError(Loc.T("General item could not be found."));

            if (existing.ItemType != itemType)
                return RedirectWithError(Loc.T("The type of an existing general item cannot be changed."));

            if (!existing.IsActive)
                return RedirectWithError(
                    Loc.T("This general item is deactivated. Create a new one instead.")
                );

            item = existing;
            item.UpdatedBy = user;
            item.UpdatedAt = now;
        }

        item.Name = itemName.Trim();
        item.Amount = amount;
        item.Frequency = frequency;
        item.EffectiveFrom = effectiveFrom.Date;
        item.EffectiveTo = effectiveTo?.Date;
        item.IsTaxable = isTaxable;
        item.Reason = !isAllowance && !string.IsNullOrWhiteSpace(reason) ? reason.Trim() : null;
        item.Scope = scope;
        item.DepartmentIds = scope == "Departments" ? string.Join(",", selectedDepartments) : null;

        // The item is saved first so its Id exists, then the employee rows are written.
        // If the second step ever fails, "Sync" on the item completes it.
        await _context.SaveChangesAsync();

        var result = await ApplyGeneralItemAsync(item, user);
        await _context.SaveChangesAsync();

        TempData["Success"] = isNew
            ? Loc.T("General {0} \"{1}\" created for {2} employee(s).", Loc.T(label).ToLower(), item.Name, result.Added)
            : Loc.T("General {0} \"{1}\" updated: {2} employee(s) updated, {3} added, {4} removed.", Loc.T(label).ToLower(), item.Name, result.Updated, result.Added, result.Removed);

        if (result.Skipped > 0)
            TempData["Success"] +=
                Loc.T(" {0} employee(s) already had a separate {1} with the same name and were skipped.", result.Skipped, Loc.T(label).ToLower());

        return RedirectToPage();
    }

    /// <summary>Apply a general item to employees who joined its scope since it was saved.</summary>
    public async Task<IActionResult> OnPostSyncGeneralAsync(int id)
    {
        var companyId = _companyContext.RequireCompanyId();

        var item = await _context.GeneralPayrollItems.FirstOrDefaultAsync(x =>
            x.Id == id && x.CompanyId == companyId
        );

        if (item == null)
            return RedirectWithError(Loc.T("General item could not be found."));

        if (!item.IsActive)
            return RedirectWithError(Loc.T("This general item is deactivated."));

        var result = await ApplyGeneralItemAsync(item, CurrentUserName());
        await _context.SaveChangesAsync();

        TempData["Success"] =
            Loc.T("\"{0}\" synced: {1} added, {2} already up to date, {3} removed (no longer covered).", item.Name, result.Added, result.Updated, result.Removed);

        return RedirectToPage();
    }

    /// <summary>Stop a general item: every employee row it created is ended today.</summary>
    public async Task<IActionResult> OnPostDeactivateGeneralAsync(int id)
    {
        var companyId = _companyContext.RequireCompanyId();

        var item = await _context.GeneralPayrollItems.FirstOrDefaultAsync(x =>
            x.Id == id && x.CompanyId == companyId
        );

        if (item == null)
            return RedirectWithError(Loc.T("General item could not be found."));

        var user = CurrentUserName();
        item.IsActive = false;
        item.UpdatedBy = user;
        item.UpdatedAt = DateTime.UtcNow;

        var result = await ApplyGeneralItemAsync(item, user); // inactive item: ends its rows
        await _context.SaveChangesAsync();

        TempData["Success"] =
            Loc.T("General {0} \"{1}\" deactivated for {2} employee(s).", Loc.T(item.ItemType).ToLower(), item.Name, result.Removed);

        return RedirectToPage();
    }

    private sealed record GeneralApplyResult(int Added, int Updated, int Removed, int Skipped);

    /// <summary>
    /// Make the per-employee rows match the general item: update the rows it already owns, add rows
    /// for covered employees that have none, and end the rows of employees no longer covered (or all
    /// rows when the item is inactive). Changes are tracked only; the caller saves.
    /// </summary>
    private async Task<GeneralApplyResult> ApplyGeneralItemAsync(
        GeneralPayrollItem item,
        string user
    )
    {
        var today = DateTime.Today;
        var now = DateTime.UtcNow;
        var targets = (await ResolveGeneralTargetsAsync(item)).ToHashSet();

        int added = 0,
            updated = 0,
            removed = 0,
            skipped = 0;

        var from = item.EffectiveFrom.Date;
        var to = item.EffectiveTo?.Date ?? DateTime.MaxValue.Date;
        var nameLower = item.Name.ToLower();

        if (item.ItemType == GeneralPayrollItemTypes.Allowance)
        {
            var linked = await _context
                .EmployeeAllowance.Where(x => x.GeneralPayrollItemID == item.Id)
                .ToListAsync();

            foreach (var row in linked)
            {
                if (item.IsActive && targets.Contains(row.EmployeeID))
                {
                    row.AllowanceName = item.Name;
                    row.Amount = item.Amount;
                    row.Frequency = item.Frequency;
                    row.EffectiveFrom = from;
                    row.EffectiveTo = item.EffectiveTo?.Date;
                    row.IsTaxable = item.IsTaxable;
                    row.IsActive = true;
                    row.UpdatedBy = user;
                    row.UpdatedAt = now;
                    updated++;
                }
                else if (row.IsActive)
                {
                    row.IsActive = false;
                    row.EffectiveTo = EndedOn(row.EffectiveFrom, today);
                    row.UpdatedBy = user;
                    row.UpdatedAt = now;
                    removed++;
                }
            }

            if (item.IsActive)
            {
                var have = linked.Select(x => x.EmployeeID).ToHashSet();
                var missing = targets.Where(t => !have.Contains(t)).ToList();

                if (missing.Count > 0)
                {
                    // An employee who already has a separate allowance with the same name would be
                    // paid twice, so they are skipped (same rule as Bulk add).
                    var alreadyHave = (
                        await _context
                            .EmployeeAllowance.Where(x =>
                                missing.Contains(x.EmployeeID)
                                && x.GeneralPayrollItemID == null
                                && x.IsActive
                                && x.AllowanceName.ToLower() == nameLower
                                && x.EffectiveFrom <= to
                                && (x.EffectiveTo == null || x.EffectiveTo >= from)
                            )
                            .Select(x => x.EmployeeID)
                            .ToListAsync()
                    ).ToHashSet();

                    foreach (var employeeId in missing)
                    {
                        if (alreadyHave.Contains(employeeId))
                        {
                            skipped++;
                            continue;
                        }

                        _context.EmployeeAllowance.Add(
                            new EmployeeAllowance
                            {
                                EmployeeID = employeeId,
                                AllowanceName = item.Name,
                                Amount = item.Amount,
                                Frequency = item.Frequency,
                                EffectiveFrom = from,
                                EffectiveTo = item.EffectiveTo?.Date,
                                IsActive = true,
                                IsTaxable = item.IsTaxable,
                                GeneralPayrollItemID = item.Id,
                                CreatedBy = user,
                                CreatedAt = now,
                            }
                        );
                        added++;
                    }
                }
            }
        }
        else
        {
            var linked = await _context
                .EmployeeDeduction.Where(x => x.GeneralPayrollItemID == item.Id)
                .ToListAsync();

            foreach (var row in linked)
            {
                if (item.IsActive && targets.Contains(row.EmployeeID))
                {
                    row.DeductionName = item.Name;
                    row.Amount = item.Amount;
                    row.Frequency = item.Frequency;
                    row.EffectiveFrom = from;
                    row.EffectiveTo = item.EffectiveTo?.Date;
                    row.Reason = item.Reason;
                    row.IsTaxable = item.IsTaxable;
                    row.IsActive = true;
                    row.UpdatedBy = user;
                    row.UpdatedAt = now;
                    updated++;
                }
                else if (row.IsActive)
                {
                    row.IsActive = false;
                    row.EffectiveTo = EndedOn(row.EffectiveFrom, today);
                    row.UpdatedBy = user;
                    row.UpdatedAt = now;
                    removed++;
                }
            }

            if (item.IsActive)
            {
                var have = linked.Select(x => x.EmployeeID).ToHashSet();
                var missing = targets.Where(t => !have.Contains(t)).ToList();

                if (missing.Count > 0)
                {
                    var alreadyHave = (
                        await _context
                            .EmployeeDeduction.Where(x =>
                                missing.Contains(x.EmployeeID)
                                && x.GeneralPayrollItemID == null
                                && x.IsActive
                                && x.DeductionName.ToLower() == nameLower
                                && x.EffectiveFrom <= to
                                && (x.EffectiveTo == null || x.EffectiveTo >= from)
                            )
                            .Select(x => x.EmployeeID)
                            .ToListAsync()
                    ).ToHashSet();

                    foreach (var employeeId in missing)
                    {
                        if (alreadyHave.Contains(employeeId))
                        {
                            skipped++;
                            continue;
                        }

                        _context.EmployeeDeduction.Add(
                            new EmployeeDeduction
                            {
                                EmployeeID = employeeId,
                                DeductionName = item.Name,
                                Amount = item.Amount,
                                Frequency = item.Frequency,
                                EffectiveFrom = from,
                                EffectiveTo = item.EffectiveTo?.Date,
                                IsActive = true,
                                Reason = item.Reason,
                                IsTaxable = item.IsTaxable,
                                GeneralPayrollItemID = item.Id,
                                CreatedBy = user,
                                CreatedAt = now,
                            }
                        );
                        added++;
                    }
                }
            }
        }

        return new GeneralApplyResult(added, updated, removed, skipped);
    }

    /// <summary>Active employees of the company that the item covers.</summary>
    private async Task<List<long>> ResolveGeneralTargetsAsync(GeneralPayrollItem item)
    {
        var query = CompanyEmployees.AsNoTracking()
            .Where(e => e.CompanyId == item.CompanyId && e.DeletedAt == null && e.IsActive);

        if (item.Scope == "Departments")
        {
            var departmentIds = ParseDepartmentIds(item.DepartmentIds);
            query = query.Where(e => departmentIds.Contains(e.DepartmentId));
        }

        return await query.Select(e => e.Id).ToListAsync();
    }

    private static List<long> ParseDepartmentIds(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
            return new List<long>();

        return csv.Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
            .Select(x => long.TryParse(x, out var id) ? id : 0)
            .Where(x => x > 0)
            .Distinct()
            .ToList();
    }

    // A row can only end on or after the day it starts.
    private static DateTime EndedOn(DateTime effectiveFrom, DateTime today) =>
        today < effectiveFrom.Date ? effectiveFrom.Date : today;

    private static string GeneralManagedMessage(string kind) =>
        kind == "allowance"
            ? Loc.T("This allowance comes from a general item, so it is edited once for everyone. Change it under General allowances & deductions.")
            : Loc.T("This deduction comes from a general item, so it is edited once for everyone. Change it under General allowances & deductions.");

    // ============================================================
    // HELPERS
    // ============================================================

    private bool IsValidFrequency(string? frequency) =>
        frequency is "Monthly" or "Yearly" or "Daily" or "OneTime";

    private string CurrentUserName()
    {
        return User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";
    }

    private IActionResult RedirectWithError(string message)
    {
        TempData["Error"] = message;

        return RedirectToPage();
    }

    // ============================================================
    // EMPLOYEE SUMMARY
    // ============================================================

    public class EmployeeSummary
    {
        public long EmployeeID { get; set; }

        public string EmployeeNumber { get; set; } = string.Empty;

        public string EmployeeName { get; set; } = string.Empty;

        public decimal TotalAllowances { get; set; }

        public decimal TotalDeductions { get; set; }
    }

    // ============================================================
    // ALLOWANCE DTO
    // ============================================================

    public class AllowanceDto
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public decimal Amount { get; set; }

        public string Frequency { get; set; } = string.Empty;

        public string EffectiveFrom { get; set; } = string.Empty;

        public string? EffectiveTo { get; set; }

        public bool IsTaxable { get; set; }

        /// <summary>Set when the row comes from a general item (cannot be edited per employee).</summary>
        public int? GeneralItemId { get; set; }
    }

    // ============================================================
    // DEDUCTION DTO
    // ============================================================

    public class DeductionDto
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public decimal Amount { get; set; }

        public string Frequency { get; set; } = string.Empty;

        public string EffectiveFrom { get; set; } = string.Empty;

        public string? EffectiveTo { get; set; }

        public bool IsTaxable { get; set; }

        /// <summary>Set when the row comes from a general item (cannot be edited per employee).</summary>
        public int? GeneralItemId { get; set; }
    }
}
