using System.Security.Claims;
using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed record GrantableUserGroup(long Id, string Code, string Name);

/// <summary>
/// Decides which user groups the signed-in user may give to a new employee login
/// (Add Employee). The rule is "you cannot give rights you do not hold yourself":
/// <list type="bullet">
/// <item>Candidates are active, non-deleted dbo.roles. The system-account groups
/// (Navigation:SystemAccountRoleCodes, by default SYSTEM_DEVELOPER and SUPER_ADMIN) are
/// never candidates, for anyone: an employee login must not become a system account.</item>
/// <item>A system account may give any remaining group.</item>
/// <item>Anyone else may give a group only when, for every role_module_permissions row of
/// that group with can_view = 1 that applies in the session workspace (company_id = the
/// session company on COMPANY modules, company_id IS NULL on SYSTEM modules, active modules
/// only - exactly the rows <see cref="NavigationPermissionService"/> unions), the actor's
/// effective access on that module (from <see cref="INavigationPermissionService.GetEffectiveAccessByModuleIdAsync"/>)
/// includes View and each of Create, Edit, Delete, Approve, Export and View sensitive that the
/// row grants, after ANDing the row with the module's supports_* / is_sensitive flags.</item>
/// <item>GROUP modules: when the actor holds a row on the group module it is compared like any
/// other module. When the actor holds no row on it, a candidate row that grants only View on
/// the group is accepted if the actor can view at least one active module below that group
/// (the sidebar shows a group as soon as one child is visible, so that is what the actor
/// already "has"). Any other right on such a group is rejected.</item>
/// <item>A group with no applicable rows grants nothing and is grantable.</item>
/// </list>
/// The company is always the session company; posted ids are re-checked on the server.
/// </summary>
public sealed class UserGroupGrantService(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    IHttpContextAccessor httpContextAccessor)
{
    public static string SelectGroupMessage => Loc.T("Select a user group for the login account.");
    public static string SystemGroupMessage => Loc.T("The System Developer and Super Admin groups cannot be given to an employee login.");
    public static string ForbiddenGroupMessage => Loc.T("You cannot give this user group: it has rights you do not hold yourself. Choose another group.");
    public static string RestrictedRecruitmentGroupMessage => Loc.T("This user group is restricted from candidate onboarding in this company. Choose an assignable user group.");

    private sealed record Candidate(long Id, string Code, string Name);
    private sealed record ModuleRow(long Id, long? ParentId, string Type, string WorkspaceScope,
        bool SupportsCreate, bool SupportsEdit, bool SupportsDelete, bool SupportsApprove, bool SupportsExport, bool IsSensitive);

    /// <summary>The groups the signed-in user may give, ordered by name. Empty without a session company.</summary>
    public async Task<IReadOnlyList<GrantableUserGroup>> GetGrantableAsync(CancellationToken ct)
    {
        var actor = httpContextAccessor.HttpContext?.User;
        if (actor?.GetCompanyId() is not { } companyId) return [];
        var candidates = (await CandidatesAsync(null, ct)).Where(c => !navigation.IsSystemRoleCode(c.Code)).ToList();
        var allowed = await FilterAsync(actor, companyId, candidates, ct);
        return allowed.Select(c => new GrantableUserGroup(c.Id, c.Code, c.Name)).ToList();
    }

    /// <summary>Ensures the company-scoped recruitment blocklist table exists before querying it.</summary>
    public async Task EnsureRecruitmentRestrictedTableAsync(CancellationToken ct = default)
    {
        if (!db.Database.IsSqlServer()) return;
        const string sql = """
            IF OBJECT_ID(N'dbo.seq_recruitment_restricted_roles', N'SO') IS NULL
                EXEC(N'CREATE SEQUENCE [dbo].[seq_recruitment_restricted_roles] AS bigint START WITH 1 INCREMENT BY 1');
            IF OBJECT_ID(N'dbo.recruitment_restricted_roles', N'U') IS NULL
            BEGIN
                CREATE TABLE [dbo].[recruitment_restricted_roles]
                (
                    [id] bigint NOT NULL CONSTRAINT [DF_recruitment_restricted_roles_id] DEFAULT (NEXT VALUE FOR [dbo].[seq_recruitment_restricted_roles]) PRIMARY KEY,
                    [company_id] bigint NOT NULL,
                    [role_id] bigint NOT NULL,
                    [created_at] datetimeoffset(7) NOT NULL,
                    [created_by] bigint NULL,
                    CONSTRAINT [UQ_recruitment_restricted_roles_company_role] UNIQUE ([company_id], [role_id])
                );
            END;
            """;
        await db.Database.ExecuteSqlRawAsync(sql, ct);
    }

    /// <summary>
    /// Active user groups assignable during Recruitment candidate conversion (opt-out blocklist per company).
    /// Any newly created active user group is assignable automatically unless explicitly restricted.
    /// </summary>
    public async Task<IReadOnlyList<GrantableUserGroup>> GetRecruitmentAssignableAsync(CancellationToken ct)
    {
        var actor = httpContextAccessor.HttpContext?.User;
        if (actor?.GetCompanyId() is not { } companyId) return [];
        await EnsureRecruitmentRestrictedTableAsync(ct);
        var restrictedIds = await db.RecruitmentRestrictedRoles.AsNoTracking()
            .Where(r => r.CompanyId == companyId)
            .Select(r => r.RoleId)
            .ToListAsync(ct);
        var restrictedSet = restrictedIds.ToHashSet();
        var candidates = await CandidatesAsync(null, ct);
        return candidates
            .Where(c => !restrictedSet.Contains(c.Id))
            .Select(c => new GrantableUserGroup(c.Id, c.Code, c.Name))
            .ToList();
    }

    /// <summary>Validates a posted group id for Recruitment conversion against dbo.recruitment_restricted_roles.</summary>
    public async Task<GrantableUserGroup> RequireRecruitmentAssignableAsync(long? roleId, CancellationToken ct)
    {
        if (roleId is not > 0) throw new EmployeeRuleException(SelectGroupMessage);
        var actor = httpContextAccessor.HttpContext?.User;
        if (actor?.GetCompanyId() is not { } companyId) throw new EmployeeRuleException(ForbiddenGroupMessage);
        await EnsureRecruitmentRestrictedTableAsync(ct);
        var candidate = (await CandidatesAsync(roleId, ct)).SingleOrDefault()
            ?? throw new EmployeeRuleException(SelectGroupMessage);
        var isRestricted = await db.RecruitmentRestrictedRoles.AsNoTracking()
            .AnyAsync(r => r.CompanyId == companyId && r.RoleId == candidate.Id, ct);
        if (isRestricted) throw new EmployeeRuleException(RestrictedRecruitmentGroupMessage);
        return new GrantableUserGroup(candidate.Id, candidate.Code, candidate.Name);
    }

    /// <summary>Validates a posted group id; throws <see cref="EmployeeRuleException"/> when it cannot be given.</summary>
    public async Task<GrantableUserGroup> RequireGrantableAsync(long? roleId, CancellationToken ct)
    {
        if (roleId is not > 0) throw new EmployeeRuleException(SelectGroupMessage);
        var actor = httpContextAccessor.HttpContext?.User;
        if (actor?.GetCompanyId() is not { } companyId) throw new EmployeeRuleException(ForbiddenGroupMessage);
        var candidate = (await CandidatesAsync(roleId, ct)).SingleOrDefault()
            ?? throw new EmployeeRuleException(SelectGroupMessage);
        if (navigation.IsSystemRoleCode(candidate.Code)) throw new EmployeeRuleException(SystemGroupMessage);
        if ((await FilterAsync(actor, companyId, [candidate], ct)).Count == 0) throw new EmployeeRuleException(ForbiddenGroupMessage);
        return new GrantableUserGroup(candidate.Id, candidate.Code, candidate.Name);
    }

    /// <summary>Existing membership administration may delegate company rights when
    /// the actor explicitly manages both company permissions and company memberships.
    /// Login creation continues to use RequireGrantableAsync's stricter ceiling.</summary>
    public async Task<GrantableUserGroup> RequireMembershipGrantableAsync(long roleId, CancellationToken ct)
    {
        var actor = httpContextAccessor.HttpContext?.User;
        if (db.CompanyAuthorizationEnabled && actor?.GetCompanyId() is not null)
        {
            var rights = await navigation.GetModuleAccessAsync(actor, "access-right-setup", ct);
            var memberships = await navigation.GetModuleAccessAsync(actor, "user-access-group-setup", ct);
            if (rights?.ModuleCode == "COMPANY_ACCESS_RIGHT_SETUP" && rights.CanEdit &&
                memberships?.ModuleCode == "COMPANY_USER_ACCESS_GROUP_SETUP" && memberships.CanEdit)
            {
                var candidate = (await CandidatesAsync(roleId, ct)).SingleOrDefault()
                    ?? throw new EmployeeRuleException(SelectGroupMessage);
                if (navigation.IsSystemRoleCode(candidate.Code)) throw new EmployeeRuleException(SystemGroupMessage);
                return new(candidate.Id, candidate.Code, candidate.Name);
            }
        }
        return await RequireGrantableAsync(roleId, ct);
    }

    private Task<List<Candidate>> CandidatesAsync(long? onlyId, CancellationToken ct) =>
        db.Roles.AsNoTracking()
            .Where(r => r.IsActive && r.DeletedAt == null && (onlyId == null || r.Id == onlyId))
            .OrderBy(r => r.RoleName).ThenBy(r => r.Id)
            .Select(r => new Candidate(r.Id, r.RoleCode, r.RoleName))
            .ToListAsync(ct);

    private async Task<List<Candidate>> FilterAsync(ClaimsPrincipal actor, long companyId, List<Candidate> candidates, CancellationToken ct)
    {
        if (candidates.Count == 0) return candidates;
        if (await navigation.IsSystemAccountAsync(actor, ct)) return candidates;

        var access = await navigation.GetEffectiveAccessByModuleIdAsync(actor, ct) ?? new Dictionary<long, ModuleAccess>();
        var modules = await db.Modules.AsNoTracking()
            .Where(m => m.IsActive && m.DeletedAt == null)
            .Select(m => new ModuleRow(m.Id, m.ParentModuleId, m.ModuleType, m.WorkspaceScope,
                m.SupportsCreate, m.SupportsEdit, m.SupportsDelete, m.SupportsApprove, m.SupportsExport, m.IsSensitive))
            .ToDictionaryAsync(m => m.Id, ct);
        var systemModuleIds = modules.Values.Where(m => m.WorkspaceScope == "SYSTEM" && !db.CompanyAuthorizationEnabled).Select(m => m.Id).ToArray();
        var companyModuleIds = modules.Values.Where(m => m.WorkspaceScope == "COMPANY").Select(m => m.Id).ToArray();
        var roleIds = candidates.Select(c => c.Id).ToArray();

        // The same row filter NavigationPermissionService applies when it unions a group's grants.
        var rows = await db.RoleModulePermissions.AsNoTracking()
            .Where(p => roleIds.Contains(p.RoleId) && p.CanView
                && ((p.CompanyId == null && systemModuleIds.Contains(p.ModuleId))
                    || (p.CompanyId == companyId && companyModuleIds.Contains(p.ModuleId))))
            .Select(p => new { p.RoleId, p.ModuleId, p.CanCreate, p.CanEdit, p.CanDelete, p.CanApprove, p.CanExport, p.CanViewSensitive })
            .ToListAsync(ct);

        var children = modules.Values.Where(m => m.ParentId.HasValue).ToLookup(m => m.ParentId!.Value, m => m.Id);
        bool ActorSeesBelow(long groupId)
        {
            var queue = new Queue<long>(children[groupId]);
            var seen = new HashSet<long>();
            while (queue.TryDequeue(out var id))
            {
                if (!seen.Add(id)) continue; // cycle guard
                if (access.ContainsKey(id)) return true;
                foreach (var child in children[id]) queue.Enqueue(child);
            }
            return false;
        }

        var rejected = new HashSet<long>();
        var actionRows = await (from p in db.RoleModuleActionPermissions.AsNoTracking()
            join a in db.ModuleActions.AsNoTracking() on p.ModuleActionId equals a.Id
            where roleIds.Contains(p.RoleId) && p.IsAllowed && a.IsActive && a.DeletedAt == null
                && p.CompanyId == companyId && companyModuleIds.Contains(a.ModuleId)
            select new { p.RoleId, a.ModuleId, a.ActionCode }).ToListAsync(ct);
        foreach (var action in actionRows)
            if (!access.TryGetValue(action.ModuleId, out var held) || !held.CanDo(action.ActionCode)) rejected.Add(action.RoleId);
        foreach (var row in rows)
        {
            if (rejected.Contains(row.RoleId)) continue;
            var module = modules[row.ModuleId];
            // What the row really grants: each right ANDed with the module's capability flags.
            bool create = row.CanCreate && module.SupportsCreate, edit = row.CanEdit && module.SupportsEdit,
                delete = row.CanDelete && module.SupportsDelete, approve = row.CanApprove && module.SupportsApprove,
                export = row.CanExport && module.SupportsExport, sensitive = row.CanViewSensitive && module.IsSensitive;

            var covered = access.TryGetValue(module.Id, out var held)
                ? (!create || held.CanCreate) && (!edit || held.CanEdit) && (!delete || held.CanDelete)
                  && (!approve || held.CanApprove) && (!export || held.CanExport) && (!sensitive || held.CanViewSensitive)
                : module.Type == "GROUP" && !(create || edit || delete || approve || export || sensitive) && ActorSeesBelow(module.Id);
            if (!covered) rejected.Add(row.RoleId);
        }
        return candidates.Where(c => !rejected.Contains(c.Id)).ToList();
    }
}
