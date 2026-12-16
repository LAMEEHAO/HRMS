using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;
namespace HRMS.Tests;

public sealed partial class CompanyScopedAuthorizationTests
{
    [Fact]
    public async Task Kpi_notifications_reuse_outbox_dedupe_company_template_pinning_and_current_record_permissions()
    {
        var s=await KpiSeed();var ids=await KpiAgreed(s);await using var db=fixture.NewScopedContext(s.Company);
        var http=Http(s.HrUser,s.Company);var nav=Navigation(db,http);var access=new NotificationAccess(db,nav,new CompanyContextService(db));
        var renderer=EmailTemplateTestSetup.Renderer(db);
        var companyVersion=await PublishDirect(db,s.HrUser,"NOTIFICATION_KPI_APPRAISAL_SELF_ASSESSMENT",s.Company,"Fictional company appraisal update");
        await PublishDirect(db,s.HrUser,"NOTIFICATION_KPI_APPRAISAL_SELF_ASSESSMENT",s.OtherCompany,"Other company wording");
        var router=new NotificationRouter(db,access,Options.Create(new NotificationOptions()),renderer);
        var e=await db.NotificationEvents.AsNoTracking().Where(e=>e.EntityType==nameof(Appraisal)&&e.EntityId==ids.Appraisal&&e.State=="1:SELF_ASSESSMENT").SingleAsync();
        await router.RouteAsync(e,default);await db.SaveChangesAsync();await router.RouteAsync(e,default);await db.SaveChangesAsync();
        var recipients=await db.NotificationRecipients.Where(r=>r.EntityType==nameof(Appraisal)&&r.EntityId==ids.Appraisal).ToListAsync();var r=Assert.Single(recipients);Assert.Equal(s.EmployeeUser,r.UserId);Assert.Equal(s.Company,r.CompanyId);Assert.Equal("appraisal",r.Category);
        Assert.DoesNotContain("score",r.Summary,StringComparison.OrdinalIgnoreCase);Assert.DoesNotContain("PRIVATE",r.Summary);
        var email=await db.NotificationDeliveries.SingleAsync(d=>d.RecipientId==r.Id&&d.Channel=="EMAIL");Assert.Equal(companyVersion,email.EmailTemplateVersionId);Assert.Equal("NOTIFICATION_KPI_APPRAISAL_SELF_ASSESSMENT",email.EmailTemplateKey);
        await PublishDirect(db,s.HrUser,"NOTIFICATION_KPI_APPRAISAL_SELF_ASSESSMENT",s.Company,"Later wording");Assert.Equal(companyVersion,(await db.NotificationDeliveries.AsNoTracking().SingleAsync(d=>d.Id==email.Id)).EmailTemplateVersionId);
        Assert.True(await access.CanViewAsync(r,default));Assert.True(await access.IsOpenAsync(r,default));Assert.Contains("/appraisal/my-appraisal?Mode=view&Id=",NotificationAccess.RecordUrl(r,"kpi-tester"));
        var module=await db.Modules.SingleAsync(m=>m.RouteSlug==r.ModuleSlug);var action=await db.ModuleActions.SingleAsync(a=>a.ModuleId==module.Id&&a.ActionCode=="appraisal.self.submit");
        await db.RoleModuleActionPermissions.Where(p=>p.RoleId==s.Role&&p.CompanyId==s.Company&&p.ModuleActionId==action.Id).ExecuteUpdateAsync(set=>set.SetProperty(p=>p.IsAllowed,false));
        http.HttpContext = Http(s.HrUser, s.Company).HttpContext;
        access.Reset();
        Assert.False(await access.IsOpenAsync(r,default));r.CompanyId=s.OtherCompany;access.Reset();Assert.False(await access.CanViewAsync(r,default));
    }
}
