using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Options;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class CompanyScopedAuthorizationTests
{
    private async Task EmailSchemaAsync()
    {
        await DeployAsync();await using var db=fixture.NewContext();
        var exists=await db.Database.SqlQueryRaw<int>("SELECT CASE WHEN OBJECT_ID('dbo.email_template_scope_migrations') IS NULL THEN 0 ELSE 1 END AS Value").SingleAsync();
        if(exists==1)return;
        // Install the production history guards, which EnsureCreated does not create.
        var original=await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/123_SystemEmailTemplates.sql"));
        var start=original.IndexOf(" EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_system_email_version_immutable",StringComparison.Ordinal);
        var end=original.IndexOf(" IF NOT EXISTS(SELECT 1 FROM dbo.modules WHERE module_code='EMAIL_TEMPLATES')",start,StringComparison.Ordinal);
        await db.Database.ExecuteSqlRawAsync(original[start..end]);
        // Rehearse an actual upgrade from the code-only identity used by 123, not just EF's new schema.
        await db.Database.ExecuteSqlRawAsync("""
            DECLARE @drop nvarchar(max)=N'';
            SELECT @drop+=N'ALTER TABLE dbo.system_email_templates DROP CONSTRAINT '+QUOTENAME(k.name)+N';'
            FROM sys.foreign_keys k JOIN sys.foreign_key_columns f ON f.constraint_object_id=k.object_id
            JOIN sys.columns c ON c.object_id=f.parent_object_id AND c.column_id=f.parent_column_id
            WHERE k.parent_object_id=OBJECT_ID('dbo.system_email_templates') AND c.name='company_id';
            EXEC sp_executesql @drop;
            DROP INDEX IX_system_email_templates_code ON dbo.system_email_templates;
            DROP INDEX IX_system_email_templates_company_id_code ON dbo.system_email_templates;
            ALTER TABLE dbo.system_email_templates DROP COLUMN company_id;
            ALTER TABLE dbo.system_email_templates ADD CONSTRAINT UX_system_email_template_code UNIQUE(code);
            ALTER TABLE dbo.notification_delivery_outbox DROP COLUMN EmailTemplateDefaultSubject,EmailTemplateDefaultBody;
            """);
        await db.Database.ExecuteSqlRawAsync("UPDATE dbo.modules SET data_scope='ORGANIZATION',supports_approve=1 WHERE module_code='EMAIL_TEMPLATES';");
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCompanyEmailTemplates',@value=1;");
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/137_CompanyEmailTemplates.sql")));
    }
    private static RecruitmentMessaging EmailMessaging(HrmsDbContext db,IDataProtectionProvider protection,EmailTemplateRenderer renderer)=>
        new(db,protection,new RecruitmentSettings(db,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Recruitment:PublicBaseUrl","https://hrms.example.invalid"}}).Build()),templates:renderer);
    private static async Task<long> PublishDirect(HrmsDbContext db,long actor,string code,long? company,string subject)
    {
        var h=await db.Set<SystemEmailTemplate>().SingleOrDefaultAsync(t=>t.Code==code&&t.CompanyId==company);
        if(h==null){h=new(){Code=code,CompanyId=company,UpdatedBy=actor,UpdatedAt=DateTimeOffset.UtcNow};db.Add(h);await db.SaveChangesAsync();}
        var d=EmailTemplateCatalog.Find(code);var n=(await db.Set<SystemEmailTemplateVersion>().Where(v=>v.TemplateId==h.Id).MaxAsync(v=>(int?)v.VersionNo)??0)+1;
        var v=new SystemEmailTemplateVersion{TemplateId=h.Id,VersionNo=n,Subject=subject,Body=d.Body,CreatedBy=actor,CreatedAt=DateTimeOffset.UtcNow};db.Add(v);await db.SaveChangesAsync();
        h.PublishedVersionId=v.Id;await db.SaveChangesAsync();return v.Id;
    }
    [Fact]
    public async Task Company_email_resolution_isolated_overrides_global_default_and_pins_survive_revert()
    {
        await EmailSchemaAsync();var s=await SeedAsync();await using var db=fixture.NewScopedContext(s.Company);var r=EmailTemplateTestSetup.Renderer(db);const string code="NOTIFICATION_ASSETS_UPDATE";
        var sample=EmailTemplateCatalog.Sample(EmailTemplateCatalog.Find(code));
        var defaultPin=await r.PinAsync("NOTIFICATION_GENERAL_REMINDER",s.Company);Assert.Null(defaultPin.VersionId);Assert.NotNull(defaultPin.DefaultBody);
        var global=await PublishDirect(db,s.User,code,null,"Global assets");
        Assert.Equal("Global assets",(await r.RenderAsync(code,sample,companyId:s.Company)).Subject);
        var a=await PublishDirect(db,s.User,code,s.Company,"Company A assets");var b=await PublishDirect(db,s.User,code,s.OtherCompany,"Company B assets");
        Assert.Equal(a,await r.PublishedVersionAsync(code,companyId:s.Company));Assert.Equal(b,await r.PublishedVersionAsync(code,companyId:s.OtherCompany));
        Assert.Equal("Company A assets",(await r.RenderAsync(code,sample,companyId:s.Company)).Subject);
        Assert.Equal("Company B assets",(await r.RenderAsync(code,sample,companyId:s.OtherCompany)).Subject);
        Assert.Equal("Global assets",(await r.RenderAsync(code,sample)).Subject);
        var h=await db.Set<SystemEmailTemplate>().SingleAsync(t=>t.Code==code&&t.CompanyId==s.Company);h.PublishedVersionId=null;await db.SaveChangesAsync();
        Assert.Equal(global,await r.PublishedVersionAsync(code,companyId:s.Company));
        Assert.Equal("Company A assets",(await r.RenderPinnedAsync(code,a,sample,companyId:s.Company)).Subject);
        await Assert.ThrowsAsync<EmailTemplateRuleException>(()=>r.RenderPinnedAsync(code,b,sample,companyId:s.Company));
        var fallback=await r.RenderPinnedAsync("NOTIFICATION_GENERAL_REMINDER",null,EmailTemplateCatalog.Sample(EmailTemplateCatalog.Find("NOTIFICATION_GENERAL_REMINDER")),companyId:s.Company,defaultSubject:"Queued built-in wording",defaultBody:defaultPin.DefaultBody);
        Assert.Equal("Queued built-in wording",fallback.Subject);
        var unused=Company("UNUSED");db.Add(unused);await db.SaveChangesAsync();
        var unique=await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.system_email_templates SET company_id={unused.Id} WHERE id={h.Id}"));Assert.Equal(56207,unique.Number);
    }
    [Fact]
    public async Task Company_editor_enforces_active_company_versions_permissions_validation_revert_and_audit()
    {
        await EmailSchemaAsync();var s=await SeedAsync();var http=Http(s.User,s.Company);await using var db=fixture.NewScopedContext(s.Company,http);
        var m=await db.Modules.SingleAsync(m=>m.ModuleCode=="EMAIL_TEMPLATES_COMPANY");
        var grant=new RoleModulePermission{RoleId=s.Role,ModuleId=m.Id,CompanyId=s.Company,CanView=true,CanEdit=true};db.Add(grant);await db.SaveChangesAsync();
        var r=EmailTemplateTestSetup.Renderer(db);var admin=new EmailTemplateAdminService(db,Navigation(db,http),http,EmailMessaging(db,new EphemeralDataProtectionProvider(),r));
        const string code="PASSWORD_RESET";await PublishDirect(db,s.User,code,null,"Global reset reference");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>admin.ReadAsync(code));
        var input=new EmailTemplateInput{Code=code};await admin.SaveAsync("customize",input,companyScope:true);
        var state=await admin.ReadAsync(code,companyScope:true);Assert.Equal("Global reset reference",state.Draft!.Subject);Assert.Null(state.Published);
        input.Version=Convert.ToBase64String(state.Head!.RowVersion);input.Reason="Company approval";
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>admin.SaveAsync("publish",input,companyScope:true));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>admin.SaveAsync("revert",input,companyScope:true));
        grant=await db.RoleModulePermissions.SingleAsync(p=>p.RoleId==s.Role&&p.ModuleId==m.Id&&p.CompanyId==s.Company);grant.CanApprove=true;await db.SaveChangesAsync();
        http.HttpContext!.Items.Clear();
        input.Subject="Company reset";input.Body="missing link";await Assert.ThrowsAsync<EmailTemplateRuleException>(()=>admin.SaveAsync("draft",input,companyScope:true));
        input.Body="{{ActionLink}}\n{{ActionLink}}";await Assert.ThrowsAsync<EmailTemplateRuleException>(()=>admin.SaveAsync("draft",input,companyScope:true));
        await admin.SaveAsync("publish",input,companyScope:true);state=await admin.ReadAsync(code,companyScope:true);Assert.NotNull(state.Published);
        var old=input.Version;input.Version=Convert.ToBase64String(state.Head!.RowVersion);await admin.SaveAsync("revert",input,companyScope:true);
        state=await admin.ReadAsync(code,companyScope:true);Assert.Null(state.Published);Assert.Null(state.Draft);Assert.NotEmpty(state.History);
        input.Version=old;input.Subject="stale";input.Body=EmailTemplateCatalog.Find(code).Body;await Assert.ThrowsAsync<EmailTemplateRuleException>(()=>admin.SaveAsync("draft",input,companyScope:true));
        var other=await PublishDirect(db,s.User,code,s.OtherCompany,"Private other reset");state=await admin.ReadAsync(code,companyScope:true);
        input.Version=Convert.ToBase64String(state.Head!.RowVersion);input.SourceVersionId=other;await Assert.ThrowsAsync<EmailTemplateRuleException>(()=>admin.SaveAsync("rollback",input,companyScope:true));
        await admin.SaveAsync("restore",input,companyScope:true);state=await admin.ReadAsync(code,companyScope:true);Assert.True(state.Draft!.UsesDefault);Assert.Null(state.Published);
        input.Version=Convert.ToBase64String(state.Head!.RowVersion);input.SourceVersionId=state.History.Last().Id;await admin.SaveAsync("rollback",input,companyScope:true);
        Assert.Equal("Global reset reference",(await admin.ReadAsync(code,companyScope:true)).Draft!.Subject);
        Assert.All(await admin.ListAsync(companyScope:true),t=>Assert.Equal(s.Company,t.CompanyId));
        var logs=await db.AuditLogs.Where(a=>a.EntityType=="CompanyEmailTemplate"&&a.UserId==s.User).ToListAsync();Assert.Contains(logs,l=>l.ActionDescription.EndsWith("revert"));Assert.All(logs,l=>Assert.Equal(s.Company,l.CompanyId));
        // Revocation is enforced by the service, even with an existing authenticated identity.
        grant=await db.RoleModulePermissions.SingleAsync(p=>p.RoleId==s.Role&&p.ModuleId==m.Id&&p.CompanyId==s.Company);grant.CanView=false;await db.SaveChangesAsync();
        http.HttpContext!.Items.Clear();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>admin.ReadAsync(code,companyScope:true));
        await using var disabled=fixture.NewContext();
        var disabledAdmin=new EmailTemplateAdminService(disabled,Navigation(disabled,http),http,EmailMessaging(disabled,new EphemeralDataProtectionProvider(),EmailTemplateTestSetup.Renderer(disabled)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>disabledAdmin.AccessAsync(companyScope:true));
        Assert.Null(await Navigation(disabled,http).GetModuleAccessAsync(http.HttpContext!.User,EmailTemplateAdminService.CompanySlug));
        Assert.False(ModuleCatalogPolicy.IsVisibleInSetup("EMAIL_TEMPLATES_COMPANY",false));
        var globalModule=await db.Modules.SingleAsync(m=>m.ModuleCode=="EMAIL_TEMPLATES");
        db.PlatformUserRoles.Add(new PlatformUserRole{UserId=s.User,RoleId=s.Role,ValidFrom=Today.AddDays(-1)});
        db.Add(new RoleModulePermission{RoleId=s.Role,ModuleId=globalModule.Id,CanView=true,CanEdit=true,CanApprove=true});await db.SaveChangesAsync();
        http.HttpContext!.Items.Clear();
        Assert.All(await admin.ListAsync(),h=>Assert.Null(h.CompanyId));
        var globalState=await admin.ReadAsync(code);var globalInput=new EmailTemplateInput{Code=code,Subject="Platform authorized wording",Body=globalState.Definition.Body,Version=Convert.ToBase64String(globalState.Head!.RowVersion),Reason="Platform fixture publication"};
        await admin.SaveAsync("draft",globalInput);globalState=await admin.ReadAsync(code);globalInput.Version=Convert.ToBase64String(globalState.Head!.RowVersion);await admin.SaveAsync("publish",globalInput);
        Assert.Equal("Platform authorized wording",(await admin.ReadAsync(code)).Published!.Subject);
        globalInput.Version=Convert.ToBase64String((await admin.ReadAsync(code)).Head!.RowVersion);globalInput.SourceVersionId=other;
        await Assert.ThrowsAsync<EmailTemplateRuleException>(()=>admin.SaveAsync("rollback",globalInput));
    }
    [Fact]
    public async Task Recruitment_and_password_and_welcome_callers_resolve_the_correct_company_and_save_snapshots()
    {
        await EmailSchemaAsync();var s=await SeedAsync();await using var db=fixture.NewScopedContext(s.Company);var r=EmailTemplateTestSetup.Renderer(db);var protection=new EphemeralDataProtectionProvider();var messaging=EmailMessaging(db,protection,r);
        await PublishDirect(db,s.User,"APPLICATION_RECEIVED",s.Company,"Application company A");await PublishDirect(db,s.User,"APPLICATION_RECEIVED",s.OtherCompany,"Application company B");
        var key="email-company-"+Guid.NewGuid();await messaging.QueueAsync(s.OtherCompany,null,"APPLICATION_RECEIVED",key,new("candidate@example.invalid","old","old"),default);await db.SaveChangesAsync();
        var queued=await db.Set<RecruitmentEmail>().AsNoTracking().SingleAsync(m=>m.DeduplicationKey==key);
        RecruitmentMail Decode(RecruitmentEmail mail)=>JsonSerializer.Deserialize<RecruitmentMail>(protection.CreateProtector("Recruitment.Email.v1").Unprotect(mail.Payload))!;
        var pinned=Decode(queued);Assert.Equal("Application company B",pinned.Subject);Assert.NotNull(pinned.TemplateVersionId);
        await PublishDirect(db,s.User,"APPLICATION_RECEIVED",s.OtherCompany,"Later wording");Assert.Equal("Application company B",Decode(queued).Subject);
        foreach(var code in new[]{"PASSWORD_RESET","PASSWORD_SETUP","WELCOME"}) {await PublishDirect(db,s.User,code,s.Company,"Home "+code);await PublishDirect(db,s.User,code,s.OtherCompany,"Wrong workspace "+code);}
        var sender=new RecordingEmailSender();var resets=new PasswordResetService(db,SqlServerFixture.Hasher,Options.Create(new AuthenticationOptions()));
        var settings=new RecruitmentSettings(db,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Recruitment:PublicBaseUrl","https://hrms.example.invalid"}}).Build());
        var links=new PasswordLinkService(db,resets,sender,settings,NullLogger<PasswordLinkService>.Instance,r);var user=await db.Users.SingleAsync(u=>u.Id==s.User);
        await links.SendResetLinkAsync(user.Email,null,default);Assert.Equal("Home PASSWORD_RESET",sender.Messages.Last().Subject);
        Assert.Equal(SetupLinkResult.Sent,await links.SendSetupLinkAsync(s.User,default));Assert.Equal("Home PASSWORD_SETUP",sender.Messages.Last().Subject);
        await messaging.WelcomeAsync(s.OtherCompany,987654,s.User,null,default);await db.SaveChangesAsync();var welcome=await db.Set<RecruitmentEmail>().SingleAsync(m=>m.DeduplicationKey=="welcome:987654");Assert.Equal("Home WELCOME",Decode(welcome).Subject);
    }
    [Fact]
    public async Task Company_email_migration_gated_idempotent_does_not_reseed_revoked_rights_or_create_overrides()
    {
        await EmailSchemaAsync();await using var db=fixture.NewContext();await db.Database.OpenConnectionAsync();
        var sql=await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/137_CompanyEmailTemplates.sql"));
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCompanyEmailTemplates',@value=0;");
        Assert.Equal(56201,(await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRawAsync(sql))).Number);
        var removed=await db.RoleModulePermissions.FirstAsync(p=>db.Modules.Any(m=>m.Id==p.ModuleId&&m.ModuleCode=="EMAIL_TEMPLATES_COMPANY"));db.Remove(removed);await db.SaveChangesAsync();
        var before=await db.Set<SystemEmailTemplate>().CountAsync();var versions=await db.Set<SystemEmailTemplateVersion>().CountAsync();var grants=await db.RoleModulePermissions.CountAsync();
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCompanyEmailTemplates',@value=1;");await db.Database.ExecuteSqlRawAsync(sql);await db.Database.ExecuteSqlRawAsync(sql);
        Assert.Equal(before,await db.Set<SystemEmailTemplate>().CountAsync());Assert.Equal(versions,await db.Set<SystemEmailTemplateVersion>().CountAsync());Assert.Equal(grants,await db.RoleModulePermissions.CountAsync());
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/138_VerifyCompanyEmailTemplates.sql")));
    }
    [Fact]
    public async Task Company_email_can_read_global_images_but_can_only_delete_its_own_images()
    {
        await EmailSchemaAsync();var s=await SeedAsync();var http=Http(s.User,s.Company);await using var db=fixture.NewScopedContext(s.Company,http);
        var m=await db.Modules.SingleAsync(m=>m.ModuleCode=="EMAIL_TEMPLATES_COMPANY");
        db.Add(new RoleModulePermission{RoleId=s.Role,ModuleId=m.Id,CompanyId=s.Company,CanView=true,CanEdit=true});await db.SaveChangesAsync();
        var protection=new EphemeralDataProtectionProvider();var r=new EmailTemplateRenderer(db,NullLogger<EmailTemplateRenderer>.Instance,protection);
        var admin=new EmailTemplateAdminService(db,Navigation(db,http),http,EmailMessaging(db,protection,r),r,protection);
        var raw=PictureFixture.Bytes(32,32);
        var globalId=Guid.NewGuid();var otherId=Guid.NewGuid();
        db.AddRange(
            new SystemEmailTemplateImage{Id=globalId,CompanyId=null,FileName="global-logo.png",ContentType="image/png",Content=protection.CreateProtector("HRMS.EmailTemplateImages.v1",globalId.ToString("N")).Protect(raw),Width=32,Height=32,CreatedAt=DateTimeOffset.UtcNow,CreatedBy=s.User},
            new SystemEmailTemplateImage{Id=otherId,CompanyId=s.OtherCompany,FileName="other-logo.png",ContentType="image/png",Content=protection.CreateProtector("HRMS.EmailTemplateImages.v1",otherId.ToString("N")).Protect(raw),Width=32,Height=32,CreatedAt=DateTimeOffset.UtcNow,CreatedBy=s.User});
        await db.SaveChangesAsync();
        await using var ms=new MemoryStream(raw);
        var coFile=new Microsoft.AspNetCore.Http.FormFile(ms,0,raw.Length,"file","company-logo.png"){Headers=new Microsoft.AspNetCore.Http.HeaderDictionary(),ContentType="image/png"};
        var uploaded=await admin.UploadImageAsync(coFile,companyScope:true);
        var listed=await admin.ListImagesAsync(companyScope:true);
        Assert.Contains(listed,x=>x.Id==globalId&&x.IsGlobal&&!x.CanDelete);
        Assert.Contains(listed,x=>x.Id==uploaded.Id&&!x.IsGlobal&&x.CanDelete);
        Assert.DoesNotContain(listed,x=>x.Id==otherId);
        await Assert.ThrowsAsync<EmailTemplateRuleException>(()=>admin.DeleteImageAsync(otherId,companyScope:true));
        await Assert.ThrowsAsync<EmailTemplateRuleException>(()=>admin.DeleteImageAsync(globalId,companyScope:true));
        await admin.DeleteImageAsync(uploaded.Id,companyScope:true);
        Assert.True(await db.Set<SystemEmailTemplateImage>().AnyAsync(x=>x.Id==globalId));
        Assert.False(await db.Set<SystemEmailTemplateImage>().AnyAsync(x=>x.Id==uploaded.Id));
    }
}
