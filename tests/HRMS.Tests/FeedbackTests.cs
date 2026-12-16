using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace HRMS.Tests;

public sealed partial class CompanyScopedAuthorizationTests
{
    private FeedbackService Feedback(HrmsDbContext db, long user, long company)
    {
        var http = new KpiFixedHttp { HttpContext = Http(user, company).HttpContext }; var time = new CompanyTimeService(db, new CurrentCompanyContext(http));
        return new(db, new AppraisalAuthorization(db, http, new CompanyContextService(db), time), new HrmsAuditWriter(db, http), time);
    }
    private async Task FeedbackSchema()
    {
        await KpiSchema(); await using var db = fixture.NewScopedContext();
        // EnsureCreated disables FKs; exercise the real SQL schema on first installation.
        if (await db.Database.SqlQueryRaw<int>("SELECT CASE WHEN OBJECT_ID('dbo.TR_feedback_round_guard','TR') IS NULL THEN 0 ELSE 1 END AS Value").SingleAsync() == 0)
            await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS dbo.feedback_summaries; DROP TABLE IF EXISTS dbo.feedback_assignments; DROP TABLE IF EXISTS dbo.feedback_rounds;");
        var parent = await db.Modules.SingleAsync(m => m.ModuleCode == "APPRAISAL");
        var section = await db.Modules.SingleOrDefaultAsync(m => m.ModuleCode == "APPRAISAL_PEER_REVIEWS");
        if (section == null) { section = new Module { ModuleCode = "APPRAISAL_PEER_REVIEWS", ModuleName = "Peer & 360 Reviews (Coming Later)", ModuleType = "GROUP", ParentModuleId = parent.Id, WorkspaceScope = "COMPANY", DataScope = "COMPANY", IsActive = true, SortOrder = 50 }; db.Add(section); await db.SaveChangesAsync(); }
        foreach (var slug in AppraisalAuthorization.FeedbackSlugs)
            if (!await db.Modules.AnyAsync(m => m.RouteSlug == slug)) db.Add(new Module { ModuleCode = slug.Replace('-', '_').ToUpperInvariant(), ModuleName = slug, RouteSlug = slug, ModuleType = "PAGE", WorkspaceScope = "COMPANY", DataScope = slug == "appraisal-360" ? "COMPANY" : "SELF", IsSensitive = slug == "appraisal-360", ParentModuleId = section.Id, IsActive = true, SupportsCreate = true, SupportsEdit = true, SupportsApprove = true });
        await db.SaveChangesAsync();
        // Reproduce the original production catalogue slug before migration.
        await db.Modules.Where(m => m.ModuleCode == "APPRAISAL_360").ExecuteUpdateAsync(m => m.SetProperty(m => m.RouteSlug, "360-appraisal"));
        var grants = await db.RoleModulePermissions.CountAsync();
        await db.Database.OpenConnectionAsync(); await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveFeedbackReviews',@value=1;");
        var root = ModuleAuditNavigationMigrationTests.Root();
        var sql = await File.ReadAllTextAsync(Path.Combine(root, "Database/177_FeedbackReviews.sql"));
        await db.Database.ExecuteSqlRawAsync(sql); await db.Database.ExecuteSqlRawAsync(sql);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(root, "Database/178_VerifyFeedbackReviews.sql")));
        var assignedRoutes = AppraisalAuthorization.AssignedFeedbackRoutes;
        var originalModules = await db.Modules.Where(m => assignedRoutes.Contains(m.RouteSlug!))
            .Select(m => m.Id).OrderBy(id => id).ToArrayAsync();
        var navigation = await File.ReadAllTextAsync(Path.Combine(root, "Database/232_CombineAssignedReviewNavigation.sql"));
        await db.Database.ExecuteSqlRawAsync(navigation);
        await db.Database.ExecuteSqlRawAsync(navigation);
        Assert.Equal(originalModules, await db.Modules.Where(m => assignedRoutes.Contains(m.RouteSlug!) && m.ParentModuleId == parent.Id)
            .Select(m => m.Id).OrderBy(id => id).ToArrayAsync());
        Assert.Equal(grants, await db.RoleModulePermissions.CountAsync());
    }
    private async Task<(KpiScenario Scenario,long Cycle,long Appraisal,List<(long Employee,long User)> Reviewers)> FeedbackSeed()
    {
        await FeedbackSchema(); var s = await KpiSeed(); var ids = await KpiAssign(s);
        await using var db = fixture.NewScopedContext(s.Company);
        foreach (var module in await db.Modules.Where(m => AppraisalAuthorization.FeedbackSlugs.Contains(m.RouteSlug!)).ToListAsync())
            db.Add(new RoleModulePermission { CompanyId = s.Company, RoleId = s.Role, ModuleId = module.Id, CanView = true, CanCreate = true, CanEdit = true, CanApprove = true, CanViewSensitive = true });
        // Use the same direct manager for the reviewee and the eligible peer reviewers.
        await db.Employees.Where(employee => employee.Id == s.Employee || employee.Id == s.Manager)
            .ExecuteUpdateAsync(update => update.SetProperty(employee => employee.SuperiorId, s.Hr));
        var reviewers = new List<(long Employee,long User)> { (s.Manager,s.ManagerUser) };
        for (var i = 0; i < 2; i++)
        {
            var employee = new Employee { CompanyId = s.Company, EmployeeNo = Guid.NewGuid().ToString("N"), FullName = "Fictional peer " + i, IsActive = true, SuperiorId = s.Hr };
            db.Add(employee); await db.SaveChangesAsync();
            var user = new UserAccount { EmployeeId = employee.Id, Email = Guid.NewGuid()+"@example.invalid", PasswordHash = "not-used", IsActive = true };
            db.Add(user); await db.SaveChangesAsync();
            db.Add(new UserRole { UserId = user.Id, CompanyId = s.Company, RoleId = s.Role, ValidFrom = Today.AddDays(-2), IsPrimary = true });
            reviewers.Add((employee.Id,user.Id));
        }
        await db.SaveChangesAsync(); return (s,ids.Cycle,ids.Appraisal,reviewers);
    }
    private static async Task<string> FeedbackVersion(HrmsDbContext db,long round) => Convert.ToBase64String((await db.Set<FeedbackRound>().AsNoTracking().SingleAsync(r => r.Id == round)).RowVersion);
    private async Task<long> FeedbackRoundDraft(FeedbackService hr, KpiScenario s,long cycle,List<(long Employee,long User)> reviewers,string kind = "360") =>
        await hr.Create("Fictional collaboration round",cycle,Today.AddDays(14),kind,"Communicates clearly\nSupports colleagues",[s.Employee],reviewers.Select(r=>r.Employee).ToArray(),"PEER",default);

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Feedback_360_accepts_reviewers_from_the_same_or_other_departments(int crossDepartmentCount)
    {
        var (scenario, cycle, _, reviewers) = await FeedbackSeed();
        await using var db = fixture.NewScopedContext(scenario.Company);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var home = new Department { CompanyId = scenario.Company, DepartmentCode = "HOME" + suffix, DepartmentName = "Home" };
        var other = new Department { CompanyId = scenario.Company, DepartmentCode = "OTHER" + suffix, DepartmentName = "Other" };
        db.Departments.AddRange(home, other);
        await db.SaveChangesAsync();
        await db.Employees.Where(e => e.Id == scenario.Employee)
            .ExecuteUpdateAsync(set => set.SetProperty(e => e.DepartmentId, home.Id));
        for (var index = 0; index < reviewers.Count; index++)
        {
            var reviewer = reviewers[index].Employee;
            var department = index < crossDepartmentCount ? other.Id : home.Id;
            await db.Employees.Where(e => e.Id == reviewer)
                .ExecuteUpdateAsync(set => set.SetProperty(e => e.DepartmentId, department)
                    .SetProperty(e => e.SuperiorId, (long?)null));
        }

        var hr = Feedback(db, scenario.HrUser, scenario.Company);
        var round = await FeedbackRoundDraft(hr, scenario, cycle, reviewers);
        await hr.Manage(round, await FeedbackVersion(db, round), "open", "", 0, 0, "", Today, "", "", default);
        Assert.Equal(reviewers.Select(r => r.Employee).Order(),
            (await hr.Assignments(round, default)).Select(a => a.Assignment.ReviewerId).Order());
    }

    [Fact]
    public async Task Feedback_360_requires_three_distinct_reviewers_per_employee_to_create_and_open()
    {
        var (scenario, cycle, _, reviewers) = await FeedbackSeed();
        await using var db = fixture.NewScopedContext(scenario.Company);
        var hr = Feedback(db, scenario.HrUser, scenario.Company);
        var reviewerIds = reviewers.Select(reviewer => reviewer.Employee).ToArray();
        var deadline = Today.AddDays(14);

        await Assert.ThrowsAsync<AppraisalRuleException>(() => hr.Create(
            "Two reviewers and a duplicate", cycle, deadline, "360", "Question",
            [scenario.Employee], [reviewerIds[0], reviewerIds[1], reviewerIds[0]], "PEER", default));
        await Assert.ThrowsAsync<AppraisalRuleException>(() => hr.Create(
            "Self-review does not count", cycle, deadline, "360", "Question",
            [scenario.Employee, reviewerIds[0]], reviewerIds, "PEER", default));
        Assert.False(await db.Set<FeedbackRound>().AnyAsync(round => round.CycleId == cycle));

        var roundId = await FeedbackRoundDraft(hr, scenario, cycle, reviewers);
        await hr.Manage(roundId, await FeedbackVersion(db, roundId), "remove", "",
            scenario.Employee, reviewerIds[2], "", deadline, "", "", default);
        await Assert.ThrowsAsync<AppraisalRuleException>(async () => await hr.Manage(
            roundId, await FeedbackVersion(db, roundId), "open", "", 0, 0, "", deadline, "", "", default));
    }

    [Fact]
    public async Task Feedback_round_detail_actions_preserve_draft_lock_and_reminder_scope()
    {
        var (scenario, cycle, _, reviewers) = await FeedbackSeed();
        await using var db = fixture.NewScopedContext(scenario.Company);
        var hr = Feedback(db, scenario.HrUser, scenario.Company);
        var deadline = Today.AddDays(14);
        var round = await FeedbackRoundDraft(hr, scenario, cycle, [reviewers[0]], "PEER");
        var assignment = Assert.Single(await hr.Assignments(round, default));

        await Assert.ThrowsAsync<AppraisalRuleException>(() => hr.Remind(round, [assignment.Assignment.Id], false, default));
        await hr.Manage(round, await FeedbackVersion(db, round), "reassign", "", scenario.Employee,
            reviewers[1].Employee, "", deadline, "", "", default, reviewers[0].Employee);
        var updated = Assert.Single(await hr.Assignments(round, default));
        Assert.Equal(assignment.Assignment.Id, updated.Assignment.Id);
        Assert.Equal(reviewers[1].Employee, updated.Assignment.ReviewerId);

        await hr.Manage(round, await FeedbackVersion(db, round), "open", "", 0, 0, "", deadline, "", "", default);
        await Assert.ThrowsAsync<AppraisalRuleException>(async () => await hr.Manage(round, await FeedbackVersion(db, round),
            "reassign", "", scenario.Employee, reviewers[0].Employee, "", deadline, "", "", default, reviewers[1].Employee));
        await Assert.ThrowsAsync<AppraisalRuleException>(() => hr.Remind(round, [0], false, default));
        Assert.Null(await hr.SubmittedResponse(round, updated.Assignment.Id, default));
        Assert.Equal(1, await hr.Remind(round, [updated.Assignment.Id, updated.Assignment.Id], false, default));
        await Assert.ThrowsAsync<AppraisalRuleException>(() => hr.Remind(round, [], true, default));
        Assert.Single(await db.NotificationEvents.Where(e => e.State == "REMINDER" && e.EntityId == updated.Assignment.Id).ToListAsync());

        var reviewer = Feedback(db, reviewers[1].User, scenario.Company);
        await reviewer.Save(updated.Assignment.Id, Convert.ToBase64String(updated.Assignment.RowVersion), [new(4, null), new(5, null)], true, default);
        Assert.NotNull(await hr.SubmittedResponse(round, updated.Assignment.Id, default));
        var reviewee = Feedback(db, scenario.EmployeeUser, scenario.Company);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => reviewee.SubmittedResponse(round, updated.Assignment.Id, default));
        await Assert.ThrowsAsync<AppraisalRuleException>(() => hr.Remind(round, [updated.Assignment.Id], false, default));
    }

    [Fact]
    public async Task Feedback_cycle_participants_standalone_choice_and_company_permissions()
    {
        var(s,cycle,appraisal,reviewers)=await FeedbackSeed();await using var db=fixture.NewScopedContext(s.Company);
        var hr=Feedback(db,s.HrUser,s.Company);
        Assert.Contains(s.Employee,await hr.CycleParticipants(cycle,default));
        Assert.Contains(cycle,(await hr.ParticipantCycles(default))[s.Employee]);
        await Assert.ThrowsAsync<AppraisalRuleException>(()=>hr.Create("Participant only",cycle,Today.AddDays(14),"PEER","Q",[reviewers[1].Employee],[s.Manager],"PEER",default,false));
        var invalidPeer = await Assert.ThrowsAsync<AppraisalRuleException>(() => hr.Create(
            "Different reporting line", cycle, Today.AddDays(14), "PEER", "Q",
            [reviewers[1].Employee], [s.Hr], "PEER", default));
        Assert.Contains("direct manager", invalidPeer.Message);
        var round=await hr.Create("Standalone",cycle,Today.AddDays(14),"PEER","Q",[reviewers[1].Employee],[s.Manager],"PEER",default,true);
        Assert.Equal(round,Assert.Single(await hr.CycleProgress(cycle,default)).RoundId);
        Assert.Empty(await hr.CycleProgress(long.MaxValue,default));
        await Assert.ThrowsAsync<AppraisalRuleException>(()=>hr.Create("Wrong company",long.MaxValue,Today.AddDays(14),"PEER","Q",[s.Employee],[s.Manager],"PEER",default,false));
        var module=await db.Modules.SingleAsync(m=>m.RouteSlug=="appraisal-360");
        await db.RoleModulePermissions.Where(p=>p.CompanyId==s.Company&&p.RoleId==s.Role&&p.ModuleId==module.Id).ExecuteUpdateAsync(p=>p.SetProperty(x=>x.CanViewSensitive,false));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>hr.CycleProgress(cycle,default));
    }

    [Fact]
    public async Task Feedback_full_cycle_drafts_locked_submissions_independent_release_safe_summary_and_audit()
    {
        var (s,cycle,appraisal,reviewers)=await FeedbackSeed(); await using var db=fixture.NewScopedContext(s.Company);
        var hr=Feedback(db,s.HrUser,s.Company);var round=await FeedbackRoundDraft(hr,s,cycle,reviewers);
        var oldVersion=await FeedbackVersion(db,round);
        Assert.Empty(await Feedback(db,s.ManagerUser,s.Company).Inbox("assigned-360-reviews",default));
        await hr.Manage(round,oldVersion,"open","",0,0,"",Today,"","",default);
        await Assert.ThrowsAsync<AppraisalRuleException>(()=>hr.Manage(round,oldVersion,"deadline","stale",0,0,"",Today.AddDays(20),"","",default));
        await Assert.ThrowsAsync<AppraisalRuleException>(async ()=>await hr.Manage(round,await FeedbackVersion(db,round),"assign","",s.Employee,s.Hr,"PEER",Today,"","",default));
        var tasks=await hr.Assignments(round,default);Assert.Equal(3,tasks.Count);
        var (processor, mail) = AppraisalMail(db, s.HrUser, s.Company);
        await DeliverAppraisalMail(db, processor);
        var assignmentIds = tasks.Select(task => task.Assignment.Id).ToArray();
        var openEvents = await db.NotificationEvents.AsNoTracking().Where(e =>
            e.EntityType == nameof(FeedbackAssignment) && assignmentIds.Contains(e.EntityId)).ToListAsync();
        Assert.True(mail.Messages.Count(message => message.Subject == "Complete your assigned feedback review" &&
            assignmentIds.Any(id => message.Text.Contains($"?Review={id}\n") || message.Text.EndsWith($"?Review={id}"))) == 3,
            string.Join(", ", openEvents.Select(e => $"{e.Id}:{e.Status}:{e.Attempts}:{e.ErrorCode}")));
        var originalScore=(await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==appraisal)).TotalScore;
        foreach(var reviewer in reviewers)
        {
            var service=Feedback(db,reviewer.User,s.Company);var task=Assert.Single(await service.Inbox("assigned-360-reviews",default));
            Assert.Equal(1,await service.Pending(default));
            await AssertAppraisalEmail(db, mail, reviewer.User, "Complete your assigned feedback review", $"feedback/assigned-360-reviews?Review={task.Assignment.Id}");
            var version=Convert.ToBase64String(task.Assignment.RowVersion);
            await service.Save(task.Assignment.Id,version,[new(4,"Private reviewer comment NEVER in employee summary"),new(null,null)],false,default);
            var draft=await service.Task(task.Assignment.Id,default);Assert.NotNull(draft.Assignment.SavedAt);Assert.Null(draft.Assignment.SubmittedAt);
            await Assert.ThrowsAsync<AppraisalRuleException>(()=>service.Save(task.Assignment.Id,version,[new(5,null),new(5,null)],true,default));
            await Assert.ThrowsAsync<AppraisalRuleException>(()=>service.Save(task.Assignment.Id,Convert.ToBase64String(draft.Assignment.RowVersion),[new(4,null),new(null,null)],true,default));
            await service.Save(task.Assignment.Id,Convert.ToBase64String(draft.Assignment.RowVersion),[new(4,"Private reviewer comment NEVER in employee summary"),new(5,null)],true,default);
            Assert.Equal(0,await service.Pending(default));
            var locked=await service.Task(task.Assignment.Id,default);
            await Assert.ThrowsAsync<AppraisalRuleException>(()=>service.Save(task.Assignment.Id,Convert.ToBase64String(locked.Assignment.RowVersion),[new(1,null),new(1,null)],false,default));
        }
        var reviewee=Feedback(db,s.EmployeeUser,s.Company);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reviewee.Task(tasks[0].Assignment.Id,default));
        await Assert.ThrowsAsync<KeyNotFoundException>(()=>reviewee.Round(round,default));
        var reviewerHr=Feedback(db,reviewers[0].User,s.Company);
        await Assert.ThrowsAsync<AppraisalRuleException>(async ()=>await reviewerHr.Manage(round,await FeedbackVersion(db,round),"release","",s.Employee,0,"",Today,"Themes","Growth",default));
        var ratings=FeedbackService.Aggregate((await hr.Assignments(round,default)).Select(t=>t.Assignment));Assert.Equal(4.5m,Assert.Single(ratings).Rating);
        Assert.Empty(await reviewee.Released(cycle,s.Employee,default));
        Assert.Empty(await reviewee.Released(null,s.Employee,default));
        await DeliverAppraisalMail(db, processor);
        await AssertAppraisalEmail(db, mail, s.HrUser, "Feedback is ready for HR release", $"feedback/appraisal-360?Id={round}");
        Assert.Single(mail.Messages, message => message.Subject == "Feedback is ready for HR release" && message.Text.Contains($"?Id={round}"));
        await hr.Manage(round,await FeedbackVersion(db,round),"release","",s.Employee,0,"",Today,"Collaborates reliably","Continue sharing context",default);
        await DeliverAppraisalMail(db, processor);
        await AssertAppraisalEmail(db, mail, s.EmployeeUser, "Your feedback summary is available", $"appraisal/my-appraisal?Mode=view&Id={appraisal}");
        Assert.Single(mail.Messages, message => message.Subject == "Your feedback summary is available" && message.Text.Contains($"Id={appraisal}"));
        // HR-released feedback is available even while the official appraisal is unreleased.
        Assert.Null((await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==appraisal)).ReleasedAt);
        var summary=Assert.Single(await reviewee.Released(cycle,s.Employee,default));
        Assert.Equal(summary,Assert.Single(await reviewee.Released(null,s.Employee,default)));
        Assert.Empty(await reviewee.Released(long.MaxValue,s.Employee,default));
        Assert.Empty(await reviewee.Released(null,s.Manager,default));
        Assert.Equal(cycle,summary.CycleId); Assert.False(summary.Standalone);
        var managerFeedback=Feedback(db,s.ManagerUser,s.Company);
        Assert.Single(await managerFeedback.ReviewerSummaries("team-appraisals",appraisal,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>hr.ReviewerSummaries("team-appraisals",appraisal,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>reviewee.ReviewerSummaries("team-appraisals",appraisal,default));
        var progress=Assert.Single(await hr.CycleProgress(cycle,default));
        Assert.Equal(3,progress.Submitted); Assert.True(progress.Released);
        Assert.Empty(await hr.CycleProgress(long.MaxValue,default));
        Assert.Equal("Collaborates reliably",summary.Strengths);Assert.DoesNotContain("Private reviewer comment",JsonSerializer.Serialize(summary));
        Assert.Equal(originalScore,(await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==appraisal)).TotalScore);
        var audit=await db.AuditLogs.Where(a=>a.EntityType=="FeedbackRound"&&a.EntityId==round).ToListAsync();
        Assert.Contains(audit,a=>a.UserId==s.HrUser);Assert.Contains(audit,a=>a.UserId==reviewers[0].User);Assert.DoesNotContain(audit,a=>a.MetadataJson!.Contains("Private reviewer comment"));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.feedback_assignments SET answers_json=N'[]' WHERE id={tasks[0].Assignment.Id}"));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dbo.feedback_summaries WHERE round_id={round}"));
    }
    [Fact]
    public async Task Feedback_source_permissions_company_boundary_cancellation_and_migration_preserve_grants()
    {
        var (s,cycle,_,reviewers)=await FeedbackSeed();await using var db=fixture.NewScopedContext(s.Company);var hr=Feedback(db,s.HrUser,s.Company);
        var peer=await FeedbackRoundDraft(hr,s,cycle,reviewers,"PEER");await hr.Manage(peer,await FeedbackVersion(db,peer),"open","",0,0,"",Today,"","",default);
        var full=await FeedbackRoundDraft(hr,s,cycle,reviewers);await hr.Manage(full,await FeedbackVersion(db,full),"open","",0,0,"",Today,"","",default);
        var service=Feedback(db,s.ManagerUser,s.Company);Assert.Equal(2,(await service.Inbox("assigned-peer-reviews",default)).Count);
        var fullTask=(await service.Inbox("assigned-peer-reviews",default)).Single(t=>t.Round.Kind=="360");
        var module=await db.Modules.SingleAsync(m=>m.RouteSlug=="assigned-360-reviews");
        await db.RoleModulePermissions.Where(p=>p.CompanyId==s.Company&&p.RoleId==s.Role&&p.ModuleId==module.Id).ExecuteUpdateAsync(p=>p.SetProperty(p=>p.CanView,false));
        Assert.Single(await service.Inbox("assigned-peer-reviews",default));await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>service.Task(fullTask.Assignment.Id,default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>Feedback(db,s.ManagerUser,s.OtherCompany).Task(fullTask.Assignment.Id,default));
        var peerTask=Assert.Single(await service.Inbox("assigned-peer-reviews",default));
        await hr.Manage(peer,await FeedbackVersion(db,peer),"cancel","Wrong reviewees selected",0,0,"",Today,"","",default);
        await Assert.ThrowsAsync<AppraisalRuleException>(()=>service.Save(peerTask.Assignment.Id,Convert.ToBase64String(peerTask.Assignment.RowVersion),[new(4,null),new(5,null)],true,default));
        var section = await db.Modules.SingleAsync(m => m.ModuleCode == "APPRAISAL_PEER_REVIEWS");
        var queueModule = await db.Modules.SingleAsync(m => m.RouteSlug == "team-appraisals");
        var queueModules = db.Modules.Where(m => m.Id == queueModule.Id);
        await queueModules.ExecuteUpdateAsync(set => set.SetProperty(m => m.ParentModuleId, section.Id)
            .SetProperty(m => m.SortOrder, 0));
        KpiFixedHttp NewNavigationRequest()
        {
            var request = new KpiFixedHttp { HttpContext = Http(s.ManagerUser, s.Company).HttpContext };
            ((System.Security.Claims.ClaimsIdentity)request.HttpContext!.User.Identity!).AddClaim(new("employee_id", s.Manager.ToString()));
            return request;
        }

        async Task<string> GetQueueRoute()
        {
            var navHttp = NewNavigationRequest();
            var nav = await Navigation(db, navHttp).GetDefinitionAsync(navHttp.HttpContext!.User);
            var group = Assert.Single(nav!.Groups, g => g.Items.Any(i => AppraisalAuthorization.IsAssignedQueue(i.Slug)));
            Assert.Equal("APPRAISAL", group.ModuleCode);
            var queue = Assert.Single(group.Items, i => AppraisalAuthorization.IsAssignedQueue(i.Slug));
            Assert.Equal("Assigned to Me", queue.Title);
            Assert.Equal(section.ModuleName, group.Items.TakeWhile(item => item != queue).Last().Title);
            Assert.True(group.Items.TakeWhile(item => item != queue).Last().IsSection);
            return queue.Slug;
        }

        Assert.Equal("team-appraisals", await GetQueueRoute());
        var peerModule = await db.Modules.SingleAsync(m => m.RouteSlug == "assigned-peer-reviews");
        await db.RoleModulePermissions.Where(p => p.CompanyId == s.Company && p.RoleId == s.Role && p.ModuleId != peerModule.Id)
            .ExecuteUpdateAsync(p => p.SetProperty(grant => grant.CanView, false));
        Assert.Equal("assigned-peer-reviews", await GetQueueRoute());

        var mySpace = await db.Modules.SingleOrDefaultAsync(m => m.ModuleCode == "MY_SPACE");
        if (mySpace == null)
        {
            mySpace = new Module { ModuleCode = "MY_SPACE", ModuleName = "My Space", ModuleType = "GROUP", WorkspaceScope = "COMPANY", IsActive = true };
            db.Modules.Add(mySpace);
            await db.SaveChangesAsync();
        }

        var peerModules = db.Modules.Where(m => m.Id == peerModule.Id);
        await peerModules.ExecuteUpdateAsync(set => set.SetProperty(m => m.ParentModuleId, mySpace.Id));
        try
        {
            Assert.Equal("assigned-peer-reviews", await GetQueueRoute());
            var request = NewNavigationRequest();
            var navigation = Navigation(db, request);
            var user = request.HttpContext!.User;
            Assert.NotNull(await navigation.GetModuleAccessAsync(user, "assigned-peer-reviews"));
            Assert.Null(await navigation.GetModuleAccessAsync(user, "assigned-360-reviews"));
        }
        finally
        {
            await peerModules.ExecuteUpdateAsync(set => set.SetProperty(m => m.ParentModuleId, peerModule.ParentModuleId));
            await queueModules.ExecuteUpdateAsync(set => set.SetProperty(m => m.ParentModuleId, queueModule.ParentModuleId)
                .SetProperty(m => m.SortOrder, queueModule.SortOrder));
        }
    }
    [Fact]
    public async Task Feedback_validation_privacy_threshold_and_atomic_audit_failure()
    {
        var responses=Enumerable.Range(0,2).Select(i=>new FeedbackAssignment{Perspective="PEER",SubmittedAt=DateTimeOffset.UtcNow,AnswersJson=JsonSerializer.Serialize(new[]{new FeedbackAnswer(5,"private")})}).ToList();
        Assert.Empty(FeedbackService.Aggregate(responses));responses.Add(new(){Perspective="MANAGER",SubmittedAt=DateTimeOffset.UtcNow,AnswersJson=responses[0].AnswersJson});Assert.Empty(FeedbackService.Aggregate(responses));
        responses.Add(new(){Perspective="PEER",SubmittedAt=DateTimeOffset.UtcNow,AnswersJson=responses[0].AnswersJson});Assert.Equal(5m,Assert.Single(FeedbackService.Aggregate(responses)).Rating);
        Assert.Throws<AppraisalRuleException>(()=>FeedbackService.ValidateAnswers(["Q"],[new(6,null)],false));Assert.Throws<AppraisalRuleException>(()=>FeedbackService.ValidateAnswers(["Q"],[new(null,null)],true));
        var (s,cycle,_,reviewers)=await FeedbackSeed();await using var db=fixture.NewScopedContext(s.Company);var hr=Feedback(db,s.HrUser,s.Company);
        await Assert.ThrowsAsync<AppraisalRuleException>(()=>hr.Create("",cycle,Today,"360","Question",[s.Employee],[s.Manager],"PEER",default));
        await Assert.ThrowsAsync<AppraisalRuleException>(()=>hr.Create("Invalid",cycle,Today.AddDays(-1),"360","Question",[s.Employee],[s.Manager],"PEER",default));
        var round=await FeedbackRoundDraft(hr,s,cycle,reviewers);
#pragma warning disable EF1002 // Generated bigint fixture ID only.
        await db.Database.ExecuteSqlRawAsync($"ALTER TABLE dbo.audit_logs WITH NOCHECK ADD CONSTRAINT CK_feedback_test_audit CHECK(entity_type<>N'FeedbackRound' OR entity_id<>{round})");
#pragma warning restore EF1002
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(async ()=>await hr.Manage(round,await FeedbackVersion(db,round),"open","",0,0,"",Today,"","",default));
            Assert.Equal("DRAFT",(await db.Set<FeedbackRound>().AsNoTracking().SingleAsync(r=>r.Id==round)).State);
            Assert.False(await db.NotificationEvents.AnyAsync(e=>e.EntityType==nameof(FeedbackAssignment)&&db.Set<FeedbackAssignment>().Where(a=>a.RoundId==round).Select(a=>a.Id).Contains(e.EntityId)));
        }
        finally { await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.audit_logs DROP CONSTRAINT CK_feedback_test_audit"); }
    }

    [Fact]
    public async Task Feedback_small_groups_are_not_released_and_draft_settings_deadlines_and_edit_grants_are_enforced()
    {
        var (s,cycle,_,reviewers)=await FeedbackSeed();await using var db=fixture.NewScopedContext(s.Company);var hr=Feedback(db,s.HrUser,s.Company);
        var round=await FeedbackRoundDraft(hr,s,cycle,reviewers.Take(2).ToList(),"PEER");
        await hr.Manage(round,await FeedbackVersion(db,round),"basics","",0,0,"",Today,"Revised draft name","New question",default);
        Assert.Equal("Revised draft name",(await hr.Round(round,default)).Name);
        await hr.Manage(round,await FeedbackVersion(db,round),"deadline","Approved extension",0,0,"",Today.AddDays(25),"","",default);
        Assert.Equal(Today.AddDays(25),(await hr.Round(round,default)).DueDate);
        await hr.Manage(round,await FeedbackVersion(db,round),"open","",0,0,"",Today,"","",default);
        await Assert.ThrowsAsync<AppraisalRuleException>(async()=>await hr.Manage(round,await FeedbackVersion(db,round),"basics","",0,0,"",Today,"Not allowed","Change",default));
        var module=await db.Modules.SingleAsync(m=>m.RouteSlug=="assigned-peer-reviews");
        var grant=db.RoleModulePermissions.Where(p=>p.CompanyId==s.Company&&p.RoleId==s.Role&&p.ModuleId==module.Id);
        var first=Feedback(db,reviewers[0].User,s.Company);var task=Assert.Single(await first.Inbox("assigned-peer-reviews",default));
        await grant.ExecuteUpdateAsync(p=>p.SetProperty(p=>p.CanEdit,false));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>first.Save(task.Assignment.Id,Convert.ToBase64String(task.Assignment.RowVersion),[new(4,null)],true,default));
        await grant.ExecuteUpdateAsync(p=>p.SetProperty(p=>p.CanEdit,true));
        foreach(var reviewer in reviewers.Take(2))
        {
            var service=Feedback(db,reviewer.User,s.Company);task=Assert.Single(await service.Inbox("assigned-peer-reviews",default));
            await service.Save(task.Assignment.Id,Convert.ToBase64String(task.Assignment.RowVersion),[new(4,null)],true,default);
        }
        var error=await Assert.ThrowsAsync<AppraisalRuleException>(async()=>await hr.Manage(round,await FeedbackVersion(db,round),"release","",s.Employee,0,"",Today,"Strengths","Development",default));
        Assert.Contains("three submitted",error.Message);Assert.Empty(await hr.Summaries(round,default));
        Assert.Equal("OPEN",(await hr.Round(round,default)).State);
    }

    [Fact]
    public async Task Feedback_readiness_fails_closed_when_a_guard_is_disabled_and_inactive_staff_are_denied()
    {
        var(s,_,_,_)=await FeedbackSeed();await using var db=fixture.NewScopedContext(s.Company);var service=Feedback(db,s.HrUser,s.Company);
        Assert.True(await service.Ready(default));
        await db.Database.ExecuteSqlRawAsync("DISABLE TRIGGER dbo.TR_feedback_summary_release_guard ON dbo.feedback_summaries");
        try { Assert.False(await service.Ready(default)); }
        finally { await db.Database.ExecuteSqlRawAsync("ENABLE TRIGGER dbo.TR_feedback_summary_release_guard ON dbo.feedback_summaries"); }
        Assert.True(await service.Ready(default));
        await db.Employees.Where(e=>e.Id==s.Manager).ExecuteUpdateAsync(e=>e.SetProperty(e=>e.IsActive,false));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>Feedback(db,s.ManagerUser,s.Company).Inbox("assigned-peer-reviews",default));
    }

    [Fact]
    public async Task Feedback_inactive_cycles_are_not_available_for_new_rounds()
    {
        var(s,cycle,_,reviewers)=await FeedbackSeed();await using var db=fixture.NewScopedContext(s.Company);var service=Feedback(db,s.HrUser,s.Company);
        await db.Set<AppraisalCycle>().Where(c=>c.Id==cycle).ExecuteUpdateAsync(c=>c.SetProperty(c=>c.IsActive,false));
        Assert.DoesNotContain(await service.Cycles(default), c=>c.Id==cycle);
        await Assert.ThrowsAsync<AppraisalRuleException>(()=>FeedbackRoundDraft(service,s,cycle,reviewers));
    }

    [Fact]
    public async Task Feedback_verifier_and_readiness_reject_missing_concurrency_columns()
    {
        var(s,_,_,_)=await FeedbackSeed();await using var db=fixture.NewScopedContext(s.Company);var service=Feedback(db,s.HrUser,s.Company);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.feedback_summaries DROP COLUMN row_version");
        try
        {
            Assert.False(await service.Ready(default));
            var sql=await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/178_VerifyFeedbackReviews.sql"));
            var error=await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRawAsync(sql));
            Assert.Contains("concurrency fields",error.Message);
        }
        finally { await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.feedback_summaries ADD row_version rowversion NOT NULL"); }
        Assert.True(await service.Ready(default));
    }
}
