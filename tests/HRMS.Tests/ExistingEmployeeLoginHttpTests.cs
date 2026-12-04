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
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class ExistingEmployeeLoginTests
{
    // The header is recognised only by this isolated loopback fixture, never by the HRMS application.
    private sealed record LoginIdentity(Seed Scenario,long OrdinaryUser);
    private sealed class LoginAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder,LoginIdentity identity)
        :AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var ordinary=Request.Headers.ContainsKey("X-Fictional-Ordinary");var s=identity.Scenario;
            var claims=new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,(ordinary?identity.OrdinaryUser:s.Actor).ToString()),new Claim(ClaimTypes.Role,ordinary?"HR_MANAGER":"SYSTEM_DEVELOPER"),new Claim(CompanyClaims.CompanyId,s.Company.ToString()),new Claim("employee_id",s.ActorEmployee.ToString())},Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(claims),Scheme.Name)));
        }
    }
    private sealed class LoginTheme:ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct=default)=>Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct=default)=>Task.FromResult(new SystemThemeState("blue",SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme,string? color,long? user,CancellationToken ct=default)=>throw new NotSupportedException();
    }

    [Fact]
    public async Task Real_Razor_HTTP_form_enforces_CSRF_permissions_scope_and_preserves_values_and_return_filters()
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var sender=new RecordingEmailSender();
        // EnsureCreated has no views. This empty integrity view exists only in the disposable test database.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE OR ALTER VIEW dbo.hrms_employee_integrity_issues AS
            SELECT id AS employee_id,company_id,CAST(N'' AS nvarchar(50)) AS issue_code,CAST(N'' AS nvarchar(400)) AS issue
            FROM dbo.employees WHERE 1=0
            """);
        var ordinary=await fixture.AddUserAsync(Guid.NewGuid()+"@example.invalid");
        var manager=await db.Roles.SingleAsync(r=>r.RoleCode=="HR_MANAGER");var module=await db.Modules.SingleAsync(m=>m.RouteSlug=="employee-list");
        db.Add(new HrmsLogin.Models.UserRole{UserId=ordinary,RoleId=manager.Id,IsPrimary=true,ValidFrom=DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1))});
        db.Add(new HrmsLogin.Models.RoleModulePermission{RoleId=manager.Id,ModuleId=module.Id,CompanyId=s.Company,CanView=true});await db.SaveChangesAsync();
        var root=new DirectoryInfo(AppContext.BaseDirectory);while(root!=null&&!File.Exists(Path.Combine(root.FullName,"HRMS.Login.csproj")))root=root.Parent;Assert.NotNull(root);
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ApplicationName=typeof(EmployeeListModel).Assembly.GetName().Name,ContentRootPath=root.FullName,WebRootPath=Path.Combine(root.FullName,"wwwroot"),EnvironmentName="Development"});
        builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");builder.Services.AddSingleton(new LoginIdentity(s,ordinary));
        builder.Services.AddAuthentication("LoginFixture").AddScheme<AuthenticationSchemeOptions,LoginAuthentication>("LoginFixture",_=>{});builder.Services.AddAuthorization();builder.Services.AddHttpContextAccessor();
        builder.Services.AddTestLocalization();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(EmployeeListModel).Assembly);builder.Services.AddScoped(_=>fixture.NewContext());
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());builder.Services.AddSingleton<IRoleDashboardCatalog,RoleDashboardCatalog>();builder.Services.AddSingleton<ISystemThemeService,LoginTheme>();
        builder.Services.AddScoped<ICurrentCompanyContext,CurrentCompanyContext>();builder.Services.AddScoped<ICompanyTimeService,CompanyTimeService>();builder.Services.AddScoped<ICompanyContextService,CompanyContextService>();
        builder.Services.AddScoped(sp=>Services(sp.GetRequiredService<HrmsLogin.Data.HrmsDbContext>(),s,sender,requestHttp:sp.GetRequiredService<IHttpContextAccessor>()));
        builder.Services.AddScoped(sp=>sp.GetRequiredService<Bundle>().Service);builder.Services.AddScoped(sp=>sp.GetRequiredService<Bundle>().Accounts);
        builder.Services.AddScoped(sp=>sp.GetRequiredService<Bundle>().Lifecycle);builder.Services.AddScoped(sp=>sp.GetRequiredService<Bundle>().Protector);
        builder.Services.AddScoped(sp=>sp.GetRequiredService<Bundle>().Navigation);builder.Services.AddScoped(sp=>sp.GetRequiredService<Bundle>().Parameters);builder.Services.AddScoped(sp=>sp.GetRequiredService<Bundle>().Audit);builder.Services.AddScoped<AddEmployeeAccessService>();
        builder.Services.AddScoped<ShiftAssignmentService>();
        await using var host=builder.Build();host.UseRouting();host.UseAuthentication();host.UseAuthorization();host.MapRazorPages();
        host.MapGet("/fixture-csrf",(Microsoft.AspNetCore.Antiforgery.IAntiforgery csrf,HttpContext context)=>csrf.GetAndStoreTokens(context).RequestToken!).RequireAuthorization();
        await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=new Uri(host.Urls.Single())};
            var path="/Dashboard/system-developer/employee-directory/company";var detail=path+"?mode=details&id="+s.Employee+"&DirectoryView=all&LoginAccess=no-account&Search=Fictional&PageNumber=2";
            var response=await client.GetAsync(detail);var html=await response.Content.ReadAsStringAsync();Assert.True(response.StatusCode==HttpStatusCode.OK,html);
            Assert.Contains("Create login account",html);Assert.Contains("CreateLogin.Email",html);Assert.Contains("CreateLogin.ConfirmEmail",html);Assert.DoesNotContain("type=\"password\"",html);
            var token=WebUtility.HtmlDecode(Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);Assert.NotEmpty(token);
            async Task<HttpResponseMessage> Post(long employee,string email,string? csrf= null,long? group=null,string? scope=null)
            {
                var values=new Dictionary<string,string>{{"CreateLogin.Email",email},{"CreateLogin.UserGroupId",(group??s.Group).ToString()},{"CreateLogin.ConfirmEmail","true"}};
                if(csrf!=null)values["__RequestVerificationToken"]=csrf;
                return await client.PostAsync((scope==null?path:path.Replace("/company","/"+scope))+"?handler=CreateLogin&id="+employee+"&DirectoryView=all&LoginAccess=no-account&Search=Fictional&PageNumber=2",new FormUrlEncodedContent(values));
            }
            var email=Guid.NewGuid()+"@example.invalid";
            Assert.Equal(HttpStatusCode.BadRequest,(await Post(s.Employee,email)).StatusCode);Assert.Equal(HttpStatusCode.BadRequest,(await Post(s.Employee,email,"tampered")).StatusCode);
            var invalid=await Post(s.Employee,"invalid-mailbox",token);var invalidHtml=await invalid.Content.ReadAsStringAsync();Assert.Equal(HttpStatusCode.OK,invalid.StatusCode);Assert.Contains("value=\"invalid-mailbox\"",invalidHtml);Assert.Contains("field-validation-error",invalidHtml);Assert.Contains("employee-create-login\" open",invalidHtml);
            Assert.Equal(HttpStatusCode.NotFound,(await Post(s.ForeignEmployee,email,token)).StatusCode);Assert.Equal(HttpStatusCode.Forbidden,(await Post(s.Employee,email,token,scope:"team")).StatusCode);
            var escalation=await Post(s.Employee,email,token,s.AdminGroup);Assert.Equal(HttpStatusCode.OK,escalation.StatusCode);Assert.Contains("data-valmsg-for=\"CreateLogin.UserGroupId\"",await escalation.Content.ReadAsStringAsync());Assert.False(await db.Users.AnyAsync(u=>u.EmployeeId==s.Employee));
            using var staff=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=client.BaseAddress};staff.DefaultRequestHeaders.Add("X-Fictional-Ordinary","true");
            var staffDetail="/Dashboard/hr-manager/employee-directory/company?mode=details&id="+s.Employee;var staffHtml=await staff.GetStringAsync(staffDetail);Assert.DoesNotContain("name=\"CreateLogin.Email\"",staffHtml);
            var staffToken=await staff.GetStringAsync("/fixture-csrf");
            var staffPost=await staff.PostAsync("/Dashboard/hr-manager/employee-directory/company?handler=CreateLogin&id="+s.Employee,new FormUrlEncodedContent(new Dictionary<string,string>{{"__RequestVerificationToken",staffToken},{"CreateLogin.Email",email},{"CreateLogin.UserGroupId",s.Group.ToString()},{"CreateLogin.ConfirmEmail","true"}}));Assert.Equal(HttpStatusCode.Forbidden,staffPost.StatusCode);
            var created=await Post(s.Employee,email,token);Assert.Equal(HttpStatusCode.Redirect,created.StatusCode);var location=created.Headers.Location!.ToString();Assert.EndsWith("#employee-login",location);Assert.Contains("DirectoryView=all",location);Assert.Contains("LoginAccess=no-account",location);Assert.Contains("Search=Fictional",location);
            Assert.Single(sender.Messages);var card=await client.GetStringAsync(location);Assert.Contains("Resend setup link",card);Assert.DoesNotContain("name=\"CreateLogin.Email\"",card);
            var repeated=await Post(s.Employee,email,token);Assert.Equal(HttpStatusCode.OK,repeated.StatusCode);Assert.Contains("already linked",await repeated.Content.ReadAsStringAsync());Assert.Single(sender.Messages);Assert.Single(await db.Users.AsNoTracking().Where(u=>u.EmployeeId==s.Employee).ToListAsync());
        }
        finally{await host.StopAsync();}
    }
}
