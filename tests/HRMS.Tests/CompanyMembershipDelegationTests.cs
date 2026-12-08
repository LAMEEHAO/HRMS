using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace HRMS.Tests;
public sealed partial class CompanyScopedAuthorizationTests
{
    [Fact]
    public async Task Membership_delegation_requires_both_company_management_rights_and_keeps_login_creation_ceiling()
    {
        var s=await SeedAsync();var http=Http(s.User,s.Company);await using var db=fixture.NewScopedContext(s.Company,http);
        var hr=new Role { RoleCode="HR_TEST_"+Guid.NewGuid().ToString("N"),RoleName="Synthetic HR manager",IsActive=true };
        var sensitive=new Module { ModuleCode="PRIVATE_HR_"+Guid.NewGuid().ToString("N"),ModuleName="Confidential HR",RouteSlug="private-hr-"+Guid.NewGuid().ToString("N"),ModuleType="PAGE",WorkspaceScope="COMPANY",DataScope="COMPANY",IsActive=true,IsSensitive=true,SupportsCreate=true };
        db.AddRange(hr,sensitive);await db.SaveChangesAsync();db.Add(new RoleModulePermission { RoleId=hr.Id,ModuleId=sensitive.Id,CompanyId=s.Company,CanView=true,CanCreate=true,CanViewSensitive=true });await db.SaveChangesAsync();
        UserGroupGrantService Policy()=>new(db,Navigation(db,http),http);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>Policy().RequireMembershipGrantableAsync(hr.Id,default));
        var rights=await db.Modules.SingleAsync(m=>m.ModuleCode=="COMPANY_ACCESS_RIGHT_SETUP");var membership=await db.Modules.SingleAsync(m=>m.ModuleCode=="COMPANY_USER_ACCESS_GROUP_SETUP");
        db.Add(new RoleModulePermission { RoleId=s.Role,ModuleId=rights.Id,CompanyId=s.Company,CanView=true,CanEdit=true });await db.SaveChangesAsync();
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>Policy().RequireMembershipGrantableAsync(hr.Id,default));
        db.Add(new RoleModulePermission { RoleId=s.Role,ModuleId=membership.Id,CompanyId=s.Company,CanView=true,CanEdit=true });await db.SaveChangesAsync();
        http.HttpContext!.Items.Clear();
        Assert.Equal(hr.Id,(await Policy().RequireMembershipGrantableAsync(hr.Id,default)).Id);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>Policy().RequireGrantableAsync(hr.Id,default));
        var nav=Navigation(db,http);var scope=new CurrentCompanyContext(http);var time=new CompanyTimeService(db,scope);
        var service=new UserAccessGroupService(db,new HrmsAuditWriter(db,http),scope,new SystemAccountGuard(db,nav,http),time,grantPolicy:Policy());
        var saved=await service.SetUserGroupsAsync(s.User,[s.Role,hr.Id],s.Role,s.User,true);Assert.True(saved.Succeeded,saved.Message);
        Assert.True(await db.UserRoles.AnyAsync(r=>r.UserId==s.User&&r.RoleId==hr.Id&&r.CompanyId==s.Company));
        Assert.False(await db.UserRoles.IgnoreQueryFilters().AnyAsync(r=>r.UserId==s.User&&r.RoleId==hr.Id&&r.CompanyId==s.OtherCompany));
        Assert.True(await db.AuditLogs.AnyAsync(a=>a.EntityType=="UserAccessGroup"&&a.EntityId==s.User&&a.CompanyId==s.Company));
    }
}
