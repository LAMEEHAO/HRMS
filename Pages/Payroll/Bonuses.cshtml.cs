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
public sealed class BonusesModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _companyContext;
    private readonly IHrmsAuditWriter _audit;

    public BonusesModel(
        HrmsDbContext context,
        ICurrentCompanyContext companyContext,
        IHrmsAuditWriter audit
    )
    {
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

    private bool CanManageBonuses =>
        User.IsInRole("SUPER_ADMIN")
        || User.IsInRole("HR_MANAGER")
        || User.IsInRole("SYSTEM_DEVELOPER");

    private bool CanApproveBonuses => User.IsInRole("SUPER_ADMIN") || User.IsInRole("HR_MANAGER");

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

        // IMPORTANT: this comparison assumes RequireCompanyId() returns
        // the same numeric type as Employee.CompanyId.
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

        var setup = await _context.PayrollSetup.FirstOrDefaultAsync();

        if (setup is null || !setup.BonusEnabled)
        {
            TempData["Error"] = "Bonus processing is disabled or Payroll Setup is missing.";
            return RedirectToPage();
        }

        var employeeExists = await _context.Employees.AnyAsync(e =>
            e.Id == Input.EmployeeId && e.CompanyId == companyId && e.IsActive
        );

        if (!employeeExists)
            return NotFound();

        var bonus = new EmployeeBonus
        {
            CompanyId = companyId,
            EmployeeId = Input.EmployeeId,
            PayPeriod = Input.PayPeriod,
            BonusType = "Year-End Bonus",
            Amount = Input.Amount,
            Status = "Draft",
            CreatedAt = DateTime.UtcNow,

            // Do not assign RowVersion.
        };

        _context.EmployeeBonuses.Add(bonus);
        await _context.SaveChangesAsync();

        _audit.RecordChanges(
            "EmployeeBonus",
            AuditAction.Create,
            bonus.Id,
            $"Created bonus for payroll period {bonus.PayPeriod}.",
            bonus.Status,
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
                new()
                {
                    Field = nameof(EmployeeBonus.Status),
                    OldValue = null,
                    NewValue = bonus.Status,
                },
            }
        );

        await _context.SaveChangesAsync();

        TempData["Success"] =
            bonus.Status == "Approved"
                ? "Bonus created and approved."
                : "Bonus submitted for approval.";

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostApproveAsync(long id)
    {
        if (!CanApproveBonuses)
            return Forbid();

        var companyId = _companyContext.RequireCompanyId();

        var bonus = await _context.EmployeeBonuses.FirstOrDefaultAsync(x =>
            x.Id == id && x.CompanyId == companyId
        );

        if (bonus is null)
            return NotFound();

        if (bonus.Status != "PendingApproval" || bonus.PayrollRunID != null)
        {
            TempData["Error"] = "Only unassigned bonuses pending approval can be approved.";
            return RedirectToPage();
        }

        var oldStatus = bonus.Status;

        bonus.Status = "Approved";
        bonus.ApprovedBy = CurrentActor;
        bonus.ApprovedAt = DateTime.UtcNow;
        bonus.RejectedBy = null;
        bonus.RejectedAt = null;
        bonus.RejectionReason = null;

        await _context.SaveChangesAsync();

        _audit.RecordChanges(
            "EmployeeBonus",
            AuditAction.Update,
            bonus.Id,
            "Approved employee bonus.",
            bonus.PayPeriod,
            new List<AuditChange>
            {
                new()
                {
                    Field = nameof(EmployeeBonus.Status),
                    OldValue = oldStatus,
                    NewValue = bonus.Status,
                },
                new()
                {
                    Field = nameof(EmployeeBonus.ApprovedBy),
                    OldValue = null,
                    NewValue = bonus.ApprovedBy,
                },
            }
        );

        await _context.SaveChangesAsync();

        TempData["Success"] = "Bonus approved.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRejectAsync(long id, string rejectionReason)
    {
        if (!CanApproveBonuses)
            return Forbid();

        if (string.IsNullOrWhiteSpace(rejectionReason))
        {
            TempData["Error"] = "Enter a reason for rejecting the bonus.";
            return RedirectToPage();
        }

        var companyId = _companyContext.RequireCompanyId();

        var bonus = await _context.EmployeeBonuses.FirstOrDefaultAsync(x =>
            x.Id == id && x.CompanyId == companyId
        );

        if (bonus is null)
            return NotFound();

        if (bonus.Status != "PendingApproval" || bonus.PayrollRunID != null)
        {
            TempData["Error"] = "Only unassigned bonuses pending approval can be rejected.";
            return RedirectToPage();
        }

        var oldStatus = bonus.Status;

        bonus.Status = "Rejected";
        bonus.RejectedBy = CurrentActor;
        bonus.RejectedAt = DateTime.UtcNow;
        bonus.RejectionReason = rejectionReason.Trim();

        await _context.SaveChangesAsync();

        _audit.RecordChanges(
            "EmployeeBonus",
            AuditAction.Update,
            bonus.Id,
            "Rejected employee bonus.",
            bonus.PayPeriod,
            new List<AuditChange>
            {
                new()
                {
                    Field = nameof(EmployeeBonus.Status),
                    OldValue = oldStatus,
                    NewValue = bonus.Status,
                },
                new()
                {
                    Field = nameof(EmployeeBonus.RejectionReason),
                    OldValue = null,
                    NewValue = bonus.RejectionReason,
                },
            }
        );

        await _context.SaveChangesAsync();

        TempData["Success"] = "Bonus rejected.";
        return RedirectToPage();
    }
}
