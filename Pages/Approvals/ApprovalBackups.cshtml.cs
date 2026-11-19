using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Approvals;

[Authorize]
public class ApprovalBackupsModel(
    HrmsDbContext db,
    ICurrentCompanyContext companyContext,
    INavigationPermissionService? navigation = null,
    IHrmsAuditWriter? audit = null
) : PageModel
{
    public const string ModuleSlug = "approval-backups";

    public bool CanView { get; private set; }

    /// <summary>HR: may manage backups for any approver. Everyone else manages their own.</summary>
    public bool CanManageAll { get; private set; }
    public long MyUserId { get; private set; }

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext context,
        PageHandlerExecutionDelegate next
    )
    {
        // Any signed-in user may manage their own backups.
        CanView = User.Identity?.IsAuthenticated == true;
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid);
        MyUserId = uid;

        // Only the right to manage OTHER people's backups depends on role or module access.
        if (navigation?.IsDatabaseDriven != true)
        {
            CanManageAll = User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN");
        }
        else
        {
            var access = await navigation.GetModuleAccessAsync(
                User,
                ModuleSlug,
                HttpContext.RequestAborted
            );
            CanManageAll = access != null && (access.IsSystemAccount || access.CanEdit);
        }

        await next();
    }

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public bool IsSuccess { get; set; }

    public sealed record UserOption(long Id, string Name);

    public sealed record Row(
        int Id,
        long ApproverId,
        string Approver,
        long BackupId,
        string Backup,
        DateOnly From,
        DateOnly? Until,
        string? Reason,
        bool IsActive,
        bool IsCurrent
    );

    public List<UserOption> Users { get; private set; } = new();
    public List<Row> Rows { get; private set; } = new();
    public List<Row> CoveringNow { get; private set; } = new();

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private async Task<List<UserOption>> CompanyUsersAsync(long company) =>
        await (
            from u in db.Users.AsNoTracking()
            join e in db.Employees.AsNoTracking() on u.EmployeeId equals (long?)e.Id
            where u.IsActive && u.DeletedAt == null && e.CompanyId == company && e.DeletedAt == null
            orderby e.FullName
            select new UserOption(u.Id, e.FullName ?? u.Email)
        ).ToListAsync();

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanView)
            return Forbid();
        var company = companyContext.RequireCompanyId();
        Users = await CompanyUsersAsync(company);
        var names = Users.ToDictionary(x => x.Id, x => x.Name);
        string Name(long id) => names.GetValueOrDefault(id, Loc.T("User {0}", id));

        var q = db.ApprovalBackups.AsNoTracking().Where(b => b.CompanyId == company);
        if (!CanManageAll)
            q = q.Where(b => b.ApproverUserId == MyUserId || b.BackupUserId == MyUserId);

        var today = Today;
        var all = (
            await q.OrderByDescending(b => b.IsActive)
                .ThenByDescending(b => b.ValidFrom)
                .ToListAsync()
        )
            .Select(b => new Row(
                b.Id,
                b.ApproverUserId,
                Name(b.ApproverUserId),
                b.BackupUserId,
                Name(b.BackupUserId),
                b.ValidFrom,
                b.ValidUntil,
                b.Reason,
                b.IsActive,
                b.IsActive
                    && b.ValidFrom <= today
                    && (b.ValidUntil == null || b.ValidUntil >= today)
            ))
            .ToList();

        CoveringNow = all.Where(r => r.IsCurrent && r.BackupId == MyUserId).ToList();
        Rows = CanManageAll ? all : all.Where(r => r.ApproverId == MyUserId).ToList();
        return Page();
    }

    private IActionResult Back(string msg, bool ok)
    {
        Message = msg;
        IsSuccess = ok;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostAddAsync(
        long? approverUserId,
        long backupUserId,
        DateOnly validFrom,
        DateOnly? validUntil,
        string? reason
    )
    {
        if (!CanView)
            return Forbid();
        var company = companyContext.RequireCompanyId();

        var approver = CanManageAll ? (approverUserId ?? MyUserId) : MyUserId;
        if (approver == backupUserId)
            return Back(Loc.T("An approver cannot be their own backup."), false);
        if (validUntil.HasValue && validUntil < validFrom)
            return Back(Loc.T("The end date cannot be before the start date."), false);

        var users = (await CompanyUsersAsync(company)).Select(x => x.Id).ToHashSet();
        if (!users.Contains(approver) || !users.Contains(backupUserId))
            return Back(Loc.T("Both people must be active users in this company."), false);

        var to = validUntil ?? DateOnly.MaxValue;
        var overlap = await db.ApprovalBackups.AnyAsync(b =>
            b.CompanyId == company
            && b.IsActive
            && b.ApproverUserId == approver
            && b.BackupUserId == backupUserId
            && b.ValidFrom <= to
            && (b.ValidUntil == null || b.ValidUntil >= validFrom)
        );
        if (overlap)
            return Back(Loc.T("This backup is already set for overlapping dates."), false);

        var row = new ApprovalBackup
        {
            CompanyId = company,
            ApproverUserId = approver,
            BackupUserId = backupUserId,
            ValidFrom = validFrom,
            ValidUntil = validUntil,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            CreatedAt = DateTime.UtcNow,
            CreatedBy = MyUserId,
        };
        db.ApprovalBackups.Add(row);
        await db.SaveChangesAsync();

        audit?.RecordChanges(
            "ApprovalBackup",
            AuditAction.Create,
            row.Id,
            "Designated a backup approver",
            "Approval Backup",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Approver user",
                    OldValue = null,
                    NewValue = approver,
                },
                new()
                {
                    Field = "Backup user",
                    OldValue = null,
                    NewValue = backupUserId,
                },
                new()
                {
                    Field = "From",
                    OldValue = null,
                    NewValue = validFrom.ToString("yyyy-MM-dd"),
                },
                new()
                {
                    Field = "Until",
                    OldValue = null,
                    NewValue = validUntil?.ToString("yyyy-MM-dd"),
                },
            }
        );
        await db.SaveChangesAsync();
        return Back(Loc.T("Backup approver added."), true);
    }

    public async Task<IActionResult> OnPostEndAsync(int id)
    {
        if (!CanView)
            return Forbid();
        var company = companyContext.RequireCompanyId();
        var row = await db.ApprovalBackups.FirstOrDefaultAsync(b =>
            b.Id == id && b.CompanyId == company
        );
        if (row == null)
            return NotFound();
        if (!CanManageAll && row.ApproverUserId != MyUserId)
            return Forbid();

        row.IsActive = false;
        audit?.RecordChanges(
            "ApprovalBackup",
            AuditAction.Update,
            row.Id,
            "Ended a backup approver designation",
            "Approval Backup",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Active",
                    OldValue = true,
                    NewValue = false,
                },
            }
        );
        await db.SaveChangesAsync();
        return Back(Loc.T("Backup ended."), true);
    }
}
