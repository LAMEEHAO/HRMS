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
        var account = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id && u.IsActive && u.DeletedAt == null && u.LockedAt == null, ct)
            ?? throw new UnauthorizedAccessException();
        if (!(await companies.GetAllowedAsync(id, ct)).Any(c => c.Id == company)) throw new UnauthorizedAccessException();
        // Read current saved grants on every operation, independent of cached sidebar permissions.
        var today = await time.GetTodayAsync(ct);
        var roles = from membership in db.UserRoles
                    join role in db.Roles on membership.RoleId equals role.Id
                    where membership.UserId == id && membership.CompanyId == company && membership.ValidFrom <= today
                       && (membership.ValidUntil == null || membership.ValidUntil >= today) && role.IsActive && role.DeletedAt == null
                    select role.Id;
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
