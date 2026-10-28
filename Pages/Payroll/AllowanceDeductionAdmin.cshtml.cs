using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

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
            var access =
                await _navigation.GetModuleAccessAsync(
                    User,
                    "allowance-deduction-admin",
                    HttpContext.RequestAborted
                )
                ?? await _navigation.GetModuleAccessAsync(
                    User,
                    "allowances-deductions",
                    HttpContext.RequestAborted
                );
            if (access == null)
            {
                handlerContext.Result = Forbid();
                return;
            }
        }
        else
        {
            if (!User.IsInRole("HR_MANAGER") && !User.IsInRole("SUPER_ADMIN"))
            {
                handlerContext.Result = Forbid();
                return;
            }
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
    // PAGE LOAD
    // ============================================================

    public async Task OnGetAsync()
    {
        var today = DateTime.Today;

        var employees = await _context.Employees.AsNoTracking().OrderBy(x => x.Id).ToListAsync();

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

        var counts = await _context
            .Employees.AsNoTracking()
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
    }

    // ============================================================
    // LOAD EMPLOYEE DETAILS FOR MODAL
    // ============================================================

    public async Task<IActionResult> OnGetEmployeeDetailsAsync(long id)
    {
        var employee = await _context.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);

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
            return RedirectWithError("Invalid employee.");
        }

        if (string.IsNullOrWhiteSpace(allowanceName))
        {
            return RedirectWithError("Allowance name is required.");
        }

        if (amount <= 0)
        {
            return RedirectWithError("Allowance amount must be greater than zero.");
        }

        if (!IsValidFrequency(frequency))
        {
            return RedirectWithError("Invalid allowance frequency.");
        }

        if (effectiveTo.HasValue && effectiveTo.Value.Date < effectiveFrom.Date)
        {
            return RedirectWithError(
                "Allowance effective end date cannot be earlier than the start date."
            );
        }

        var employeeExists = await _context.Employees.AnyAsync(x => x.Id == employeeId);

        if (!employeeExists)
        {
            return RedirectWithError("Employee could not be found.");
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

        TempData["Success"] = "Allowance added successfully.";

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
            x.EmployeeAllowanceID == allowanceId
        );

        if (allowance == null)
        {
            return RedirectWithError("Allowance could not be found.");
        }

        if (string.IsNullOrWhiteSpace(allowanceName))
        {
            return RedirectWithError("Allowance name is required.");
        }

        if (amount <= 0)
        {
            return RedirectWithError("Allowance amount must be greater than zero.");
        }

        if (!IsValidFrequency(frequency))
        {
            return RedirectWithError("Invalid allowance frequency.");
        }

        if (effectiveTo.HasValue && effectiveTo.Value.Date < effectiveFrom.Date)
        {
            return RedirectWithError(
                "Allowance effective end date cannot be earlier than the start date."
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

        TempData["Success"] = "Allowance updated successfully.";

        return RedirectToPage();
    }

    // ============================================================
    // DEACTIVATE ALLOWANCE
    // ============================================================

    public async Task<IActionResult> OnPostDeactivateAllowanceAsync(int allowanceId)
    {
        var allowance = await _context.EmployeeAllowance.FirstOrDefaultAsync(x =>
            x.EmployeeAllowanceID == allowanceId
        );

        if (allowance == null)
        {
            return RedirectWithError("Allowance could not be found.");
        }

        allowance.IsActive = false;
        allowance.EffectiveTo = DateTime.Today;

        allowance.UpdatedBy = CurrentUserName();
        allowance.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        TempData["Success"] = "Allowance deactivated successfully.";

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
        string? reason
    )
    {
        if (employeeId <= 0)
        {
            return RedirectWithError("Invalid employee.");
        }

        if (string.IsNullOrWhiteSpace(deductionName))
        {
            return RedirectWithError("Deduction name is required.");
        }

        if (amount <= 0)
        {
            return RedirectWithError("Deduction amount must be greater than zero.");
        }

        if (!IsValidFrequency(frequency))
        {
            return RedirectWithError("Invalid deduction frequency.");
        }

        if (effectiveTo.HasValue && effectiveTo.Value.Date < effectiveFrom.Date)
        {
            return RedirectWithError(
                "Deduction effective end date cannot be earlier than the start date."
            );
        }

        var employeeExists = await _context.Employees.AnyAsync(x => x.Id == employeeId);

        if (!employeeExists)
        {
            return RedirectWithError("Employee could not be found.");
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
        };

        _context.EmployeeDeduction.Add(deduction);

        await _context.SaveChangesAsync();

        TempData["Success"] = "Deduction added successfully.";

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
        string? reason
    )
    {
        var deduction = await _context.EmployeeDeduction.FirstOrDefaultAsync(x =>
            x.EmployeeDeductionID == deductionId
        );

        if (deduction == null)
        {
            return RedirectWithError("Deduction could not be found.");
        }

        if (string.IsNullOrWhiteSpace(deductionName))
        {
            return RedirectWithError("Deduction name is required.");
        }

        if (amount <= 0)
        {
            return RedirectWithError("Deduction amount must be greater than zero.");
        }

        if (!IsValidFrequency(frequency))
        {
            return RedirectWithError("Invalid deduction frequency.");
        }

        if (effectiveTo.HasValue && effectiveTo.Value.Date < effectiveFrom.Date)
        {
            return RedirectWithError(
                "Deduction effective end date cannot be earlier than the start date."
            );
        }

        deduction.DeductionName = deductionName.Trim();

        deduction.Amount = amount;

        deduction.Frequency = frequency;

        deduction.EffectiveFrom = effectiveFrom.Date;

        deduction.EffectiveTo = effectiveTo?.Date;

        deduction.Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

        deduction.UpdatedBy = CurrentUserName();

        deduction.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        TempData["Success"] = "Deduction updated successfully.";

        return RedirectToPage();
    }

    // ============================================================
    // DEACTIVATE DEDUCTION
    // ============================================================

    public async Task<IActionResult> OnPostDeactivateDeductionAsync(int deductionId)
    {
        var deduction = await _context.EmployeeDeduction.FirstOrDefaultAsync(x =>
            x.EmployeeDeductionID == deductionId
        );

        if (deduction == null)
        {
            return RedirectWithError("Deduction could not be found.");
        }

        deduction.IsActive = false;

        deduction.EffectiveTo = DateTime.Today;

        deduction.UpdatedBy = CurrentUserName();

        deduction.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        TempData["Success"] = "Deduction deactivated successfully.";

        return RedirectToPage();
    }

    // ============================================================
    // BULK ADD (all employees, or selected departments)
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
            return RedirectWithError("Choose Allowance or Deduction.");

        var label = isAllowance ? "Allowance" : "Deduction";

        if (string.IsNullOrWhiteSpace(itemName))
            return RedirectWithError($"{label} name is required.");

        if (amount <= 0)
            return RedirectWithError($"{label} amount must be greater than zero.");

        if (!IsValidFrequency(frequency))
            return RedirectWithError($"Invalid {label.ToLower()} frequency.");

        if (effectiveFrom == default)
            return RedirectWithError("Enter the effective from date.");

        if (effectiveTo.HasValue && effectiveTo.Value.Date < effectiveFrom.Date)
            return RedirectWithError("The end date cannot be earlier than the start date.");

        if (scope != "All" && scope != "Departments")
            return RedirectWithError("Choose who this applies to.");

        var selectedDepartments = (departmentIds ?? new()).Distinct().ToList();
        if (scope == "Departments" && selectedDepartments.Count == 0)
            return RedirectWithError("Select at least one department.");

        // Active employees of the current company only.
        var companyId = _companyContext.RequireCompanyId();
        var query = _context
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.DeletedAt == null && e.IsActive);

        if (scope == "Departments")
            query = query.Where(e => selectedDepartments.Contains(e.DepartmentId));

        var employeeIds = await query.Select(e => e.Id).ToListAsync();
        if (employeeIds.Count == 0)
            return RedirectWithError("No active employees match the selection.");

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
                        CreatedBy = user,
                        CreatedAt = now,
                    }
                );
            }
        }

        await _context.SaveChangesAsync(); // one save: all rows or none

        var skipped = employeeIds.Count - targets.Count;
        TempData["Success"] =
            $"{label} \"{name}\" added for {targets.Count} employee(s)."
            + (skipped > 0 ? $" {skipped} already had it and were skipped." : "");

        return RedirectToPage();
    }

    // ============================================================
    // HELPERS
    // ============================================================

    private bool IsValidFrequency(string? frequency)
    {
        return frequency is "Monthly" or "Daily" or "OneTime";
    }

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
    }
}
