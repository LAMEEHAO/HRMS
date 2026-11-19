using HrmsLogin.Data;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>
/// Legacy protection guard. System accounts are retired; all accounts are real audited users
/// governed by standard role_module_permissions in Access Right Setup.
/// </summary>
public sealed class SystemAccountGuard(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    IHttpContextAccessor httpContextAccessor)
{
    public static string ProtectedGroupMessage =>
        Loc.T("Only an authorized administrator can change user groups or assign and remove members.");

    public static string ProtectedAccountMessage =>
        Loc.T("You do not have permission to change this user's group assignments.");

    public bool IsSystemRoleCode(string? roleCode) => navigation.IsSystemRoleCode(roleCode);

    /// <summary>True when the signed-in user is a system account. Always false when system accounts are retired.</summary>
    public Task<bool> ActorIsSystemAccountAsync(CancellationToken cancellationToken = default) =>
        httpContextAccessor.HttpContext?.User is { } user
            ? navigation.IsSystemAccountAsync(user, cancellationToken)
            : Task.FromResult(false);

    /// <summary>Every dbo.roles id that is a system-account group (empty in real-account environment).</summary>
    public async Task<HashSet<long>> SystemRoleIdsAsync(CancellationToken cancellationToken = default)
    {
        var codes = navigation.SystemRoleCodes.ToArray();
        if (codes.Length == 0) return [];
        var ids = await db.Roles.AsNoTracking()
            .Where(role => codes.Contains(role.RoleCode))
            .Select(role => role.Id)
            .ToListAsync(cancellationToken);
        return ids.ToHashSet();
    }

    /// <summary>
    /// The subset of <paramref name="userIds"/> holding any membership row in a system-account group.
    /// Empty when system accounts are retired.
    /// </summary>
    public async Task<HashSet<long>> SystemAccountUserIdsAsync(
        IReadOnlyCollection<long> userIds, CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0) return [];
        var roleIds = await SystemRoleIdsAsync(cancellationToken);
        if (roleIds.Count == 0) return [];
        var ids = await db.UserRoles.AsNoTracking()
            .Where(row => userIds.Contains(row.UserId) && roleIds.Contains(row.RoleId))
            .Select(row => row.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);
        return ids.ToHashSet();
    }
}
