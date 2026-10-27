using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class RecruitmentSecurity(HrmsDbContext db, INavigationPermissionService navigation,
    IHttpContextAccessor http, ICurrentCompanyContext company, ICompanyContextService companies)
{
    public sealed record Approver(long Id,string Email);
    public long? CompanyId => company.CompanyId;
    public long Company => company.RequireCompanyId();
    public long Actor => long.TryParse(http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
        ? id : throw new EmployeeRuleException("Sign in before continuing.");
    public async Task<bool> UserAssignedAsync(long id, CancellationToken ct, long? targetCompanyId = null)
    {
        var targetCompany = targetCompanyId ?? company.CompanyId;
        if (!targetCompany.HasValue) return false;
        return (await companies.GetAllowedAsync(id, ct)).Any(c => c.Id == targetCompany.Value);
    }
    public async Task<bool> CanApproveRequestsAsync(long id,CancellationToken ct)
    {
        if(!await UserAssignedAsync(id,ct))return false;
        if(!await db.Users.AnyAsync(u=>u.Id==id&&u.IsActive&&u.DeletedAt==null,ct))return false;
        var employee=await db.Users.Where(u=>u.Id==id&&u.IsActive&&u.DeletedAt==null).Select(u=>u.EmployeeId).SingleOrDefaultAsync(ct);
        var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,id.ToString()),new(CompanyClaims.CompanyId,Company.ToString())};
        if(employee.HasValue)claims.Add(new("employee_id",employee.Value.ToString()));
        var principal=new ClaimsPrincipal(new ClaimsIdentity(claims,"permission-check"));
        return (await navigation.GetModuleAccessAsync(principal,RecruitmentModuleSlugs.Requisitions,ct))?.CanApprove==true
            ||(await navigation.GetModuleAccessAsync(principal,RecruitmentModuleSlugs.Offers,ct))?.CanApprove==true
            ||(await navigation.GetModuleAccessAsync(principal,RecruitmentModuleSlugs.Tools,ct))?.CanApprove==true
            ||(await navigation.GetModuleAccessAsync(principal,RecruitmentModuleSlugs.Canonical,ct))?.CanApprove==true;
    }
    public async Task<Approver?> DefaultSuperAdminApproverAsync(CancellationToken ct,long? excludeUserId=null)
    {
        var today=DateOnly.FromDateTime(DateTime.UtcNow);
        return await db.UserRoles.AsNoTracking()
            .Where(r=>r.Role.RoleCode=="SUPER_ADMIN"&&r.Role.IsActive&&r.Role.DeletedAt==null
                &&r.User.IsActive&&r.User.DeletedAt==null&&r.ValidFrom<=today
                &&(r.ValidUntil==null||r.ValidUntil>=today)&&r.UserId!=excludeUserId)
            .OrderByDescending(r=>r.IsPrimary).ThenBy(r=>r.UserId)
            .Select(r=>new Approver(r.UserId,r.User.Email)).FirstOrDefaultAsync(ct);
    }
    public async Task<bool> IsUserInRoleAsync(long userId, long roleId, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return await db.UserRoles.AsNoTracking().AnyAsync(r =>
            r.UserId == userId && r.RoleId == roleId && r.Role.IsActive && r.Role.DeletedAt == null
            && r.User.IsActive && r.User.DeletedAt == null
            && r.ValidFrom <= today && (r.ValidUntil == null || r.ValidUntil >= today), ct);
    }
    public async Task<bool> CanUserReviewStep1Async(long userId, long? step1RoleId, CancellationToken ct)
    {
        if (!await UserAssignedAsync(userId, ct)) return false;
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.DeletedAt == null, ct)) return false;
        if (step1RoleId.HasValue)
        {
            return await IsUserInRoleAsync(userId, step1RoleId.Value, ct);
        }
        return await EligibleHrReviewerAsync(userId, ct);
    }
    public async Task<bool> CanUserApproveStep2Async(long userId, long? step2RoleId, CancellationToken ct)
    {
        if (!await UserAssignedAsync(userId, ct)) return false;
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.DeletedAt == null, ct)) return false;
        if (step2RoleId.HasValue)
        {
            return await IsUserInRoleAsync(userId, step2RoleId.Value, ct);
        }
        var isSuperAdmin = await db.UserRoles.AnyAsync(r => r.UserId == userId && r.Role.RoleCode == "SUPER_ADMIN"
            && r.Role.IsActive && r.Role.DeletedAt == null && r.User.IsActive && r.User.DeletedAt == null, ct);
        return isSuperAdmin && await CanApproveRequestsAsync(userId, ct);
    }
    public async Task EnsureFinalApproverCompanyAccessAsync(long userId,CancellationToken ct)
    {
        if(await UserAssignedAsync(userId,ct))return;
        var today=DateOnly.FromDateTime(DateTime.UtcNow);
        var grant=await db.UserCompanyAccesses.SingleOrDefaultAsync(a=>a.UserId==userId&&a.CompanyId==Company,ct);
        if(grant==null)db.UserCompanyAccesses.Add(new UserCompanyAccess{UserId=userId,CompanyId=Company,IsDefault=false,ValidFrom=today});
        else {grant.ValidFrom=today;grant.ValidUntil=null;}
        await db.SaveChangesAsync(ct);
    }
    public async Task<ModuleAccess> AccessAsync(string module, CancellationToken ct)
    {
        var user = http.HttpContext?.User ?? throw new EmployeeRuleException("Sign in before continuing.");
        var access = await navigation.GetRecruitmentAccessAsync(user, module, ct);
        if (access == null)
            throw new EmployeeRuleException("You do not have access to this recruitment page.");

        if ((RecruitmentModuleSlugs.IsStageSlug(module) || module is RecruitmentModuleSlugs.Canonical or RecruitmentModuleSlugs.Tools)
            && (access.DataScope is "SELF" or "TEAM" or "ASSIGNED"))
            throw new EmployeeRuleException("This page requires company recruitment access.");
        return access;
    }
    // Page visibility plus an active assignment is sufficient for a personal scorecard.
    // Broad recruitment write or sensitive privileges are deliberately not required.
    public async Task<ModuleAccess> InterviewAccessAsync(CancellationToken ct)
    {
        var user = http.HttpContext?.User ?? throw new EmployeeRuleException("Sign in before continuing.");
        var moduleAccess = await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.Interviews, ct)
            ?? await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.Canonical, ct);
        if (moduleAccess != null) return moduleAccess;

        var myAccess = await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.MyInterviews, ct);
        if (myAccess != null) return myAccess;

        var employee = await EmployeeIdAsync(ct);
        if (employee.HasValue)
        {
            return new ModuleAccess(0, "MY_INTERVIEWS", "My Interviews", "my-interviews", "Recruitment",
                CanCreate: false, CanEdit: false, CanDelete: false, CanApprove: false, CanExport: false, CanViewSensitive: false,
                DataScope: "ASSIGNED", IsSystemAccount: false);
        }
        throw new EmployeeRuleException("You do not have access to interviews.");
    }
    public async Task<bool> IsInterviewCoordinatorAsync(CancellationToken ct)
    {
        var user = http.HttpContext?.User ?? throw new EmployeeRuleException("Sign in before continuing.");
        var access = await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.Interviews, ct)
            ?? await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.Canonical, ct);
        if (access == null) return false;
        return access.CanApprove && access.CanViewSensitive && access.DataScope is "COMPANY" or "ORGANIZATION";
    }
    public async Task RequireInterviewCoordinatorAsync(CancellationToken ct)
    {
        if (!await IsInterviewCoordinatorAsync(ct)) throw new EmployeeRuleException("Recruitment approval and sensitive access in this company are required.");
    }
    public async Task RequireAsync(string action, CancellationToken ct, string module = RecruitmentModuleSlugs.Canonical)
    {
        var a = await AccessAsync(module, ct);
        if (!(action switch { "view" => true, "create" => a.CanCreate, "edit" => a.CanEdit, "approve" => a.CanApprove,
            "delete" => a.CanDelete, "export" => a.CanExport, "sensitive" => a.CanViewSensitive, _ => false }))
            throw new EmployeeRuleException("You do not have permission for this action.");
    }
    public async Task RequireConversionAsync(CancellationToken ct)
    {
        if(!await RecruitmentConversionReadiness.CanConvertAsync(navigation,http.HttpContext?.User??new(),ct))
            throw new EmployeeRuleException("Employee conversion requires company offer Create, Edit and View sensitive rights plus Employee List Create and View sensitive rights.");
    }
    public Task<long?> EmployeeIdAsync(CancellationToken ct) =>
        (from u in db.Users join e in db.Employees on u.EmployeeId equals e.Id
         where u.Id == Actor && u.IsActive && u.DeletedAt == null && e.CompanyId == Company && e.IsActive && e.DeletedAt == null
         select (long?)e.Id).SingleOrDefaultAsync(ct);
    public async Task<bool> CanEditVacancySalaryAsync(CancellationToken ct, string module = RecruitmentModuleSlugs.Vacancies)
    {
        var access = await navigation.GetRecruitmentAccessAsync(http.HttpContext!.User, module, ct);
        return access?.CanEdit == true && await CanViewVacancySalaryAsync(ct, module);
    }
    public async Task<bool> EligibleHrReviewerAsync(long id, CancellationToken ct)
    {
        if (!await UserAssignedAsync(id, ct)) return false;
        var employee = await (from u in db.Users join e in db.Employees on u.EmployeeId equals e.Id
            where u.Id == id && u.IsActive && u.DeletedAt == null && e.CompanyId == Company && e.IsActive && e.DeletedAt == null
            select (long?)e.Id).SingleOrDefaultAsync(ct);
        if (!employee.HasValue) return false;
        var zone = await db.Companies.Where(c => c.Id == Company).Select(c => c.Timezone).SingleAsync(ct);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, CompanyTimeService.Resolve(zone)).DateTime);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, id.ToString()),
            new(CompanyClaims.CompanyId, Company.ToString()), new("employee_id", employee.Value.ToString())], "permission-check"));
        var access = await navigation.GetModuleAccessAsync(principal, RecruitmentModuleSlugs.Requisitions, ct)
            ?? await navigation.GetModuleAccessAsync(principal, RecruitmentModuleSlugs.Canonical, ct);
        if (access != null && access.CanDo("requisitions.hr_review") && access.DataScope is "COMPANY" or "ORGANIZATION")
            return true;
        if (!await db.UserRoles.AnyAsync(r => r.UserId == id && r.Role.RoleCode == "HR_MANAGER" && r.Role.IsActive && r.Role.DeletedAt == null
            && r.ValidFrom <= today && (r.ValidUntil == null || r.ValidUntil >= today), ct)) return false;
        return access is { CanApprove: true, CanEdit: true, CanViewSensitive: true } && access.DataScope is "COMPANY" or "ORGANIZATION";
    }
    public async Task<bool> CanViewVacancySalaryAsync(CancellationToken ct, string module = RecruitmentModuleSlugs.Vacancies)
    {
        var access = await navigation.GetRecruitmentAccessAsync(http.HttpContext!.User, module, ct);
        if (access?.CanViewSensitive != true || access.DataScope is "SELF" or "TEAM" or "ASSIGNED" || !await UserAssignedAsync(Actor, ct)) return false;
        var zone = await db.Companies.Where(c => c.Id == Company).Select(c => c.Timezone).SingleAsync(ct);
        TimeZoneInfo timeZone;
        try { timeZone = TimeZoneInfo.FindSystemTimeZoneById(zone ?? "UTC"); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException) { timeZone = TimeZoneInfo.Utc; }
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, timeZone).DateTime);
        // HR_MANAGER is the existing HR access group, not a dashboard/department/display-name check.
        return await db.UserRoles.AnyAsync(r => r.UserId == Actor && r.Role.RoleCode == "HR_MANAGER"
            && r.User.IsActive && r.User.DeletedAt == null && r.Role.IsActive && r.Role.DeletedAt == null
            && r.ValidFrom <= today && (r.ValidUntil == null || r.ValidUntil >= today), ct);
    }
    public async Task<HashSet<long>> DepartmentsAsync(CancellationToken ct, string module = RecruitmentModuleSlugs.Vacancies)
    {
        var full = await navigation.GetRecruitmentAccessAsync(http.HttpContext!.User, module, ct);
        var recruitment = (RecruitmentModuleSlugs.IsStageSlug(module) || module is RecruitmentModuleSlugs.Canonical or RecruitmentModuleSlugs.Tools)
            ? full
            : await navigation.GetModuleAccessAsync(http.HttpContext!.User, RecruitmentModuleSlugs.Vacancies, ct)
                ?? await navigation.GetModuleAccessAsync(http.HttpContext!.User, RecruitmentModuleSlugs.Canonical, ct);
        var rows = await db.Departments.Where(d => d.CompanyId == Company && d.IsActive && d.DeletedAt == null)
            .Select(d => new { d.Id, d.ParentDepartmentId }).ToListAsync(ct);
        if (full?.DataScope is "COMPANY" or "ORGANIZATION" || recruitment?.DataScope is "COMPANY" or "ORGANIZATION") return rows.Select(d => d.Id).ToHashSet();
        var employee = await EmployeeIdAsync(ct);
        var own = await db.Employees.Where(e => e.Id == employee && e.CompanyId == Company).Select(e => (long?)e.DepartmentId).SingleOrDefaultAsync(ct);
        var result = new HashSet<long>();
        if (own.HasValue) result.Add(own.Value);
        bool changed;
        do { changed = false; foreach (var d in rows) if (d.ParentDepartmentId.HasValue && result.Contains(d.ParentDepartmentId.Value)) changed |= result.Add(d.Id); } while (changed);
        return result;
    }
}
