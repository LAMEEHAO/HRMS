using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace HRMS.Tests;
public sealed partial class CompanyScopedAuthorizationTests
{
    [Fact]
    public async Task Kpi_cycle_retains_retired_template_refreshes_tasks_and_audits_identifiers()
    {
        var s=await KpiSeed();var ids=await KpiAssign(s);await using var db=fixture.NewScopedContext(s.Company);
        var hr=KpiService(db,s.HrUser,s.Company,out _);
        var ev=await db.NotificationEvents.FirstAsync(e=>e.EntityType==nameof(Appraisal)&&e.EntityId==ids.Appraisal);
        var notification=new NotificationRecipient{EventId=ev.Id,UserId=s.EmployeeUser,CompanyId=s.Company,DeduplicationKey=Guid.NewGuid().ToString(),Category="appraisal",Kind="TASK",Title="Synthetic",ModuleSlug="my-appraisal",EntityType=nameof(Appraisal),EntityId=ids.Appraisal,State="1:GOAL_DRAFT",RequiresAction=true,DueAt=DateTimeOffset.UtcNow,CreatedAt=DateTimeOffset.UtcNow,ReminderCount=2};
        db.Add(notification);await db.SaveChangesAsync();var notificationId=notification.Id;
        var version=await db.Set<AppraisalFormVersion>().AsNoTracking().SingleAsync(v=>v.Id==ids.Template);
        await hr.ExecuteAsync("appraisal-cycles","retire-template",new(){Id=version.Id,Version=Convert.ToBase64String(version.RowVersion),Reason="Retire for future cycles"});
        var cycle=await db.Set<AppraisalCycle>().AsNoTracking().SingleAsync(c=>c.Id==ids.Cycle);
        var edit=new AppraisalEdit{Id=cycle.Id,Version=Convert.ToBase64String(cycle.RowVersion),Code=cycle.CycleCode+"-EDIT",Name=cycle.CycleName,TemplateVersionId=ids.Template,PeriodStart=cycle.PeriodStart,PeriodEnd=cycle.PeriodEnd,GoalsDue=Today.AddDays(4),SelfDue=Today.AddDays(30),ManagerDue=Today.AddDays(35),FinalizationDue=Today.AddDays(40),Reason="Extend goal deadline"};
        await hr.ExecuteAsync("appraisal-cycles","save-cycle",edit);
        var saved=await db.NotificationRecipients.AsNoTracking().SingleAsync(n=>n.Id==notificationId);
        var zone=CompanyTimeService.Resolve(await db.Companies.Where(c=>c.Id==s.Company).Select(c=>c.Timezone).SingleAsync());
        Assert.Equal(new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(edit.GoalsDue.ToDateTime(new TimeOnly(23,59,59),DateTimeKind.Unspecified),zone)),saved.DueAt);Assert.Equal(0,saved.ReminderCount);
        var audit=await db.AuditLogs.AsNoTracking().Where(a=>a.EntityType=="AppraisalCycle"&&a.EntityId==ids.Cycle).OrderByDescending(a=>a.Id).FirstAsync();
        Assert.Contains("TemplateVersionId",audit.MetadataJson);Assert.Contains(edit.Code!,audit.MetadataJson);Assert.Contains(cycle.CycleCode,audit.MetadataJson);
        edit.Id=0;edit.Code=Guid.NewGuid().ToString();
        await Assert.ThrowsAsync<AppraisalRuleException>(()=>hr.ExecuteAsync("appraisal-cycles","save-cycle",edit));
    }
    [Fact]
    public async Task Kpi_bulk_assignment_is_atomic_independent_and_lists_only_authorized_reviewers()
    {
        var s=await KpiSeed();var ids=await KpiAssign(s);await using var db=fixture.NewScopedContext(s.Company);var hr=KpiService(db,s.HrUser,s.Company,out _);
        var allowed=await hr.ReviewerIdsAsync("appraisal-cycles");Assert.Contains(s.Manager,allowed);
        var c=await db.Set<AppraisalCycle>().AsNoTracking().SingleAsync(c=>c.Id==ids.Cycle);
        var batch=new AppraisalEdit{CycleId=c.Id,Version=Convert.ToBase64String(c.RowVersion),EmployeeIds=[s.Hr,long.MaxValue],ReviewerId=s.Manager};
        await Assert.ThrowsAsync<AppraisalRuleException>(()=>hr.ExecuteAsync("appraisal-cycles","assign-many",batch));
        Assert.False(await db.Set<Appraisal>().AnyAsync(a=>a.AppraisalCycleId==c.Id&&a.EmployeeId==s.Hr));
        batch.EmployeeIds=[s.Manager];await Assert.ThrowsAsync<AppraisalRuleException>(()=>hr.ExecuteAsync("appraisal-cycles","assign-many",batch));
        var extra=new Employee{CompanyId=s.Company,EmployeeNo=Guid.NewGuid().ToString(),FullName="Second batch employee",IsActive=true};db.Add(extra);await db.SaveChangesAsync();
        db.Add(new UserAccount{EmployeeId=extra.Id,Email=Guid.NewGuid()+"@example.invalid",PasswordHash="not-used",IsActive=true});await db.SaveChangesAsync();
        batch.EmployeeIds=[s.Hr,extra.Id];await hr.ExecuteAsync("appraisal-cycles","assign-many",batch);
        Assert.Equal(3,await db.Set<Appraisal>().CountAsync(a=>a.AppraisalCycleId==c.Id));
        var action=await db.ModuleActions.Where(a=>a.ActionCode=="appraisal.manager.submit").Select(a=>a.Id).ToArrayAsync();
        await db.RoleModuleActionPermissions.Where(p=>p.CompanyId==s.Company&&p.RoleId==s.Role&&action.Contains(p.ModuleActionId)).ExecuteUpdateAsync(u=>u.SetProperty(p=>p.IsAllowed,false));
        Assert.Empty(await hr.ReviewerIdsAsync("appraisal-cycles"));
    }
    [Fact]
    public async Task Kpi_old_cycle_can_be_selected_beyond_the_recent_cycle_limit()
    {
        var s=await KpiSeed();var ids=await KpiAssign(s);await using var db=fixture.NewScopedContext(s.Company);var hr=KpiService(db,s.HrUser,s.Company,out _);
        var original=await db.Set<AppraisalCycle>().SingleAsync(c=>c.Id==ids.Cycle);original.PeriodStart=Today.AddYears(-5);
        for(var n=0;n<101;n++)db.Add(new AppraisalCycle{CompanyId=s.Company,CycleCode=Guid.NewGuid().ToString(),CycleName="Synthetic newer cycle",PeriodStart=Today,PeriodEnd=Today.AddDays(30),StatusId=original.StatusId,WorkflowVersion=2,WorkflowState="DRAFT",TemplateVersionId=ids.Template});
        await db.SaveChangesAsync();Assert.DoesNotContain(await hr.CycleRowsAsync("appraisal-cycles"),r=>r.Cycle.Id==ids.Cycle);
        Assert.Contains(await hr.CycleRowsAsync("appraisal-cycles",default,ids.Cycle),r=>r.Cycle.Id==ids.Cycle);
        var other=KpiService(db,s.HrUser,s.OtherCompany,out _);await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>other.CycleRowsAsync("appraisal-cycles",default,ids.Cycle));
    }
}
