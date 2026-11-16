using System.Security.Claims;
using System.Text;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HRMS.Tests;

internal static class EmailTemplateTestSetup
{
    internal static EmailTemplateRenderer Renderer(HrmsDbContext db)=>new(db,NullLogger<EmailTemplateRenderer>.Instance);
}

public sealed class EmailTemplateCatalogTests
{
    public static IEnumerable<object[]> Definitions=>EmailTemplateCatalog.All.Select(d=>new object[]{d.Code});
    [Theory,MemberData(nameof(Definitions))]
    public void Every_builtin_template_renders_safe_sample_HTML_and_plain_text(string code)
    {
        var d=EmailTemplateCatalog.Find(code);var sample=EmailTemplateCatalog.Sample(d);var rendered=EmailTemplateRenderer.Render(d,d.Subject,d.Body,sample);
        Assert.NotEmpty(rendered.Subject);Assert.NotEmpty(rendered.Text);Assert.Contains("<main",rendered.Html);Assert.DoesNotContain("{{",rendered.Text);Assert.DoesNotContain("{{",rendered.Subject);
        Assert.Equal(EmailTemplateCatalog.All.Count,EmailTemplateCatalog.All.Select(x=>x.Code).Distinct().Count());
    }
    [Fact]
    public void Unknown_expressions_missing_links_header_injection_and_unsafe_urls_are_rejected()
    {
        var d=EmailTemplateCatalog.Find("PASSWORD_RESET");
        foreach(var body in new[]{"Missing link","{{Unknown}}\n{{ActionLink}}","{{7*7}}\n{{ActionLink}}","{{ActionLink","Click [{{ActionLink}}](https://evil.invalid)","{{ActionLink}}\n{{ActionLink}}"})
            Assert.Throws<EmailTemplateRuleException>(()=>EmailTemplateRenderer.Validate(d,d.Subject,body));
        foreach(var subject in new[]{"bad\r\nBcc: victim@example.invalid","{{ActionLink}}"})Assert.Throws<EmailTemplateRuleException>(()=>EmailTemplateRenderer.Validate(d,subject,d.Body));
        var data=EmailTemplateCatalog.Sample(d);data["ActionLink"]="javascript:alert(1)";Assert.Throws<EmailTemplateRuleException>(()=>EmailTemplateRenderer.Render(d,d.Subject,d.Body,data));
        Assert.Throws<EmailTemplateRuleException>(()=>EmailTemplateRenderer.Render(d,d.Subject,d.Body,new Dictionary<string,string>()));
    }
    [Fact]
    public void Runtime_values_are_encoded_once_never_executed_as_templates_or_HTML()
    {
        var d=EmailTemplateCatalog.Find("APPLICATION");var data=EmailTemplateCatalog.Sample(d);data["CandidateName"]="<img src=x onerror=alert(1)> {{NotATemplate}} **not formatting**";
        var rendered=EmailTemplateRenderer.Render(d,d.Subject,d.Body,data);
        Assert.DoesNotContain("<img",rendered.Html);Assert.Contains("&lt;img",rendered.Html);Assert.Contains("{{NotATemplate}}",rendered.Html);Assert.DoesNotContain("<strong>not formatting</strong>",rendered.Html);
        var raw=EmailTemplateRenderer.Render(d,d.Subject,"<script>alert(1)</script>\n"+d.Body,data);Assert.DoesNotContain("<script>",raw.Html);
    }
}

public sealed partial class EmailTemplateTests(SqlServerFixture fixture):IClassFixture<SqlServerFixture>
{
    internal sealed class Request:IHttpContextAccessor{public HttpContext? HttpContext{get;set;}}
    internal sealed record Bundle(HrmsDbContext Db,ModuleAuditTestSetup.Bundle Identity,EmailTemplateAdminService Admin,EmailTemplateRenderer Renderer,RecruitmentMessaging Messaging,IDataProtectionProvider Protection,long Company);
    internal static async Task<Bundle> Services(HrmsDbContext db,long co,bool admin=true)
    {
        var seeded=await ModuleAuditTestSetup.CreateAsync(db,co,admin);
        var http=new Request{HttpContext=new DefaultHttpContext{User=seeded.User}};
        var identity=ModuleAuditTestSetup.Services(db,seeded.UserId,seeded.RoleId,seeded.User.FindFirstValue(ClaimTypes.Role)!,co,http);
        if(!await db.Modules.AnyAsync(m=>m.ModuleCode=="EMAIL_TEMPLATES"))
        {
            var parent=await db.Modules.SingleAsync(m=>m.ModuleCode=="SYSTEM");
            db.Add(new Module{ModuleCode="EMAIL_TEMPLATES",ModuleName="Email Templates",RouteSlug="email-templates",ParentModuleId=parent.Id,WorkspaceScope="SYSTEM",DataScope="ORGANIZATION",SupportsEdit=true,SupportsApprove=true,IsActive=true});await db.SaveChangesAsync();
        }
        var renderer=new EmailTemplateRenderer(db,NullLogger<EmailTemplateRenderer>.Instance);var protection=new EphemeralDataProtectionProvider();
        var settings=new RecruitmentSettings(db,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Recruitment:PublicBaseUrl","https://hrms.example.invalid"}}).Build());
        var messaging=new RecruitmentMessaging(db,protection,settings,templates:renderer);
        return new(db,identity,new(db,identity.Navigation,http,messaging),renderer,messaging,protection,co);
    }
    private async Task<Bundle> Setup()
    {
        var db=fixture.NewContext();var co=ModuleAuditTestSetup.Company();db.Add(co);await db.SaveChangesAsync();return await Services(db,co.Id);
    }
    internal static async Task<EmailTemplateInput> Input(Bundle b,string code)
    {var state=await b.Admin.ReadAsync(code);return new(){Code=code,Version=state.Head==null?null:Convert.ToBase64String(state.Head.RowVersion),Subject=state.Definition.Subject,Body=state.Definition.Body,Reason="Fixture publication",TestRecipient="test@example.invalid"};}
    [Fact]
    public async Task Draft_publish_restore_and_audit_preserve_immutable_revisions_and_do_not_publish_on_save()
    {
        var b=await Setup();await using var db=b.Db;const string code="PASSWORD_RESET";
        var input=await Input(b,code);input.Subject="Custom password reset";await b.Admin.SaveAsync("draft",input);
        var sample=EmailTemplateCatalog.Sample(EmailTemplateCatalog.Find(code));Assert.NotEqual(input.Subject,(await b.Renderer.RenderAsync(code,sample)).Subject);
        var draft=await b.Admin.ReadAsync(code);Assert.NotNull(draft.Draft);Assert.Null(draft.Published);
        await b.Admin.SaveAsync("publish",await Input(b,code));Assert.Equal(input.Subject,(await b.Renderer.RenderAsync(code,sample)).Subject);
        await b.Admin.SaveAsync("restore",await Input(b,code));Assert.Equal(input.Subject,(await b.Renderer.RenderAsync(code,sample)).Subject);
        await b.Admin.SaveAsync("publish",await Input(b,code));Assert.Equal(EmailTemplateCatalog.Find(code).Subject,(await b.Renderer.RenderAsync(code,sample)).Subject);
        var state=await b.Admin.ReadAsync(code);Assert.Equal(2,state.HistoryCount);Assert.True(state.Published!.UsesDefault);
        var audit=await db.AuditLogs.AsNoTracking().Where(a=>a.EntityType=="EmailTemplate"&&a.UserId==b.Identity.UserId).ToListAsync();Assert.Equal(4,audit.Count);
        Assert.All(audit,a=>{Assert.Null(a.CompanyId);Assert.DoesNotContain("ActionLink",a.MetadataJson);Assert.DoesNotContain("Custom password reset",a.MetadataJson);});
        var auditView=await b.Identity.Reader.ReadAsync(b.Identity.User,"system-audit-trail",new AuditTrailFilter{Scope="global",Area="EmailTemplate",Actor=b.Identity.UserId});
        Assert.Equal(4,auditView.Total);Assert.Contains(auditView.Rows,r=>r.Action=="Published");Assert.All(auditView.Rows,r=>Assert.Equal(b.Identity.UserId,r.UserId));
        var version=await db.Set<SystemEmailTemplateVersion>().FirstAsync(v=>v.TemplateId==state.Head!.Id);version.Body="tampered";
        await Assert.ThrowsAsync<InvalidOperationException>(()=>db.SaveChangesAsync());
    }
    [Fact]
    public async Task Ordinary_company_grants_cannot_manage_global_templates_and_edit_does_not_imply_publish()
    {
        var b=await Setup();await using var db=b.Db;var staff=await Services(db,b.Company,admin:false);var input=await Input(b,"PASSWORD_SETUP");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>staff.Admin.SaveAsync("draft",input));
        var module=await db.Modules.SingleAsync(m=>m.ModuleCode=="EMAIL_TEMPLATES");
        var grant=new RoleModulePermission{CompanyId=b.Company,RoleId=staff.Identity.RoleId,ModuleId=module.Id,CanView=true,CanEdit=true,CanApprove=true};db.Add(grant);await db.SaveChangesAsync();staff.Identity.Signal.Invalidate();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>staff.Admin.ReadAsync(input.Code));
        grant.CompanyId=null;grant.CanApprove=false;await db.SaveChangesAsync();staff.Identity.Signal.Invalidate();
        await staff.Admin.SaveAsync("draft",input);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async()=>await staff.Admin.SaveAsync("publish",await Input(staff,input.Code)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async()=>await staff.Admin.SaveAsync("grant-admin",await Input(staff,input.Code)));
        var user=await db.Users.SingleAsync(u=>u.Id==staff.Identity.UserId);user.LockedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>staff.Admin.ReadAsync(input.Code));
    }
    [Fact]
    public async Task Stale_saves_and_cross_template_rollbacks_are_rejected_and_copy_requires_publication()
    {
        var b=await Setup();await using var db=b.Db;const string code="APPLICATION";
        var input=await Input(b,code);await b.Admin.SaveAsync("draft",input);
        await Assert.ThrowsAsync<EmailTemplateRuleException>(()=>b.Admin.SaveAsync("draft",input));
        var first=(await b.Admin.ReadAsync(code)).Draft!;
        input=await Input(b,code);input.Subject="Second revision";await b.Admin.SaveAsync("draft",input);await b.Admin.SaveAsync("publish",await Input(b,code));
        input=await Input(b,code);input.SourceVersionId=first.Id;await b.Admin.SaveAsync("rollback",input);
        Assert.Equal("Second revision",(await b.Admin.ReadAsync(code)).Published!.Subject);Assert.Equal(first.Subject,(await b.Admin.ReadAsync(code)).Draft!.Subject);
        await b.Admin.SaveAsync("draft",await Input(b,"PREHIRE"));var other=(await b.Admin.ReadAsync("PREHIRE")).Draft!;
        input=await Input(b,code);input.SourceVersionId=other.Id;await Assert.ThrowsAsync<EmailTemplateRuleException>(()=>b.Admin.SaveAsync("rollback",input));
    }
    [Fact]
    public async Task Test_delivery_uses_fictional_data_encrypted_outbox_rate_limit_and_never_generates_tokens()
    {
        var b=await Setup();await using var db=b.Db;var before=await db.PasswordResetTokens.CountAsync();var input=await Input(b,"FILLUP");
        await b.Admin.SaveAsync("test",input);var mail=await db.Set<RecruitmentEmail>().AsNoTracking().SingleAsync(m=>m.DeduplicationKey.StartsWith("template-test:"+b.Identity.UserId+":"));
        Assert.DoesNotContain("test@example.invalid",Encoding.UTF8.GetString(mail.Payload));
        var payload=JsonSerializer.Deserialize<RecruitmentMail>(b.Protection.CreateProtector("Recruitment.Email.v1").Unprotect(mail.Payload))!;
        Assert.Equal(input.TestRecipient,payload.To);Assert.StartsWith("[TEST",payload.Subject);Assert.Contains("example.invalid",payload.Body);Assert.Null(payload.Calendar);Assert.Null(payload.PasswordSetupEmail);Assert.Null(payload.TemplateValues);
        Assert.Equal(before,await db.PasswordResetTokens.CountAsync());await Assert.ThrowsAsync<EmailTemplateRuleException>(()=>b.Admin.SaveAsync("test",input));
        Assert.Null((await b.Admin.ReadAsync(input.Code)).Head);
    }
    [Fact]
    public async Task Published_versions_are_pinned_for_notification_retries_and_queued_recruitment_is_not_rewritten()
    {
        var b=await Setup();await using var db=b.Db;const string code="NOTIFICATION_PAYROLL_UPDATE";var input=await Input(b,code);input.Subject="First published notification";
        await b.Admin.SaveAsync("draft",input);await b.Admin.SaveAsync("publish",await Input(b,code));var pin=await b.Renderer.PublishedVersionAsync(code);
        input=await Input(b,code);input.Subject="Second published notification";await b.Admin.SaveAsync("draft",input);await b.Admin.SaveAsync("publish",await Input(b,code));
        var sample=EmailTemplateCatalog.Sample(EmailTemplateCatalog.Find(code));Assert.Equal("First published notification",(await b.Renderer.RenderPinnedAsync(code,pin,sample)).Subject);
        Assert.Equal("Second published notification",(await b.Renderer.RenderAsync(code,sample)).Subject);
        Assert.Equal(EmailTemplateCatalog.Find(code).Subject,(await b.Renderer.RenderPinnedAsync(code,null,sample)).Subject);
        await b.Messaging.QueueAsync(b.Company,null,"APPLICATION_RECEIVED","fixture:"+Guid.NewGuid(),new("candidate@example.invalid","legacy","legacy"),default);await db.SaveChangesAsync();
        var queued=await db.Set<RecruitmentEmail>().AsNoTracking().SingleAsync(m=>m.CompanyId==b.Company);var bytes=queued.Payload.ToArray();
        input=await Input(b,"APPLICATION_RECEIVED");input.Subject="New application receipt";await b.Admin.SaveAsync("draft",input);await b.Admin.SaveAsync("publish",await Input(b,input.Code));
        Assert.Equal(bytes,(await db.Set<RecruitmentEmail>().AsNoTracking().SingleAsync(m=>m.Id==queued.Id)).Payload);
    }
    [Fact]
    public async Task Concurrent_edits_commit_only_one_revision_for_the_same_expected_head_version()
    {
        var b=await Setup();await using var db=b.Db;const string code="WELCOME";await b.Admin.SaveAsync("draft",await Input(b,code));var input=await Input(b,code);
        await using var second=fixture.NewContext();var settings=new RecruitmentSettings(second,new ConfigurationBuilder().Build());
        var nav=ModuleAuditTestSetup.Services(second,b.Identity.UserId,b.Identity.RoleId,b.Identity.User.FindFirstValue(ClaimTypes.Role)!,b.Company,b.Identity.Http).Navigation;
        var service=new EmailTemplateAdminService(second,nav,b.Identity.Http,new RecruitmentMessaging(second,b.Protection,settings));
        static async Task<bool> Save(EmailTemplateAdminService service,EmailTemplateInput input){try{await service.SaveAsync("draft",input);return true;}catch(EmailTemplateRuleException){return false;}}
        Assert.Single(await Task.WhenAll(Save(b.Admin,input),Save(service,input)),x=>x);Assert.Equal(2,(await b.Admin.ReadAsync(code)).HistoryCount);
    }
    [Fact]
    public async Task Welcome_template_renders_greeting_company_button_and_fallback_link()
    {
        var b=await Setup();await using var db=b.Db;
        var companyName=await db.Companies.Where(c=>c.Id==b.Company).Select(c=>c.CompanyName).SingleAsync();
        await b.Messaging.WelcomeAsync(b.Company,555001,b.Identity.UserId,"personal@example.invalid",default);
        await db.SaveChangesAsync();
        var queued=await db.Set<RecruitmentEmail>().AsNoTracking().SingleAsync(m=>m.DeduplicationKey=="welcome:555001");
        var mail=JsonSerializer.Deserialize<RecruitmentMail>(b.Protection.CreateProtector("Recruitment.Email.v1").Unprotect(queued.Payload))!;
        Assert.Contains(companyName,mail.Subject);
        Assert.Contains("Dear ",mail.Body);
        Assert.Contains("HR & IT Team",mail.Body);
        Assert.NotNull(mail.Html);
        Assert.Contains("Set Up HRMS Password",mail.Html);
        Assert.Contains("Or copy and paste this link into your browser:",mail.Html);
        Assert.Contains("display:inline-block",mail.Html);
    }
}
