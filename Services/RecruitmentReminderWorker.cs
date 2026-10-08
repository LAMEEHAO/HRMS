using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class RecruitmentReminderWorker(IServiceScopeFactory scopes,ILogger<RecruitmentReminderWorker> log):BackgroundService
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
                    where i.DeletedAt==null&&a.DeletedAt==null&&i.FeedbackLockedAt==null&&i.DecisionDueDate!=null
                    &&db.ReferenceValues.Any(r=>r.Id==a.StatusId&&r.ValueCode=="INTERVIEW") orderby i.DecisionDueDate,i.Id select new{i,a}).Take(1000).ToListAsync(ct);
                foreach(var row in rows)
                {
                    var today=await clock.GetTodayForCompanyAsync(row.a.AppliedCompanyId,ct);
                    if(row.i.DecisionDueDate>=today)continue;
                    await db.Database.CreateExecutionStrategy().ExecuteAsync(async()=>
                    {
                        await using var transaction=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
                        await messaging.RecruiterNoticeAsync(row.a.AppliedCompanyId,row.a,"DECISION_OVERDUE_REMINDER",$"overdue:{row.i.Id}:{today:yyyyMMdd}",
                            $"A hiring decision for application {row.a.ApplicationNo}, interview round {row.i.RoundNo}, is overdue. Review feedback and record the next step in HRMS.",ct);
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
