using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public sealed class BonusesModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _companyContext;
    private readonly IHrmsAuditWriter _audit;
    private readonly ApprovalFlowService _approvals;
    private readonly INavigationPermissionService _navigation;

    public BonusesModel(
        HrmsDbContext context,
        ICurrentCompanyContext companyContext,
        IHrmsAuditWriter audit,
        ApprovalFlowService approvals,
        INavigationPermissionService navigation
    )
    {
        _navigation = navigation;
        _context = context;
        _companyContext = companyContext;
        _audit = audit;
        _approvals = approvals;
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

        // Payroll Setup decides whether a bonus needs approval at all. When it does, the bonus is
        // submitted straight away and follows the company's approval flow (Approval Setup) or, when
        // no flow matches, the single-step approval on this page.
        var requireApproval = setup.BonusRequireApproval;

        var bonus = new EmployeeBonus
        {
            CompanyId = companyId,
            EmployeeId = Input.EmployeeId,
            PayPeriod = Input.PayPeriod,
            BonusType = string.IsNullOrWhiteSpace(Input.BonusType)
                ? "Year-End Bonus"
                : Input.BonusType.Trim(),
            Amount = decimal.Round(Input.Amount, 2),
            Status = requireApproval ? "PendingApproval" : "Approved",
            Reason = string.IsNullOrWhiteSpace(Input.Reason) ? null : Input.Reason.Trim(),
            CreatedBy = CurrentActor,
            CreatedAt = DateTime.UtcNow,
            ApprovedBy = requireApproval ? null : CurrentActor,
            ApprovedAt = requireApproval ? null : DateTime.UtcNow,

            // Do not assign RowVersion.
        };

        var followsFlow = false;
        await _context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var transaction = await _context.Database.BeginTransactionAsync();

                _context.EmployeeBonuses.Add(bonus);
                await _context.SaveChangesAsync();

                if (requireApproval)
                    followsFlow = await StartApprovalFlowAsync(bonus, companyId);

                await transaction.CommitAsync();
            });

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
            bonus.Status == "Approved" ? Loc.T("Bonus created and approved.")
            : followsFlow
                ? Loc.T("Bonus submitted. It needs approval from more than one person, in order.")
            : Loc.T("Bonus submitted for approval.");

        return RedirectToPage();
    }

    // Starts the multi-level approval chain for a pending bonus, when a flow matches. The bonus is
    // attributed to the employee who receives it, so their own supervisor / department head are
    // the approvers and they can never approve their own bonus. Saves when a chain was started.
    private async Task<bool> StartApprovalFlowAsync(EmployeeBonus bonus, long companyId)
    {
        var recipientUserId = await _context
            .Users.AsNoTracking()
            .Where(u => u.EmployeeId == bonus.EmployeeId && u.IsActive && u.DeletedAt == null)
            .OrderBy(u => u.Id)
            .Select(u => u.Id)
            .FirstOrDefaultAsync(); // 0 when the employee has no login

        var request = await _approvals.StartAsync(
            new ApprovalStartInput(
                companyId,
                ApprovalProcess.Bonus,
                bonus.Id,
                recipientUserId,
                bonus.EmployeeId,
                bonus.BonusType,
                bonus.Amount,
                $"{bonus.BonusType} RM {bonus.Amount:N2} for {bonus.PayPeriod}"
            )
        );
        if (request == null)
            return false;

        await _context.SaveChangesAsync();
        return true;
    }

    // Bonuses created before the approval flow was connected are stuck in "Draft". This submits them.
    public async Task<IActionResult> OnPostSubmitAsync(long id)
    {
        if (!CanManageBonuses)
            return Forbid();

        var companyId = _companyContext.RequireCompanyId();
        var bonus = await _context.EmployeeBonuses.FirstOrDefaultAsync(x =>
            x.Id == id && x.CompanyId == companyId
        );
        if (bonus is null)
            return NotFound();

        if (bonus.Status != "Draft" || bonus.PayrollRunID != null)
        {
            TempData["Error"] = Loc.T("Only draft bonuses can be submitted.");
            return RedirectToPage();
        }

        var setup = await PayrollSettings.LoadAsync(_context, companyId);
        var requireApproval = setup?.BonusRequireApproval ?? true;
        var followsFlow = false;

        await _context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var transaction = await _context.Database.BeginTransactionAsync();

                var tracked = await _context.EmployeeBonuses.FirstAsync(x => x.Id == id);
                tracked.Status = requireApproval ? "PendingApproval" : "Approved";
                if (!requireApproval)
                {
                    tracked.ApprovedBy = CurrentActor;
                    tracked.ApprovedAt = DateTime.UtcNow;
                }
                await _context.SaveChangesAsync();

                if (requireApproval)
                    followsFlow = await StartApprovalFlowAsync(tracked, companyId);

                await transaction.CommitAsync();
            });

        TempData["Success"] =
            !requireApproval ? Loc.T("Bonus approved.")
            : followsFlow
                ? Loc.T("Bonus submitted. It needs approval from more than one person, in order.")
            : Loc.T("Bonus submitted for approval.");
        return RedirectToPage();
    }

    // The single-step Approve/Reject on this page must not skip a multi-level chain, and nobody
    // may decide a bonus paid to themselves.
    private async Task<string?> BlockedDecisionAsync(EmployeeBonus bonus)
    {
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var myEmployeeId = await _context
            .Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync();
        if (myEmployeeId.HasValue && myEmployeeId.Value == bonus.EmployeeId)
            return Loc.T("You cannot decide a bonus paid to yourself.");

        if (await _approvals.HasRequestAsync(ApprovalProcess.Bonus, bonus.Id))
            return Loc.T("This bonus follows a multi-level approval flow. Decide it in My Approvals.");

        return null;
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
            TempData["Error"] = Loc.T("Only unassigned bonuses pending approval can be approved.");
            return RedirectToPage();
        }

        var blocked = await BlockedDecisionAsync(bonus);
        if (blocked != null)
        {
            TempData["Error"] = blocked;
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

        TempData["Success"] = Loc.T("Bonus approved.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRejectAsync(long id, string rejectionReason)
    {
        if (!CanApproveBonuses)
            return Forbid();

        if (string.IsNullOrWhiteSpace(rejectionReason))
        {
            TempData["Error"] = Loc.T("Enter a reason for rejecting the bonus.");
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
            TempData["Error"] = Loc.T("Only unassigned bonuses pending approval can be rejected.");
            return RedirectToPage();
        }

        var blocked = await BlockedDecisionAsync(bonus);
        if (blocked != null)
        {
            TempData["Error"] = blocked;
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

        TempData["Success"] = Loc.T("Bonus rejected.");
        return RedirectToPage();
    }
}
