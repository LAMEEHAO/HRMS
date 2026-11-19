using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using HrmsLogin.Options;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace HRMS.Tests;
public sealed partial class CompanyScopedAuthorizationTests
{
    [Fact]
    public async Task Company_email_Razor_routes_use_active_company_and_independent_global_rights_and_CSRF()
    {
        await EmailSchemaAsync();var s=await SeedAsync();string role;long module;
        await using(var db=fixture.NewScopedContext(s.Company))
        {
            role=(await db.Roles.SingleAsync(r=>r.Id==s.Role)).RoleCode;
            module=(await db.Modules.SingleAsync(m=>m.ModuleCode=="EMAIL_TEMPLATES_COMPANY")).Id;
            db.Add(new RoleModulePermission{RoleId=s.Role,ModuleId=module,CompanyId=s.Company,CanView=true,CanEdit=true,CanApprove=true});await db.SaveChangesAsync();
            await PublishDirect(db,s.User,"FILLUP_RECEIVED",null,"Public global reference");
            await PublishDirect(db,s.User,"FILLUP_RECEIVED",s.OtherCompany,"Other company secret wording");
        }
        var root=ModuleAuditNavigationMigrationTests.Root();
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ApplicationName=typeof(EmailTemplatesModel).Assembly.GetName().Name,ContentRootPath=root,WebRootPath=Path.Combine(root,"wwwroot"),EnvironmentName="Development",Args=["--hostBuilder:reloadConfigOnChange=false"]});
        builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o=>{o.Events.OnRedirectToAccessDenied=c=>{c.Response.StatusCode=403;return Task.CompletedTask;};o.Events.OnRedirectToLogin=c=>{c.Response.StatusCode=401;return Task.CompletedTask;};});
        var translationCatalog=new HrmsLogin.Services.Localization.TranslationCatalog(Path.Combine(root,"Resources","i18n"));
        HrmsLogin.Services.Localization.Loc.Initialize(translationCatalog);
        builder.Services.AddSingleton(translationCatalog);
        builder.Services.AddSingleton<Microsoft.Extensions.Localization.IStringLocalizerFactory,HrmsLogin.Services.Localization.JsonStringLocalizerFactory>();
        builder.Services.AddTransient(typeof(Microsoft.Extensions.Localization.IStringLocalizer<>),typeof(Microsoft.Extensions.Localization.StringLocalizer<>));
        builder.Services.AddTransient<Microsoft.Extensions.Localization.IStringLocalizer>(sp=>sp.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizerFactory>().Create(typeof(HrmsLogin.SharedResource)));
        builder.Services.AddScoped<HrmsLogin.Services.Localization.UserLanguagePreferenceService>();
        builder.Services.AddAuthorization();builder.Services.AddHttpContextAccessor();builder.Services.AddRazorPages().AddApplicationPart(typeof(EmailTemplatesModel).Assembly);
        builder.Services.AddScoped(sp=>fixture.NewScopedContext(http:sp.GetRequiredService<IHttpContextAccessor>()));
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());builder.Services.AddMemoryCache();builder.Services.AddSingleton<INavigationCacheSignal,NavigationCacheSignal>();
        builder.Services.Configure<NavigationOptions>(o=>{o.DatabaseDriven=true;o.CacheSeconds=0;});builder.Services.AddScoped<INavigationPermissionService,NavigationPermissionService>();
        builder.Services.AddSingleton<IRoleDashboardCatalog,RoleDashboardCatalog>();builder.Services.AddSingleton<IRoleDashboardResolver,RoleDashboardResolver>();builder.Services.AddSingleton<ISystemThemeService,ScopedTheme>();
        builder.Services.AddScoped<ICurrentCompanyContext,CurrentCompanyContext>();builder.Services.AddScoped<ICompanyTimeService,CompanyTimeService>();builder.Services.AddScoped<ICompanyContextService,CompanyContextService>();builder.Services.AddScoped<ISystemParameterService,SystemParameterService>();
        builder.Services.AddScoped<EmailTemplateRenderer>();builder.Services.AddScoped<EmailTemplateAdminService>();builder.Services.AddScoped<RecruitmentMessaging>();builder.Services.AddScoped<RecruitmentSettings>();
        await using var host=builder.Build();host.UseDeveloperExceptionPage();host.UseStaticFiles();host.UseRouting();host.UseAuthentication();host.UseMiddleware<CompanyContextGuardMiddleware>();host.UseMiddleware<DatabaseNavigationAccessMiddleware>();host.UseAuthorization();host.MapRazorPages();
        host.MapGet("/_email-fixture/login",async(HttpContext context)=>{await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier,s.User.ToString()),new(ClaimTypes.Role,role),new(CompanyClaims.CompanyId,s.Company.ToString())],CookieAuthenticationDefaults.AuthenticationScheme)));return Results.Ok();});
        await host.StartAsync();
        try
        {
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=new Uri(host.Urls.Single())};await client.GetAsync("/_email-fixture/login");
            var path="/Dashboard/system-developer/system-setup/company-email-templates";
            var response=await client.GetAsync(path);if(response.StatusCode==HttpStatusCode.Redirect){path=response.Headers.Location!.OriginalString;response=await client.GetAsync(path);}var html=await response.Content.ReadAsStringAsync();Assert.True(response.IsSuccessStatusCode,html);Assert.Contains("Company Email Templates",html);Assert.Contains("Using global",html);
            var detail=path+(path.Contains('?')?"&":"?")+"Code=FILLUP_RECEIVED";html=await client.GetStringAsync(detail);Assert.Contains("Global wording",html);Assert.Contains("Public global reference",html);Assert.DoesNotContain("Other company secret wording",html);Assert.Contains("company-email-templates",html);
            string Token(string text)=>WebUtility.HtmlDecode(Regex.Match(text,"name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);
            var token=Token(html);Assert.NotEmpty(token);
            var form=new Dictionary<string,string>{{"Input.Code","FILLUP_RECEIVED"},{"operation","customize"},{"companyId",s.OtherCompany.ToString()},{"Input.CompanyId",s.OtherCompany.ToString()}};
            Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync(detail,new FormUrlEncodedContent(form))).StatusCode);
            form["__RequestVerificationToken"]=token;Assert.Equal(HttpStatusCode.Redirect,(await client.PostAsync(detail,new FormUrlEncodedContent(form))).StatusCode);
            await using var verify=fixture.NewScopedContext(s.Company);var own=await verify.Set<SystemEmailTemplate>().SingleAsync(t=>t.CompanyId==s.Company&&t.Code=="FILLUP_RECEIVED");Assert.NotNull(own.DraftVersionId);Assert.Null(own.PublishedVersionId);
            Assert.Equal("Other company secret wording",(await EmailTemplateTestSetup.Renderer(verify).RenderAsync("FILLUP_RECEIVED",EmailTemplateCatalog.Sample(EmailTemplateCatalog.Find("FILLUP_RECEIVED")),companyId:s.OtherCompany)).Subject);
            var globalPath=path.Replace("company-email-templates","email-templates");Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(globalPath)).StatusCode);
            var grant=await verify.RoleModulePermissions.SingleAsync(p=>p.RoleId==s.Role&&p.ModuleId==module&&p.CompanyId==s.Company);grant.CanEdit=false;await verify.SaveChangesAsync();
            html=await client.GetStringAsync(detail);Assert.DoesNotContain("value=\"draft\"",html);form["__RequestVerificationToken"]=Token(html);form["Input.Version"]=Convert.ToBase64String(own.RowVersion);form["operation"]="draft";form["Input.Subject"]="Denied";form["Input.Body"]="Denied";
            Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsync(detail,new FormUrlEncodedContent(form))).StatusCode);
        }
        finally{await host.StopAsync();}
    }
}
