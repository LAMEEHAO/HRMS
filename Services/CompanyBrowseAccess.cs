using System.Security.Claims;
using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>Directory discovery never grants membership, workspace access or company management.</summary>
public sealed class CompanyBrowseAccess(HrmsDbContext db, INavigationPermissionService navigation, ICompanyTimeService clock)
{
    public const string DirectoryCode = "COMPANY_DIRECTORY";
    public const string DirectorySlug = "company-directory";
    public const string MineCode = "MY_COMPANIES";
    public const string MineSlug = "my-companies";

    public async Task<bool> HasActiveAccountAsync(ClaimsPrincipal user, CancellationToken ct = default) =>
        user.Identity?.IsAuthenticated == true
        && long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
        && await db.Users.AsNoTracking().AnyAsync(u => u.Id == id && u.IsActive && u.LockedAt == null && u.DeletedAt == null, ct);

    public async Task<bool> CanViewDirectoryAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (!await HasActiveAccountAsync(user, ct)) return false;
        var access = await navigation.GetModuleAccessAsync(user, DirectorySlug, ct);
        if (access?.ModuleCode != DirectoryCode || access.DataScope != "ORGANIZATION") return false;
        var actor = long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var today = await clock.GetTodayForCompanyAsync(user.GetCompanyId(), ct);
        var platformToday = await clock.GetTodayForCompanyAsync(null, ct);
        var roleIds = db.CompanyAuthorizationEnabled
            ? await db.PlatformUserRoles.Where(r => r.UserId == actor && r.ValidFrom <= platformToday
                && (r.ValidUntil == null || r.ValidUntil >= platformToday) && r.Role.IsActive && r.Role.DeletedAt == null)
                .Select(r => r.RoleId).ToListAsync(ct)
            : await db.UserRoles.Where(r => r.UserId == actor && r.ValidFrom <= today
                && (r.ValidUntil == null || r.ValidUntil >= today) && r.Role.IsActive && r.Role.DeletedAt == null)
                .Select(r => r.RoleId).ToListAsync(ct);
        // Read the actual grant on every request, including image requests. Neither a system-role
        // bypass nor a cached menu can retain this cross-company permission after revocation.
        return await db.RoleModulePermissions.AsNoTracking().AnyAsync(p => p.ModuleId == access.ModuleId
            && p.CompanyId == null && p.CanView
            && db.Modules.Any(m => m.Id == p.ModuleId && m.ModuleCode == DirectoryCode && m.IsActive && m.DeletedAt == null
                && m.WorkspaceScope == "SYSTEM" && m.DataScope == "ORGANIZATION")
            && roleIds.Contains(p.RoleId), ct);
    }
}
