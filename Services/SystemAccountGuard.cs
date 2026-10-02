using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>
/// Protects the system-account groups (Navigation:SystemAccountRoleCodes, by default
/// SYSTEM_DEVELOPER and SUPER_ADMIN) in User Group Setup and User Access Group Setup.
/// Membership of those groups now grants every right in every company, so only a
/// system account may change the groups themselves, assign or remove them, or change
/// the group assignments of a person who already holds one. Everyone else can still
/// see them; nothing is hidden that was visible before.
/// </summary>
public sealed class SystemAccountGuard(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    IHttpContextAccessor httpContextAccessor)
{
    public const string ProtectedGroupMessage =
        "Only a system account can change the System Developer or Super Admin groups, or assign and remove them.";

    public const string ProtectedAccountMessage =
        "This person holds a system-account group. Only a system account can change their group assignments.";

    public bool IsSystemRoleCode(string? roleCode) => navigation.IsSystemRoleCode(roleCode);

    /// <summary>True when the signed-in user is a system account. False without a request.</summary>
    public Task<bool> ActorIsSystemAccountAsync(CancellationToken cancellationToken = default) =>
        httpContextAccessor.HttpContext?.User is { } user
            ? navigation.IsSystemAccountAsync(user, cancellationToken)
            : Task.FromResult(false);

    /// <summary>Every dbo.roles id (including inactive or soft-deleted) that is a system-account group.</summary>
    public async Task<HashSet<long>> SystemRoleIdsAsync(CancellationToken cancellationToken = default)
    {
        var codes = navigation.SystemRoleCodes.ToArray();
        var ids = await db.Roles.AsNoTracking()
            .Where(role => codes.Contains(role.RoleCode))
            .Select(role => role.Id)
            .ToListAsync(cancellationToken);
        return ids.ToHashSet();
    }

    /// <summary>
    /// The subset of <paramref name="userIds"/> holding any membership row (current or
    /// not) in a system-account group. Any row counts, so a future-dated or expired
    /// Super Admin membership cannot be edited by a non-system account either.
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
