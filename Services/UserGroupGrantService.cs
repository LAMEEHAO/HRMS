using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record GrantableUserGroup(long Id, string Code, string Name);

/// <summary>
/// Provides user groups available to assign to a new employee login (Recruitment conversion and Add Employee).
/// All active, non-deleted user groups are visible and grantable.
/// </summary>
public sealed class UserGroupGrantService(
    HrmsDbContext db,
    INavigationPermissionService? navigation = null,
    IHttpContextAccessor? httpContextAccessor = null)
{
    public const string SelectGroupMessage = "Select a user group for the login account.";
    public const string SystemGroupMessage = "The System Developer and Super Admin groups cannot be given to an employee login.";
    public const string ForbiddenGroupMessage = "You cannot give this user group: it has rights you do not hold yourself. Choose another group.";

    private sealed record Candidate(long Id, string Code, string Name);

    /// <summary>The user groups available to assign to a login, ordered by name.</summary>
    public async Task<IReadOnlyList<GrantableUserGroup>> GetGrantableAsync(CancellationToken ct)
    {
        _ = navigation;
        _ = httpContextAccessor;
        var candidates = await CandidatesAsync(null, ct);
        return candidates.Select(c => new GrantableUserGroup(c.Id, c.Code, c.Name)).ToList();
    }

    /// <summary>Validates a posted group id; throws <see cref="EmployeeRuleException"/> when it cannot be given.</summary>
    public async Task<GrantableUserGroup> RequireGrantableAsync(long? roleId, CancellationToken ct)
    {
        if (roleId is not > 0) throw new EmployeeRuleException(SelectGroupMessage);
        var candidate = (await CandidatesAsync(roleId, ct)).SingleOrDefault()
            ?? throw new EmployeeRuleException(SelectGroupMessage);
        return new GrantableUserGroup(candidate.Id, candidate.Code, candidate.Name);
    }

    private Task<List<Candidate>> CandidatesAsync(long? onlyId, CancellationToken ct) =>
        db.Roles.AsNoTracking()
            .Where(r => r.DeletedAt == null && (onlyId == null || r.Id == onlyId))
            .OrderBy(r => r.RoleName).ThenBy(r => r.Id)
            .Select(r => new Candidate(r.Id, r.RoleCode, r.RoleName))
            .ToListAsync(ct);
}
