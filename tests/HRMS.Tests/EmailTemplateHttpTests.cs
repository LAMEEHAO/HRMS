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
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class EmailTemplateTests
{
    private sealed record WebIdentity(ClaimsPrincipal Admin,ClaimsPrincipal Denied);
    private sealed class TemplateAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder,WebIdentity identity)
        :AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()=>Task.FromResult(Request.Headers.ContainsKey("X-Anonymous")?AuthenticateResult.NoResult():
            AuthenticateResult.Success(new AuthenticationTicket(Request.Headers.ContainsKey("X-Denied")?identity.Denied:identity.Admin,Scheme.Name)));
    }
    private sealed class TemplateTheme:ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct=default)=>Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct=default)=>Task.FromResult(new SystemThemeState("blue",SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme,string? color,long? user,CancellationToken ct=default)=>throw new NotSupportedException();
    }
    [Fact]
    public async Task Real_Razor_menu_editor_preview_draft_publish_and_rollback_are_CSRF_and_permission_protected()
    {
        var b=await Setup();await using var db=b.Db;var denied=await Services(db,b.Company,false);var root=ModuleAuditNavigationMigrationTests.Root();
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ApplicationName=typeof(EmailTemplatesModel).Assembly.GetName().Name,ContentRootPath=root,WebRootPath=Path.Combine(root,"wwwroot"),EnvironmentName="Development"});
        builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");builder.Services.AddSingleton(new WebIdentity(b.Identity.User,denied.Identity.User));
        builder.Services.AddAuthentication("TemplateFixture").AddScheme<AuthenticationSchemeOptions,TemplateAuthentication>("TemplateFixture",_=>{});builder.Services.AddAuthorization();builder.Services.AddHttpContextAccessor();
        var translationCatalog=new HrmsLogin.Services.Localization.TranslationCatalog(Path.Combine(root,"Resources","i18n"));
        HrmsLogin.Services.Localization.Loc.Initialize(translationCatalog);
        builder.Services.AddSingleton(translationCatalog);
        builder.Services.AddSingleton<Microsoft.Extensions.Localization.IStringLocalizerFactory,HrmsLogin.Services.Localization.JsonStringLocalizerFactory>();
        builder.Services.AddTransient(typeof(Microsoft.Extensions.Localization.IStringLocalizer<>),typeof(Microsoft.Extensions.Localization.StringLocalizer<>));
        builder.Services.AddTransient<Microsoft.Extensions.Localization.IStringLocalizer>(sp=>sp.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizerFactory>().Create(typeof(HrmsLogin.SharedResource)));
        builder.Services.AddScoped<HrmsLogin.Services.Localization.UserLanguagePreferenceService>();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(EmailTemplatesModel).Assembly);builder.Services.AddScoped(_=>fixture.NewContext());
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());builder.Services.AddSingleton<IRoleDashboardCatalog,RoleDashboardCatalog>();builder.Services.AddSingleton<IRoleDashboardResolver,RoleDashboardResolver>();builder.Services.AddSingleton<ISystemThemeService,TemplateTheme>();
        builder.Services.AddScoped<ICurrentCompanyContext,CurrentCompanyContext>();builder.Services.AddScoped<ICompanyTimeService,CompanyTimeService>();builder.Services.AddScoped<ICompanyContextService,CompanyContextService>();builder.Services.AddScoped<ISystemParameterService,SystemParameterService>();
        builder.Services.AddScoped<EmailTemplateRenderer>();builder.Services.AddScoped<EmailTemplateAdminService>();builder.Services.AddScoped<RecruitmentMessaging>();builder.Services.AddScoped<RecruitmentSettings>();
        builder.Services.AddScoped<INavigationPermissionService>(sp=>ModuleAuditTestSetup.Services(sp.GetRequiredService<HrmsLogin.Data.HrmsDbContext>(),b.Identity.UserId,b.Identity.RoleId,
            b.Identity.User.FindFirstValue(ClaimTypes.Role)!,b.Company,sp.GetRequiredService<IHttpContextAccessor>()).Navigation);
        await using var host=builder.Build();host.UseStaticFiles();host.UseRouting();host.UseAuthentication();host.UseAuthorization();host.UseMiddleware<DatabaseNavigationAccessMiddleware>();host.MapRazorPages();
        await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=new Uri(host.Urls.Single())};
            var role=(await b.Identity.Navigation.GetDefinitionAsync(b.Identity.User))!.Slug;
            var menu=await client.GetAsync($"/Dashboard/{role}/module/email-templates");Assert.Equal(HttpStatusCode.Redirect,menu.StatusCode);var path=menu.Headers.Location!.OriginalString;
            var list=await client.GetAsync(path);var html=await list.Content.ReadAsStringAsync();Assert.True(list.StatusCode==HttpStatusCode.OK,html);Assert.True(list.Headers.CacheControl!.NoStore);Assert.Contains("Outgoing message templates",html);
            var detail=path+"?Code=FILLUP_RECEIVED";var editor=await client.GetAsync(detail);html=await editor.Content.ReadAsStringAsync();Assert.True(editor.StatusCode==HttpStatusCode.OK,html);Assert.Contains("Global fallback",html);Assert.Contains("sandbox=\"\"",html);Assert.Contains("Supported placeholders",html);Assert.Contains("Back to templates",html);Assert.DoesNotContain("Outgoing message templates",html);
            string Token(string source)=>WebUtility.HtmlDecode(Regex.Match(source,"name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);
            var csrf=Token(html);Assert.NotEmpty(csrf);var definition=EmailTemplateCatalog.Find("FILLUP_RECEIVED");
            var form=new Dictionary<string,string>{{"Input.Code",definition.Code},{"Input.Subject","HTTP template preview"},{"Input.Body",definition.Body},{"operation","draft"},{"__RequestVerificationToken",csrf}};
            Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync(detail,new FormUrlEncodedContent(new Dictionary<string,string>{{"operation","draft"}}))).StatusCode);
            var preview=await client.PostAsync(detail+"&handler=Preview",new FormUrlEncodedContent(form));Assert.Equal(HttpStatusCode.OK,preview.StatusCode);Assert.Contains("HTTP template preview",await preview.Content.ReadAsStringAsync());Assert.Null((await b.Admin.ReadAsync(definition.Code)).Head);
            var unsavedTestBody="Unsaved test edit\n"+definition.Body;
            var testForm=new Dictionary<string,string>{{"Input.Code",definition.Code},{"Input.Subject","HTTP template preview"},{"Input.Body",unsavedTestBody},{"Input.TestRecipient","alex@example.invalid"},{"operation","test"},{"__RequestVerificationToken",csrf}};
            var testResponse=await client.PostAsync(detail,new FormUrlEncodedContent(testForm));
            var testHtml=await testResponse.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK,testResponse.StatusCode);
            Assert.Contains("Test email queued with sample data.",testHtml);
            Assert.Contains("HTTP template preview",testHtml);
            Assert.Contains("Unsaved test edit",testHtml);
            Assert.NotNull(await db.Set<RecruitmentEmail>().AsNoTracking().SingleOrDefaultAsync(m=>m.TemplateCode=="EMAIL_TEMPLATE_TEST"&&m.DeduplicationKey.StartsWith("template-test:"+b.Identity.UserId+":")));
            using(var ajaxTest=new HttpRequestMessage(HttpMethod.Post,detail){Content=new FormUrlEncodedContent(testForm)}){ajaxTest.Headers.Add("X-Requested-With","XMLHttpRequest");var ajaxResp=await client.SendAsync(ajaxTest);Assert.Equal(HttpStatusCode.BadRequest,ajaxResp.StatusCode);Assert.Contains("\"error\":",await ajaxResp.Content.ReadAsStringAsync());}
            using(var deniedPost=new HttpRequestMessage(HttpMethod.Post,detail){Content=new FormUrlEncodedContent(form)}){deniedPost.Headers.Add("X-Denied","true");Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(deniedPost)).StatusCode);}
            Assert.Equal(HttpStatusCode.Redirect,(await client.PostAsync(detail,new FormUrlEncodedContent(form))).StatusCode);
            var state=await b.Admin.ReadAsync(definition.Code);var draft=state.Draft!;
            var publish=new Dictionary<string,string>{{"Input.Code",definition.Code},{"Input.Version",Convert.ToBase64String(state.Head!.RowVersion)},{"Input.Reason","HTTP fixture publication"},{"operation","publish"},{"__RequestVerificationToken",csrf}};
            Assert.Equal(HttpStatusCode.Redirect,(await client.PostAsync(detail,new FormUrlEncodedContent(publish))).StatusCode);Assert.Equal(draft.Id,(await b.Admin.ReadAsync(definition.Code)).Published!.Id);
            html=await client.GetStringAsync(detail);Assert.Contains("Version history",html);Assert.Contains("Copy as draft",html);
            using(var deniedGet=new HttpRequestMessage(HttpMethod.Get,detail)){deniedGet.Headers.Add("X-Denied","true");Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(deniedGet)).StatusCode);}
            using(var anon=new HttpRequestMessage(HttpMethod.Get,path)){anon.Headers.Add("X-Anonymous","true");Assert.Equal(HttpStatusCode.Unauthorized,(await client.SendAsync(anon)).StatusCode);}
            Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(path+"?Code=UNKNOWN")).StatusCode);
        }
        finally{await host.StopAsync();}
    }
}
