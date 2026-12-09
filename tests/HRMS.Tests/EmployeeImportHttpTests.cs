using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class EmployeeImportTests
{
    // Synthetic auth is registered only inside this disposable test host; never in Program.cs or HRMS.
    private sealed record Identity(long Actor, long Company, long Employee);
    private sealed class Authentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, Identity identity)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.NameIdentifier, identity.Actor.ToString()), new Claim(CompanyClaims.CompanyId, identity.Company.ToString()),
            new Claim(CompanyClaims.CompanyName, "Fictional import preview"), new Claim(CompanyClaims.CompanyCode, "QA"), new Claim(ClaimTypes.Role, "HR_MANAGER"), new Claim("employee_id", identity.Employee.ToString()) }, Scheme.Name)), Scheme.Name)));
    }
    private sealed class Theme : ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct = default) => Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct = default) => Task.FromResult(new SystemThemeState("blue", SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme, string? color, long? user, CancellationToken ct = default) => throw new NotSupportedException();
    }
    [Fact]
    public async Task Razor_HTTP_upload_preview_confirm_and_antiforgery_and_permission_checks_work()
    {
        Seed s;
        await using (var seedDb = fixture.NewContext()) s = await SeedAsync(seedDb);
        var root = ModuleAuditNavigationMigrationTests.Root();
        var hold = int.TryParse(Environment.GetEnvironmentVariable("HRMS_IMPORT_BROWSER_HOLD_SECONDS"), out var seconds) ? Math.Clamp(seconds, 0, 300) : 0;
        Environment.SetEnvironmentVariable("DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE", "false");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(EmployeeImportModel).Assembly.GetName().Name, ContentRootPath = root, WebRootPath = Path.Combine(root, "wwwroot"), EnvironmentName = "Development" });
        builder.Logging.ClearProviders(); builder.WebHost.UseUrls(hold > 0 ? "http://127.0.0.1:5199" : "http://127.0.0.1:0");
        builder.Services.AddSingleton(new Identity(s.Actor, s.Company, s.Supervisor));
        builder.Services.AddAuthentication("ImportTest").AddScheme<AuthenticationSchemeOptions, Authentication>("ImportTest", _ => { }); builder.Services.AddAuthorization(); builder.Services.AddHttpContextAccessor();
        builder.Services.AddLocalization();
        builder.Services.AddSingleton(new HrmsLogin.Services.Localization.TranslationCatalog(Path.Combine(root, "Resources", "i18n")));
        builder.Services.AddRazorPages().AddApplicationPart(typeof(EmployeeImportModel).Assembly);
        builder.Services.AddScoped(_ => fixture.NewContext());
        builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>(); builder.Services.AddSingleton<ISystemThemeService, Theme>();
        builder.Services.AddScoped<ICurrentCompanyContext, CurrentCompanyContext>(); builder.Services.AddScoped<ICompanyTimeService, CompanyTimeService>(); builder.Services.AddScoped<ICompanyContextService, CompanyContextService>(); builder.Services.AddScoped<ISystemParameterService, SystemParameterService>();
        builder.Services.AddScoped<INavigationPermissionService>(sp => new Navigation { CanAddEmployees = !sp.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>().HttpContext!.Request.Headers.ContainsKey("X-Import-Deny") });
        builder.Services.AddScoped(sp => Services(sp.GetRequiredService<HrmsDbContext>(), s, (Navigation)sp.GetRequiredService<INavigationPermissionService>()).Service);
        await using var host = builder.Build(); host.UseStaticFiles(); host.UseRouting(); host.UseAuthentication(); host.UseAuthorization(); host.MapRazorPages();
        await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(host.Urls.Single()) };
            const string path = "/Dashboard/hr-manager/employee-import";
            var response = await client.GetAsync(path); var html = await response.Content.ReadAsStringAsync(); Assert.True(response.StatusCode == HttpStatusCode.OK, html); Assert.True(response.Headers.CacheControl!.NoStore);
            Assert.Contains("Import employees", html); Assert.Contains("Download bulk template", html); Assert.Contains("No imports yet", html);
            string Token(string content) => WebUtility.HtmlDecode(Regex.Match(content, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            var token = Token(html); Assert.NotEmpty(token);
            var download = await client.GetAsync(path + "?handler=Template"); Assert.Equal(HttpStatusCode.OK, download.StatusCode); Assert.Equal(EmployeeImportWorkbook.ContentType, download.Content.Headers.ContentType!.MediaType);
            using (var missingToken = new MultipartFormDataContent()) { missingToken.Add(new ByteArrayContent(EmployeeImportWorkbookTests.Book(Row(s))), "Workbook", "employees.xlsx"); Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(path + "?handler=Upload", missingToken)).StatusCode); }
            var row = Row(s); row[16] = "<script>uploaded value</script>";
            var customFile = EmployeeImportWorkbookTests.Edit(EmployeeImportWorkbookTests.Book(row), "xl/worksheets/sheet1.xml", d => d.Descendants().First(x => x.Name.LocalName == "t").Value = "Employee Name");
            using var form = new MultipartFormDataContent(); form.Add(new StringContent(token), "__RequestVerificationToken"); form.Add(new ByteArrayContent(customFile), "Workbook", "existing-staff.xlsx");
            var uploaded = await client.PostAsync(path + "?handler=Upload", form); Assert.Equal(HttpStatusCode.Redirect, uploaded.StatusCode);
            var previewUrl = uploaded.Headers.Location!.ToString(); var previewHtml = await client.GetStringAsync(previewUrl);
            Assert.Contains("Match your columns", previewHtml); Assert.DoesNotContain("Confirm import ·", previewHtml);
            if (hold > 0) { Console.WriteLine("Fictional employee mapping preview: " + host.Urls.Single() + previewUrl); await Task.Delay(TimeSpan.FromSeconds(hold)); }
            string Hidden(string name, string content) => WebUtility.HtmlDecode(Regex.Match(content, "name=\"" + name + "\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            var mappingFields = new Dictionary<string,string> { ["__RequestVerificationToken"] = Token(previewHtml), ["BatchId"] = Hidden("BatchId",previewHtml), ["RowVersion"] = Hidden("RowVersion",previewHtml) };
            for(var field=0;field<EmployeeImportWorkbook.Headers.Length;field++)mappingFields[$"ColumnMap[{field}]"]=field.ToString();
            var mapped = await client.PostAsync(path+"?handler=Mapping",new FormUrlEncodedContent(mappingFields)); Assert.Equal(HttpStatusCode.Redirect,mapped.StatusCode);
            previewUrl=mapped.Headers.Location!.ToString(); previewHtml=await client.GetStringAsync(previewUrl);
            Assert.Contains("All fields", previewHtml); Assert.Contains("1 ready", previewHtml); Assert.Contains("&lt;script&gt;uploaded value&lt;/script&gt;", previewHtml); Assert.DoesNotContain("<script>uploaded value</script>", previewHtml);

            string Field(string name) => WebUtility.HtmlDecode(Regex.Match(previewHtml, "name=\"" + name + "\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            var confirm = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(previewHtml), ["BatchId"] = Field("BatchId"), ["RowVersion"] = Field("RowVersion"), ["ConfirmReviewed"] = "true" });
            var saved = await client.PostAsync(path + "?handler=Confirm", confirm); Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode); var done = await client.GetStringAsync(saved.Headers.Location!.ToString()); Assert.Contains("Import complete", done); Assert.Contains("Employee and initial salary created", done);
            var candidateDownload=await client.GetAsync(path+"?handler=CandidateTemplate"); Assert.Equal(HttpStatusCode.OK,candidateDownload.StatusCode);
            var candidateRow=Row(s);candidateRow[11]="990205145544";candidateRow[0]="Fictional candidate";candidateRow[31]="";candidateRow[32]="";
            var candidateFile=EmployeeCandidateFormTests.Filled(await candidateDownload.Content.ReadAsByteArrayAsync(),candidateRow);
            using var candidateUpload=new MultipartFormDataContent();candidateUpload.Add(new StringContent(Token(done)),"__RequestVerificationToken");candidateUpload.Add(new ByteArrayContent(candidateFile),"Workbook","candidate.xlsx");
            var candidateResponse=await client.PostAsync(path+"?handler=Upload",candidateUpload);Assert.Equal(HttpStatusCode.Redirect,candidateResponse.StatusCode);
            var candidateHtml=await client.GetStringAsync(candidateResponse.Headers.Location!.ToString());Assert.Contains("HR employment &amp; account details",candidateHtml);Assert.DoesNotContain("Match your columns",candidateHtml);
            var hrFields=new Dictionary<string,string> { ["__RequestVerificationToken"]=Token(candidateHtml),["BatchId"]=Hidden("BatchId",candidateHtml),["RowVersion"]=Hidden("RowVersion",candidateHtml) };
            for(var field=0;field<EmployeeImportWorkbook.Headers.Length;field++)hrFields[$"HrValues[{field}]"]=EmployeeCandidateForm.HrFields.Contains(field)?candidateRow[field]:"";
            var candidateApplied=await client.PostAsync(path+"?handler=HrDetails",new FormUrlEncodedContent(hrFields));Assert.Equal(HttpStatusCode.Redirect,candidateApplied.StatusCode);
            candidateHtml=await client.GetStringAsync(candidateApplied.Headers.Location!.ToString());Assert.Contains("1 ready",candidateHtml);
            var candidateConfirm=new Dictionary<string,string> { ["__RequestVerificationToken"]=Token(candidateHtml),["BatchId"]=Hidden("BatchId",candidateHtml),["RowVersion"]=Hidden("RowVersion",candidateHtml),["ConfirmReviewed"]="true" };
            var candidateSaved=await client.PostAsync(path+"?handler=Confirm",new FormUrlEncodedContent(candidateConfirm));Assert.Equal(HttpStatusCode.Redirect,candidateSaved.StatusCode);
            Assert.Contains("Import complete",await client.GetStringAsync(candidateSaved.Headers.Location!.ToString()));
            using var denied = new HttpRequestMessage(HttpMethod.Get, path); denied.Headers.Add("X-Import-Deny", "true"); Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(denied)).StatusCode);
        }
        finally { await host.StopAsync(); }
    }
}
