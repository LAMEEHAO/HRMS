using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public sealed class BonusesModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _companyContext;
    private readonly IHrmsAuditWriter _audit;
    private readonly INavigationPermissionService _navigation;

    public sealed record SalaryInfo(decimal Salary, DateOnly From);

    public Dictionary<long, SalaryInfo> CurrentSalaries { get; private set; } = new();

    public sealed record SalaryChangeRow(
        string EmployeeNo,
        string EmployeeName,
        decimal? Previous,
        decimal NewSalary,
        DateOnly EffectiveFrom,
        DateTimeOffset ChangedAt,
        string ChangedBy,
        string? Reason,
        long Id,
        bool Scheduled,
        bool CanRevoke
    );

    public List<SalaryChangeRow> SalaryChanges { get; private set; } = new();

    public BonusesModel(
        HrmsDbContext context,
        ICurrentCompanyContext companyContext,
        IHrmsAuditWriter audit,
        INavigationPermissionService navigation
    )
    {
        _navigation = navigation;
        _context = context;
        _companyContext = companyContext;
        _audit = audit;
    }

    public List<EmployeeBonus> Bonuses { get; private set; } = new();

    public List<EmployeeOption> Employees { get; private set; } = new();

    [BindProperty]
    public BonusInput Input { get; set; } = new();

    public sealed class EmployeeOption
    {
        public long Id { get; init; }
        public string Name { get; init; } = "";
        public string EmployeeNo { get; init; } = "";
    }

    public sealed class BonusInput
    {
        [Required]
        public long EmployeeId { get; set; }

        [Required, RegularExpression(@"^\d{4}-(0[1-9]|1[0-2])$")]
        public string PayPeriod { get; set; } = DateTime.Today.ToString("yyyy-MM");

        [Required, StringLength(100)]
        public string BonusType { get; set; } = "Year-End Bonus";

        [Range(typeof(decimal), "0.01", "999999999.99")]
        public decimal Amount { get; set; }

        [StringLength(500)]
        public string? Reason { get; set; }
    }

    // The named roles, or the rights given on the Bonus module in Access Right Setup.
    private bool _canManage;
    private bool _canApprove;

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext handlerContext,
        PageHandlerExecutionDelegate next
    )
    {
        var ct = HttpContext.RequestAborted;
        _canApprove = await PayrollPageAccess.HasAsync(
            _navigation,
            User,
            "bonus",
            a => a.CanApprove,
            ct,
            "SUPER_ADMIN",
            "HR_MANAGER"
        );
        _canManage =
            _canApprove
            || await PayrollPageAccess.HasAsync(
                _navigation,
                User,
                "bonus",
                a => a.CanEdit || a.CanCreate,
                ct,
                "SYSTEM_DEVELOPER"
            );
        await next();
    }

    // Public so the page can hide actions the signed-in user has no right to (the handlers still
    // enforce the same checks on every POST).
    public bool CanManageBonuses => _canManage;

    public bool CanApproveBonuses => _canApprove;

    private string CurrentActor =>
        User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanManageBonuses)
            return Forbid();

        await LoadPageAsync();
        return Page();
    }

    private async Task LoadPageAsync()
    {
        var companyId = _companyContext.RequireCompanyId();

        Employees = await _context
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.IsActive)
            .OrderBy(e => e.FullName)
            .Select(e => new EmployeeOption
            {
                Id = e.Id,
                Name = e.FullName,
                EmployeeNo = e.EmployeeNo,
            })
            .ToListAsync();

        Bonuses = await _context
            .EmployeeBonuses.AsNoTracking()
            .Where(x => x.CompanyId == companyId)
            .OrderByDescending(x => x.PayPeriod)
            .ThenBy(x => x.EmployeeId)
            .ToListAsync();

        if (CanAssignSalary)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var ids = Employees.Select(e => e.Id).ToList();
            var rows = await _context
                .Set<EmployeeSalaryHistory>()
                .AsNoTracking()
                .Where(h =>
                    ids.Contains(h.EmployeeId)
                    && h.EffectiveFrom <= today
                    && (h.EffectiveTo == null || h.EffectiveTo >= today)
                )
                .ToListAsync();
            CurrentSalaries = rows.GroupBy(h => h.EmployeeId)
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var r = g.OrderByDescending(h => h.EffectiveFrom).First();
                        return new SalaryInfo(r.BasicSalary, r.EffectiveFrom);
                    }
                );
            var all = await _context
                .Set<EmployeeSalaryHistory>()
                .AsNoTracking()
                .Where(h => ids.Contains(h.EmployeeId))
                .ToListAsync();

            var creatorIds = all.Where(h => h.CreatedBy.HasValue)
                .Select(h => h.CreatedBy!.Value)
                .Distinct()
                .ToList();
            var creators = await _context
                .Users.AsNoTracking()
                .Where(u => creatorIds.Contains(u.Id))
                .Select(u => new
                {
                    u.Id,
                    u.Email,
                    u.EmployeeId,
                })
                .ToListAsync();
            var empIds = creators
                .Where(c => c.EmployeeId.HasValue)
                .Select(c => c.EmployeeId!.Value)
                .ToList();
            var empNames = await _context
                .Employees.AsNoTracking()
                .Where(e => empIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => e.FullName);
            string Who(long? id)
            {
                if (id == null)
                    return Loc.T("System");
                var u = creators.FirstOrDefault(c => c.Id == id.Value);
                if (u == null)
                    return Loc.T("User {0}", id);
                return
                    u.EmployeeId.HasValue
                    && empNames.TryGetValue(u.EmployeeId.Value, out var n)
                    && !string.IsNullOrWhiteSpace(n)
                    ? n
                    : u.Email;
            }

            var people = Employees.ToDictionary(e => e.Id);
            var rowsOut = new List<SalaryChangeRow>();
            var runPeriods = await _context
                .PayrollRuns.AsNoTracking()
                .Where(r => r.CompanyId == companyId)
                .Select(r => r.PayPeriod)
                .ToListAsync();

            foreach (var g in all.GroupBy(h => h.EmployeeId))
            {
                var ordered = g.OrderBy(h => h.EffectiveFrom).ToList();

                for (var i = 1; i < ordered.Count; i++)
                {
                    var previous = ordered[i - 1];
                    var current = ordered[i];

                    // Only show changes from an existing, positive salary.
                    // Initial salary assignments are excluded.
                    if (previous.BasicSalary <= 0)
                        continue;

                    people.TryGetValue(current.EmployeeId, out var p);

                    var isLast = i == ordered.Count - 1;
                    var effPeriod = current.EffectiveFrom.ToString("yyyy-MM");
                    var scheduled = current.EffectiveFrom > today;
                    var canRevoke =
                        scheduled
                        && isLast
                        && !runPeriods.Any(p => string.Compare(p, effPeriod) >= 0);

                    rowsOut.Add(
                        new SalaryChangeRow(
                            p?.EmployeeNo ?? "",
                            p?.Name ?? Loc.T("Employee {0}", current.EmployeeId),
                            previous.BasicSalary,
                            current.BasicSalary,
                            current.EffectiveFrom,
                            current.CreatedAt,
                            Who(current.CreatedBy),
                            current.Remarks,
                            current.Id,
                            scheduled,
                            canRevoke
                        )
                    );
                }
            }

            SalaryChanges = rowsOut.OrderByDescending(r => r.ChangedAt).ToList();
        }
    }

    public async Task<IActionResult> OnPostAssignSalaryAsync()
    {
        if (!CanAssignSalary)
            return Forbid();

        var companyId = _companyContext.RequireCompanyId();
        var effective = Salary.EffectiveDate;
        var newSalary = decimal.Round(Salary.NewSalary, 2);

        string? Fail(string m)
        {
            TempData["Error"] = m;
            return m;
        }

        if (
            Salary.EmployeeId <= 0
            || newSalary <= 0
            || newSalary > 999999999.99m
            || effective == default
        )
        {
            Fail(Loc.T("Choose an employee, a salary above zero and an effective date."));
            return RedirectToPage();
        }

        var employee = await _context
            .Employees.AsNoTracking()
            .Where(e =>
                e.Id == Salary.EmployeeId
                && e.CompanyId == companyId
                && e.IsActive
                && e.DeletedAt == null
            )
            .Select(e => new { e.Id, e.FullName })
            .FirstOrDefaultAsync();
        if (employee == null)
            return NotFound();

        if (await IsOwnRecordAsync(employee.Id))
        {
            Fail(Loc.T("You cannot change your own salary."));
            return RedirectToPage();
        }

        // Payroll already approved or paid for that month or later would not match the new salary.
        var period = effective.ToString("yyyy-MM");
        if (
            await _context.PayrollRuns.AnyAsync(r =>
                r.CompanyId == companyId
                && string.Compare(r.PayPeriod, period) >= 0
                && r.Status != "Calculated"
            )
        )
        {
            Fail(
                Loc.T(
                    "Payroll for that month or later is already approved or paid. Choose a later effective date."
                )
            );
            return RedirectToPage();
        }

        var history = _context.Set<EmployeeSalaryHistory>();
        var rows = await history.Where(h => h.EmployeeId == employee.Id).ToListAsync();

        if (rows.Any(h => h.EffectiveFrom >= effective))
        {
            Fail(Loc.T("A salary already starts on or after that date. Choose a later date."));
            return RedirectToPage();
        }

        var current = rows.Where(h =>
                h.EffectiveFrom < effective && (h.EffectiveTo == null || h.EffectiveTo >= effective)
            )
            .OrderByDescending(h => h.EffectiveFrom)
            .FirstOrDefault();
        if (current != null && current.BasicSalary == newSalary)
        {
            Fail(Loc.T("That is already the employee's salary on that date."));
            return RedirectToPage();
        }

        var template = current ?? rows.OrderByDescending(h => h.EffectiveFrom).FirstOrDefault();
        if (template == null)
        {
            Fail(
                Loc.T(
                    "This employee has no salary record to copy the salary type from. Add their first salary on the employee profile."
                )
            );
            return RedirectToPage();
        }

        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId);

        var oldSalary = current?.BasicSalary;
        if (current != null)
            current.EffectiveTo = effective.AddDays(-1);

        history.Add(
            new EmployeeSalaryHistory
            {
                EmployeeId = employee.Id,
                BasicSalary = newSalary,
                EffectiveFrom = effective,
                EffectiveTo = null,
                SalaryTypeId = template.SalaryTypeId,
                CurrencyCode = template.CurrencyCode,
                ApprovedBy = actorId == 0 ? null : actorId,
                ApprovedAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = actorId == 0 ? null : actorId,
                Remarks = string.IsNullOrWhiteSpace(Salary.Reason)
                    ? null
                    : Salary.Reason.Trim()[..Math.Min(500, Salary.Reason.Trim().Length)],
            }
        );

        _audit.RecordChanges(
            "EmployeeSalary",
            AuditAction.Update,
            employee.Id,
            $"Assigned new basic salary for {employee.FullName} effective {effective:yyyy-MM-dd}."
                + (
                    string.IsNullOrWhiteSpace(Salary.Reason)
                        ? ""
                        : $" Reason: {Salary.Reason.Trim()}"
                ),
            "Employee Salary",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Basic salary",
                    OldValue = oldSalary,
                    NewValue = newSalary,
                },
                new()
                {
                    Field = "Effective from",
                    OldValue = null,
                    NewValue = effective.ToString("yyyy-MM-dd"),
                },
            }
        );
        await _context.SaveChangesAsync();

        TempData["Success"] = Loc.T(
            "New salary assigned. Payroll uses it from the effective date."
        );
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        if (!CanManageBonuses)
            return Forbid();

        if (!ModelState.IsValid)
        {
            await LoadPageAsync();
            return Page();
        }

        var companyId = _companyContext.RequireCompanyId();

        var setup = await PayrollSettings.LoadAsync(_context, companyId);
        if (setup is null || !setup.BonusEnabled)
        {
            TempData["Error"] = Loc.T("Bonus processing is disabled or Payroll Setup is missing.");
            return RedirectToPage();
        }

        var employeeExists = await _context.Employees.AnyAsync(e =>
            e.Id == Input.EmployeeId && e.CompanyId == companyId && e.IsActive
        );
        if (!employeeExists)
            return NotFound();

        // With no approval step, nobody may assign a bonus to themselves.
        if (await IsOwnRecordAsync(Input.EmployeeId))
        {
            TempData["Error"] = Loc.T("You cannot assign a bonus to yourself.");
            return RedirectToPage();
        }

        var bonus = new EmployeeBonus
        {
            CompanyId = companyId,
            EmployeeId = Input.EmployeeId,
            PayPeriod = Input.PayPeriod,
            BonusType = string.IsNullOrWhiteSpace(Input.BonusType)
                ? "Year-End Bonus"
                : Input.BonusType.Trim(),
            Amount = decimal.Round(Input.Amount, 2),
            Reason = string.IsNullOrWhiteSpace(Input.Reason) ? null : Input.Reason.Trim(),
            CreatedBy = CurrentActor,
            CreatedAt = DateTime.UtcNow,
            ApprovedBy = CurrentActor,
            ApprovedAt = DateTime.UtcNow,
        };

        _context.EmployeeBonuses.Add(bonus);
        await _context.SaveChangesAsync();

        _audit.RecordChanges(
            "EmployeeBonus",
            AuditAction.Create,
            bonus.Id,
            $"Assigned bonus for payroll period {bonus.PayPeriod}.",
            bonus.PayPeriod,
            new List<AuditChange>
            {
                new()
                {
                    Field = nameof(EmployeeBonus.EmployeeId),
                    OldValue = null,
                    NewValue = bonus.EmployeeId,
                },
                new()
                {
                    Field = nameof(EmployeeBonus.PayPeriod),
                    OldValue = null,
                    NewValue = bonus.PayPeriod,
                },
                new()
                {
                    Field = nameof(EmployeeBonus.Amount),
                    OldValue = null,
                    NewValue = bonus.Amount,
                },
            }
        );
        await _context.SaveChangesAsync();

        TempData["Success"] = Loc.T("Bonus assigned. It will be included in the next payroll run.");
        return RedirectToPage();
    }

    // REVOKE HANDLERS
    public async Task<IActionResult> OnPostRevokeBonusAsync(long id)
    {
        if (!CanManageBonuses)
            return Forbid();

        var companyId = _companyContext.RequireCompanyId();
        var bonus = await _context.EmployeeBonuses.FirstOrDefaultAsync(x =>
            x.Id == id && x.CompanyId == companyId
        );
        if (bonus is null)
            return NotFound();

        // Once payroll has picked it up (or paid it), it can no longer be revoked.
        if (bonus.PayrollRunID != null || bonus.PaidAt != null)
        {
            TempData["Error"] = Loc.T(
                "This bonus has already been applied to payroll and cannot be revoked."
            );
            return RedirectToPage();
        }

        _audit.RecordChanges(
            "EmployeeBonus",
            AuditAction.Delete,
            bonus.Id,
            $"Revoked bonus of RM {bonus.Amount:N2} for payroll period {bonus.PayPeriod} (employee {bonus.EmployeeId}).",
            bonus.PayPeriod,
            new List<AuditChange>
            {
                new()
                {
                    Field = nameof(EmployeeBonus.Amount),
                    OldValue = bonus.Amount,
                    NewValue = null,
                },
                new()
                {
                    Field = nameof(EmployeeBonus.PayPeriod),
                    OldValue = bonus.PayPeriod,
                    NewValue = null,
                },
                new()
                {
                    Field = nameof(EmployeeBonus.EmployeeId),
                    OldValue = bonus.EmployeeId,
                    NewValue = null,
                },
            }
        );

        _context.EmployeeBonuses.Remove(bonus);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Payroll locked it to a run at the same moment.
            TempData["Error"] = Loc.T("This bonus just changed. Reload and check its status.");
            return RedirectToPage();
        }

        TempData["Success"] = Loc.T("Bonus revoked. It will not be paid.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRevokeSalaryAsync(long id)
    {
        if (!CanAssignSalary)
            return Forbid();

        var companyId = _companyContext.RequireCompanyId();
        var history = _context.Set<EmployeeSalaryHistory>();

        var row = await history.FirstOrDefaultAsync(h => h.Id == id);
        if (row == null)
            return NotFound();

        var employee = await _context
            .Employees.AsNoTracking()
            .Where(e => e.Id == row.EmployeeId && e.CompanyId == companyId)
            .Select(e => new { e.Id, e.FullName })
            .FirstOrDefaultAsync();
        if (employee == null)
            return NotFound();

        if (await IsOwnRecordAsync(employee.Id))
        {
            TempData["Error"] = Loc.T("You cannot change your own salary.");
            return RedirectToPage();
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        if (row.EffectiveFrom <= today)
        {
            TempData["Error"] = Loc.T(
                "This salary change is already in effect and cannot be revoked."
            );
            return RedirectToPage();
        }

        var period = row.EffectiveFrom.ToString("yyyy-MM");
        if (
            await _context.PayrollRuns.AnyAsync(r =>
                r.CompanyId == companyId && string.Compare(r.PayPeriod, period) >= 0
            )
        )
        {
            TempData["Error"] = Loc.T(
                "Payroll already exists for that month or later. It cannot be revoked."
            );
            return RedirectToPage();
        }

        var rows = await history.Where(h => h.EmployeeId == employee.Id).ToListAsync();
        if (rows.Any(h => h.EffectiveFrom > row.EffectiveFrom))
        {
            TempData["Error"] = Loc.T("A later salary change exists. Revoke that one first.");
            return RedirectToPage();
        }

        var previous = rows.Where(h => h.EffectiveFrom < row.EffectiveFrom)
            .OrderByDescending(h => h.EffectiveFrom)
            .FirstOrDefault();
        if (previous == null)
        {
            TempData["Error"] = Loc.T("The employee's first salary record cannot be revoked.");
            return RedirectToPage();
        }

        var revokedSalary = row.BasicSalary;
        var effective = row.EffectiveFrom;
        previous.EffectiveTo = row.EffectiveTo; // reopen the previous salary
        history.Remove(row);

        _audit.RecordChanges(
            "EmployeeSalary",
            AuditAction.Update,
            employee.Id,
            $"Revoked scheduled salary change for {employee.FullName} effective {effective:yyyy-MM-dd}.",
            "Employee Salary",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Scheduled basic salary",
                    OldValue = revokedSalary,
                    NewValue = null,
                },
                new()
                {
                    Field = "Effective from",
                    OldValue = effective.ToString("yyyy-MM-dd"),
                    NewValue = null,
                },
            }
        );

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            TempData["Error"] = Loc.T("This salary record just changed. Reload and try again.");
            return RedirectToPage();
        }

        TempData["Success"] = Loc.T(
            "Scheduled salary change revoked. The previous salary stays in effect."
        );
        return RedirectToPage();
    }

    public bool CanAssignSalary => _canApprove; // HR-level only; change if you want a different right

    [BindProperty]
    public SalaryChangeInput Salary { get; set; } = new();

    // No DataAnnotations on purpose: they would make Create's ModelState.IsValid fail
    // whenever this form's fields are absent. It is validated manually below.
    public sealed class SalaryChangeInput
    {
        public long EmployeeId { get; set; }
        public decimal NewSalary { get; set; }
        public DateOnly EffectiveDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
        public string? Reason { get; set; }
    }

    private async Task<bool> IsOwnRecordAsync(long employeeId)
    {
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var mine = await _context
            .Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync();
        return mine.HasValue && mine.Value == employeeId;
    }
}
