using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class AssetExitClearanceTests
{
    private sealed record ClearanceIdentity(ClaimsPrincipal Admin,ClaimsPrincipal Denied);
    private sealed class ClearanceAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder,ClearanceIdentity identity)
        :AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()=>Task.FromResult(Request.Headers.ContainsKey("X-Anonymous")?AuthenticateResult.NoResult():
            AuthenticateResult.Success(new AuthenticationTicket(Request.Headers.ContainsKey("X-Denied")?identity.Denied:identity.Admin,Scheme.Name)));
    }
    private sealed class ClearanceTheme:ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct=default)=>Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct=default)=>Task.FromResult(new SystemThemeState("blue",SystemThemes.DefaultCustomColor));
        public Task SetThemeAsync(string theme,string? color,long? user,CancellationToken ct=default)=>throw new NotSupportedException();
    }
    [Fact]
    public async Task Real_Razor_sidebar_list_detail_and_CSRF_protected_POST_enforce_permissions()
    {
        var s=await SetupAsync();await using var db=s.Db;var denied=await ModuleAuditTestSetup.CreateAsync(db,s.Company);
        var actorEmployee=await db.Users.Where(u=>u.Id==s.Admin.UserId).Select(u=>u.EmployeeId).SingleAsync();
        ((ClaimsIdentity)s.Admin.User.Identity!).AddClaim(new Claim("employee_id",actorEmployee!.Value.ToString()));
        var parent=await db.Modules.SingleAsync(m=>m.ModuleCode=="ASSET_MANAGEMENT");
        foreach(var section in AssetService.Sections)
            if(!await db.Modules.AnyAsync(m=>m.RouteSlug==section.Key))
                db.Add(new Module{ModuleCode=section.Key.Replace('-','_').ToUpperInvariant(),ModuleName=section.Value,RouteSlug=section.Key,
                    ParentModuleId=parent.Id,ModuleType="PAGE",WorkspaceScope="COMPANY",
                    DataScope=section.Key=="my-assets"?"SELF":section.Key=="team-assets"?"TEAM":"COMPANY",
                    SupportsCreate=true,SupportsEdit=true,SupportsDelete=true,IsActive=true});
        await db.SaveChangesAsync();
        var root=ModuleAuditNavigationMigrationTests.Root();
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ApplicationName=typeof(AssetExitClearanceModel).Assembly.GetName().Name,ContentRootPath=root,WebRootPath=Path.Combine(root,"wwwroot"),EnvironmentName="Development"});
        builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new ClearanceIdentity(s.Admin.User,denied.User));
        builder.Services.AddAuthentication("ClearanceFixture").AddScheme<AuthenticationSchemeOptions,ClearanceAuthentication>("ClearanceFixture",_=>{});builder.Services.AddAuthorization();
        builder.Services.AddHttpContextAccessor();builder.Services.AddRazorPages().AddApplicationPart(typeof(AssetExitClearanceModel).Assembly);
        builder.Services.AddScoped(_=>fixture.NewContext());builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddSingleton<IRoleDashboardCatalog,RoleDashboardCatalog>();builder.Services.AddSingleton<IRoleDashboardResolver,RoleDashboardResolver>();builder.Services.AddSingleton<ISystemThemeService,ClearanceTheme>();
        builder.Services.AddScoped<ICurrentCompanyContext,CurrentCompanyContext>();builder.Services.AddScoped<ICompanyTimeService,CompanyTimeService>();builder.Services.AddScoped<ICompanyContextService,CompanyContextService>();
        builder.Services.AddScoped<ISystemParameterService,SystemParameterService>();builder.Services.AddScoped<IHrmsAuditWriter,HrmsAuditWriter>();builder.Services.AddScoped<AssetExitClearanceService>();
        builder.Services.AddScoped<AssetService>();builder.Services.AddScoped<AuditTrailReadService>();
        builder.Services.AddScoped<INavigationPermissionService>(sp=>ModuleAuditTestSetup.Services(sp.GetRequiredService<HrmsLogin.Data.HrmsDbContext>(),s.Admin.UserId,s.Admin.RoleId,
            s.Admin.User.FindFirstValue(ClaimTypes.Role)!,s.Company,sp.GetRequiredService<IHttpContextAccessor>()).Navigation);
        await using var host=builder.Build();host.UseStaticFiles();host.UseRouting();host.UseAuthentication();host.UseAuthorization();host.UseMiddleware<DatabaseNavigationAccessMiddleware>();host.MapRazorPages();
        await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=new Uri(host.Urls.Single())};
            var role=(await s.Admin.Navigation.GetDefinitionAsync(s.Admin.User))!.Slug;
            // Every inventory menu shares Assets.cshtml. Losing its stylesheet breaks all seven pages.
            foreach(var section in AssetService.Sections)
            {
                var assetPath=$"/Dashboard/{role}/asset-management/{section.Key}";
                var response=await client.GetAsync(assetPath);var assetHtml=await response.Content.ReadAsStringAsync();
                Assert.True(response.StatusCode==HttpStatusCode.OK,$"{section.Key}: {response.StatusCode} -> {response.Headers.Location}\n{assetHtml}");
                Assert.Matches("href=\"/css/assets\\.css\\?v=[^\"]+\"",assetHtml);
                Assert.Contains("company-page setup-page asset-page",assetHtml);
                Assert.Contains(section.Value,WebUtility.HtmlDecode(assetHtml));
                using var deniedRequest=new HttpRequestMessage(HttpMethod.Get,assetPath);
                deniedRequest.Headers.Add("X-Denied","true");
                Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(deniedRequest)).StatusCode);
            }
            foreach(var editorPath in new[]{"assets?mode=create",$"assets?mode=edit&id={s.Asset}","asset-setup?mode=category"})
            {
                var editor=await client.GetStringAsync($"/Dashboard/{role}/asset-management/{editorPath}");
                Assert.Contains("/css/assets.css?v=",editor);Assert.Contains("company-form-grid",editor);
                Assert.Contains("__RequestVerificationToken",editor);
            }
            var assetStyles=await client.GetStringAsync("/css/assets.css");
            Assert.Contains(".asset-stats",assetStyles);Assert.Contains(".asset-filters",assetStyles);
            Assert.Contains(".asset-detail-grid",assetStyles);Assert.Contains(".asset-inline-actions",assetStyles);
            var audit=await client.GetStringAsync($"/Dashboard/{role}/audit-trail/asset-audit-trail");
            Assert.Contains("/css/module-audit-trail.css?v=",audit);Assert.Contains("Recorded events",audit);
            var menu=await client.GetAsync($"/Dashboard/{role}/module/asset-exit-clearance");Assert.Equal(HttpStatusCode.Redirect,menu.StatusCode);
            var path=menu.Headers.Location!.OriginalString;
            var list=await client.GetAsync(path);var html=await list.Content.ReadAsStringAsync();Assert.True(list.StatusCode==HttpStatusCode.OK,html);
            Assert.True(list.Headers.CacheControl!.NoStore);
            Assert.Contains("Clearance register",html);Assert.Contains("Fictional departing employee",html);Assert.Contains("asset-exit-clearance",html);
            Assert.Contains("/css/assets.css?v=",html);Assert.Contains("/css/asset-clearance.css?v=",html);
            Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync(path,new FormUrlEncodedContent(new Dictionary<string,string>{{"action","start"},{"Input.ExitId",s.Exit.ToString()}}))).StatusCode);
            var detailPath=path+"?ExitId="+s.Exit;var detail=await client.GetAsync(detailPath);html=await detail.Content.ReadAsStringAsync();Assert.True(detail.StatusCode==HttpStatusCode.OK,html);
            Assert.Contains("Start clearance",html);Assert.Contains("Fixture laptop",html);Assert.Contains("Back to list",html);Assert.DoesNotContain("Clearance register",html);
            var csrf=WebUtility.HtmlDecode(Regex.Match(html,"name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);Assert.NotEmpty(csrf);
            var values=new Dictionary<string,string>{{"action","start"},{"Input.ExitId",s.Exit.ToString()},{"Input.ExitVersion",(await Input(s)).ExitVersion!},{"__RequestVerificationToken",csrf}};
            using(var forbidden=new HttpRequestMessage(HttpMethod.Post,detailPath){Content=new FormUrlEncodedContent(values)}){forbidden.Headers.Add("X-Denied","true");Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(forbidden)).StatusCode);}
            var saved=await client.PostAsync(detailPath,new FormUrlEncodedContent(values));Assert.Equal(HttpStatusCode.Redirect,saved.StatusCode);
            var opened=await client.GetStringAsync(saved.Headers.Location);Assert.Contains("In progress",opened);Assert.Contains("Update this asset",opened);Assert.Contains("Complete clearance",opened);
            csrf=WebUtility.HtmlDecode(Regex.Match(opened,"name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);
            var returnInput=await Input(s);
            var returned=await client.PostAsync(detailPath,new FormUrlEncodedContent(new Dictionary<string,string>{
                {"action","return"},{"Input.ExitId",s.Exit.ToString()},{"Input.Version",returnInput.Version!},{"Input.ExitVersion",returnInput.ExitVersion!},
                {"Input.AssignmentId",s.Assignment.ToString()},{"Input.AssignmentVersion",returnInput.AssignmentVersion!},{"Input.AssetVersion",returnInput.AssetVersion!},
                {"Input.Date",returnInput.Date.ToString("yyyy-MM-dd")},{"Input.Condition","Good, with charger"},{"Input.Outcome","AVAILABLE"},{"__RequestVerificationToken",csrf}}));
            Assert.Equal(HttpStatusCode.Redirect,returned.StatusCode);
            var completeInput=await Input(s);
            var completed=await client.PostAsync(detailPath,new FormUrlEncodedContent(new Dictionary<string,string>{
                {"action","complete"},{"Input.ExitId",s.Exit.ToString()},{"Input.Version",completeInput.Version!},{"Input.ExitVersion",completeInput.ExitVersion!},
                {"Input.Notes","All equipment received"},{"__RequestVerificationToken",csrf}}));Assert.Equal(HttpStatusCode.Redirect,completed.StatusCode);
            var finalHtml=await client.GetStringAsync(completed.Headers.Location);Assert.Contains("All equipment received",finalHtml);Assert.Contains("Reopen clearance",finalHtml);
            using(var forbidden=new HttpRequestMessage(HttpMethod.Get,detailPath)){forbidden.Headers.Add("X-Denied","true");Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(forbidden)).StatusCode);}
            using(var anonymous=new HttpRequestMessage(HttpMethod.Get,path)){anonymous.Headers.Add("X-Anonymous","true");Assert.Equal(HttpStatusCode.Unauthorized,(await client.SendAsync(anonymous)).StatusCode);}
            Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(path+"?ExitId=9223372036854775807")).StatusCode);
            Assert.Equal(HttpStatusCode.OK,(await client.GetAsync(path+"?Search=Fictional&Status=OPEN&PageNumber=999")).StatusCode);
        }
        finally{await host.StopAsync();}
    }
}
