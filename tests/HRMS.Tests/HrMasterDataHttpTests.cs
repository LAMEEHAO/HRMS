using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class HrMasterDataFixTests
{
    private sealed class Auth(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder,Setup setup)
        :AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()=>Task.FromResult(Request.Headers.ContainsKey("X-Anonymous")?AuthenticateResult.NoResult():
            AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(setup.Http.HttpContext!.User.Claims,Scheme.Name)),Scheme.Name)));
    }
    private sealed class Theme:ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct=default)=>Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct=default)=>Task.FromResult(new SystemThemeState("blue",SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme,string? color,long? user,CancellationToken ct=default)=>throw new NotSupportedException();
    }
    [Fact]
    public async Task Real_Razor_master_forms_validate_csrf_rights_and_versions_and_create_without_runtime_migrations()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ApplicationName=typeof(PositionModel).Assembly.GetName().Name,ContentRootPath=ModuleAuditNavigationMigrationTests.Root(),EnvironmentName="Development"});builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(s);builder.Services.AddAuthentication("MasterFixture").AddScheme<AuthenticationSchemeOptions,Auth>("MasterFixture",_=>{});builder.Services.AddAuthorization();builder.Services.AddHttpContextAccessor();builder.Services.AddTestLocalization();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(PositionModel).Assembly);
        builder.Services.AddScoped(_=>fixture.NewContext());builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());builder.Services.AddSingleton<IRoleDashboardCatalog,RoleDashboardCatalog>();builder.Services.AddSingleton<IRoleDashboardResolver,RoleDashboardResolver>();builder.Services.AddSingleton<INavigationPermissionService>(s.Nav);builder.Services.AddSingleton<ISystemThemeService,Theme>();
        builder.Services.AddScoped<ICurrentCompanyContext,CurrentCompanyContext>();builder.Services.AddScoped<ICompanyContextService,CompanyContextService>();builder.Services.AddScoped<ICompanyTimeService,CompanyTimeService>();builder.Services.AddScoped<ISystemParameterService,SystemParameterService>();builder.Services.AddScoped<IHrmsAuditWriter,HrmsAuditWriter>();builder.Services.AddScoped<HrSetupWriteService>();
        builder.Services.AddScoped<IBranchSiteSchemaService,BranchSiteSchemaService>();builder.Services.AddScoped<IDepartmentSchemaService,DepartmentSchemaService>();builder.Services.AddScoped<IPositionSchemaService,PositionSchemaService>();
        await using var host=builder.Build();host.UseDeveloperExceptionPage();host.UseRouting();host.UseAuthentication();host.UseMiddleware<DatabaseNavigationAccessMiddleware>();host.UseAuthorization();host.MapRazorPages();await host.StartAsync();
        try{
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=new Uri(host.Urls.Single())};const string path="/Dashboard/hr-manager/module/position";
            var html=await client.GetStringAsync(path+"?mode=add");var token=WebUtility.HtmlDecode(Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);Assert.NotEmpty(token);
            var code=Guid.NewGuid().ToString("N")[..10];var form=new Dictionary<string,string>{{"Input.PositionCode",code},{"Input.PositionTitle","Fictional HTTP position"},{"Input.DepartmentId",s.Department.Id.ToString()},{"Input.JobGradeId",s.Grade.Id.ToString()},{"Input.EmploymentCategoryId",s.Category.Id.ToString()},{"Input.MinimumHeadcount","0"},{"Input.MaximumHeadcount","5"},{"Input.IsActive","true"}};
            Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync(path+"?handler=Save",new FormUrlEncodedContent(form))).StatusCode);form["__RequestVerificationToken"]=token;
            s.Nav.Edit=false;s.Nav.Allowed=false;Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsync(path+"?handler=Save",new FormUrlEncodedContent(form))).StatusCode);s.Nav.Edit=true;s.Nav.Allowed=true;
            var save=await client.PostAsync(path+"?handler=Save",new FormUrlEncodedContent(form));Assert.True(save.StatusCode==HttpStatusCode.Redirect,await save.Content.ReadAsStringAsync());
            using var anonymous=new HttpRequestMessage(HttpMethod.Get,path);anonymous.Headers.Add("X-Anonymous","true");Assert.Equal(HttpStatusCode.Unauthorized,(await client.SendAsync(anonymous)).StatusCode);
            // Missing version fails closed even with a valid CSRF token and Edit permission.
            var toggle=await client.PostAsync(path+"?handler=ToggleStatus",new FormUrlEncodedContent(new Dictionary<string,string>{{"__RequestVerificationToken",token},{"positionId",s.Position.Id.ToString()}}));Assert.Equal(HttpStatusCode.Redirect,toggle.StatusCode);
            Assert.True(await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.Positions,p=>p.PositionCode==code&&p.IsActive));
            Assert.True(await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.Positions,p=>p.Id==s.Position.Id&&p.IsActive));
            foreach(var alias in new[]{"team-employment-information","team-contact-information"}){
                s.Nav.OnlyModule=alias;
                Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync("/Dashboard/hr-manager/module/"+alias)).StatusCode);
                s.Nav.OnlyModule="team-employee-list";
                var redirected=await client.GetAsync("/Dashboard/hr-manager/module/"+alias);
                Assert.Equal(HttpStatusCode.Redirect,redirected.StatusCode);Assert.Contains("/employee-directory/team",redirected.Headers.Location!.ToString());
            }
            s.Nav.OnlyModule=null;
        }finally{await host.StopAsync();}
    }
}
