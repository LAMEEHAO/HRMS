using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Options;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Services;

public sealed class RecruitmentReminderWorker(IServiceScopeFactory scopes,ILogger<RecruitmentReminderWorker> log,IOptions<NotificationOptions>? notificationOptions=null):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Reminder maintenance can begin after the host starts accepting requests.
        // The remote SQL connection must not sit on the critical startup path.
        await Task.Yield();
        while(!ct.IsCancellationRequested)
        {
            try
            {
                using var scope=scopes.CreateScope();var db=scope.ServiceProvider.GetRequiredService<HrmsDbContext>();
                var messaging=scope.ServiceProvider.GetRequiredService<RecruitmentMessaging>();var clock=scope.ServiceProvider.GetRequiredService<ICompanyTimeService>();
                var rows=await (from i in db.Set<ApplicationInterview>().AsNoTracking() join a in db.Set<JobApplication>().AsNoTracking() on i.ApplicationId equals a.Id
                    where i.DeletedAt==null&&i.ArchivedAt==null&&a.DeletedAt==null&&a.ArchivedAt==null&&i.FeedbackLockedAt==null&&i.DecisionDueDate!=null
                    &&i.OnHoldAt==null&&i.EvaluationsReleasedAt!=null&&db.ReferenceValues.Any(r=>r.Id==i.StatusId&&r.ValueCode=="COMPLETED")
                    &&db.Set<ApplicationInterviewer>().Any(p=>p.InterviewId==i.Id&&p.DeletedAt==null)
                    &&!db.Set<ApplicationInterviewer>().Any(p=>p.InterviewId==i.Id&&p.DeletedAt==null&&p.WaivedAt==null
                        &&!db.Set<InterviewFeedback>().Any(f=>f.InterviewId==i.Id&&f.InterviewerEmployeeId==p.InterviewerEmployeeId&&f.DeletedAt==null&&f.SubmittedAt!=null))
                    &&db.ReferenceValues.Any(r=>r.Id==a.StatusId&&r.ValueCode=="INTERVIEW") orderby i.DecisionDueDate,i.Id select new{i,a}).Take(1000).ToListAsync(ct);
                foreach(var row in rows)
                {
                    var today=await clock.GetTodayForCompanyAsync(row.a.AppliedCompanyId,ct);
                    if(row.i.DecisionDueDate>=today)continue;
                    await db.Database.CreateExecutionStrategy().ExecuteAsync(async()=>
                    {
                        await using var transaction=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
                        var prefix=$"overdue:{row.i.Id}:";
                        if(await db.Set<RecruitmentEmail>().CountAsync(m=>m.DeduplicationKey.StartsWith(prefix)&&m.DeletedAt==null&&m.Status!="CANCELLED",ct)
                            >=Math.Clamp(notificationOptions?.Value.MaxReminders??3,0,5))
                        {await transaction.CommitAsync(ct);return;}
                        await messaging.RecruiterNoticeAsync(row.a.AppliedCompanyId,row.a,"DECISION_OVERDUE_REMINDER",$"overdue:{row.i.Id}:{today:yyyyMMdd}",
                            $"A hiring decision for application {row.a.ApplicationNo}, interview round {row.i.RoundNo}, is overdue. Review feedback and record the next step in HRMS.",ct,new Dictionary<string,string>{{"RoundNo",row.i.RoundNo.ToString()}});
                        await db.SaveChangesAsync(ct);await transaction.CommitAsync(ct);
                    });
                }
            }
            catch(OperationCanceledException)when(ct.IsCancellationRequested){break;}
            catch(Exception){log.LogWarning("Recruitment decision reminder check will retry later.");}
            await Task.Delay(TimeSpan.FromMinutes(30),ct);
        }
    }
}
