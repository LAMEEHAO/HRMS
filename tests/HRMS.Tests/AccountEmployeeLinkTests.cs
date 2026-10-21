using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Options;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Razor.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class AccountEmployeeLinkTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private sealed class FixedContext : IHttpContextAccessor { public HttpContext? HttpContext { get; set; } }
    [Fact]
    public void RemovedFeatureHasNoMappedEntitiesCompiledPagesOrServiceTypes()
    {
        using var db=fixture.NewContext();
        Assert.DoesNotContain(db.Model.GetEntityTypes(),e=>e.GetTableName()?.StartsWith("emergency_",StringComparison.OrdinalIgnoreCase)==true);
        var assembly=typeof(HrmsDbContext).Assembly;
        Assert.DoesNotContain(assembly.GetTypes(),t=>t.Name.StartsWith("EmergencyAccess",StringComparison.Ordinal)||t.Name=="EmergencyLoginRevocationChecker");
        Assert.DoesNotContain(new RazorCompiledItemLoader().LoadItems(assembly),p=>p.Identifier.Contains("/EmergencyAccess",StringComparison.OrdinalIgnoreCase)||p.Identifier.Contains("/EmergencyTasks",StringComparison.OrdinalIgnoreCase));
    }
    [Theory]
    [InlineData("SYSTEM_DEVELOPER",false)]
    [InlineData("SYSTEM_DEVELOPER",true)]
    [InlineData("SUPER_ADMIN",false)]
    [InlineData("SUPER_ADMIN",true)]
    public async Task NormalAdminLoginCompanyAndRoleRightsDoNotRequireRecoveryFeature(string roleCode,bool linked)
    {
        await using var db=fixture.NewContext();var now=DateTimeOffset.UtcNow;
        var company=new Company{CompanyCode=Guid.NewGuid().ToString("N"),CompanyName="Fictional link test",CreatedAt=now};
        var employee=new Employee{FullName="Fictional administrator",IsActive=true,CreatedAt=now};
        var role=await db.Roles.SingleOrDefaultAsync(r=>r.RoleCode==roleCode);
        if(role==null){role=new Role{RoleCode=roleCode,RoleName=roleCode,IsActive=true,CreatedAt=now};db.Add(role);}
        db.Add(company);await db.SaveChangesAsync();employee.CompanyId=company.Id;db.Add(employee);await db.SaveChangesAsync();
        const string password="Link-Test-Password!123";
        var id=await fixture.AddUserAsync(Guid.NewGuid()+"@example.invalid",password);
        var user=await db.Users.SingleAsync(u=>u.Id==id);user.MustChangePassword=false;user.EmployeeId=linked?employee.Id:null;
        db.Add(new UserRole{UserId=id,RoleId=role.Id,IsPrimary=true,ValidFrom=DateOnly.FromDateTime(now.UtcDateTime)});
        db.Add(new UserCompanyAccess{UserId=id,CompanyId=company.Id,IsDefault=true});await db.SaveChangesAsync();
        var memberships=await db.UserRoles.AsNoTracking().Where(r=>r.UserId==id).Select(r=>new{r.Id,r.RoleId,r.IsPrimary,r.ValidFrom,r.ValidUntil}).ToListAsync();
        var hash=user.PasswordHash;
        var login=await new AuthenticationService(db,SqlServerFixture.Hasher,Options.Create(new HrmsLogin.Options.AuthenticationOptions())).AuthenticateAsync(user.Email,password,"127.0.0.1",default);
        Assert.True(login.Succeeded);Assert.Equal(roleCode,login.RoleCode);Assert.Equal(linked?employee.Id:(long?)null,login.User!.EmployeeId);
        var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,id.ToString()),new Claim(ClaimTypes.Role,roleCode),new Claim(CompanyClaims.CompanyId,company.Id.ToString())},"Test"));
        using var cache=new MemoryCache(new MemoryCacheOptions());
        var navigation=new NavigationPermissionService(db,new RoleDashboardCatalog(),cache,new NavigationCacheSignal(),Options.Create(new NavigationOptions()),NullLogger<NavigationPermissionService>.Instance,new FixedContext{HttpContext=new DefaultHttpContext{User=principal}});
        Assert.True(await navigation.IsSystemAccountAsync(principal));
        Assert.Contains(await new CompanyContextService(db).GetAllowedAsync(id),c=>c.Id==company.Id);
        Assert.Equal(hash,user.PasswordHash);Assert.Equal(memberships,await db.UserRoles.AsNoTracking().Where(r=>r.UserId==id).Select(r=>new{r.Id,r.RoleId,r.IsPrimary,r.ValidFrom,r.ValidUntil}).ToListAsync());
    }
    [Fact]
    public async Task ReviewedTestLinkPreservesIdentityPasswordMembershipAndSalaryBasedPayrollSelection()
    {
        await using var db=fixture.NewContext();var now=DateTimeOffset.UtcNow;
        var employee=new Employee{CompanyId=1,FullName="Fictional verified person",IsActive=true,CreatedAt=now};db.Add(employee);await db.SaveChangesAsync();
        var salary=new EmployeeSalaryHistory{EmployeeId=employee.Id,BasicSalary=1234,EffectiveFrom=DateOnly.FromDateTime(now.UtcDateTime.Date.AddMonths(-1)),CreatedAt=now};db.Add(salary);await db.SaveChangesAsync();
        const string password="Test-Existing-Password!123";var userId=await fixture.AddUserAsync(Guid.NewGuid()+"@example.invalid",password);
        var user=await db.Users.SingleAsync(u=>u.Id==userId);var hash=user.PasswordHash;var email=user.Email;
        var role=await db.Roles.SingleOrDefaultAsync(r=>r.RoleCode=="SYSTEM_DEVELOPER");
        if(role==null){role=new Role{RoleCode="SYSTEM_DEVELOPER",RoleName="Test existing administrator",IsActive=true};db.Add(role);await db.SaveChangesAsync();}
        var grant=new UserRole{UserId=userId,RoleId=role.Id,ValidFrom=DateOnly.FromDateTime(now.UtcDateTime)};db.Add(grant);await db.SaveChangesAsync();
        var originalSalary=salary.BasicSalary;
        var periodStart=new DateOnly(now.Year,now.Month,1);var periodEnd=periodStart.AddMonths(1).AddDays(-1);
        async Task<long[]> Selection()=>await db.Employees.Where(e=>db.Set<EmployeeSalaryHistory>().Any(s=>s.EmployeeId==e.Id&&s.BasicSalary>0&&s.EffectiveFrom<=periodEnd&&(s.EffectiveTo==null||s.EffectiveTo>=periodStart))).Select(e=>e.Id).OrderBy(id=>id).ToArrayAsync();
        var selectedBefore=await Selection();Assert.Contains(employee.Id,selectedBefore);
        // Only fictional fixture data: production mappings remain pending human approval.
        user.EmployeeId=employee.Id;db.AuditLogs.Add(new AuditLog{UserId=userId,EntityType="AccountEmployeeLink",EntityId=userId,ActionDescription="Verified fixture link",MetadataJson="{\"before\":null,\"after\":"+employee.Id+"}",CreatedAt=now});await db.SaveChangesAsync();
        db.ChangeTracker.Clear();var after=await db.Users.SingleAsync(u=>u.Id==userId);
        Assert.Equal(employee.Id,after.EmployeeId);Assert.Equal(email,after.Email);Assert.Equal(hash,after.PasswordHash);
        Assert.Equal(role.Id,(await db.UserRoles.SingleAsync(r=>r.Id==grant.Id)).RoleId);
        Assert.Equal(selectedBefore,await Selection());Assert.Equal(originalSalary,(await db.Set<EmployeeSalaryHistory>().SingleAsync(s=>s.Id==salary.Id)).BasicSalary);
        Assert.Single(await db.Set<EmployeeSalaryHistory>().Where(s=>s.EmployeeId==employee.Id).ToListAsync());
    }
    [Fact]
    public async Task AdministratorWithoutSalaryIsNotMadePayrollEligibleAndAuditsRemainAppendOnly()
    {
        await using var db=fixture.NewContext();var employee=new Employee{CompanyId=1,FullName="Fictional no salary",IsActive=true,CreatedAt=DateTimeOffset.UtcNow};db.Add(employee);await db.SaveChangesAsync();
        Assert.False(await db.Set<EmployeeSalaryHistory>().AnyAsync(s=>s.EmployeeId==employee.Id&&s.BasicSalary>0));
        var log=new AuditLog{EntityType="LinkReview",ActionDescription="Preserved",CreatedAt=DateTimeOffset.UtcNow};db.Add(log);await db.SaveChangesAsync();
        log.ActionDescription="tampered";await Assert.ThrowsAsync<InvalidOperationException>(()=>db.SaveChangesAsync());db.Entry(log).State=EntityState.Unchanged;db.Remove(log);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>db.SaveChangesAsync());
    }
}
