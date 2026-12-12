using System.Data.Common;
using System.Net;
using HrmsLogin.Data;
using System.Security.Claims;
using System.Text.Encodings.Web;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class EmployeeDirectoryOrganizationTests
{
    // Fictional identities are accepted only by this isolated loopback test host, never HRMS.
    private sealed record DirectoryIdentity(long Company,long Employee);
    private sealed class DirectoryAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder,DirectoryIdentity identity)
        :AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims=new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"987654"),new Claim(ClaimTypes.Role,"HR_MANAGER"),new Claim(ClaimTypes.Email,"directory.qa@example.invalid"),new Claim(CompanyClaims.CompanyId,identity.Company.ToString()),new Claim(CompanyClaims.CompanyName,"Fictional directory preview"),new Claim(CompanyClaims.CompanyCode,"QA"),new Claim("employee_id",identity.Employee.ToString())},Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(claims),Scheme.Name)));
        }
    }
    private sealed class DirectoryTheme:ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct=default)=>Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct=default)=>Task.FromResult(new SystemThemeState("blue",SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme,string? color,long? user,CancellationToken ct=default)=>throw new NotSupportedException();
    }

    private sealed class DirectoryQueryCounter : DbCommandInterceptor
    {
        private int readers;
        public int Readers => Volatile.Read(ref readers);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref readers);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task Real_Razor_directory_HTTP_renders_filters_and_keeps_company_and_export_authorization()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);
        var root=new DirectoryInfo(AppContext.BaseDirectory);while(root!=null&&!File.Exists(Path.Combine(root.FullName,"HRMS.Login.csproj")))root=root.Parent;
        Assert.NotNull(root);Environment.SetEnvironmentVariable("DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE","false");
        var hold=int.TryParse(Environment.GetEnvironmentVariable("HRMS_DIRECTORY_BROWSER_HOLD_SECONDS"),out var seconds)?Math.Clamp(seconds,0,300):0;
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ApplicationName=typeof(HrmsLogin.Pages.Dashboard.EmployeeListModel).Assembly.GetName().Name,ContentRootPath=root.FullName,WebRootPath=Path.Combine(root.FullName,"wwwroot"),EnvironmentName="Development"});
        builder.Logging.ClearProviders();builder.WebHost.UseUrls(hold>0?"http://127.0.0.1:5198":"http://127.0.0.1:0");
        builder.Services.AddSingleton(new DirectoryIdentity(s.Company.Id,s.Current.Id));
        builder.Services.AddAuthentication("DirectoryTest").AddScheme<AuthenticationSchemeOptions,DirectoryAuthentication>("DirectoryTest",_=>{});builder.Services.AddAuthorization();builder.Services.AddHttpContextAccessor();
        builder.Services.AddTestLocalization();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(HrmsLogin.Pages.Dashboard.EmployeeListModel).Assembly);
        var queryCounter = new DirectoryQueryCounter();
        builder.Services.AddScoped(_ => new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseSqlServer(db.Database.GetConnectionString(), sql => sql.EnableRetryOnFailure(3))
            .AddInterceptors(queryCounter).Options));
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddScoped<ICurrentCompanyContext,CurrentCompanyContext>();builder.Services.AddScoped<ICompanyTimeService,CompanyTimeService>();builder.Services.AddScoped<ICompanyContextService,CompanyContextService>();
        builder.Services.AddScoped<IHrmsAuditWriter,HrmsAuditWriter>();builder.Services.AddScoped<ISystemParameterService,SystemParameterService>();builder.Services.AddSingleton<IRoleDashboardCatalog,RoleDashboardCatalog>();builder.Services.AddSingleton<ISystemThemeService,DirectoryTheme>();
        builder.Services.AddScoped<INavigationPermissionService>(sp=>new Navigation(!sp.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>().HttpContext!.Request.Headers.ContainsKey("X-Directory-Deny"),true, includeDirectoryLinks: true));
        builder.Services.AddScoped<EmployeeLifecycleService>();builder.Services.AddScoped<AddEmployeeAccessService>();builder.Services.AddScoped<AccountAdministrationService>();
        builder.Services.AddSingleton(PersonalDataProtector.CreateForStandaloneVerifier(new EphemeralDataProtectionProvider(),new TestEnvironment()));
        builder.Services.AddScoped<ShiftAssignmentService>();
        await using var host=builder.Build();host.UseStaticFiles();host.UseRouting();host.UseAuthentication();host.UseAuthorization();host.MapRazorPages();await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        try{
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=new Uri(host.Urls.Single())};
            const string path="/Dashboard/hr-manager/employee-directory/company";
            var start = System.Diagnostics.Stopwatch.StartNew();
            var response=await client.GetAsync(path);var html=await response.Content.ReadAsStringAsync();Assert.True(response.StatusCode==HttpStatusCode.OK,html);
            // The isolated test uses the real directory view and SQL with a synthetic permission provider.
            // Pin an upper bound so a later change cannot silently reintroduce the separate filter/count reads.
            var reads = queryCounter.Readers;
            Console.WriteLine($"Employee List (isolated): {reads} SQL reader commands, {start.ElapsedMilliseconds} ms");
            Assert.InRange(reads, 1, 12);
            var sidebar = html[html.IndexOf("id=\"hrms-sidebar-navigation\"", StringComparison.Ordinal)..];
            sidebar = sidebar[..sidebar.IndexOf("</nav>", StringComparison.Ordinal)];
            Assert.Contains("href=\"/Dashboard/hr-manager/employee-directory/company\"", sidebar);
            Assert.Contains("href=\"/Dashboard/hr-manager/employee-directory/team\"", sidebar);
            Assert.DoesNotContain("href=\"/Dashboard/hr-manager/module/employee-list\"", sidebar);
            Assert.Contains("Current employees",html);Assert.Contains(s.Current.FullName!,html);Assert.Contains(s.Notice.FullName!,html);Assert.DoesNotContain(s.Resigned.FullName!,html);Assert.DoesNotContain(s.Foreign.FullName!,html);
            var exportLink=System.Text.RegularExpressions.Regex.Match(html,@"<a\b(?=[^>]*\bdata-directory-pdf\b)[^>]*>").Value;
            Assert.NotEmpty(exportLink);Assert.Contains("data-smooth-navigation=\"off\"",exportLink);Assert.Contains("download",exportLink);
            Assert.Contains("Not enabled",html);Assert.Contains("Disabled",html);Assert.Contains("handler=ExportPdf",html);Assert.DoesNotContain("Export CSV",html);
            Assert.Contains("aria-current=\"page\"",html);Assert.Contains("name=\"DirectoryView\"",html);Assert.Contains("value=\"current\"",html);Assert.Contains("directory-filter-toggle",html);
            Assert.Contains("data-directory-filter-panel",html);
            var former=await client.GetStringAsync(path+"?DirectoryView=former&LoginAccess=with-account");
            Assert.Contains(s.Inactive.FullName!,former);Assert.DoesNotContain(s.Current.FullName!,former);Assert.Contains("LoginAccess=with-account",former);Assert.Contains("DirectoryView=former",former);
            var all=await client.GetStringAsync(path+"?DirectoryView=all");Assert.Contains(s.Current.FullName!,all);Assert.Contains(s.Resigned.FullName!,all);Assert.DoesNotContain(s.Foreign.FullName!,all);Assert.DoesNotContain(s.Deleted.FullName!,all);
            var advanced=await client.GetStringAsync(path+"?DirectoryView=current&ConfirmationDue=true");Assert.Contains("data-directory-filter-panel",advanced);Assert.Contains(s.Probation.FullName!,advanced);Assert.DoesNotContain(s.Current.FullName!,advanced);
            var paged = await client.GetStringAsync(path + "?PageSize=10");
            Assert.Contains("data-directory-page-choice", paged);
            Assert.Contains("name=\"PageSize\" value=\"10\"", paged);
            var previewUrl = path + "?mode=details&id=" + s.Current.Id;
            var preview = await client.GetStringAsync(previewUrl);
            Assert.Contains("data-directory-preview", preview);
            var pdf=await client.GetAsync(path+"?handler=ExportPdf&DirectoryView=former&LoginAccess=with-account");Assert.Equal(HttpStatusCode.OK,pdf.StatusCode);Assert.Equal("application/pdf",pdf.Content.Headers.ContentType!.MediaType);
            Assert.Equal("attachment",pdf.Content.Headers.ContentDisposition?.DispositionType);
            Assert.StartsWith("%PDF-",System.Text.Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync()));
            var teamPath="/Dashboard/hr-manager/employee-directory/team";
            var team=await client.GetStringAsync(teamPath);
            var teamExportLink=System.Text.RegularExpressions.Regex.Match(team,@"<a\b(?=[^>]*\bdata-directory-pdf\b)[^>]*>").Value;
            Assert.Contains("data-smooth-navigation=\"off\"",teamExportLink);Assert.Contains("download",teamExportLink);
            var teamPdf=await client.GetAsync(teamPath+"?handler=ExportPdf");
            Assert.Equal(HttpStatusCode.OK,teamPdf.StatusCode);Assert.Equal("application/pdf",teamPdf.Content.Headers.ContentType?.MediaType);
            Assert.Equal("attachment",teamPdf.Content.Headers.ContentDisposition?.DispositionType);
            Assert.StartsWith("%PDF-",System.Text.Encoding.ASCII.GetString(await teamPdf.Content.ReadAsByteArrayAsync()));
            Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(path+"?mode=details&id="+s.Foreign.Id)).StatusCode);
            using var denied=new HttpRequestMessage(HttpMethod.Get,path+"?handler=ExportPdf&DirectoryView=all");denied.Headers.Add("X-Directory-Deny","true");Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(denied)).StatusCode);
            const string reportingPath="/Dashboard/hr-manager/employee-directory/company/reporting-structure";
            var structure=await client.GetAsync(reportingPath);
            var structureHtml=await structure.Content.ReadAsStringAsync();
            Assert.True(structure.StatusCode==HttpStatusCode.OK,structureHtml);
            Assert.Contains("Reporting hierarchy",structureHtml);Assert.Contains(s.Current.FullName!,structureHtml);
            Assert.DoesNotContain(s.Foreign.FullName!,structureHtml);Assert.DoesNotContain(s.Deleted.FullName!,structureHtml);
            var listHtml=await client.GetStringAsync(reportingPath+"?View=list");Assert.Contains("Reporting list",listHtml);Assert.Contains("Reports to",listHtml);
            var emptyHtml=await client.GetStringAsync(reportingPath+"?Search=does-not-exist");Assert.Contains("No employees match your filters",emptyHtml);
            using var reportingDenied=new HttpRequestMessage(HttpMethod.Get,reportingPath);reportingDenied.Headers.Add("X-Directory-Deny","true");
            Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(reportingDenied)).StatusCode);
            if(hold>0){Console.WriteLine("Fictional employee-directory preview: "+host.Urls.Single()+path);await Task.Delay(TimeSpan.FromSeconds(hold));}
        }finally{await host.StopAsync();}
    }
}
