using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class EmailTemplateMigrationTests(SqlServerFixture fixture):IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Migration_is_gated_idempotent_preserves_grants_and_enforces_real_immutable_history_and_owner_constraints()
    {
        await using var db=fixture.NewContext();
        Assert.Empty(await db.Set<SystemEmailTemplate>().ToListAsync());
        // Only remove the two empty template tables/relationships in this owned disposable database.
        await db.Database.ExecuteSqlRawAsync("""
          DECLARE @drop nvarchar(max)=N'';
          SELECT @drop+=N'ALTER TABLE '+QUOTENAME(OBJECT_SCHEMA_NAME(parent_object_id))+N'.'+QUOTENAME(OBJECT_NAME(parent_object_id))+N' DROP CONSTRAINT '+QUOTENAME(name)+N';'
          FROM sys.foreign_keys WHERE parent_object_id IN(OBJECT_ID('dbo.system_email_templates'),OBJECT_ID('dbo.system_email_template_versions')) OR referenced_object_id IN(OBJECT_ID('dbo.system_email_templates'),OBJECT_ID('dbo.system_email_template_versions'));
          EXEC sp_executesql @drop;
          DROP TABLE dbo.system_email_template_versions;
          DROP TABLE dbo.system_email_templates;
          DROP INDEX IX_notification_delivery_outbox_EmailTemplateVersionId ON dbo.notification_delivery_outbox;
          ALTER TABLE dbo.notification_delivery_outbox DROP COLUMN EmailTemplateKey,EmailTemplateVersionId;
          """);
        var co=ModuleAuditTestSetup.Company();db.Add(co);await db.SaveChangesAsync();
        var parent=new Module{ModuleCode="SYSTEM",ModuleName="System Setup",ModuleType="GROUP",IsActive=true};db.Add(parent);await db.SaveChangesAsync();
        db.Add(new RoleModulePermission{CompanyId=null,RoleId=999,ModuleId=parent.Id,CanView=true});
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("INSERT dbo.notification_delivery_outbox(RecipientId,Channel,Status,Attempts,NextAttemptAt) VALUES(999,'EMAIL','PENDING',0,SYSDATETIMEOFFSET());");
        var grants=await db.RoleModulePermissions.CountAsync();var emails=await db.Set<RecruitmentEmail>().CountAsync();var audit=await db.AuditLogs.CountAsync();
        var sql=await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/123_SystemEmailTemplates.sql"));
        await db.Database.OpenConnectionAsync();Assert.Equal(55700,(await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync(sql))).Number);
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveSystemEmailTemplates',@value=1;");
        await db.Database.ExecuteSqlRawAsync(sql);await db.Database.ExecuteSqlRawAsync(sql);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/124_VerifySystemEmailTemplates.sql")));
        Assert.Equal(grants,await db.RoleModulePermissions.CountAsync());Assert.Equal(emails,await db.Set<RecruitmentEmail>().CountAsync());Assert.Equal(audit,await db.AuditLogs.CountAsync());
        Assert.Null((await db.NotificationDeliveries.AsNoTracking().SingleAsync()).EmailTemplateKey);
        // This test targets 123's original schema. Supply the additive column expected by the
        // current application; full 137 upgrade/constraints are covered by CompanyEmailTemplateTests.
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.system_email_templates ADD company_id bigint NULL;");
        var b=await EmailTemplateTests.Services(db,co.Id);
        await b.Admin.SaveAsync("draft",await EmailTemplateTests.Input(b,"PASSWORD_RESET"));await b.Admin.SaveAsync("publish",await EmailTemplateTests.Input(b,"PASSWORD_RESET"));
        await b.Admin.SaveAsync("restore",await EmailTemplateTests.Input(b,"PASSWORD_RESET"));
        await b.Admin.SaveAsync("draft",await EmailTemplateTests.Input(b,"PASSWORD_SETUP"));
        var first=await b.Admin.ReadAsync("PASSWORD_RESET");var other=await b.Admin.ReadAsync("PASSWORD_SETUP");
        var immutable=await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.system_email_template_versions SET subject=N'forbidden' WHERE id={first.Published!.Id}"));Assert.Equal(55710,immutable.Number);
        var ownership=await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.system_email_templates SET published_version_id={other.Draft!.Id} WHERE id={first.Head!.Id}"));Assert.Equal(55712,ownership.Number);
        Assert.Equal(first.Published!.Id,(await b.Admin.ReadAsync("PASSWORD_RESET")).Published!.Id);
        var module=await db.Modules.SingleAsync(m=>m.ModuleCode=="EMAIL_TEMPLATES");module.DeletedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync();
        Assert.Equal(55705,(await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync(sql))).Number);
    }
}
