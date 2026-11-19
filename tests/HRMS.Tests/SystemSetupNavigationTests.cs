using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace HRMS.Tests;
public sealed partial class CompanyScopedAuthorizationTests
{
    [Fact] public async Task Setup_navigation_reuses_page_ids_routes_scopes_and_grants()
    {
        await DeployAsync();await using var db=fixture.NewScopedContext();
        var root=new Module{ModuleCode="SYSTEM",ModuleName="System Setup",ModuleType="GROUP",WorkspaceScope="SYSTEM",IsActive=true};db.Add(root);await db.SaveChangesAsync();
        var it=await db.Modules.SingleAsync(x=>x.ModuleCode=="IT_SETUP");it.ParentModuleId=root.Id;await db.SaveChangesAsync();
        var pages=await db.Modules.Where(x=>x.ModuleType=="PAGE").OrderBy(x=>x.Id).Select(x=>new{x.Id,x.ModuleCode,x.RouteSlug,x.WorkspaceScope,x.IsActive}).ToListAsync();
        var grants=await db.RoleModulePermissions.OrderBy(x=>x.Id).Select(x=>new{x.Id,x.ModuleId,x.RoleId,x.CompanyId,x.CanView,x.CanEdit}).ToListAsync();
        var sql=await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/171_SystemSetupNavigation.sql"));
        await db.Database.OpenConnectionAsync();Assert.Equal(56911,(await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRawAsync(sql))).Number);
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveSystemSetupNavigation',@value=1;");
        await db.Database.ExecuteSqlRawAsync(sql);await db.Database.ExecuteSqlRawAsync(sql);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/172_VerifySystemSetupNavigation.sql")));
        Assert.Equal(pages,await db.Modules.Where(x=>x.ModuleType=="PAGE").OrderBy(x=>x.Id).Select(x=>new{x.Id,x.ModuleCode,x.RouteSlug,x.WorkspaceScope,x.IsActive}).ToListAsync());
        Assert.Equal(grants,await db.RoleModulePermissions.OrderBy(x=>x.Id).Select(x=>new{x.Id,x.ModuleId,x.RoleId,x.CompanyId,x.CanView,x.CanEdit}).ToListAsync());
        Assert.Equal("Modules",await db.Modules.Where(x=>x.ModuleCode=="MODULE_SETUP").Select(x=>x.ModuleName).SingleAsync());
        Assert.Equal("Company",SystemSetupMenuHints.Scope("company-access-setup"));
        Assert.Equal("Company",SystemSetupMenuHints.Scope("recruitment-user-groups-setup"));
        Assert.Equal("Company",SystemSetupMenuHints.Scope("recruitment-email-delivery"));

        var recSetup=new Module{ModuleCode="RECRUITMENT_SETUP",ModuleName="Recruitment Setup",ModuleType="GROUP",WorkspaceScope="COMPANY",IsActive=true};db.Add(recSetup);await db.SaveChangesAsync();
        var userGroupsMod=new Module{ModuleCode="RECRUITMENT_USER_GROUPS_SETUP",ModuleName="Onboarding User Groups Setup",ModuleType="PAGE",RouteSlug="recruitment-user-groups-setup",ParentModuleId=recSetup.Id,WorkspaceScope="COMPANY",DataScope="COMPANY",SupportsEdit=true,IsActive=true};
        var emailDelMod=new Module{ModuleCode="RECRUITMENT_EMAIL_DELIVERY",ModuleName="Email Delivery Status",ModuleType="PAGE",RouteSlug="recruitment-email-delivery",ParentModuleId=recSetup.Id,WorkspaceScope="COMPANY",DataScope="COMPANY",SupportsEdit=true,IsActive=true};
        db.AddRange(userGroupsMod,emailDelMod);await db.SaveChangesAsync();

        var sql190=await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/190_RelocateOnboardingUserGroupsAndEmailDeliveryToSystemSetup.sql"));
        await db.Database.ExecuteSqlRawAsync(sql190);
        await db.Database.ExecuteSqlRawAsync(sql190);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/191_VerifyRelocateOnboardingUserGroupsAndEmailDeliveryToSystemSetup.sql")));
        db.ChangeTracker.Clear();

        var companyAdminId=await db.Modules.Where(x=>x.ModuleCode=="SYSTEM_COMPANY_ADMIN").Select(x=>x.Id).SingleAsync();
        var sysConfigId=await db.Modules.Where(x=>x.ModuleCode=="SYSTEM_CONFIGURATION").Select(x=>x.Id).SingleAsync();
        var relocatedUserGroups=await db.Modules.AsNoTracking().SingleAsync(x=>x.Id==userGroupsMod.Id);
        var relocatedEmailDel=await db.Modules.AsNoTracking().SingleAsync(x=>x.Id==emailDelMod.Id);
        Assert.Equal(companyAdminId,relocatedUserGroups.ParentModuleId);
        Assert.Equal("Assignable User Groups",relocatedUserGroups.ModuleName);
        Assert.Equal(40,relocatedUserGroups.SortOrder);
        Assert.Equal("recruitment-user-groups-setup",relocatedUserGroups.RouteSlug);
        Assert.Equal(sysConfigId,relocatedEmailDel.ParentModuleId);
        Assert.Equal(50,relocatedEmailDel.SortOrder);
        Assert.Equal("recruitment-email-delivery",relocatedEmailDel.RouteSlug);
    }
}
