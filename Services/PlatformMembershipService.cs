using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed class PlatformMembershipService(HrmsDbContext db, INavigationPermissionService navigation,
    IHttpContextAccessor http, IHrmsAuditWriter audit, INavigationCacheSignal cache)
{
    public const string Slug = "platform-memberships";
    public sealed record Member(long Id, long UserId, string Email, string Group, long RoleId, DateOnly From, DateOnly? Until);
    public Task<List<Member>> ListAsync(string? search, CancellationToken ct) => db.PlatformUserRoles.AsNoTracking()
        .Where(r => r.User.DeletedAt == null && (search == null || r.User.Email.Contains(search) || r.Role.RoleName.Contains(search)))
        .OrderBy(r => r.User.Email).ThenBy(r => r.Role.RoleName).Take(100)
        .Select(r => new Member(r.Id, r.UserId, r.User.Email, r.Role.RoleName, r.RoleId, r.ValidFrom, r.ValidUntil)).ToListAsync(ct);

    public Task<UserAccessSaveResult> SaveAsync(long userId, long roleId, DateOnly from, DateOnly? until, bool remove, CancellationToken ct) =>
        ScopedAdministrationSafety.ChangeAsync(db, token => SaveCoreAsync(userId, roleId, from, until, remove, token), r => r.Succeeded, ct);

    private async Task<UserAccessSaveResult> SaveCoreAsync(long userId, long roleId, DateOnly from, DateOnly? until, bool remove, CancellationToken ct)
    {
        if (!db.CompanyAuthorizationEnabled || http.HttpContext?.User is not { } actor
            || (await navigation.GetModuleAccessAsync(actor, Slug, ct))?.CanEdit != true)
            return UserAccessSaveResult.Fail(Loc.T("Platform membership management is not authorized."));
        if (until < from) return UserAccessSaveResult.Fail(Loc.T("The end date cannot precede the start date."));
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, ct);
        var role = await db.Roles.SingleOrDefaultAsync(r => r.Id == roleId && (remove || r.IsActive) && r.DeletedAt == null, ct);
        if (user == null || role == null || (!remove && (!user.IsActive || user.LockedAt != null)))
            return UserAccessSaveResult.Fail(Loc.T("Select an active, unlocked account and an active group."));
        var existing = await db.PlatformUserRoles.SingleOrDefaultAsync(r => r.UserId == userId && r.RoleId == roleId, ct);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, CompanyTimeService.Resolve(null)).DateTime);
        if (existing != null && (remove || from > today || until < today))
        {
            var admins = await ScopedAdministrationSafety.AdministratorsAsync(db, null, ct);
            if (admins.Any(a => a.UserId == userId && a.RoleId == roleId) && !admins.Any(a => a.UserId != userId || a.RoleId != roleId))
                return UserAccessSaveResult.Fail(Loc.T("Assign another usable platform administrator before removing or expiring this membership."));
        }
        if (!remove)
        {
            var held = await navigation.GetEffectiveAccessByModuleIdAsync(actor, ct) ?? new Dictionary<long, ModuleAccess>();
            var grants = await (from p in db.RoleModulePermissions join m in db.Modules on p.ModuleId equals m.Id
                where p.RoleId == roleId && p.CompanyId == null && p.CanView && m.WorkspaceScope == "SYSTEM" && m.IsActive && m.DeletedAt == null
                select new { p.ModuleId, p.CanCreate, p.CanEdit, p.CanDelete, p.CanApprove, p.CanExport, p.CanViewSensitive, Module = m }).ToListAsync(ct);
            foreach (var grant in grants)
            {
                if (!held.TryGetValue(grant.ModuleId, out var own) || (grant.CanCreate && grant.Module.SupportsCreate && !own.CanCreate)
                    || (grant.CanEdit && grant.Module.SupportsEdit && !own.CanEdit) || (grant.CanDelete && grant.Module.SupportsDelete && !own.CanDelete)
                    || (grant.CanApprove && grant.Module.SupportsApprove && !own.CanApprove) || (grant.CanExport && grant.Module.SupportsExport && !own.CanExport)
                    || (grant.CanViewSensitive && grant.Module.IsSensitive && !own.CanViewSensitive))
                    return UserAccessSaveResult.Fail(Loc.T("The selected group grants platform rights you do not hold."));
            }
            var actions = await (from p in db.RoleModuleActionPermissions join a in db.ModuleActions on p.ModuleActionId equals a.Id
                join m in db.Modules on a.ModuleId equals m.Id
                where p.RoleId == roleId && p.CompanyId == null && p.IsAllowed && a.IsActive && a.DeletedAt == null && m.WorkspaceScope == "SYSTEM"
                select new { a.ModuleId, a.ActionCode }).ToListAsync(ct);
            if (actions.Any(a => !held.TryGetValue(a.ModuleId, out var own) || !own.CanDo(a.ActionCode)))
                return UserAccessSaveResult.Fail(Loc.T("The selected group grants platform actions you do not hold."));
            if (existing == null) { existing = new PlatformUserRole { UserId = userId, RoleId = roleId }; db.PlatformUserRoles.Add(existing); }
            existing.ValidFrom = from; existing.ValidUntil = until;
        }
        else if (existing != null) db.PlatformUserRoles.Remove(existing);
        audit.Record("UserAccessGroup", remove ? AuditAction.Delete : AuditAction.Update, userId,
            remove ? "Removed explicit platform membership." : "Saved explicit platform membership.",
            new { scope = "PLATFORM", userId, roleId, from, until, actingUserId = actor.FindFirstValue(ClaimTypes.NameIdentifier) });
        await db.SaveChangesAsync(ct); cache.Invalidate();
        return UserAccessSaveResult.Ok([], Loc.T("Platform membership saved. No company access was granted."));
    }
}
