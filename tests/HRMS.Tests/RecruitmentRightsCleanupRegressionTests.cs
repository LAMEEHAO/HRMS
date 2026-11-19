using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace HRMS.Tests;

public sealed partial class CompanyScopedAuthorizationTests
{
    [Fact]
    public async Task Recruitment_cleanup_preserves_existing_interview_coordinator_authority()
    {
        var s=await SeedAsync();
        await using var db=fixture.NewScopedContext(s.Company);
        var module=new Module { ModuleCode="RECRUITMENT_INTERVIEWS",ModuleName="Interviews",RouteSlug=RecruitmentModuleSlugs.Interviews,WorkspaceScope="COMPANY",DataScope="COMPANY",ModuleType="PAGE",IsActive=true,SupportsApprove=true,SupportsEdit=true,IsSensitive=true };
        db.Add(module);await db.SaveChangesAsync();
        db.Add(new RoleModulePermission { CompanyId=s.Company,RoleId=s.Role,ModuleId=module.Id,CanView=true,CanEdit=true,CanApprove=true,CanViewSensitive=true });await db.SaveChangesAsync();
        RecruitmentSecurity Security()
        {
            var http=Http(s.User,s.Company);
            return new(db,Navigation(db,http),http,new CurrentCompanyContext(http),new CompanyContextService(db));
        }
        Assert.True(await Security().IsInterviewCoordinatorAsync(default));
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/165_CleanRecruitmentAccessRights.sql")));
        Assert.False(await Security().IsInterviewCoordinatorAsync(default));
        var grants=await db.RoleModulePermissions.AsNoTracking().Where(p=>p.ModuleId==module.Id).Select(p=>new{p.Id,p.CanView,p.CanEdit,p.CanApprove,p.CanViewSensitive}).ToListAsync();
        var sql=await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/169_RestoreRecruitmentApprovalCapabilities.sql"));
        await db.Database.OpenConnectionAsync();
        Assert.Equal(56901,(await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRawAsync(sql))).Number);
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveRecruitmentCapabilityRepair',@value=1;");
        await db.Database.ExecuteSqlRawAsync(sql);await db.Database.ExecuteSqlRawAsync(sql);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/170_VerifyRecruitmentApprovalCapabilities.sql")));
        Assert.True(await Security().IsInterviewCoordinatorAsync(default));
        Assert.Equal(grants,await db.RoleModulePermissions.AsNoTracking().Where(p=>p.ModuleId==module.Id).Select(p=>new{p.Id,p.CanView,p.CanEdit,p.CanApprove,p.CanViewSensitive}).ToListAsync());
        await db.RoleModulePermissions.Where(p=>p.ModuleId==module.Id).ExecuteUpdateAsync(p=>p.SetProperty(x=>x.CanApprove,false));
        Assert.False(await Security().IsInterviewCoordinatorAsync(default));
    }
}
