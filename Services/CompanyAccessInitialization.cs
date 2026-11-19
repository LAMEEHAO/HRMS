using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class CompanyAccessInitialization(HrmsDbContext db, INavigationPermissionService navigation,
    IHttpContextAccessor http, ICompanyContextService companyAccess, ICompanyTimeService time, IHrmsAuditWriter audit, INavigationCacheSignal cache)
{
    public async Task<List<Company>> CopySourcesAsync(CancellationToken ct)
    {
        if (!db.CompanyAuthorizationEnabled || !long.TryParse(http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor)) return [];
        var ids = await companyAccess.GetAuthorizedCompanyIdsAsync(actor, cancellationToken: ct);
        var companies = await db.Companies.AsNoTracking().Where(c => ids.Contains(c.Id) && c.IsActive && c.DeletedAt == null).OrderBy(c => c.CompanyName).ToListAsync(ct);
        var result = new List<Company>();
        foreach (var company in companies) if (await CanCopyAsync(company.Id, ct)) result.Add(company);
        return result;
    }

    private async Task<bool> CanCopyAsync(long companyId, CancellationToken ct)
    {
        if (http.HttpContext?.User is not { } actor) return false;
        var claims = actor.Claims.Where(c => c.Type != CompanyClaims.CompanyId).Append(new Claim(CompanyClaims.CompanyId, companyId.ToString()));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "scope-check"));
        var previous = db.AuthorizationCompanyId;
        var previousDate = db.AuthorizationDate;
        try
        {
            db.AuthorizationCompanyId = companyId;
            var access = await navigation.GetModuleAccessAsync(principal, "access-right-setup", ct);
            return access?.ModuleCode == "COMPANY_ACCESS_RIGHT_SETUP" && access.CanEdit;
        }
        finally { db.AuthorizationCompanyId = previous; db.AuthorizationDate = previousDate; }
    }

    public Task<bool> SaveAsync(Company company, long userId, string choice, long? sourceId,
        Func<CancellationToken, Task> persistCompany, CancellationToken ct) =>
        ScopedAdministrationSafety.ChangeAsync(db, token => SaveCoreAsync(company, userId, choice, sourceId, persistCompany, token), r => r, ct);

    private async Task<bool> SaveCoreAsync(Company company, long userId, string choice, long? sourceId,
        Func<CancellationToken, Task> persistCompany, CancellationToken ct)
    {
        if (!db.CompanyAuthorizationEnabled || choice is not ("empty" or "copy")) throw new EmployeeRuleException("Choose how the new company's access should be initialized.");
        if (http.HttpContext?.User is not { } actor || actor.FindFirstValue(ClaimTypes.NameIdentifier) != userId.ToString()
            || (await navigation.GetModuleAccessAsync(actor, "company", ct))?.CanCreate != true)
            throw new EmployeeRuleException("Creating this company is not authorized.");
        if (choice == "copy")
        {
            var authorized = await companyAccess.GetAuthorizedCompanyIdsAsync(userId, cancellationToken: ct);
            if (!sourceId.HasValue || !authorized.Contains(sourceId.Value) || !await CanCopyAsync(sourceId.Value, ct))
                throw new EmployeeRuleException("Select a source company whose access configuration you are authorized to manage.");
        }
        await persistCompany(ct);
        var today = await time.GetTodayForCompanyAsync(company.Id, ct);
        var bootstrap = new Role { RoleCode = "COMPANY_SETUP_" + company.Id, RoleName = company.CompanyCode + " company setup administrator",
            Description = "Company-specific setup only. No platform, employee, recruitment or payroll privileges.", IsActive = true, CreatedAt = DateTimeOffset.UtcNow, CreatedBy = userId };
        db.Roles.Add(bootstrap); await db.SaveChangesAsync(ct);
        var setupCodes = new[] { "COMPANY_ACCESS_RIGHT_SETUP", "COMPANY_USER_ACCESS_GROUP_SETUP", "COMPANY_COMPANY_ACCESS_SETUP", "SYSTEM_PARAMETER_COMPANY" };
        var setupModules = await db.Modules.Where(m => setupCodes.Contains(m.ModuleCode) && m.WorkspaceScope == "COMPANY" && m.IsActive && m.DeletedAt == null).ToListAsync(ct);
        if (setupModules.Count != setupCodes.Length) throw new EmployeeRuleException("Company setup modules are incomplete; the new company was not committed.");
        var optionalSetupModules = await db.Modules.Where(m => m.ModuleCode == "RECRUITMENT_USER_GROUPS_SETUP" && m.WorkspaceScope == "COMPANY" && m.IsActive && m.DeletedAt == null).ToListAsync(ct);
        foreach (var module in setupModules.Concat(optionalSetupModules)) db.RoleModulePermissions.Add(new RoleModulePermission { RoleId = bootstrap.Id, CompanyId = company.Id,
            ModuleId = module.Id, CanView = true, CanEdit = module.SupportsEdit, CanCreate = module.SupportsCreate, CanDelete = module.SupportsDelete });
        var sourceDate = await time.GetTodayForCompanyAsync(sourceId, ct);
        var sourceMemberships = choice == "copy"
            ? await db.UserRoles.IgnoreQueryFilters().AsNoTracking().Where(r => r.UserId == userId && r.CompanyId == sourceId
                && r.Role.IsActive && r.Role.DeletedAt == null && r.ValidFrom <= sourceDate
                && (r.ValidUntil == null || (r.ValidUntil >= sourceDate && r.ValidUntil >= today))).ToListAsync(ct) : [];
        if (choice == "copy")
        {
            var companyModules = db.Modules.Where(m => m.WorkspaceScope == "COMPANY" && m.DeletedAt == null).Select(m => m.Id);
            var sourceRights = await db.RoleModulePermissions.AsNoTracking().Where(p => p.CompanyId == sourceId && companyModules.Contains(p.ModuleId)).ToListAsync(ct);
            foreach (var p in sourceRights) db.RoleModulePermissions.Add(new RoleModulePermission { RoleId = p.RoleId, ModuleId = p.ModuleId, CompanyId = company.Id,
                CanView = p.CanView, CanCreate = p.CanCreate, CanEdit = p.CanEdit, CanDelete = p.CanDelete, CanApprove = p.CanApprove, CanExport = p.CanExport, CanViewSensitive = p.CanViewSensitive });
            var actions = await (from p in db.RoleModuleActionPermissions.AsNoTracking() join a in db.ModuleActions on p.ModuleActionId equals a.Id
                where p.CompanyId == sourceId && companyModules.Contains(a.ModuleId) select p).ToListAsync(ct);
            foreach (var p in actions) db.RoleModuleActionPermissions.Add(new RoleModuleActionPermission { RoleId = p.RoleId, ModuleActionId = p.ModuleActionId,
                CompanyId = company.Id, IsAllowed = p.IsAllowed, CreatedAt = DateTimeOffset.UtcNow, CreatedBy = userId });
            var restrictedRoles = await db.RecruitmentRestrictedRoles.AsNoTracking().Where(r => r.CompanyId == sourceId).ToListAsync(ct);
            foreach (var rr in restrictedRoles)
                db.RecruitmentRestrictedRoles.Add(new RecruitmentRestrictedRole { CompanyId = company.Id, RoleId = rr.RoleId, CreatedAt = DateTimeOffset.UtcNow, CreatedBy = userId });
        }
        var previous = db.AuthorizationCompanyId;
        try
        {
            db.AuthorizationCompanyId = company.Id;
            db.UserRoles.Add(new UserRole { UserId = userId, RoleId = bootstrap.Id, CompanyId = company.Id, IsPrimary = sourceMemberships.Count == 0, ValidFrom = today });
            foreach (var r in sourceMemberships) db.UserRoles.Add(new UserRole { UserId = userId, RoleId = r.RoleId, CompanyId = company.Id,
                IsPrimary = r.IsPrimary, ValidFrom = r.ValidFrom > today ? r.ValidFrom : today, ValidUntil = r.ValidUntil });
            audit.Record("Company", AuditAction.Update, company.Id, "Initialized new company access.",
                new { choice, sourceCompanyId = choice == "copy" ? sourceId : null, creatorUserId = userId, bootstrapRoleId = bootstrap.Id,
                    copiedOtherUsers = false, copiedPlatformGrants = false, parameterMode = "Inherit global defaults" });
            await db.SaveChangesAsync(ct); cache.Invalidate();
        }
        finally { db.AuthorizationCompanyId = previous; }
        return true;
    }
}
