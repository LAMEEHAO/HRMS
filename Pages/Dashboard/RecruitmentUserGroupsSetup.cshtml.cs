using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RecruitmentUserGroupsSetupModel(
    HrmsDbContext db,
    UserGroupGrantService userGroups,
    RecruitmentSecurity security,
    INavigationPermissionService navigation,
    IHrmsAuditWriter audit) : PageModel
{
    public sealed record UserGroupRow(
        long Id,
        string Code,
        string Name,
        string? Description,
        bool IsSystem,
        bool IsAssignable);

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess? Access { get; private set; }
    public string CompanyName { get; private set; } = "Company";
    public bool CanView { get; private set; }
    public bool CanEdit { get; private set; }

    public List<UserGroupRow> Groups { get; private set; } = [];

    [BindProperty]
    public List<long> AssignableRoleIds { get; set; } = [];

    [TempData]
    public string? Message { get; set; }

    private async Task<bool> IsAccessAdminAsync(CancellationToken ct)
    {
        if (!db.CompanyAuthorizationEnabled)
            return Access?.IsSystemAccount == true;

        var rights = await navigation.GetModuleAccessAsync(User, "access-right-setup", ct);
        var memberships = await navigation.GetModuleAccessAsync(User, "user-access-group-setup", ct);
        return rights?.ModuleCode == "COMPANY_ACCESS_RIGHT_SETUP" && rights.CanEdit
            && memberships?.ModuleCode == "COMPANY_USER_ACCESS_GROUP_SETUP" && memberships.CanEdit;
    }

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.RecruitmentUserGroupsSetup, ct)
            ?? await navigation.GetRecruitmentAccessAsync(User, RecruitmentModuleSlugs.RecruitmentUserGroupsSetup, ct);
        var isAccessAdmin = await IsAccessAdminAsync(ct);

        CanView = RecruitmentStageAccess.HasCompanyScope(Access) || isAccessAdmin;
        CanEdit = (Access is { CanEdit: true } && RecruitmentStageAccess.HasCompanyScope(Access)) || isAccessAdmin;
        return CanView;
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }

        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();
        if (!CanEdit) return Forbid();

        await userGroups.EnsureRecruitmentRestrictedTableAsync(ct);

        var companyId = security.Company;
        var activeRoleIds = await db.Roles.AsNoTracking()
            .Where(r => r.IsActive && r.DeletedAt == null)
            .Select(r => r.Id)
            .ToListAsync(ct);

        var activeRoleSet = activeRoleIds.ToHashSet();
        var assignableSet = (AssignableRoleIds ?? [])
            .Where(activeRoleSet.Contains)
            .ToHashSet();

        if (activeRoleIds.Count > 0 && assignableSet.Count == 0)
        {
            ModelState.AddModelError(string.Empty, Loc.T("Keep at least one assignable user group."));
            await LoadAsync(ct, overrideRestrictedIds: activeRoleSet);
            return Page();
        }

        var desiredRestrictedIds = activeRoleIds
            .Where(id => !assignableSet.Contains(id))
            .ToHashSet();

        var existingRows = await db.RecruitmentRestrictedRoles
            .Where(r => r.CompanyId == companyId)
            .ToListAsync(ct);

        var toRemove = existingRows.Where(r => !desiredRestrictedIds.Contains(r.RoleId)).ToList();
        var existingRestrictedRoleIds = existingRows.Select(r => r.RoleId).ToHashSet();
        var toAddIds = desiredRestrictedIds.Where(id => !existingRestrictedRoleIds.Contains(id)).ToList();

        if (toRemove.Count > 0)
        {
            db.RecruitmentRestrictedRoles.RemoveRange(toRemove);
        }

        var now = DateTimeOffset.UtcNow;
        var actorId = security.Actor;
        foreach (var roleId in toAddIds)
        {
            db.RecruitmentRestrictedRoles.Add(new RecruitmentRestrictedRole
            {
                CompanyId = companyId,
                RoleId = roleId,
                CreatedAt = now,
                CreatedBy = actorId
            });
        }

        audit.Record(
            "RecruitmentRestrictedRole",
            AuditAction.Update,
            companyId,
            "Updated assignable user groups.",
            new
            {
                companyId,
                assignableCount = assignableSet.Count,
                restrictedCount = desiredRestrictedIds.Count,
                restrictedRoleIds = desiredRestrictedIds.OrderBy(x => x).ToArray()
            });

        await db.SaveChangesAsync(ct);

        Message = Loc.T("Assignable user group settings saved.");
        return RedirectToPage(new { roleDashboard = Definition.Slug });
    }

    private async Task LoadAsync(CancellationToken ct, HashSet<long>? overrideRestrictedIds = null)
    {
        await userGroups.EnsureRecruitmentRestrictedTableAsync(ct);

        var companyId = security.Company;
        CompanyName = await db.Companies.AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => c.CompanyName)
            .FirstOrDefaultAsync(ct) ?? "Company";

        var restrictedSet = overrideRestrictedIds ?? (await db.RecruitmentRestrictedRoles.AsNoTracking()
            .Where(r => r.CompanyId == companyId)
            .Select(r => r.RoleId)
            .ToListAsync(ct)).ToHashSet();

        var roles = await db.Roles.AsNoTracking()
            .Where(r => r.IsActive && r.DeletedAt == null)
            .OrderBy(r => r.RoleName)
            .ThenBy(r => r.Id)
            .Select(r => new
            {
                r.Id,
                r.RoleCode,
                r.RoleName,
                r.Description,
                r.IsSystemRole
            })
            .ToListAsync(ct);

        Groups = roles
            .Select(r => new UserGroupRow(
                r.Id,
                r.RoleCode,
                r.RoleName,
                r.Description,
                r.IsSystemRole,
                !restrictedSet.Contains(r.Id)))
            .ToList();
    }
}
