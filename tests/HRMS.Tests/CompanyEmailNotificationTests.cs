using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;
public sealed partial class NotificationTests
{
    [Fact]
    public async Task Notification_router_and_reminder_worker_pin_recipient_company_and_deliver_original_wording()
    {
        await using var db=fixture.NewContext(true);var s=await Seed(db);
        async Task<long> Publish(string code,long? company,string subject)
        {
            var h=await db.Set<SystemEmailTemplate>().SingleOrDefaultAsync(t=>t.Code==code&&t.CompanyId==company);
            if(h==null){h=new(){Code=code,CompanyId=company,UpdatedBy=s.First,UpdatedAt=DateTimeOffset.UtcNow};db.Add(h);await db.SaveChangesAsync();}
            var v=new SystemEmailTemplateVersion{TemplateId=h.Id,VersionNo=(await db.Set<SystemEmailTemplateVersion>().Where(v=>v.TemplateId==h.Id).MaxAsync(v=>(int?)v.VersionNo)??0)+1,Subject=subject,Body=EmailTemplateCatalog.Find(code).Body,CreatedBy=s.First,CreatedAt=DateTimeOffset.UtcNow};
            db.Add(v);await db.SaveChangesAsync();h.PublishedVersionId=v.Id;await db.SaveChangesAsync();return v.Id;
        }
        await Publish("NOTIFICATION_LEAVE_UPDATE",null,"Global leave");
        var pin=await Publish("NOTIFICATION_LEAVE_UPDATE",s.Company,"Company leave at queue time");
        var reminder=await Publish("NOTIFICATION_LEAVE_REMINDER",s.Company,"Company reminder at queue time");
        var leave=new LeaveApplication{UserId=s.Requester.ToString(),ApproverUserId=s.First.ToString()};db.Add(leave);await db.SaveChangesAsync();var services=Services(db);
        await services.Processor.ProcessAsync(default,deliverEmail:false);
        var row=await db.NotificationRecipients.SingleAsync(r=>r.EntityId==leave.Id&&r.EntityType==nameof(LeaveApplication)&&r.UserId==s.First);
        var queued=await db.NotificationDeliveries.SingleAsync(d=>d.RecipientId==row.Id&&d.Channel=="EMAIL");Assert.Equal(pin,queued.EmailTemplateVersionId);
        row.DueAt=DateTimeOffset.UtcNow.AddHours(-2);row.CreatedAt=DateTimeOffset.UtcNow.AddHours(-3);await db.SaveChangesAsync();
        await services.Processor.ProcessAsync(default,deliverEmail:false);
        Assert.Equal(reminder,(await db.NotificationDeliveries.SingleAsync(d=>d.RecipientId==row.Id&&d.Channel=="REMINDER1")).EmailTemplateVersionId);
        await Publish("NOTIFICATION_LEAVE_UPDATE",s.Company,"Later update");await Publish("NOTIFICATION_LEAVE_REMINDER",s.Company,"Later reminder");
        await services.Processor.DeliverEmailsAsync(default);
        Assert.Contains(services.Mail.Messages,m=>m.Subject=="Company leave at queue time");Assert.Contains(services.Mail.Messages,m=>m.Subject=="Company reminder at queue time");Assert.DoesNotContain(services.Mail.Messages,m=>m.Subject.StartsWith("Later"));
    }
    [Fact]
    public async Task Notification_builtin_fallback_is_saved_in_queue_instead_of_resolved_again()
    {
        await using var db=fixture.NewContext(true);var s=await Seed(db);var leave=new LeaveApplication{UserId=s.Requester.ToString(),ApproverUserId=s.First.ToString()};db.Add(leave);await db.SaveChangesAsync();
        var services=Services(db);await services.Processor.ProcessAsync(default,deliverEmail:false);
        var deliveries=await db.NotificationDeliveries.Where(d=>d.Channel=="EMAIL"&&db.NotificationRecipients.Any(r=>r.Id==d.RecipientId&&r.EntityId==leave.Id&&r.EntityType==nameof(LeaveApplication))).ToListAsync();Assert.NotEmpty(deliveries);
        // The previous test may have a global publication; choose a fresh category explicitly via PinAsync too.
        var p=await EmailTemplateTestSetup.Renderer(db).PinAsync("NOTIFICATION_GENERAL_UPDATE",s.Company);Assert.Null(p.VersionId);Assert.Equal(EmailTemplateCatalog.Find("NOTIFICATION_GENERAL_UPDATE").Body,p.DefaultBody);
        Assert.All(deliveries,d=>Assert.True(d.EmailTemplateVersionId!=null || (d.EmailTemplateDefaultSubject!=null&&d.EmailTemplateDefaultBody!=null)));
    }
}
