using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace HRMS.Tests;
public sealed partial class CompanyScopedAuthorizationTests
{
    [Fact]
    public async Task Kpi_audit_requires_company_authorization_and_fresh_sensitive_grants_without_legacy_bypass()
    {
        var s=await KpiSeed();var ids=await KpiAssign(s);var http=Http(s.HrUser,s.Company);await using var db=fixture.NewScopedContext(s.Company,http);
        var nav=Navigation(db,http);var time=new CompanyTimeService(db,new CurrentCompanyContext(http));var reader=new AuditTrailReadService(db,nav,new CompanyContextService(db,time),time);
        const string slug="appraisal-audit-trail";var module=await db.Modules.SingleAsync(m=>m.RouteSlug==slug);
        var grant=new RoleModulePermission{CompanyId=s.Company,RoleId=s.Role,ModuleId=module.Id,CanView=true};db.Add(grant);await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(http.HttpContext!.User,slug,new()));
        grant.CanViewSensitive=true;await db.SaveChangesAsync();
        http.HttpContext = Http(s.HrUser, s.Company).HttpContext;
        var result=await reader.ReadAsync(http.HttpContext!.User,slug,new());Assert.True(result.Sensitive);Assert.NotEmpty(result.Rows);
        await db.RoleModulePermissions.Where(p=>p.Id==grant.Id).ExecuteUpdateAsync(set=>set.SetProperty(p=>p.CanViewSensitive,false));
        http.HttpContext = Http(s.HrUser, s.Company).HttpContext;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reader.ReadAsync(http.HttpContext!.User,slug,new()));
        await using var legacy=fixture.NewContext();var old=new AuditTrailReadService(legacy,Navigation(legacy,http),new CompanyContextService(legacy),new CompanyTimeService(legacy,new CurrentCompanyContext(http)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>old.ReadAsync(http.HttpContext!.User,slug,new()));
    }
}
