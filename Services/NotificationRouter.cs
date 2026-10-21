using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using HrmsLogin.Models.EmployeeDetails;

namespace HrmsLogin.Services;

// Routing uses committed assignments, not role-wide HR broadcasts. Existing candidate
// and recruiter emails are kept in RecruitmentMessaging; no second email is queued here.
public sealed class NotificationRouter(
    HrmsDbContext db,
    NotificationAccess access,
    IOptions<NotificationOptions>? options = null,EmailTemplateRenderer? templates=null
)
{
    public async Task RouteAsync(NotificationEvent e, CancellationToken ct)
    {
        switch (e.EntityType)
        {
            case nameof(JobRequisition): await RequestAsync(e, e.EntityId, ct); break;
            case nameof(RequisitionHrRoute):
                var route = await db.Set<RequisitionHrRoute>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == e.EntityId, ct);
                if (route != null && e.State == route.Stage + ":" + route.Revision) await RequestAsync(e, route.RequisitionId, ct);
                break;
            case nameof(JobRequisitionApproval):
                var approval = await db.Set<JobRequisitionApproval>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == e.EntityId, ct);
                if (approval != null)
                    await RequestAsync(e, approval.RequisitionId, ct);
                break;
            case nameof(JobApplication):
                var app = await db.Set<JobApplication>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == e.EntityId && x.DeletedAt == null, ct);
                if (app != null && app.StatusId.ToString() == e.State)
                {
                    var code = await Code(app.StatusId, ct);
                    if (code is not ("DRAFT" or "INVITED"))
                        await RecruiterAsync(
                            e,
                            app.Id,
                            "Application updated",
                            "Application status: " + code + ".",
                            "candidates-applicants",
                            code is "NEW" or "SUBMITTED",
                            ct,
                            existingEmail: code is "NEW" or "SUBMITTED"
                        );
                }
                break;
            case nameof(ApplicantFillUpForm):
                var form = await db.Set<ApplicantFillUpForm>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == e.EntityId && x.DeletedAt == null, ct);
                if (
                    form != null
                    && form.Status == e.State
                    && form.Status is not ("FILLUP_INVITED" or "FILLUP_IN_PROGRESS")
                )
                    await RecruiterAsync(
                        e,
                        form.ApplicationId,
                        "Employee fill-up form updated",
                        "Form status: " + form.Status + ".",
                        "employee-fill-up-forms",
                        form.Status == "FILLUP_SUBMITTED",
                        ct,
                        form.AssignedRecruiterUserId,
                        existingEmail: form.Status == "FILLUP_SUBMITTED"
                    );
                break;
            case nameof(ApplicationInterview):
                await InterviewAsync(e, e.EntityId, ct);
                break;
            case nameof(ApplicationInterviewer):
                var interviewer = await db.Set<ApplicationInterviewer>()
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == e.EntityId, ct);
                if (interviewer != null)
                    await InterviewAsync(e, interviewer.InterviewId, ct);
                break;
            case nameof(InterviewFeedback):
                var feedback = await db.Set<InterviewFeedback>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == e.EntityId && x.DeletedAt == null, ct);
                if (feedback?.SubmittedAt != null)
                {
                    var interview = await db.Set<ApplicationInterview>()
                        .AsNoTracking()
                        .SingleOrDefaultAsync(
                            x => x.Id == feedback.InterviewId && x.DeletedAt == null,
                            ct
                        );
                    if (interview != null)
                    {
                        await RecruiterAsync(
                            e,
                            interview.ApplicationId,
                            "Interview feedback submitted",
                            "Assigned interview feedback is available for review.",
                            "interviews:" + interview.Id,
                            false,
                            ct
                        );
                        await DecisionTaskAsync(e, interview, ct);
                    }
                }
                break;
            case nameof(ApplicationDecision):
                var decision = await db.Set<ApplicationDecision>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == e.EntityId && x.DeletedAt == null, ct);
                if (decision != null)
                    await RecruiterAsync(
                        e,
                        decision.ApplicationId,
                        "Screening decision recorded",
                        "The application decision has been updated.",
                        "candidates-applicants",
                        false,
                        ct
                    );
                break;
            case nameof(JobOffer):
                var offer = await db.Set<JobOffer>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == e.EntityId && x.DeletedAt == null, ct);
                if (offer != null && offer.StatusId.ToString() == e.State)
                {
                    var offerStatus = await Code(offer.StatusId, ct);
                    await RecruiterAsync(
                        e,
                        offer.ApplicationId,
                        "Offer updated",
                        "Offer status: " + offerStatus + ".",
                        "job-offers:" + offer.Id,
                        false,
                        ct,
                        existingEmail: offerStatus is "ACCEPTED" or "REJECTED"
                    );
                }
                break;
            case nameof(OnboardingCase):
                await OnboardingAsync(e, e.EntityId, null, ct);
                break;
            case nameof(OnboardingTask):
                var task = await db.Set<OnboardingTask>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == e.EntityId && x.DeletedAt == null, ct);
                if (task != null)
                    await OnboardingAsync(e, task.OnboardingCaseId, task, ct);
                break;
            case nameof(LeaveApplication):
                await LeaveAsync(e, ct);
                break;
            case nameof(PayrollRun):
                await PayrollAsync(e, ct);
                await PayslipsAsync(e, ct);
                break;
            case nameof(AssetAssignment):
                await AssignmentAsync(e, ct);
                break;
            case nameof(AssetMaintenance):
                await MaintenanceAsync(e, ct);
                break;
            case nameof(EmployeeOvertimePay):
                var ot = await db.Set<EmployeeOvertimePay>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.EmployeeOvertimeID == e.EntityId, ct);
                if (ot != null)
                    await ApplicationAsync(
                        e,
                        ot.EmployeeID,
                        ot.Status,
                        "Overtime claim",
                        "payroll",
                        "overtime-approval",
                        "overtime-claim",
                        ct
                    );
                break;
            case nameof(ClaimApplication):
                var claim = await db.Set<ClaimApplication>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == e.EntityId, ct);
                if (claim != null)
                    await ApplicationAsync(
                        e,
                        claim.EmployeeId,
                        claim.Status,
                        "Claim",
                        "payroll",
                        "claims-approval",
                        "my-claims",
                        ct
                    );
                break;
            case nameof(PayrollErrorReport):
                await DisputeAsync(e, ct);
                break;
            case nameof(PayrollItem):
                await ReviewReminderAsync(e, ct);
                break;
        }
        // Keep an auditable skipped state for workflows without a routable recipient.
        e.Status = db.NotificationRecipients.Local.Any(x => x.EventId == e.Id)
            ? "PROCESSED"
            : "NO_RECIPIENT";
    }

    private Task<long?> CompanyOf(long employeeId, CancellationToken ct) =>
        db
            .Employees.Where(x => x.Id == employeeId && x.DeletedAt == null)
            .Select(x => (long?)x.CompanyId)
            .SingleOrDefaultAsync(ct);

    private Task<long?> UserOf(long employeeId, CancellationToken ct) =>
        db
            .Users.Where(x => x.EmployeeId == employeeId && x.IsActive && x.DeletedAt == null)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(ct);

    // Candidate approvers by role. NotificationAccess.CanViewAsync still enforces company access
    // and the module's CanApprove right before anything is shown or emailed.
    private async Task<List<long>> ApproversAsync(CancellationToken ct)
    {
        var codes = options?.Value.ApproverRoleCodes ?? ["HR_MANAGER", "SUPER_ADMIN"];
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return await (
            from ur in db.Set<UserRole>()
            join r in db.Set<Role>() on ur.RoleId equals r.Id
            join u in db.Users on ur.UserId equals u.Id
            where
                codes.Contains(r.RoleCode)
                && r.IsActive
                && r.DeletedAt == null
                && u.IsActive
                && u.DeletedAt == null
                && ur.ValidFrom <= today
                && (ur.ValidUntil == null || ur.ValidUntil >= today)
            select u.Id
        )
            .Distinct()
            .ToListAsync(ct);
    }

    // Pending -> approvers (task). Approved/Rejected/Cancelled -> the applicant (update).
    private async Task ApplicationAsync(
        NotificationEvent e,
        long employeeId,
        string status,
        string label,
        string category,
        string approverModule,
        string ownerModule,
        CancellationToken ct
    )
    {
        if (!e.State.Equals(status, StringComparison.OrdinalIgnoreCase))
            return;
        var company = await CompanyOf(employeeId, ct);
        if (!company.HasValue)
            return;
        var owner = await UserOf(employeeId, ct);
        if (status.Equals("Pending", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var approver in (await ApproversAsync(ct)).Where(x => x != owner))
                await Add(
                    e,
                    approver,
                    company.Value,
                    category,
                    label + " approval required",
                    $"A {label.ToLowerInvariant()} is awaiting your decision.",
                    approverModule,
                    e.EntityType,
                    e.EntityId,
                    "Pending",
                    true,
                    null,
                    false,
                    ct
                );
        }
        else if (owner.HasValue && status is "Approved" or "Rejected" or "Cancelled")
        {
            var verb = status.ToLowerInvariant();
            await Add(
                e,
                owner.Value,
                company.Value,
                category,
                $"{label} {verb}",
                $"Your {label.ToLowerInvariant()} has been {verb}.",
                ownerModule,
                e.EntityType,
                e.EntityId,
                status,
                false,
                null,
                false,
                ct
            );
        }
    }

    private async Task DisputeAsync(NotificationEvent e, CancellationToken ct)
    {
        var r = await db
            .PayrollErrorReports.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == e.EntityId, ct);
        if (r == null || r.Status != e.State)
            return;
        var company = await CompanyOf(r.EmployeeId, ct);
        if (!company.HasValue)
            return;
        if (r.Status == "Pending")
        {
            var owner = await UserOf(r.EmployeeId, ct);
            foreach (var approver in (await ApproversAsync(ct)).Where(x => x != owner))
                await Add(
                    e,
                    approver,
                    company.Value,
                    "payroll",
                    "Payroll error reported",
                    "An employee reported an issue with their payroll. Review it on the payroll run page.",
                    "payroll-run",
                    nameof(PayrollErrorReport),
                    r.Id,
                    "Pending",
                    true,
                    null,
                    false,
                    ct
                );
        }
        else if (
            r.Status is "Amended" or "CarriedOver" or "Rejected"
            && await UserOf(r.EmployeeId, ct) is long user
        )
        {
            var text = r.Status switch
            {
                "Amended" => "Your payroll report was accepted and corrected in the current run.",
                "CarriedOver" =>
                    "Your payroll report was accepted. The adjustment will be paid in the next payroll run.",
                _ =>
                    "Your payroll report was reviewed and not accepted. See My Payroll for the remarks.",
            };
            await Add(
                e,
                user,
                company.Value,
                "payroll",
                "Payroll report update",
                text,
                "my-payroll",
                nameof(PayrollErrorReport),
                r.Id,
                r.Status,
                false,
                null,
                false,
                ct
            );
        }
    }

    private async Task ReviewReminderAsync(NotificationEvent e, CancellationToken ct)
    {
        if (e.State != "REMINDER")
            return;
        var item = await db
            .PayrollItems.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == e.EntityId, ct);
        if (item == null || item.EmployeeViewedAt != null)
            return;
        var run = await db
            .PayrollRuns.AsNoTracking()
            .SingleOrDefaultAsync(x => x.PayrollRunID == item.PayrollRunId, ct);
        if (run == null || !PayrollReview.OpenStatuses.Contains(run.Status ?? ""))
            return;
        var company = await CompanyOf(item.EmployeeId, ct);
        var user = await UserOf(item.EmployeeId, ct);
        if (company.HasValue && user.HasValue)
            await Add(
                e,
                user.Value,
                company.Value,
                "payroll",
                "Please review your payroll",
                "Your payroll is ready. Review it and report any errors before the bank file is generated.",
                "my-payroll",
                nameof(PayrollItem),
                item.Id,
                "REMINDER",
                true,
                null,
                false,
                ct
            );
    }

    private async Task<string> Code(long? id, CancellationToken ct) =>
        await db
            .ReferenceValues.Where(x => x.Id == id)
            .Select(x => x.ValueCode)
            .FirstOrDefaultAsync(ct)
        ?? "UPDATED";

    private async Task RequestAsync(NotificationEvent e, long id, CancellationToken ct)
    {
        var r = await db.Set<JobRequisition>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct);
        if (r == null || (e.EntityType == nameof(JobRequisition) && r.StatusId.ToString() != e.State)) return;
        var hrTable = await db.Database.SqlQueryRaw<bool>("SELECT CAST(CASE WHEN OBJECT_ID('dbo.requisition_hr_routes','U') IS NULL THEN 0 ELSE 1 END AS bit) AS [Value]").SingleAsync(ct);
        var hr = hrTable ? await db.Set<RequisitionHrRoute>().AsNoTracking().SingleOrDefaultAsync(x => x.RequisitionId == id && x.CompanyId == r.CompanyId, ct) : null;
        if (hr != null)
        {
            var target = hr.Stage switch { "PENDING_HR" => hr.ReviewerUserId, "PENDING_MANAGEMENT" => hr.ManagementUserId, _ => r.CreatedBy };
            if (target.HasValue && hr.Stage != "DRAFT") await Add(e, target.Value, r.CompanyId, "recruitment", "Requisition " + hr.Stage.Replace('_',' ').ToLowerInvariant(),
                "Your assigned requisition has an update. Open the record for details.", "recruitment-management", nameof(JobRequisition), id,
                hr.Stage + ":" + hr.Revision, hr.Stage is "PENDING_HR" or "PENDING_MANAGEMENT" or "RETURNED", null, true, ct,
                key: $"hr-review:{r.CompanyId}:{id}:{hr.Revision}:{hr.Stage}:{target.Value}");
            return;
        }
        var status = await Code(r.StatusId, ct);
        var first = await db.Set<JobRequisitionApproval>()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.RequisitionId == id && x.LevelNo == 1 && x.DeletedAt == null,
                ct
            );
        if (status == "SUBMITTED")
        {
            var final = first?.Decision == "APPROVED";
            var user = final ? r.SecondApproverId : r.FirstApproverId;
            if (user.HasValue && (first == null || final))
                await Add(e, user.Value, r.CompanyId, "recruitment", "Requisition approval required",
                    final ? "First approval is complete. Review the requisition and any pending HR completion before final approval." : "A submitted requisition awaits your first approval.",
                    "recruitment-management", nameof(JobRequisition), id, final ? "FINAL" : "FIRST", true, null, true, ct);
        }
        else if (status is "APPROVED" or "FULFILLED" or "REJECTED" or "CANCELLED")
        {
            var decision = status == "FULFILLED" ? "APPROVED" : status;
            var requester = r.CreatedBy ?? await db.Users.Where(x => x.EmployeeId == r.RequestedByEmployeeId).Select(x => (long?)x.Id).FirstOrDefaultAsync(ct);
            if (requester.HasValue) await Add(e, requester.Value, r.CompanyId, "recruitment", "Requisition " + decision.ToLowerInvariant(),
                "Your requisition has a new decision. Open the record for details.", "recruitment-management", nameof(JobRequisition), id, status, false, null, true, ct);
            var recruiters = await db.Set<JobVacancy>().Where(x => x.RequisitionId == id && x.DeletedAt == null && x.RecruiterUserId != null).Select(x => x.RecruiterUserId!.Value).Distinct().ToListAsync(ct);
            foreach (var user in recruiters.Where(x => x != requester)) await Add(e, user, r.CompanyId, "recruitment", "Requisition updated", "A requisition linked to your vacancy has a new decision.", "recruitment-management", nameof(JobRequisition), id, status, false, null, false, ct);
        }
    }

    private async Task RecruiterAsync(
        NotificationEvent e,
        long appId,
        string title,
        string summary,
        string section,
        bool action,
        CancellationToken ct,
        long? assigned = null,
        bool existingEmail = false,
        DateTimeOffset? due = null
    )
    {
        var app = await db.Set<JobApplication>()
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == appId && x.DeletedAt == null, ct);
        if (app == null)
            return;
        var vacancyRecruiter = await db.Set<JobVacancy>()
            .Where(x => x.Id == app.VacancyId && x.DeletedAt == null)
            .Select(x => x.RecruiterUserId)
            .SingleOrDefaultAsync(ct);
        var recruiter = assigned ?? vacancyRecruiter;
        if (recruiter.HasValue)
            await Add(
                e,
                recruiter.Value,
                app.AppliedCompanyId,
                "recruitment",
                title,
                summary,
                "recruitment-management",
                nameof(JobApplication),
                appId,
                section,
                action,
                due,
                existingEmail && recruiter == vacancyRecruiter,
                ct
            );
    }

    private async Task InterviewAsync(NotificationEvent e, long id, CancellationToken ct)
    {
        var i = await db.Set<ApplicationInterview>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct);
        if (i == null || (e.EntityType == nameof(ApplicationInterview) && e.State != $"{i.StatusId}:{i.CalendarSequence}")) return;
        var company = await db.Set<JobApplication>().Where(x => x.Id == i.ApplicationId && x.DeletedAt == null).Select(x => (long?)x.AppliedCompanyId).SingleOrDefaultAsync(ct);
        if (!company.HasValue) return;
        var cancelled = await Code(i.StatusId, ct) is "CANCELLED" or "NO_SHOW";
        var assignees = await db.Set<ApplicationInterviewer>().AsNoTracking().Where(x => x.InterviewId == id).ToListAsync(ct);
        foreach (var row in assignees)
        {
            var user = row.InterviewerUserId ?? await db.Users.Where(x => x.EmployeeId == row.InterviewerEmployeeId).Select(x => (long?)x.Id).FirstOrDefaultAsync(ct);
            if (user.HasValue) await Add(e, user.Value, company.Value, "recruitment", cancelled ? "Interview cancelled" : "Interview assignment updated",
                cancelled ? "An assigned interview has been cancelled." : "Review the interview schedule and submit feedback when it opens.", "recruitment-management",
                nameof(ApplicationInterview), id, "FEEDBACK:" + i.CalendarSequence, !cancelled && i.FeedbackLockedAt == null && row.WaivedAt == null,
                i.DecisionDueDate.HasValue ? await Deadline(company.Value, i.DecisionDueDate.Value, ct) : null, true, ct);
        }
        await RecruiterAsync(
            e,
            i.ApplicationId,
            "Interview updated",
            "The interview schedule or status has changed.",
            "interviews:" + i.Id,
            false,
            ct
        );
        await DecisionTaskAsync(e, i, ct);
    }

    private async Task DecisionTaskAsync(
        NotificationEvent e,
        ApplicationInterview interview,
        CancellationToken ct
    )
    {
        if (interview.FeedbackLockedAt != null || interview.OnHoldAt != null || await Code(interview.StatusId, ct) != "COMPLETED") return;
        if (!await db.Set<ApplicationInterviewer>().AnyAsync(x => x.InterviewId == interview.Id && x.DeletedAt == null,ct)
            || await db.Set<ApplicationInterviewer>().AnyAsync(x => x.InterviewId == interview.Id && x.DeletedAt == null && x.WaivedAt == null
                && !db.Set<InterviewFeedback>().Any(f => f.InterviewId == interview.Id && f.InterviewerEmployeeId == x.InterviewerEmployeeId && f.DeletedAt == null && f.SubmittedAt != null),ct)) return;
        var company = await db.Set<JobApplication>().Where(x => x.Id == interview.ApplicationId && x.DeletedAt == null).Select(x => (long?)x.AppliedCompanyId).SingleOrDefaultAsync(ct);
        if (company == null) return;
        await RecruiterAsync(e, interview.ApplicationId, interview.EvaluationsReleasedAt==null?"Interview evaluations ready":"Hiring decision required",
            interview.EvaluationsReleasedAt==null?"Required evaluations are resolved. Review and release the round.":"Assigned feedback is complete and released. Record the next step.",
            interview.EvaluationsReleasedAt==null?"interviews:"+interview.Id:"decision:"+interview.Id, interview.EvaluationsReleasedAt!=null, ct, due: interview.DecisionDueDate.HasValue ? await Deadline(company.Value, interview.DecisionDueDate.Value, ct) : null);
    }

    private async Task OnboardingAsync(
        NotificationEvent e,
        long id,
        OnboardingTask? task,
        CancellationToken ct
    )
    {
        var o = await db.Set<OnboardingCase>()
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct);
        if (o == null)
            return;
        var company = o.EmployeeId.HasValue
            ? await db
                .Employees.Where(x => x.Id == o.EmployeeId && x.DeletedAt == null)
                .Select(x => (long?)x.CompanyId)
                .SingleOrDefaultAsync(ct)
            : await db.Set<JobApplication>()
                .Where(x => x.Id == o.ApplicationId && x.DeletedAt == null)
                .Select(x => (long?)x.AppliedCompanyId)
                .SingleOrDefaultAsync(ct);
        if (!company.HasValue)
            return;
        if (task is { CompletedAt: null, AssignedToUserId: not null } && o.CompletedAt == null)
            await Add(
                e,
                task.AssignedToUserId.Value,
                company.Value,
                "onboarding",
                "Onboarding task assigned",
                "An onboarding task requires your attention.",
                "recruitment-management",
                nameof(OnboardingTask),
                task.Id,
                "OPEN",
                true,
                task.DueDate.HasValue
                    ? await Deadline(company.Value, DateOnly.FromDateTime(task.DueDate.Value), ct)
                    : null,
                false,
                ct
            );
        await Add(
            e,
            o.AssignedHrUserId,
            company.Value,
            "onboarding",
            task?.CompletedAt != null ? "Onboarding task completed" : "Onboarding updated",
            "Review the assigned onboarding record.",
            "recruitment-management",
            nameof(OnboardingCase),
            id,
            "OPEN",
            task == null && o.CompletedAt == null,
            null,
            false,
            ct
        );
    }

    private async Task LeaveAsync(NotificationEvent e, CancellationToken ct)
    {
        var leave = await db
            .LeaveApplications.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == e.EntityId, ct);
        if (
            leave == null
            || leave.Status != e.State
            || !long.TryParse(leave.UserId, out var employeeUser)
        )
            return;
        var company = await (
            from u in db.Users
            join emp in db.Employees on u.EmployeeId equals emp.Id
            where u.Id == employeeUser && emp.DeletedAt == null
            select (long?)emp.CompanyId
        ).SingleOrDefaultAsync(ct);
        if (!company.HasValue)
            return;
        if (
            leave.Status.Equals("Pending", StringComparison.OrdinalIgnoreCase)
            && long.TryParse(leave.ApproverUserId, out var approver)
        )
            await Add(
                e,
                approver,
                company.Value,
                "leave",
                "Leave approval required",
                "A leave request is awaiting your decision.",
                "leave-approval",
                nameof(LeaveApplication),
                leave.Id,
                "Pending",
                true,
                null,
                false,
                ct
            );
        else
            await Add(
                e,
                employeeUser,
                company.Value,
                "leave",
                "Leave request updated",
                "Your leave request status has changed. Open My Leave for details.",
                "my-leave",
                nameof(LeaveApplication),
                leave.Id,
                leave.Status,
                false,
                null,
                false,
                ct
            );
        if (
            leave.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase)
            && long.TryParse(leave.ApproverUserId, out var cancelledApprover)
        )
            await Add(
                e,
                cancelledApprover,
                company.Value,
                "leave",
                "Leave request cancelled",
                "A request assigned to you has been cancelled.",
                "leave-approval",
                nameof(LeaveApplication),
                leave.Id,
                leave.Status,
                false,
                null,
                false,
                ct
            );
    }

    private async Task PayslipsAsync(NotificationEvent e, CancellationToken ct)
    {
        if (
            !e.State.Equals("Paid", StringComparison.OrdinalIgnoreCase)
            || !await db.PayrollRuns.AnyAsync(
                x => x.PayrollRunID == e.EntityId && x.Status == "Paid",
                ct
            )
        )
            return;
        var slips = await db
            .Payslips.AsNoTracking()
            .Where(x => x.PayrollRunID == e.EntityId && x.EmployeeID != null)
            .Select(x => new { x.PayslipID, x.EmployeeID })
            .ToListAsync(ct);
        foreach (var slip in slips)
        {
            var user = await (
                from u in db.Users
                join emp in db.Employees on u.EmployeeId equals emp.Id
                where emp.Id == slip.EmployeeID && emp.DeletedAt == null
                select new { u.Id, emp.CompanyId }
            ).FirstOrDefaultAsync(ct);
            if (user != null)
                await Add(
                    e,
                    user.Id,
                    user.CompanyId,
                    "payroll",
                    "Payslip available",
                    "A published payslip is available in My Payslip.",
                    "my-payslip",
                    nameof(Payslip),
                    slip.PayslipID,
                    "PUBLISHED",
                    false,
                    null,
                    false,
                    ct,
                    "payslip:" + slip.PayslipID + ":" + user.Id
                );
        }
    }

    private async Task PayrollAsync(NotificationEvent e, CancellationToken ct)
    {
        var run = await db
            .PayrollRuns.AsNoTracking()
            .SingleOrDefaultAsync(x => x.PayrollRunID == e.EntityId, ct);
        if (
            run == null
            || run.Status != e.State
            || run.Status
                is not (
                    "Validated"
                    or "Approved"
                    or "Bank File Generated"
                    or "Bank File Sent"
                    or "Paid"
                )
        )
            return;
        // Legacy payroll has no company/approval assignment columns. Only route
        // informational status to an unambiguous creator and single-company run.
        var creator = await db
            .Users.Where(x => x.Email == run.CreatedBy && x.IsActive && x.DeletedAt == null)
            .Select(x => (long?)x.Id)
            .SingleOrDefaultAsync(ct);
        var companies = await (
            from item in db.PayrollItems
            join emp in db.Employees on item.EmployeeId equals emp.Id
            where item.PayrollRunId == run.PayrollRunID && emp.DeletedAt == null
            select emp.CompanyId
        )
            .Distinct()
            .Take(2)
            .ToListAsync(ct);
        if (creator.HasValue && companies.Count == 1)
            await Add(
                e,
                creator.Value,
                companies[0],
                "payroll",
                "Payroll run updated",
                "A payroll run you created has advanced to its next stage.",
                "payroll-run",
                nameof(PayrollRun),
                run.PayrollRunID,
                run.Status,
                false,
                null,
                false,
                ct
            );
    }

    private async Task AssignmentAsync(NotificationEvent e, CancellationToken ct)
    {
        var a = await db.Set<AssetAssignment>()
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == e.EntityId, ct);
        if (a == null || e.State != (a.ReturnDate.HasValue ? "RETURNED" : "ASSIGNED"))
            return;
        var company = await db.Set<CompanyAsset>()
            .Where(x => x.Id == a.AssetId && x.DeletedAt == null)
            .Select(x => (long?)x.CompanyId)
            .SingleOrDefaultAsync(ct);
        var user = await db
            .Users.Where(x => x.EmployeeId == a.EmployeeId)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(ct);
        if (company.HasValue && user.HasValue)
            await Add(
                e,
                user.Value,
                company.Value,
                "assets",
                a.ReturnDate.HasValue ? "Asset return recorded" : "Asset assigned",
                "Your asset assignment has been updated.",
                "my-assets",
                nameof(AssetAssignment),
                a.Id,
                e.State,
                !a.ReturnDate.HasValue && a.ExpectedReturnDate.HasValue,
                a.ExpectedReturnDate.HasValue
                    ? await Deadline(company.Value, a.ExpectedReturnDate.Value, ct)
                    : null,
                false,
                ct
            );
    }

    private async Task<DateTimeOffset> Deadline(long company, DateOnly date, CancellationToken ct)
    {
        var zone = CompanyTimeService.Resolve(
            await db.Companies.Where(x => x.Id == company).Select(x => x.Timezone).SingleAsync(ct)
        );
        var local = date.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    private async Task MaintenanceAsync(NotificationEvent e, CancellationToken ct)
    {
        var m = await db.Set<AssetMaintenance>()
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == e.EntityId, ct);
        if (m == null || m.Status != e.State)
            return;
        var company = await db.Set<CompanyAsset>()
            .Where(x => x.Id == m.AssetId && x.DeletedAt == null)
            .Select(x => (long?)x.CompanyId)
            .SingleOrDefaultAsync(ct);
        if (company.HasValue)
            await Add(
                e,
                m.CreatedBy,
                company.Value,
                "assets",
                "Asset maintenance updated",
                "A maintenance record you created has been updated.",
                "asset-maintenance",
                nameof(AssetMaintenance),
                m.Id,
                m.Status,
                false,
                null,
                false,
                ct
            );
    }

    private async Task Add(
        NotificationEvent e,
        long user,
        long company,
        string category,
        string title,
        string summary,
        string module,
        string type,
        long id,
        string state,
        bool action,
        DateTimeOffset? due,
        bool existingEmail,
        CancellationToken ct,
        string? key = null
    )
    {
        key ??= $"{e.OperationId}:{type}:{id}:{user}:{state}";
        if (
            db.NotificationRecipients.Local.Any(x => x.DeduplicationKey == key)
            || await db.NotificationRecipients.AnyAsync(x => x.DeduplicationKey == key, ct)
        )
            return;
        var preference = await db
            .NotificationPreferences.AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.UserId == user && x.CompanyId == company && x.Category == category,
                ct
            );
        var row = new NotificationRecipient
        {
            EventId = e.Id,
            UserId = user,
            CompanyId = company,
            DeduplicationKey = key,
            Category = category,
            Kind = action ? "TASK" : "UPDATE",
            Title = title,
            Summary = summary,
            ModuleSlug = module,
            EntityType = type,
            EntityId = id,
            State = state,
            RequiresAction = action,
            DueAt = due,
            CreatedAt = e.CreatedAt,
            InAppVisible = action || preference?.InAppEnabled != false,
        };
        if (!await access.CanViewAsync(row, ct))
            return;
        if (action && !await access.IsOpenAsync(row, ct))
            return;
        if (action)
            await db
                .NotificationRecipients.Where(x =>
                    x.UserId == user
                    && x.CompanyId == company
                    && x.EntityType == type
                    && x.EntityId == id
                    && x.RequiresAction
                    && x.ResolvedAt == null
                )
                .ExecuteUpdateAsync(
                    s => s.SetProperty(x => x.ResolvedAt, DateTimeOffset.UtcNow),
                    ct
                );
        db.NotificationRecipients.Add(row);
        // Save recipients under the worker's transaction before assigning identity FKs.
        await db.SaveChangesAsync(ct);
        db.NotificationDeliveries.Add(
            new NotificationDelivery
            {
                RecipientId = row.Id,
                Channel = "PUSH",
                NextAttemptAt = DateTimeOffset.UtcNow,
            }
        );
        if (!existingEmail && preference?.EmailEnabled != false)
            db.NotificationDeliveries.Add(
                new NotificationDelivery
                {
                    RecipientId = row.Id,
                    Channel = "EMAIL",
                    EmailTemplateKey=templates==null?null:EmailTemplateCatalog.NotificationKey(category,false),
                    EmailTemplateVersionId=templates==null?null:await templates.PublishedVersionAsync(EmailTemplateCatalog.NotificationKey(category,false),ct),
                    NextAttemptAt = DateTimeOffset.UtcNow,
                }
            );
    }
}
