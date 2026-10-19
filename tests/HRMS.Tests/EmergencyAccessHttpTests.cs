using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class EmergencyAccessTests
{
    private sealed record TestIdentities(long Owner,long Reviewer,long Company,DateTimeOffset Birth);
    private sealed class EmergencyTestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder,TestIdentities identities)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() {
            if(!long.TryParse(Request.Headers["X-Test-Actor"],out var user) || user!=identities.Owner&&user!=identities.Reviewer)
                return Task.FromResult(AuthenticateResult.NoResult());
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[] {
                new Claim(ClaimTypes.NameIdentifier,user.ToString()),new Claim(ClaimTypes.Role,"SUPER_ADMIN"),SessionStamp.ClaimFor(null),
                new Claim(CompanyClaims.CompanyId,identities.Company.ToString()),new Claim(EmergencyAccessService.LoginClaim,new string((char)('A'+user%20),64)),
                new Claim(EmergencyAccessService.LoginStartedClaim,identities.Birth.ToUnixTimeMilliseconds().ToString()) },Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal,Scheme.Name)));
        }
    }
    [Fact] public async Task RazorFormsEnforceCsrfIndependentApprovalSecretCookieAndEndSessionWithoutFactors() {
        var s=await SetupAsync();await using var db=fixture.NewContext();
        var root=new DirectoryInfo(AppContext.BaseDirectory);while(root!=null&&!File.Exists(Path.Combine(root.FullName,"HRMS.Login.csproj")))root=root.Parent;Assert.NotNull(root);
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName=typeof(EmergencyAccessModel).Assembly.GetName().Name,
            ContentRootPath=root.FullName,WebRootPath=Path.Combine(root.FullName,"wwwroot"),EnvironmentName="Development" });
        builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new TestIdentities(s.Owner,s.Reviewer,s.Company,s.Clock.At.AddMinutes(-5)));
        builder.Services.AddAuthentication("EmergencyTest").AddScheme<AuthenticationSchemeOptions,EmergencyTestAuthentication>("EmergencyTest",_=>{});
        builder.Services.AddAuthorization();builder.Services.AddHttpContextAccessor();builder.Services.AddSingleton(protection);
        builder.Services.AddSingleton<TimeProvider>(s.Clock);builder.Services.Configure<EmergencyAccessOptions>(o=>o.Enabled=true);builder.Services.Configure<NavigationOptions>(_=>{});
        builder.Services.AddSingleton(new DbContextOptionsBuilder<HrmsDbContext>().UseSqlServer(db.Database.GetConnectionString(),sql=>sql.EnableRetryOnFailure(3)).Options);
        builder.Services.AddScoped<IPasswordHasher<UserAccount>,PasswordHasher<UserAccount>>();builder.Services.AddScoped<EmergencyAccessService>();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(EmergencyAccessModel).Assembly);
        await using var host=builder.Build();host.UseRouting();host.UseAuthentication();host.UseMiddleware<EmergencyAccessMiddleware>();host.UseAuthorization();host.MapRazorPages();
        var businessChanged=false;host.MapPost("/Payroll/PayrollRun",()=>{businessChanged=true;return "must not run";});await host.StartAsync();
        try {
            HttpClient Client(long actor) { var c=new HttpClient(new HttpClientHandler {AllowAutoRedirect=false}){BaseAddress=new Uri(host.Urls.Single())};c.DefaultRequestHeaders.Add("X-Test-Actor",actor.ToString());return c; }
            using var owner=Client(s.Owner);using var reviewer=Client(s.Reviewer);
            using var anonymous=Client(0);
            Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync(EmergencyAccessService.ConsolePath)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync(EmergencyAccessService.TasksPath)).StatusCode);
            async Task<string> Token(HttpClient client) { var response=await client.GetAsync(EmergencyAccessService.ConsolePath);var html=await response.Content.ReadAsStringAsync();Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.DoesNotContain(Seed,html);
                var match=Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");Assert.True(match.Success);return WebUtility.HtmlDecode(match.Groups[1].Value); }
            async Task<HttpResponseMessage> Post(HttpClient client,string handler,params (string Key,string Value)[] fields) {
                var values=fields.Select(p=>new KeyValuePair<string,string>(p.Key,p.Value)).ToList();values.Add(new("__RequestVerificationToken",await Token(client)));
                return await client.PostAsync(EmergencyAccessService.ConsolePath+"?handler="+handler,new FormUrlEncodedContent(values)); }
            var missingCsrf=await owner.PostAsync(EmergencyAccessService.ConsolePath+"?handler=Request",new FormUrlEncodedContent(new Dictionary<string,string>{{"reason","Verified incident"},{"tasks","1"},{"password",Password},{"code",Code(s)}}));Assert.Equal(HttpStatusCode.BadRequest,missingCsrf.StatusCode);
            Assert.Equal(HttpStatusCode.OK,(await Post(owner,"Request",("reason","HTTP verified incident"),("tasks","7"),("password",Password),("code",Code(s)))).StatusCode);
            var request=await db.Set<EmergencyAccessSession>().AsNoTracking().SingleAsync(x=>x.UserId==s.Owner);
            var decision=await Post(reviewer,"Decision",("id",request.Id.ToString()),("approve","true"),("password",Password),("code",Code(s)));Assert.Equal(HttpStatusCode.OK,decision.StatusCode);
            s.Clock.Next();var activation=await Post(owner,"Activate",("id",request.Id.ToString()),("password",Password),("code",Code(s)));Assert.Equal(HttpStatusCode.OK,activation.StatusCode);
            Assert.Contains(activation.Headers.GetValues("Set-Cookie"),v=>v.StartsWith(EmergencyAccessService.CookieName+"=")&&v.Contains("httponly",StringComparison.OrdinalIgnoreCase)&&v.Contains("samesite=strict",StringComparison.OrdinalIgnoreCase));
            var tools=await owner.GetAsync(EmergencyAccessService.TasksPath);Assert.Equal(HttpStatusCode.OK,tools.StatusCode);Assert.Contains("Restricted emergency mode",await tools.Content.ReadAsStringAsync());
            var blocked=await owner.PostAsync("/Payroll/PayrollRun",new StringContent("forged"));Assert.Equal(HttpStatusCode.Forbidden,blocked.StatusCode);Assert.False(businessChanged);
            using var noSecret=Client(s.Owner);Assert.Equal(HttpStatusCode.Forbidden,(await noSecret.GetAsync(EmergencyAccessService.TasksPath)).StatusCode);
            var end=await Post(owner,"Terminate",("id",request.Id.ToString()));Assert.Equal(HttpStatusCode.OK,end.StatusCode);
            Assert.Equal("TERMINATED",(await db.Set<EmergencyAccessSession>().AsNoTracking().SingleAsync(x=>x.Id==request.Id)).State);
            Assert.True(await db.AuditLogs.AnyAsync(a=>a.UserId==s.Owner&&a.ActionDescription=="Emergency endpoint request received for authentication and CSRF validation"));
        }
        finally { await host.StopAsync(); }
    }
    [Fact] public async Task NormalCookieValidationHonorsRevocationsEvenWhenEmergencyActivationIsDisabled() {
        var s=await SetupAsync();var now=DateTimeOffset.UtcNow;await using var db=fixture.NewContext();
        db.Add(new EmergencyLoginRevocation{UserId=s.Staff,RevokedAt=now.AddMinutes(-1)});await db.SaveChangesAsync();
        var services=new ServiceCollection();services.AddLogging();services.AddScoped(_=>fixture.NewContext());
        services.AddSingleton(new DbContextOptionsBuilder<HrmsDbContext>().UseSqlServer(db.Database.GetConnectionString()).Options);
        services.AddScoped<EmergencyLoginRevocationChecker>();services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        await using var provider=services.BuildServiceProvider();
        async Task<CookieValidatePrincipalContext> Validate(DateTimeOffset birth,DateTimeOffset issued) {
            var http=new DefaultHttpContext{RequestServices=provider};
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,s.Staff.ToString()),SessionStamp.ClaimFor(null),new Claim(EmergencyAccessService.LoginStartedClaim,birth.ToUnixTimeMilliseconds().ToString())},"Cookies"));
            var scheme=new AuthenticationScheme("Cookies",null,typeof(CookieAuthenticationHandler));
            var context=new CookieValidatePrincipalContext(http,scheme,new CookieAuthenticationOptions(),new AuthenticationTicket(principal,new AuthenticationProperties{IssuedUtc=issued,ExpiresUtc=now.AddHours(1)},"Cookies"));
            await SessionStamp.ValidateAsync(context);return context;
        }
        s.Options.Enabled=false;
        Assert.Null((await Validate(now.AddHours(-1),now)).Principal); // sliding renewal cannot revive an older login
        Assert.NotNull((await Validate(now,now)).Principal);
    }
}
