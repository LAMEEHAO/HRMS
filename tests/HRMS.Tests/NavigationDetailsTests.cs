using HrmsLogin.Models;
using HrmsLogin.Pages;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Xunit;
namespace HRMS.Tests;
public sealed partial class CompanyScopedAuthorizationTests
{
    [Fact] public async Task Menu_details_follow_current_company_saved_metadata_grants_and_revocation()
    {
        var s=await SeedAsync();await using var db=fixture.NewScopedContext(s.Company);
        var module=await db.Modules.SingleAsync(m=>m.Id==s.Module);module.Description="Edit the selected company's configuration.";
        var action=new ModuleAction{ModuleId=module.Id,ActionCode="fixture.inspect",Label="Inspect settings",IsActive=true};db.Add(action);await db.SaveChangesAsync();
        db.Add(new RoleModuleActionPermission{RoleId=s.Role,CompanyId=s.Company,ModuleActionId=action.Id,IsAllowed=true});await db.SaveChangesAsync();
        async Task<IActionResult> Get(long company)
        {
            db.AuthorizationCompanyId = company;
            var http = Http(s.User, company);
            var navigation = Navigation(db, http);
            var companies = new CompanyContextService(db);
            var recruitment = new RecruitmentSecurity(db, navigation, http, new CurrentCompanyContext(http), companies);
            var model = new NavigationDetailsModel(db, navigation, companies, recruitment)
            {
                PageContext = new PageContext { HttpContext = http.HttpContext! }
            };
            return await model.OnGetAsync(module.RouteSlug!, default);
        }
        var result=Assert.IsType<JsonResult>(await Get(s.Company));var json=JsonSerializer.Serialize(result.Value);using var parsed=JsonDocument.Parse(json);
        Assert.Equal(new[]{"View","Edit"},parsed.RootElement.GetProperty("rights").EnumerateArray().Select(x=>x.GetString()).ToArray());
        Assert.Contains("Inspect settings",json);Assert.Contains("selected company",json);
        var other=Assert.IsType<JsonResult>(await Get(s.OtherCompany));using var otherJson=JsonDocument.Parse(JsonSerializer.Serialize(other.Value));Assert.Single(otherJson.RootElement.GetProperty("rights").EnumerateArray());Assert.Empty(otherJson.RootElement.GetProperty("actions").EnumerateArray());
        await db.RoleModulePermissions.Where(p=>p.ModuleId==s.Module&&p.CompanyId==s.Company).ExecuteUpdateAsync(p=>p.SetProperty(x=>x.CanView,false));
        Assert.IsType<ForbidResult>(await Get(s.Company));
        await db.Users.Where(u=>u.Id==s.User).ExecuteUpdateAsync(u=>u.SetProperty(x=>x.LockedAt,DateTimeOffset.UtcNow));Assert.IsType<ForbidResult>(await Get(s.OtherCompany));
    }
}
