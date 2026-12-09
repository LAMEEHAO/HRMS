using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace HRMS.Tests;

public sealed partial class NotificationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long seed = 800000;
    private sealed record Scenario(long Company, long Requester, long First, long Final, long Other, long Employee, long Submitted, long Approved);
    private async Task<Scenario> Seed(HrmsDbContext db)
    {
        var id = Interlocked.Add(ref seed, 20); var now = DateTimeOffset.UtcNow;
        db.Companies.Add(new Company { Id = id, CompanyCode = "N" + id, CompanyName = "Notification test", IsActive = true });
        for (var i = 1; i <= 4; i++)
        {
            db.Employees.Add(new Employee { Id = id + i, CompanyId = id, FullName = "Private employee", IsActive = true });
            db.Users.Add(new UserAccount { Id = id + i, EmployeeId = id + i, Email = "test" + (id + i) + "@invalid.test", PasswordHash = "unused", IsActive = true, CreatedAt = now, UpdatedAt = now });
        }
        db.ReferenceValues.AddRange(new ReferenceValue { Id = id + 10, ReferenceTypeId = id, ValueCode = "SUBMITTED", ValueName = "Submitted", IsActive = true },
            new ReferenceValue { Id = id + 11, ReferenceTypeId = id, ValueCode = "APPROVED", ValueName = "Approved", IsActive = true });
        await db.SaveChangesAsync();
        return new Scenario(id, id + 1, id + 2, id + 3, id + 4, id + 1, id + 10, id + 11);
    }
    private static ClaimsPrincipal User(long user, long company) => new(new ClaimsIdentity([
        new Claim(ClaimTypes.NameIdentifier, user.ToString()), new Claim(CompanyClaims.CompanyId, company.ToString()), new Claim(ClaimTypes.Role, "HR_MANAGER")], "test"));
    private static (NotificationAccess Access, NotificationInbox Inbox, NotificationProcessor Processor, RecordingEmailSender Mail, FakeHub Hub) Services(HrmsDbContext db, TestNavigation? nav = null, bool email = true)
    {
        nav ??= new TestNavigation();
        var access = new NotificationAccess(db, nav, new CompanyContextService(db));
        var mail = new RecordingEmailSender(); var hub = new FakeHub();
        var renderer=EmailTemplateTestSetup.Renderer(db);
        var processor = new NotificationProcessor(db, new NotificationRouter(db, access,templates:renderer), access, hub, mail,
            Options.Create(new NotificationOptions { EmailDeliveryEnabled = email, PublicBaseUrl = "https://hrms.invalid.test", ReminderHours = 1, MaxReminders = 2 }),renderer);
        return (access, new NotificationInbox(db, access, nav), processor, mail, hub);
    }
    private static JobRequisition Request(Scenario s) => new() { CompanyId = s.Company, StatusId = s.Submitted,
        RequisitionNo = "REQ-TEST-" + s.Company, CreatedBy = s.Requester, RequestedByEmployeeId = s.Employee,
        FirstApproverId = s.First, SecondApproverId = s.Final, ApprovalLevels = 2, Justification = "Private justification" };

    [Fact]
    public async Task Action_sweep_advances_past_a_full_batch()
    {
        await using var db = fixture.NewContext();
        var scenario = await Seed(db);
        var notificationEvent = new NotificationEvent
        {
            OperationId = Guid.NewGuid(), EntityType = "RetiredWorkflow", EntityId = scenario.Company,
            Status = "ROUTED"
        };
        db.Add(notificationEvent);
        await db.SaveChangesAsync();
        var recipients = Enumerable.Range(1, 101).Select(i => new NotificationRecipient
        {
            EventId = notificationEvent.Id, UserId = scenario.Requester, CompanyId = scenario.Company,
            DeduplicationKey = $"action-sweep:{notificationEvent.Id}:{i}",
            Category = "leave", EntityType = notificationEvent.EntityType, EntityId = i,
            RequiresAction = true
        }).ToArray();
        db.AddRange(recipients);
        await db.SaveChangesAsync();
        var firstId = recipients.Min(row => row.Id);
        var processor = Services(db).Processor;

        var cursor = await processor.ProcessAsync(default, deliverEmail: false, actionCursor: firstId - 1);

        Assert.True(cursor >= firstId);
        Assert.Equal(1, await db.NotificationRecipients.CountAsync(row =>
            row.EventId == notificationEvent.Id && row.ResolvedAt == null));
        Assert.Equal(0, await processor.ProcessAsync(default, deliverEmail: false, actionCursor: cursor));
        Assert.False(await db.NotificationRecipients.AnyAsync(row =>
            row.EventId == notificationEvent.Id && row.ResolvedAt == null));
    }

    [Fact]
    public async Task Inbox_pages_same_timestamp_rows_and_counts_only_visible_payslips()
    {
        await using var db = fixture.NewContext();
        var scenario = await Seed(db);
        var now = DateTimeOffset.UtcNow;
        var ownRun = new PayrollRun { CompanyId = scenario.Company, Status = "Paid" };
        var otherRun = new PayrollRun { CompanyId = scenario.Company + 1, Status = "Paid" };
        db.AddRange(ownRun, otherRun);
        await db.SaveChangesAsync();
        var ownSlip = new Payslip { PayrollRunID = ownRun.PayrollRunID, EmployeeID = scenario.Employee };
        var otherSlip = new Payslip { PayrollRunID = otherRun.PayrollRunID, EmployeeID = scenario.Employee };
        var eventRecord = new NotificationEvent
        {
            OperationId = Guid.NewGuid(), EntityType = nameof(PayrollRun), EntityId = ownRun.PayrollRunID,
            CreatedAt = now, Status = "PROCESSED"
        };
        db.AddRange(ownSlip, otherSlip, eventRecord);
        await db.SaveChangesAsync();

        var rows = Enumerable.Range(0, 136).Select(index => new NotificationRecipient
        {
            EventId = eventRecord.Id, UserId = scenario.Requester, CompanyId = scenario.Company,
            DeduplicationKey = $"inbox-pagination:{eventRecord.Id}:{index}",
            Category = "payroll", ModuleSlug = "my-payslip", EntityType = nameof(Payslip),
            EntityId = index == 135 ? otherSlip.PayslipID : ownSlip.PayslipID,
            CreatedAt = now, ReadAt = index == 0 ? now : null
        }).ToArray();
        db.AddRange(rows);
        await db.SaveChangesAsync();

        var principal = User(scenario.Requester, scenario.Company);
        var services = Services(db);
        var inbox = await services.Inbox.ListAsync(principal, "hr-manager",
            null, null, null, false, int.MaxValue, 20, default);
        Assert.Equal(135, inbox.Total);
        Assert.Equal(134, inbox.UnreadCount);
        Assert.Equal(7, inbox.Page);
        var expected = rows.Where(row => row.EntityId == ownSlip.PayslipID)
            .OrderByDescending(row => row.Id).Skip(120).Select(row => row.Id);
        Assert.Equal(expected, inbox.Items.Select(item => item.Id));
        Assert.Equal(134, await services.Inbox.CountAsync(principal, default));
        Assert.False(await services.Access.CanViewAsync(rows[^1], default));
    }

    [Fact]
    public async Task CapturesGeneratedIdentityAtomicallyButIgnoresPrivateFieldEdits()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db);
        var leave = new LeaveApplication { UserId = s.Requester.ToString(), ApproverUserId = s.First.ToString(), Reason = "PRIVATE_REASON", FromDate = DateTime.Today, ToDate = DateTime.Today };
        db.LeaveApplications.Add(leave); await db.SaveChangesAsync();
        var e = await db.NotificationEvents.SingleAsync(x => x.EntityType == nameof(LeaveApplication) && x.EntityId == leave.Id);
        Assert.True(leave.Id > 0); Assert.Equal("Pending", e.State);
        leave.Reason = "OTHER_PRIVATE_REASON"; await db.SaveChangesAsync();
        Assert.Equal(1, await db.NotificationEvents.CountAsync(x => x.EntityType == nameof(LeaveApplication) && x.EntityId == leave.Id));
    }

    [Fact]
    public async Task OuterRollbackLeavesNoEventOrBusinessRecord()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db); long id = 0;
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var req = Request(s); db.Add(req); await db.SaveChangesAsync(); id = req.Id;
            Assert.True(await db.NotificationEvents.AnyAsync(x => x.EntityId == id));
            await tx.RollbackAsync();
        });
        db.ChangeTracker.Clear();
        Assert.False(await db.Set<JobRequisition>().AnyAsync(x => x.Id == id));
        Assert.False(await db.NotificationEvents.AnyAsync(x => x.EntityType == nameof(JobRequisition) && x.EntityId == id));
    }

    [Theory]
    [InlineData(RecruitmentModuleSlugs.Requisitions, true)]
    [InlineData(RecruitmentModuleSlugs.Offers, false)]
    public async Task Historical_requisition_notifications_use_the_new_requisition_grant(string module, bool expected)
    {
        await using var db = fixture.NewContext(); var s = await Seed(db);
        var req = Request(s); db.Add(req); await db.SaveChangesAsync();
        var access = Services(db, new TestNavigation { OnlyModule = module }).Access;
        var notification = new NotificationRecipient { UserId = s.First, CompanyId = s.Company,
            ModuleSlug = RecruitmentModuleSlugs.Canonical, EntityType = nameof(JobRequisition),
            EntityId = req.Id, State = "FIRST", RequiresAction = true };
        Assert.Equal(expected, await access.CanViewAsync(notification, default));
        Assert.Equal(RecruitmentModuleSlugs.Canonical, notification.ModuleSlug);
    }

    [Fact]
    public async Task RequisitionIsStrictlyFirstThenFinalThenRequesterAndReadDoesNotResolve()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db); var req = Request(s); db.Add(req); await db.SaveChangesAsync();
        var services = Services(db); await services.Processor.ProcessAsync(default);
        var first = await db.NotificationRecipients.SingleAsync(x => x.EntityId == req.Id && x.UserId == s.First);
        Assert.Equal("FIRST", first.State); Assert.False(await db.NotificationRecipients.AnyAsync(x => x.EntityId == req.Id && x.UserId == s.Final));
        Assert.True(await services.Inbox.SetReadAsync(User(s.First, s.Company), first.Id, true, default));
        Assert.True(await services.Access.IsOpenAsync(first, default));
        Assert.False(await services.Inbox.SetReadAsync(User(s.Other, s.Company), first.Id, true, default));
        Assert.False(await services.Inbox.SetReadAsync(User(s.First, s.Company + 999), first.Id, true, default));
        db.Add(new JobRequisitionApproval { RequisitionId = req.Id, LevelNo = 1, ApproverUserId = s.First, Decision = "APPROVED" }); await db.SaveChangesAsync();
        await services.Processor.ProcessAsync(default); db.ChangeTracker.Clear();
        Assert.NotNull((await db.NotificationRecipients.SingleAsync(x => x.Id == first.Id)).ResolvedAt);
        var final = await db.NotificationRecipients.SingleAsync(x => x.EntityId == req.Id && x.UserId == s.Final);
        Assert.True(await services.Access.IsOpenAsync(final, default));
        req = await db.Set<JobRequisition>().SingleAsync(x => x.Id == req.Id); req.StatusId = s.Approved;
        db.Add(new JobRequisitionApproval { RequisitionId = req.Id, LevelNo = 2, ApproverUserId = s.Final, Decision = "APPROVED" }); await db.SaveChangesAsync();
        await services.Processor.ProcessAsync(default);
        Assert.Single(await db.NotificationRecipients.Where(x => x.EntityId == req.Id && x.UserId == s.Requester).ToListAsync());
        Assert.False(await services.Access.IsOpenAsync(final, default));
        // Other tests share this fixture and can leave delayed fake-email retries.
        // This requisition must use only the existing recruitment email outbox.
        Assert.False(await db.NotificationDeliveries.AnyAsync(d => d.Channel == "EMAIL"
            && db.NotificationRecipients.Any(n => n.Id == d.RecipientId && n.EntityType == nameof(JobRequisition) && n.EntityId == req.Id)));
    }

    [Fact]
    public async Task FulfilledRequisitionStillNotifiesRequesterOfApprovalWithoutSendingRealEmail()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db);
        db.ReferenceValues.Add(new ReferenceValue { Id = s.Company + 12, ReferenceTypeId = s.Company, ValueCode = "FULFILLED", ValueName = "Fulfilled", IsActive = true });
        var req = Request(s); req.StatusId = s.Company + 12; db.Add(req); await db.SaveChangesAsync();
        var services = Services(db); await services.Processor.ProcessAsync(default);
        var notice = await db.NotificationRecipients.SingleAsync(x => x.EntityId == req.Id && x.UserId == s.Requester);
        Assert.Equal("Requisition approved", notice.Title); Assert.False(notice.RequiresAction);
        Assert.False(await db.NotificationDeliveries.AnyAsync(d => d.Channel == "EMAIL"
            && db.NotificationRecipients.Any(n => n.Id == d.RecipientId && n.EntityType == nameof(JobRequisition) && n.EntityId == req.Id)));
    }

    [Fact]
    public async Task StaleAndPermissionRevokedNotificationsAreNotDelivered()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db); var req = Request(s); db.Add(req); await db.SaveChangesAsync();
        req.StatusId = s.Approved; await db.SaveChangesAsync();
        var nav = new TestNavigation(); var services = Services(db, nav); await services.Processor.ProcessAsync(default);
        Assert.False(await db.NotificationRecipients.AnyAsync(x => x.EntityId == req.Id && x.UserId == s.First));
        nav.Allowed = false;
        services.Access.Reset();
        var list = await services.Inbox.ListAsync(User(s.Requester, s.Company), "hr-manager", null, null, null, false, 1, 20, default);
        Assert.Empty(list.Items); Assert.Equal(0, list.UnreadCount);
    }

    [Fact]
    public async Task LeaveNotificationsTargetAssignedApproverAndOwnerWithGenericEmail()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db);
        var leave = new LeaveApplication { UserId = s.Requester.ToString(), ApproverUserId = s.First.ToString(), Reason = "SECRET_REASON", EmployeeName = "SECRET_PERSON" };
        db.Add(leave); await db.SaveChangesAsync(); var services = Services(db); await services.Processor.ProcessAsync(default);
        Assert.True(await db.NotificationRecipients.AnyAsync(x => x.EntityId == leave.Id && x.EntityType == nameof(LeaveApplication) && x.UserId == s.First && x.RequiresAction));
        Assert.All(services.Mail.Messages, x => { Assert.DoesNotContain("SECRET", x.Text); Assert.Equal("HRMS notification", x.Subject); });
        leave = await db.LeaveApplications.SingleAsync(x => x.Id == leave.Id); leave.Status = "Approved"; await db.SaveChangesAsync();
        await services.Processor.ProcessAsync(default);
        Assert.True(await db.NotificationRecipients.AnyAsync(x => x.EntityId == leave.Id && x.EntityType == nameof(LeaveApplication) && x.UserId == s.Requester));
        Assert.All(services.Hub.Messages, x => { Assert.Equal("InboxChanged", x.Method); Assert.Empty(x.Args); });
    }

    [Fact]
    public async Task OptionalPreferencesCanMuteUpdatesButNeverMandatoryTasks()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db); var services = Services(db);
        await services.Inbox.SavePreferenceAsync(User(s.First, s.Company), "recruitment", false, false, false, default);
        var req = Request(s); db.Add(req); await db.SaveChangesAsync(); await services.Processor.ProcessAsync(default);
        var list = await services.Inbox.ListAsync(User(s.First, s.Company), "hr-manager", null, null, null, false, 1, 20, default);
        Assert.Single(list.Items); Assert.True(list.Items[0].ActionRequired);
        await services.Inbox.SavePreferenceAsync(User(s.Requester, s.Company), "recruitment", false, false, false, default);
        req = await db.Set<JobRequisition>().SingleAsync(x => x.Id == req.Id); req.StatusId = s.Approved; await db.SaveChangesAsync(); await services.Processor.ProcessAsync(default);
        list = await services.Inbox.ListAsync(User(s.Requester, s.Company), "hr-manager", null, null, null, false, 1, 20, default);
        Assert.Empty(list.Items);
        await services.Inbox.SavePreferenceAsync(User(s.Requester, s.Company), "recruitment", true, false, false, default);
        Assert.Single((await services.Inbox.ListAsync(User(s.Requester, s.Company), "hr-manager", null, null, null, false, 1, 20, default)).Items);
    }

    [Fact]
    public async Task PayslipsOnlyNotifyAfterPublicationAndRemainDeduplicated()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db);
        var run = new PayrollRun { CompanyId = s.Company, Status = "Approved" }; db.Add(run); await db.SaveChangesAsync();
        var slip = new Payslip { PayrollRunID = run.PayrollRunID, EmployeeID = s.Employee, BasicSalary = 87654 }; db.Add(slip); await db.SaveChangesAsync();
        var services = Services(db); await services.Processor.ProcessAsync(default);
        Assert.False(await db.NotificationRecipients.AnyAsync(x => x.EntityType == nameof(Payslip) && x.EntityId == slip.PayslipID));
        run = await db.PayrollRuns.SingleAsync(x => x.PayrollRunID == run.PayrollRunID); run.Status = "Paid"; await db.SaveChangesAsync(); await services.Processor.ProcessAsync(default);
        var row = await db.NotificationRecipients.SingleAsync(x => x.EntityType == nameof(Payslip) && x.EntityId == slip.PayslipID);
        Assert.Equal(s.Requester, row.UserId); Assert.DoesNotContain("87654", row.Summary);
        db.NotificationEvents.Add(new NotificationEvent { OperationId = Guid.NewGuid(), EntityType = nameof(PayrollRun), EntityId = run.PayrollRunID, State = "Paid", CreatedAt = DateTimeOffset.UtcNow, NextAttemptAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(); await services.Processor.ProcessAsync(default);
        Assert.Equal(1, await db.NotificationRecipients.CountAsync(x => x.EntityType == nameof(Payslip) && x.EntityId == slip.PayslipID));
    }

    [Fact]
    public async Task DisabledEmailIsNotFalselyMarkedDelivered()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db);
        db.Add(new LeaveApplication { UserId = s.Requester.ToString(), ApproverUserId = s.First.ToString() }); await db.SaveChangesAsync();
        var services = Services(db, email: false); await services.Processor.ProcessAsync(default);
        Assert.Empty(services.Mail.Messages);
        Assert.True(await db.NotificationDeliveries.AnyAsync(x => x.Channel == "EMAIL" && x.Status == "PENDING" && x.ErrorCode == "EMAIL_DISABLED" && x.Attempts == 0));
    }

    [Fact]
    public async Task CaptureFailureRollsBackGeneratedIdentityAndCanBeRetriedSafely()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.notification_events ADD CONSTRAINT CK_notification_test_failure CHECK (State <> N'FAIL_CAPTURE')");
        var leave = new LeaveApplication { UserId = s.Requester.ToString(), ApproverUserId = s.First.ToString(), Status = "FAIL_CAPTURE" };
        db.Add(leave);
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.False(await db.LeaveApplications.AnyAsync(x => x.UserId == s.Requester.ToString()));
            Assert.Equal(EntityState.Added, db.Entry(leave).State);
            leave.Status = "Pending"; await db.SaveChangesAsync();
            Assert.Single(await db.LeaveApplications.Where(x => x.UserId == s.Requester.ToString()).ToListAsync());
            Assert.Single(await db.NotificationEvents.Where(x => x.EntityType == nameof(LeaveApplication) && x.EntityId == leave.Id).ToListAsync());
        }
        finally { await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.notification_events DROP CONSTRAINT CK_notification_test_failure"); }
    }

    [Fact]
    public async Task ApplicationFillUpInterviewAndOfferUpdatesUseAssignedRecipientsAndCorrectRecordLinks()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db);
        db.ReferenceValues.Add(new ReferenceValue { Id = s.Company + 12, ReferenceTypeId = s.Company, ValueCode = "NEW", ValueName = "New", IsActive = true });
        await db.SaveChangesAsync();
        var vacancy = new JobVacancy { CompanyId = s.Company, RecruiterUserId = s.First, VacancyCode = "VAC-" + s.Company, Title = "Private vacancy" }; db.Add(vacancy); await db.SaveChangesAsync();
        var app = new JobApplication { AppliedCompanyId = s.Company, VacancyId = vacancy.Id, ApplicationNo = "APP-" + s.Company, StatusId = s.Company + 12 }; db.Add(app); await db.SaveChangesAsync();
        var services = Services(db); await services.Processor.ProcessAsync(default);
        var applicationTask = await db.NotificationRecipients.SingleAsync(x => x.EntityType == nameof(JobApplication) && x.EntityId == app.Id);
        Assert.Equal(s.First, applicationTask.UserId); Assert.True(await services.Access.IsOpenAsync(applicationTask, default));
        Assert.Empty(await db.NotificationDeliveries.Where(x => x.RecipientId == applicationTask.Id && x.Channel == "EMAIL").ToListAsync());
        var form = new ApplicantFillUpForm { ApplicationId = app.Id, AssignedRecruiterUserId = s.First, Status = "FILLUP_SUBMITTED" }; db.Add(form); await db.SaveChangesAsync();
        await services.Processor.ProcessAsync(default);
        var formTask = await db.NotificationRecipients.SingleAsync(x => x.EntityType == nameof(JobApplication) && x.EntityId == app.Id && x.State == "employee-fill-up-forms");
        Assert.EndsWith("employee-fill-up-forms?mode=view&id=" + form.Id, await services.Inbox.OpenAsync(User(s.First, s.Company), "hr-manager", formTask.Id, default));
        var interview = new ApplicationInterview { ApplicationId = app.Id, ScheduledStart = DateTimeOffset.UtcNow.AddDays(-1), ScheduledEnd = DateTimeOffset.UtcNow.AddHours(-20), DecisionDueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), CalendarSequence = 1 };
        db.Add(interview); await db.SaveChangesAsync();
        db.Add(new ApplicationInterviewer { InterviewId = interview.Id, InterviewerUserId = s.Final, InterviewerEmployeeId = s.Final }); await db.SaveChangesAsync();
        await services.Processor.ProcessAsync(default);
        var interviewTask = await db.NotificationRecipients.SingleAsync(x => x.EntityType == nameof(ApplicationInterview) && x.EntityId == interview.Id && x.ResolvedAt == null);
        Assert.Equal(s.Final, interviewTask.UserId); Assert.True(await services.Access.IsOpenAsync(interviewTask, default));
        interview = await db.Set<ApplicationInterview>().SingleAsync(x => x.Id == interview.Id); interview.CalendarSequence = 2; interview.ScheduledStart = DateTimeOffset.UtcNow.AddHours(-10); await db.SaveChangesAsync();
        await services.Processor.ProcessAsync(default);
        Assert.Single(await db.NotificationRecipients.Where(x => x.EntityType == nameof(ApplicationInterview) && x.EntityId == interview.Id && x.ResolvedAt == null).ToListAsync());
        db.Add(new InterviewFeedback { InterviewId = interview.Id, InterviewerEmployeeId = s.Final, SubmittedAt = DateTimeOffset.UtcNow }); await db.SaveChangesAsync(); await services.Processor.ProcessAsync(default);
        Assert.Empty(await db.NotificationRecipients.Where(x => x.EntityType == nameof(ApplicationInterview) && x.EntityId == interview.Id && x.ResolvedAt == null).ToListAsync());
        var offer = new JobOffer { ApplicationId = app.Id, OfferNo = "OFF-" + s.Company, StatusId = s.Approved, BasicSalary = 998877 }; db.Add(offer); await db.SaveChangesAsync(); await services.Processor.ProcessAsync(default);
        var offerNotice = await db.NotificationRecipients.SingleAsync(x => x.EntityType == nameof(JobApplication) && x.EntityId == app.Id && x.State == "job-offers:" + offer.Id);
        Assert.EndsWith("job-offers?mode=view&id=" + offer.Id, await services.Inbox.OpenAsync(User(s.First, s.Company), "hr-manager", offerNotice.Id, default));
        Assert.DoesNotContain("998877", offerNotice.Summary);
        Assert.False(await db.NotificationRecipients.AnyAsync(x => x.EntityType == nameof(JobApplication) && x.EntityId == app.Id && x.UserId == s.Other));
    }

    [Fact]
    public async Task AssetAssignmentReturnAndMaintenanceHaveSafeRecipientRouting()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db);
        var asset = new CompanyAsset { CompanyId = s.Company, Code = "A" + s.Company, Name = "Private asset", CreatedBy = s.First }; db.Add(asset); await db.SaveChangesAsync();
        var assignment = new AssetAssignment { AssetId = asset.Id, EmployeeId = s.Employee, AssignedBy = s.First, ExpectedReturnDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)) }; db.Add(assignment); await db.SaveChangesAsync();
        var maintenance = new AssetMaintenance { AssetId = asset.Id, CreatedBy = s.First, Description = "Private maintenance" }; db.Add(maintenance); await db.SaveChangesAsync();
        var services = Services(db); await services.Processor.ProcessAsync(default);
        var row = await db.NotificationRecipients.SingleAsync(x => x.EntityType == nameof(AssetAssignment) && x.EntityId == assignment.Id);
        Assert.Equal(s.Requester, row.UserId); Assert.True(await services.Access.IsOpenAsync(row, default));
        Assert.EndsWith("/asset-management/my-assets", await services.Inbox.OpenAsync(User(s.Requester, s.Company), "hr-manager", row.Id, default));
        Assert.True(await db.NotificationRecipients.AnyAsync(x => x.EntityType == nameof(AssetMaintenance) && x.EntityId == maintenance.Id && x.UserId == s.First));
        assignment = await db.Set<AssetAssignment>().SingleAsync(x => x.Id == assignment.Id); assignment.ReturnDate = DateOnly.FromDateTime(DateTime.UtcNow); await db.SaveChangesAsync(); await services.Processor.ProcessAsync(default);
        Assert.False(await services.Access.IsOpenAsync(row, default));
        Assert.True(await db.NotificationRecipients.AnyAsync(x => x.EntityType == nameof(AssetAssignment) && x.EntityId == assignment.Id && x.State == "RETURNED" && !x.RequiresAction));
    }

    [Fact]
    public async Task DeliveryFailureBacksOffAndCanResumeWithoutCreatingAnotherRecipient()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db);
        db.Add(new LeaveApplication { UserId = s.Requester.ToString(), ApproverUserId = s.First.ToString() }); await db.SaveChangesAsync();
        var normal = Services(db); var failing = new NotificationProcessor(db, new NotificationRouter(db, normal.Access), normal.Access, normal.Hub,
            new FailingMail(), Options.Create(new NotificationOptions { PublicBaseUrl = "https://hrms.invalid.test" }));
        await failing.ProcessAsync(default);
        var delivery = await db.NotificationDeliveries.SingleAsync(x => x.Channel == "EMAIL" && db.NotificationRecipients.Any(r => r.Id == x.RecipientId && r.UserId == s.First));
        Assert.Equal("PENDING", delivery.Status); Assert.Equal("DELIVERY_FAILED", delivery.ErrorCode); Assert.Equal(1, delivery.Attempts); Assert.True(delivery.NextAttemptAt > DateTimeOffset.UtcNow);
        await db.NotificationDeliveries.Where(x => x.Id == delivery.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        await normal.Processor.ProcessAsync(default);
        Assert.Equal("DELIVERED", (await db.NotificationDeliveries.AsNoTracking().SingleAsync(x => x.Id == delivery.Id)).Status);
        Assert.Single(await db.NotificationRecipients.Where(x => x.UserId == s.First && x.Category == "leave").ToListAsync());
    }
    private sealed class FailingMail : IHrmsEmailSender
    {
        public int Calls { get; private set; }
        public Task SendPasswordResetAsync(string email, string url, CancellationToken ct) => throw new NotSupportedException();
        public Task SendAsync(EmailMessage message, CancellationToken ct) { Calls++; throw new InvalidOperationException("Simulated provider failure with private details that must never be logged/stored."); }
    }

    [Fact]
    public async Task InboxAndPushProcessingDoNotWaitForEmailProvider()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db);
        var leave = new LeaveApplication { UserId = s.Requester.ToString(), ApproverUserId = s.First.ToString() }; db.Add(leave); await db.SaveChangesAsync();
        var services = Services(db); var mail = new FailingMail();
        var processor = new NotificationProcessor(db, new NotificationRouter(db, services.Access), services.Access, services.Hub, mail,
            Options.Create(new NotificationOptions { PublicBaseUrl = "https://hrms.invalid.test" }));
        await processor.ProcessAsync(default, deliverEmail: false);
        Assert.Equal(0, mail.Calls);
        var recipient = await db.NotificationRecipients.SingleAsync(x => x.EntityType == nameof(LeaveApplication) && x.EntityId == leave.Id);
        Assert.True(await db.NotificationDeliveries.AnyAsync(x => x.RecipientId == recipient.Id && x.Channel == "PUSH" && x.Status == "DELIVERED"));
        Assert.True(await db.NotificationDeliveries.AnyAsync(x => x.RecipientId == recipient.Id && x.Channel == "EMAIL" && x.Status == "PENDING" && x.Attempts == 0));
        await processor.DeliverEmailsAsync(default); Assert.True(mail.Calls > 0);
        Assert.True(await db.NotificationDeliveries.AnyAsync(x => x.RecipientId == recipient.Id && x.Channel == "EMAIL" && x.Status == "PENDING" && x.ErrorCode == "DELIVERY_FAILED"));
    }

    [Fact]
    public async Task HiringDecisionTaskRequiresFinalFeedbackReleaseSensitiveAndApprovalRights()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db);
        db.ReferenceValues.AddRange(new ReferenceValue { Id = s.Company + 12, ReferenceTypeId = s.Company, ValueCode = "INTERVIEW", ValueName = "Interview", IsActive = true },
            new ReferenceValue { Id = s.Company + 13, ReferenceTypeId = s.Company, ValueCode = "COMPLETED", ValueName = "Completed", IsActive = true }); await db.SaveChangesAsync();
        var vacancy = new JobVacancy { CompanyId = s.Company, RecruiterUserId = s.First, VacancyCode = "DEC" + s.Company }; db.Add(vacancy); await db.SaveChangesAsync();
        var app = new JobApplication { AppliedCompanyId = s.Company, VacancyId = vacancy.Id, ApplicationNo = "DEC" + s.Company, StatusId = s.Company + 12 }; db.Add(app); await db.SaveChangesAsync();
        var interview = new ApplicationInterview { ApplicationId = app.Id, StatusId = s.Company + 13, ScheduledStart = DateTimeOffset.UtcNow.AddDays(-2), ScheduledEnd = DateTimeOffset.UtcNow.AddDays(-1), DecisionDueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)) }; db.Add(interview); await db.SaveChangesAsync();
        db.Add(new ApplicationInterviewer { InterviewId = interview.Id, InterviewerEmployeeId = s.Final, InterviewerUserId = s.Final }); await db.SaveChangesAsync();
        var nav = new TestNavigation(); var services = Services(db, nav); await services.Processor.ProcessAsync(default);
        Assert.False(await db.NotificationRecipients.AnyAsync(x => x.EntityId == app.Id && x.EntityType == nameof(JobApplication) && x.State == "decision:" + interview.Id));
        var feedback=new InterviewFeedback { InterviewId = interview.Id, InterviewerEmployeeId = s.Final };
        db.Add(feedback); await db.SaveChangesAsync(); await services.Processor.ProcessAsync(default);
        Assert.False(await db.NotificationRecipients.AnyAsync(x=>x.EntityId==app.Id&&x.EntityType==nameof(JobApplication)&&x.State=="decision:"+interview.Id));
        feedback=await db.Set<InterviewFeedback>().SingleAsync(f=>f.Id==feedback.Id);feedback.SubmittedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync();await services.Processor.ProcessAsync(default);
        Assert.False(await db.NotificationRecipients.AnyAsync(x=>x.EntityId==app.Id&&x.EntityType==nameof(JobApplication)&&x.State=="decision:"+interview.Id));
        interview=await db.Set<ApplicationInterview>().SingleAsync(x=>x.Id==interview.Id);interview.EvaluationsReleasedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync();await services.Processor.ProcessAsync(default);
        var task = await db.NotificationRecipients.SingleAsync(x => x.EntityId == app.Id && x.EntityType == nameof(JobApplication) && x.State == "decision:" + interview.Id);
        Assert.True(task.RequiresAction); Assert.NotNull(task.DueAt); Assert.True(await services.Access.IsOpenAsync(task, default));
        await services.Processor.ProcessAsync(default);
        Assert.Equal(1,await db.NotificationRecipients.CountAsync(x=>x.EntityId==app.Id&&x.EntityType==nameof(JobApplication)&&x.State=="decision:"+interview.Id));
        nav.Sensitive = false; services.Access.Reset(); Assert.False(await services.Access.CanViewAsync(task, default));
        nav.Sensitive = true; nav.Edit = false; services.Access.Reset(); Assert.True(await services.Access.CanViewAsync(task, default));
        nav.Approve=false;services.Access.Reset();Assert.False(await services.Access.CanViewAsync(task,default));nav.Approve=true;
        nav.Edit = true; services.Access.Reset();
        interview = await db.Set<ApplicationInterview>().SingleAsync(x => x.Id == interview.Id); interview.FeedbackLockedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); await services.Processor.ProcessAsync(default);
        Assert.NotNull((await db.NotificationRecipients.AsNoTracking().SingleAsync(x => x.Id == task.Id)).ResolvedAt);
    }

    [Fact]
    public async Task MutingInternalRecruitmentEmailKeepsCandidateConfirmationAndPrivateEmailPipeline()
    {
        await using var db = fixture.NewContext(true); var s = await Seed(db); var services = Services(db);
        await services.Inbox.SavePreferenceAsync(User(s.First, s.Company), "recruitment", true, false, false, default);
        var vacancy = new JobVacancy { CompanyId = s.Company, RecruiterUserId = s.First, VacancyCode = "MAIL" + s.Company }; db.Add(vacancy); await db.SaveChangesAsync();
        var app = new JobApplication { AppliedCompanyId = s.Company, VacancyId = vacancy.Id, ApplicationNo = "MAIL" + s.Company, StatusId = s.Submitted }; db.Add(app); await db.SaveChangesAsync();
        db.Add(new ApplicantPersonalDetail { ApplicationId = app.Id, FullName = "Private candidate", PersonalEmail = "candidate@invalid.test" }); await db.SaveChangesAsync();
        var config = new ConfigurationBuilder().Build();
        var messaging = new RecruitmentMessaging(db, new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider(), new RecruitmentSettings(db, config),templates:EmailTemplateTestSetup.Renderer(db));
        await messaging.ApplicationReceivedAsync(s.Company, app, default); await db.SaveChangesAsync();
        Assert.True(await db.Set<RecruitmentEmail>().AnyAsync(x => x.ApplicationId == app.Id && x.DeduplicationKey == "received:" + app.Id));
        Assert.False(await db.Set<RecruitmentEmail>().AnyAsync(x => x.ApplicationId == app.Id && x.DeduplicationKey == "received-hr:" + app.Id));
    }

    [Fact]
    public async Task CourseNotification_CanViewAndIsOpen_WhenCourseInProgress()
    {
        await using var db = fixture.NewContext(true);
        var s = await Seed(db);
        var (access, inbox, _, _, _) = Services(db);

        var course = new Course
        {
            Id = Interlocked.Add(ref seed, 20),
            CompanyId = s.Company,
            Title = "Security Training",
            Status = "Published",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Courses.Add(course);

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 20),
            CompanyId = s.Company,
            CourseId = course.Id,
            EmployeeId = s.Employee,
            UserId = s.Requester,
            Status = "In Progress",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseEnrollments.Add(enrollment);

        var notifEvent = new NotificationEvent
        {
            OperationId = Guid.NewGuid(),
            EntityType = "Course",
            EntityId = course.Id,
            State = "REMINDER",
            CreatedAt = DateTimeOffset.UtcNow,
            NextAttemptAt = DateTimeOffset.UtcNow
        };
        db.NotificationEvents.Add(notifEvent);
        await db.SaveChangesAsync();

        var notif = new NotificationRecipient
        {
            EventId = notifEvent.Id,
            UserId = s.Requester,
            CompanyId = s.Company,
            Category = "LEARNING",
            Kind = "REMINDER",
            EntityType = "Course",
            EntityId = course.Id,
            State = "REMINDER",
            DeduplicationKey = $"learning-{course.Id}-{s.Requester}",
            Title = "Training Reminder",
            Summary = "Please complete course",
            ModuleSlug = "my-training",
            RequiresAction = true,
            InAppVisible = true,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.NotificationRecipients.Add(notif);
        await db.SaveChangesAsync();

        var canView = await access.CanViewAsync(notif, CancellationToken.None);
        Assert.True(canView);

        var isOpen = await access.IsOpenAsync(notif, CancellationToken.None);
        Assert.True(isOpen);

        var principal = User(s.Requester, s.Company);
        var result = await inbox.ListAsync(principal, "EMPLOYEE", null, null, null, false, 1, 20, CancellationToken.None);
        Assert.Contains(result.Items, i => i.Id == notif.Id);
    }

    public sealed class TestNavigation : INavigationPermissionService
    {
        public RoleDashboardDefinition? Menu { get; set; }
        public bool Allowed { get; set; } = true;
        public bool Sensitive { get; set; } = true;
        public bool Edit { get; set; } = true;
        public bool Approve { get; set; } = true;
        public string? OnlyModule { get; set; }
        public IReadOnlySet<string> AllowedActions { get; set; } = new HashSet<string>();
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? code) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal u, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal u, CancellationToken ct = default) => Task.FromResult(Menu ?? new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal u, string? slug, CancellationToken ct = default) => Task.FromResult<ModuleAccess?>(Allowed && (OnlyModule == null || slug == OnlyModule) ? new ModuleAccess(1, "TEST", "Test", slug!, "Test", true, Edit, false, Approve, false, Sensitive) { AllowedActions = AllowedActions } : null);
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal u, CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }
    public sealed class FakeHub : IHubContext<NotificationHub>, IHubClients, IGroupManager, IClientProxy
    {
        public List<(string Method, object?[] Args)> Messages { get; } = [];
        public IHubClients Clients => this; public IGroupManager Groups => this; public IClientProxy All => this;
        public IClientProxy AllExcept(IReadOnlyList<string> ids) => this; public IClientProxy Client(string id) => this;
        public IClientProxy ClientsProxy(IReadOnlyList<string> ids) => this;
        IClientProxy IHubClients<IClientProxy>.Clients(IReadOnlyList<string> ids) => this;
        public IClientProxy Group(string name) => this; public IClientProxy GroupExcept(string name, IReadOnlyList<string> ids) => this;
        public IClientProxy GroupsProxy(IReadOnlyList<string> names) => this;
        IClientProxy IHubClients<IClientProxy>.Groups(IReadOnlyList<string> names) => this;
        public IClientProxy User(string id) => this; public IClientProxy Users(IReadOnlyList<string> ids) => this;
        public Task AddToGroupAsync(string id, string group, CancellationToken ct = default) => Task.CompletedTask;
        public Task RemoveFromGroupAsync(string id, string group, CancellationToken ct = default) => Task.CompletedTask;
        public Task SendCoreAsync(string method, object?[] args, CancellationToken ct = default) { Messages.Add((method, args)); return Task.CompletedTask; }
    }
}
