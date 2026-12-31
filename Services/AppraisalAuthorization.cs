using HrmsLogin.Services.Localization;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record AppraisalActor(long UserId, long? EmployeeId, long CompanyId, ModuleAccess Access);
public sealed class AppraisalAuthorization(HrmsDbContext db, IHttpContextAccessor http, ICompanyContextService companies, ICompanyTimeService time)
{
    public static readonly string[] FeedbackSlugs = ["appraisal-360", "assigned-peer-reviews", "assigned-360-reviews"];
    public static readonly string[] Slugs = ["appraisal-cycles", "corporate-kpi", "site-operational-kpi", "staff-scorecard", "my-scorecard", "team-scorecards", "my-appraisal", "self-assessment", "team-appraisals", "review-subordinates"];
    public static bool IsOwn(string slug) => slug is "my-scorecard" or "my-appraisal" or "self-assessment";
    public static bool IsTeam(string slug) => slug is "team-scorecards" or "team-appraisals" or "review-subordinates";
    public static readonly string[] AssignedAppraisalRoutes = ["team-appraisals", "review-subordinates", "team-scorecards"];
    public static readonly string[] AssignedFeedbackRoutes = ["assigned-360-reviews", "assigned-peer-reviews"];
    public static bool IsAssignedQueue(string slug) => IsTeam(slug) || AssignedFeedbackRoutes.Contains(slug);
    public static bool IsReview(string slug) => IsOwn(slug) || IsTeam(slug) || slug == "staff-scorecard";
    public static string? ReviewWorkspace(string slug) => slug switch
    {
        "my-scorecard" or "self-assessment" => "my-appraisal",
        "team-scorecards" or "review-subordinates" => "team-appraisals",
        _ => null
    };

    public static bool CoversReviewAccess(ModuleAccess workspace, ModuleAccess source) =>
        !workspace.IsSystemAccount && workspace.DataScope == source.DataScope &&
        (!source.CanViewSensitive || workspace.CanViewSensitive) &&
        (!source.CanEdit || workspace.CanEdit) &&
        (!source.CanApprove || workspace.CanApprove) &&
        (!source.CanExport || workspace.CanExport) &&
        source.AllowedActions.All(workspace.AllowedActions.Contains);

    public async Task<AppraisalActor> DemandAsync(string slug, CancellationToken ct = default)
    {
        var user = http.HttpContext?.User ?? new ClaimsPrincipal();
        if (!db.CompanyAuthorizationEnabled || user.Identity?.IsAuthenticated != true || (!Slugs.Contains(slug) && !FeedbackSlugs.Contains(slug) && slug != "compensation-reviews" && !AppraisalTaskService.IsCalendar(slug))
            || !long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) || user.GetCompanyId() is not long company)
            throw new UnauthorizedAccessException();
        return await DemandForAccountAsync(slug, id, company, ct);
    }

    internal async Task<IReadOnlyDictionary<long, string>> CycleManagerChoicesAsync(AppraisalActor actor, CancellationToken ct)
    {
        if (actor.Access.RouteSlug != "appraisal-cycles") throw new UnauthorizedAccessException();
        var today = await time.GetTodayAsync(ct);
        var candidates = await (from membership in db.UserRoles
                                join grant in db.RoleModuleActionPermissions on membership.RoleId equals grant.RoleId
                                join action in db.ModuleActions on grant.ModuleActionId equals action.Id
                                join account in db.Users on membership.UserId equals account.Id
                                where membership.CompanyId == actor.CompanyId && grant.CompanyId == actor.CompanyId
                                    && membership.ValidFrom <= today && (membership.ValidUntil == null || membership.ValidUntil >= today)
                                    && grant.IsAllowed && action.ModuleId == actor.Access.ModuleId && action.ActionCode == "appraisal.cycle.open"
                                    && action.IsActive && action.DeletedAt == null && account.IsActive && account.LockedAt == null
                                    && account.DeletedAt == null
                                select new { account.Id, account.DisplayName, account.Email }).Distinct().ToListAsync(ct);
        var result = new Dictionary<long, string>();
        foreach (var candidate in candidates.OrderBy(candidate => candidate.Email))
        {
            try
            {
                var manager = await DemandForAccountAsync("appraisal-cycles", candidate.Id, actor.CompanyId, ct);
                Operation(manager, "edit", "cycle.open");
                result.Add(candidate.Id, string.IsNullOrWhiteSpace(candidate.DisplayName)
                    ? candidate.Email : $"{candidate.DisplayName} · {candidate.Email}");
            }
            catch (UnauthorizedAccessException) { /* Omit accounts without current cycle-opening access. */ }
        }
        return result;
    }

    private IQueryable<long> CompanyRoleIds(long id, long company, DateOnly today) =>
        from membership in db.UserRoles
        join role in db.Roles on membership.RoleId equals role.Id
        where membership.UserId == id && membership.CompanyId == company && membership.ValidFrom <= today
            && (membership.ValidUntil == null || membership.ValidUntil >= today) && role.IsActive && role.DeletedAt == null
        select role.Id;

    internal async Task<(long EmployeeId, long CompanyId, string[] Kinds)?> PendingFeedbackAccessAsync(CancellationToken ct)
    {
        var user = http.HttpContext?.User;
        if (!db.CompanyAuthorizationEnabled || user?.Identity?.IsAuthenticated != true
            || !long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            || user.GetCompanyId() is not long company)
            return null;

        var employeeId = await (
            from account in db.Users.AsNoTracking()
            join employee in db.Employees.AsNoTracking() on account.EmployeeId equals employee.Id
            where account.Id == id && account.IsActive && account.DeletedAt == null && account.LockedAt == null
                && employee.CompanyId == company && employee.IsActive && employee.DeletedAt == null
            select (long?)employee.Id).SingleOrDefaultAsync(ct);
        if (employeeId is not long activeEmployeeId || !(await companies.GetAllowedAsync(id, ct)).Any(c => c.Id == company))
            return null;

        var roles = CompanyRoleIds(id, company, await time.GetTodayAsync(ct));
        var modules = await db.Modules.AsNoTracking().Where(m => m.IsActive && m.DeletedAt == null)
            .Select(m => new
            {
                m.Id, m.ParentModuleId,
                Kind = m.WorkspaceScope != "COMPANY" ? null
                    : m.RouteSlug == "assigned-peer-reviews" && m.ModuleCode == "ASSIGNED_PEER_REVIEWS" ? "PEER"
                    : m.RouteSlug == "assigned-360-reviews" && m.ModuleCode == "ASSIGNED_360_REVIEWS" ? "360" : null,
                CanEdit = m.SupportsEdit && db.RoleModulePermissions.Any(p =>
                    p.ModuleId == m.Id && p.CompanyId == company && p.CanView && p.CanEdit && roles.Contains(p.RoleId))
            }).ToListAsync(ct);
        var parents = modules.ToDictionary(m => m.Id, m => m.ParentModuleId);
        var kinds = modules.Where(m => m.Kind != null).GroupBy(m => m.Kind)
            .Where(group => group.Count() == 1)
            .Select(group => group.Single())
            .Where(m => m.CanEdit && HasActiveAncestors(m.ParentModuleId))
            .Select(m => m.Kind!).ToArray();
        return (activeEmployeeId, company, kinds);

        bool HasActiveAncestors(long? parentId)
        {
            var seen = new HashSet<long>();
            while (parentId is long parent)
                if (!seen.Add(parent) || !parents.TryGetValue(parent, out parentId)) return false;
            return true;
        }
    }

    internal async Task<HashSet<long>> Feedback360ReviewerIdsAsync(long company, CancellationToken ct)
    {
        var modules = await db.Modules.AsNoTracking().Where(m => m.IsActive && m.DeletedAt == null)
            .Select(m => new { m.Id, m.ParentModuleId, m.RouteSlug, m.ModuleCode, m.WorkspaceScope, m.SupportsEdit })
            .ToListAsync(ct);
        var target = modules.SingleOrDefault(m => m.RouteSlug == "assigned-360-reviews" &&
            m.ModuleCode == "ASSIGNED_360_REVIEWS" && m.WorkspaceScope == "COMPANY");
        if (target is not { SupportsEdit: true }) return [];

        var parents = modules.ToDictionary(m => m.Id, m => m.ParentModuleId);
        var visited = new HashSet<long>();
        for (var parentId = target.ParentModuleId; parentId is long parent;)
            if (!visited.Add(parent) || !parents.TryGetValue(parent, out parentId)) return [];

        var today = await time.GetTodayAsync(ct);
        var ids = await (from account in db.Users.AsNoTracking()
                         join employee in db.Employees.AsNoTracking() on account.EmployeeId equals employee.Id
                         where account.IsActive && account.DeletedAt == null && account.LockedAt == null &&
                             employee.CompanyId == company && employee.IsActive && employee.DeletedAt == null
                         where (from membership in db.UserRoles
                                join role in db.Roles on membership.RoleId equals role.Id
                                join grant in db.RoleModulePermissions on role.Id equals grant.RoleId
                                where membership.UserId == account.Id && membership.CompanyId == company &&
                                    membership.ValidFrom <= today && (membership.ValidUntil == null || membership.ValidUntil >= today) &&
                                    role.IsActive && role.DeletedAt == null && grant.CompanyId == company &&
                                    grant.ModuleId == target.Id && grant.CanView && grant.CanEdit
                                select membership.UserId).Any()
                         select employee.Id).Distinct().ToListAsync(ct);
        return ids.ToHashSet();
    }

    private async Task<AppraisalActor> DemandForAccountAsync(string slug, long id, long company, CancellationToken ct)
    {
        var account = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id && u.IsActive && u.DeletedAt == null && u.LockedAt == null, ct)
            ?? throw new UnauthorizedAccessException();
        if (!(await companies.GetAllowedAsync(id, ct)).Any(c => c.Id == company)) throw new UnauthorizedAccessException();
        // Read current saved grants on every operation, independent of cached sidebar permissions.
        var today = await time.GetTodayAsync(ct);
        var roles = CompanyRoleIds(id, company, today);
        var module = await db.Modules.AsNoTracking().SingleOrDefaultAsync(m => m.RouteSlug == slug && m.ModuleCode == slug.Replace('-', '_').ToUpper() && m.IsActive && m.DeletedAt == null && m.WorkspaceScope == "COMPANY", ct)
            ?? throw new UnauthorizedAccessException();
        if ((slug is "appraisal-cycles" or "corporate-kpi" or "site-operational-kpi") && module.DataScope != "COMPANY") throw new UnauthorizedAccessException();
        // Disabled ancestors revoke access too.
        var parentId = module.ParentModuleId; var seen = new HashSet<long>();
        while (parentId.HasValue)
        {
            if (!seen.Add(parentId.Value)) throw new UnauthorizedAccessException();
            var parent = await db.Modules.AsNoTracking().SingleOrDefaultAsync(m => m.Id == parentId && m.IsActive && m.DeletedAt == null, ct) ?? throw new UnauthorizedAccessException();
            parentId = parent.ParentModuleId;
        }
        var grants = await db.RoleModulePermissions.AsNoTracking().Where(p => p.ModuleId == module.Id && p.CompanyId == company && p.CanView && roles.Contains(p.RoleId)).ToListAsync(ct);
        if (grants.Count == 0) throw new UnauthorizedAccessException();
        var actions = await (from p in db.RoleModuleActionPermissions
                             join a in db.ModuleActions on p.ModuleActionId equals a.Id
                             where p.CompanyId == company && p.IsAllowed && roles.Contains(p.RoleId) && a.ModuleId == module.Id && a.IsActive && a.DeletedAt == null
                             select a.ActionCode).ToListAsync(ct);
        var access = new ModuleAccess(module.Id, module.ModuleCode, module.ModuleName, slug, "KPI & Appraisal",
            module.SupportsCreate && grants.Any(p => p.CanCreate), module.SupportsEdit && grants.Any(p => p.CanEdit), false,
            module.SupportsApprove && grants.Any(p => p.CanApprove), module.SupportsExport && grants.Any(p => p.CanExport),
            module.IsSensitive && grants.Any(p => p.CanViewSensitive), module.DataScope)
        { AllowedActions = actions.ToHashSet(StringComparer.OrdinalIgnoreCase) };
        return new(id, account.EmployeeId, company, access);
    }
    public static void Operation(AppraisalActor actor, string right, string? action = null)
    {
        var a = actor.Access;
        if (!(right switch { "create" => a.CanCreate, "edit" => a.CanEdit, "approve" => a.CanApprove, "export" => a.CanExport, "view" => true, _ => false })
            || (action != null && !a.AllowedActions.Contains("appraisal." + action))) throw new UnauthorizedAccessException();
    }
    public static void Record(AppraisalActor actor, Appraisal appraisal)
    {
        var slug = actor.Access.RouteSlug;
        if (!IsReview(slug)) throw new UnauthorizedAccessException();
        if (IsOwn(slug)) { if (appraisal.EmployeeId != actor.EmployeeId) throw new UnauthorizedAccessException(); }
        else if (!actor.Access.CanViewSensitive || (IsTeam(slug) ? appraisal.SupervisorId != actor.EmployeeId : actor.Access.DataScope != "COMPANY")) throw new UnauthorizedAccessException();
    }
    public static void Independent(AppraisalActor actor, Appraisal appraisal, bool finalizer = false)
    {
        if(finalizer&&appraisal.AssignedHrEmployeeId.HasValue&&actor.EmployeeId!=appraisal.AssignedHrEmployeeId)throw new AppraisalRuleException(Loc.T("Only the assigned HR finalizer can perform this action."));
        if (actor.EmployeeId == null || actor.EmployeeId == appraisal.EmployeeId || (finalizer && (actor.EmployeeId == appraisal.SupervisorId || actor.UserId == appraisal.ManagerSubmittedBy)))
            throw new AppraisalRuleException(Loc.T("An independent authorized staff member must perform this action."));
    }
}
