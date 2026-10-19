using System.Text.Json;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed partial class RecruitmentService
{
    public const string HrReviewConfigurationModule = "user-access-group-setup";
    public string? ReadHrReviewNotes(RequisitionHrRoute route) => protector.DecryptForAuthorizedView(route.ReviewNotesCiphertext);
    public Task<bool> HrReviewReadyAsync(CancellationToken ct) => db.Database.SqlQueryRaw<bool>("""
        SELECT CAST(CASE WHEN OBJECT_ID('dbo.requisition_hr_rules','U') IS NOT NULL
          AND OBJECT_ID('dbo.requisition_hr_routes','U') IS NOT NULL
          AND OBJECT_ID('dbo.requisition_hr_events','U') IS NOT NULL
          AND EXISTS (SELECT 1 FROM sys.extended_properties WHERE major_id=OBJECT_ID('dbo.requisition_hr_routes')
            AND minor_id=0 AND name='HRMS_WorkflowVersion' AND CONVERT(nvarchar(100),value)='HR_REVIEW_V1')
          THEN 1 ELSE 0 END AS bit) AS [Value]
        """).SingleAsync(ct);

    // Existing authority to edit access configuration is required, not merely an HR role.
    public async Task<bool> CanConfigureHrReviewAsync(CancellationToken ct)
    {
        try
        {
            var access = await security!.AccessAsync(HrReviewConfigurationModule, ct);
            return access.CanEdit && access.DataScope is "COMPANY" or "ORGANIZATION" && await security.UserAssignedAsync(security.Actor, ct);
        }
        catch (EmployeeRuleException) { return false; }
    }

    public sealed record HrAssignment(long? ReviewerId, string ReviewerName, string CompanyName, string? Issue, long? RuleId = null, int? RuleVersion = null);
    public async Task<HrAssignment> ResolveHrReviewerAsync(long positionId, long requesterId, long? finalId, CancellationToken ct)
    {
        var companyName = await db.Companies.Where(c => c.Id == Company).Select(c => c.CompanyName).SingleAsync(ct);
        HrAssignment Error(string message) => new(null, "Not assigned", companyName, message);
        if (!await HrReviewReadyAsync(ct)) return Error("Automatic HR review is awaiting administrator-approved database setup.");
        var department = await db.Positions.Where(p => p.Id == positionId && p.CompanyId == Company && p.IsActive && p.DeletedAt == null)
            .Select(p => (long?)p.DepartmentId).SingleOrDefaultAsync(ct);
        if (!department.HasValue) return Error("Select a position to see the assigned HR reviewer.");
        var rule = await db.Set<RequisitionHrRule>().AsNoTracking().Where(x => x.CompanyId == Company && x.DeletedAt == null && x.IsActive
                && (x.DepartmentId == department || x.DepartmentId == null))
            .OrderByDescending(x => x.DepartmentId != null).FirstOrDefaultAsync(ct);
        if (rule == null) return Error("No HR review route is configured for this company/department. Contact an authorised administrator.");
        foreach (var id in new long?[] { rule.ReviewerUserId, rule.AlternateUserId }.Where(x => x.HasValue).Select(x => x!.Value))
        {
            if (id == requesterId || id == finalId || !await security!.EligibleHrReviewerAsync(id, ct)) continue;
            var name = await ReviewerNameAsync(id, ct);
            return new(id, name, companyName, null, rule.Id, rule.Version);
        }
        return Error("The configured HR reviewer and alternate are unavailable, unauthorised, or would review their own request/final approval. Correct the approval setup.");
    }

    public async Task<string> ReviewerNameAsync(long? id, CancellationToken ct) => await db.Users.Where(u => u.Id == id)
        .Select(u => db.Employees.Where(e => e.Id == u.EmployeeId).Select(e => e.FullName).FirstOrDefault() ?? u.Email)
        .SingleOrDefaultAsync(ct) ?? "Unavailable reviewer";

    public async Task<long> SaveHrRuleAsync(long? id, string? version, long? departmentId, long reviewerId, long? alternateId, bool active, CancellationToken ct)
        => await lifecycle.TransactionAsync(async () =>
    {
        if (!await CanConfigureHrReviewAsync(ct)) throw new EmployeeRuleException("Approval configuration editing permission in this company is required.");
        if (!await HrReviewReadyAsync(ct)) throw new EmployeeRuleException("HR review database setup is pending approval.");
        if (departmentId.HasValue && !await db.Departments.AnyAsync(d => d.Id == departmentId && d.CompanyId == Company && d.IsActive && d.DeletedAt == null, ct))
            throw new RecruitmentFieldRuleException("DepartmentId", "Select an active department in this company.");
        if (!await security!.EligibleHrReviewerAsync(reviewerId, ct)) throw new RecruitmentFieldRuleException("ReviewerId", "Select an active, company-assigned HR user with review, editing and sensitive permissions.");
        if (alternateId == reviewerId) throw new RecruitmentFieldRuleException("AlternateId", "The alternate must be different from the primary reviewer.");
        if (alternateId.HasValue && !await security.EligibleHrReviewerAsync(alternateId.Value, ct)) throw new RecruitmentFieldRuleException("AlternateId", "Select an eligible HR alternate in this company.");
        var rule = id.HasValue ? await db.Set<RequisitionHrRule>().SingleOrDefaultAsync(x => x.Id == id && x.CompanyId == Company && x.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException("Approval rule unavailable.") : new RequisitionHrRule { CompanyId = Company };
        if (id.HasValue) Version(rule, version);
        if (await db.Set<RequisitionHrRule>().AnyAsync(x => x.CompanyId == Company && x.DepartmentId == departmentId && x.Id != rule.Id, ct))
            throw new RecruitmentFieldRuleException("DepartmentId", "A rule already exists for this scope. Edit that rule instead.");
        rule.DepartmentId = departmentId; rule.ReviewerUserId = reviewerId; rule.AlternateUserId = alternateId; rule.IsActive = active;
        if (id.HasValue) rule.Version++; else db.Add(rule);
        Stamp(rule, !id.HasValue); await db.SaveChangesAsync(ct);
        audit.Record("Requisition approval setup", AuditAction.Update, rule.Id, "HR approval route configured", new { companyId = Company, rule.DepartmentId, rule.ReviewerUserId, rule.AlternateUserId, rule.Version, rule.IsActive });
        return rule.Id;
    }, ct);

    public async Task<bool> CanViewRequisitionSalaryAsync(JobRequisition r, CancellationToken ct)
    {
        var route = await HrReviewReadyAsync(ct) ? await db.Set<RequisitionHrRoute>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.RequisitionId == r.Id && x.CompanyId == Company, ct) : null;
        if (route?.Stage is "DRAFT" or "RETURNED" or "CANCELLED") return false;
        if (await security!.CanViewVacancySalaryAsync(ct, RecruitmentModuleSlugs.Requisitions)) return true;
        if (r.SecondApproverId != Actor || route == null) return false;
        var access = await security.AccessAsync(RecruitmentModuleSlugs.Requisitions, ct);
        return access.CanViewSensitive && access.DataScope is "COMPANY" or "ORGANIZATION"
            && await security.UserAssignedAsync(security.Actor, ct);
    }

    private async Task<long> HrReviewRequisitionAsync(RecruitmentWorkflowInput i, CancellationToken ct, string module)
    {
        if (module is not (RecruitmentModuleSlugs.Canonical or RecruitmentModuleSlugs.Tools or RecruitmentModuleSlugs.Requisitions or "hiring-requests")) throw new EmployeeRuleException("Invalid request scope.");
        await security!.AccessAsync(module, ct);
        if (i.Action is not ("save" or "submit" or "cancel" or "hr-save" or "hr-complete" or "hr-return" or "reject" or "approve" or "return-hr" or "reassign"))
            throw new EmployeeRuleException("Choose a valid HR review action.");
        if (!i.Id.HasValue)
        {
            if (i.Action is not ("save" or "submit") || i.CreationKey == Guid.Empty) throw new EmployeeRuleException("Reload the new requisition form before saving.");
            var replay = await db.Set<RequisitionVacancyDraft>().AsNoTracking().SingleOrDefaultAsync(d => d.CompanyId == Company && d.CreatedBy == Actor && d.CreationKey == i.CreationKey, ct);
            if (replay != null) return replay.RequisitionId;
        }
        var r = i.Id.HasValue ? await db.Set<JobRequisition>().SingleOrDefaultAsync(x => x.Id == i.Id && x.CompanyId == Company && x.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException("Hiring request unavailable.") : new JobRequisition { CompanyId = Company,
                RequisitionNo = await lifecycle.NumberAsync("REQUISITION_NO", "REQ", ct), RequestedByEmployeeId = await security.EmployeeIdAsync(ct) };
        if (i.Id.HasValue) Version(r, i.RowVersion);
        if (r.ArchivedAt.HasValue) throw new EmployeeRuleException("Archived requests are read-only.");
        var route = i.Id.HasValue ? await db.Set<RequisitionHrRoute>().SingleAsync(x => x.RequisitionId == r.Id && x.CompanyId == Company, ct)
            : new RequisitionHrRoute { CompanyId = Company };
        var old = route.Stage;
        if (i.Action is "save" or "submit")
        {
            if (route.Stage is not ("DRAFT" or "RETURNED") || (i.Id.HasValue && r.CreatedBy != Actor)) throw new EmployeeRuleException("Only the requester can edit a draft or returned request.");
            await FillHrRequestAsync(r, i, i.Action == "submit", ct, module);
            var final = await security.DefaultSuperAdminApproverAsync(ct, Actor);
            var assignment = await ResolveHrReviewerAsync(i.PositionId, security.Actor, final?.Id, ct);
            r.ApprovalLevels = 2; r.FirstApproverId = assignment.ReviewerId; r.SecondApproverId = final?.Id;
            if (i.Action == "submit")
            {
                if (final == null) throw new EmployeeRuleException("An active Super Admin account is required for management approval.");
                if (assignment.Issue != null) throw new RecruitmentFieldRuleException("Input.FirstApproverId", assignment.Issue);
                await security.EnsureFinalApproverCompanyAccessAsync(final.Id, ct);
                if (!await security.CanApproveRequestsAsync(final.Id, ct)) throw new EmployeeRuleException("The final approver lacks company approval permission.");
                // Resolve again inside this serializable transaction; posted IDs never determine routing.
                route.Revision++; route.RuleId = assignment.RuleId; route.RuleVersion = assignment.RuleVersion;
                route.ReviewerUserId = assignment.ReviewerId; route.ManagementUserId = final.Id;
                route.Stage = "PENDING_HR"; route.ReviewedAt = null; route.ReviewedBy = null; route.ReviewNotesCiphertext = null; route.ReturnReason = null;
                r.StatusId = await RefAsync("REQUISITION_STATUS", "SUBMITTED", ct);
            }
            else r.StatusId = await RefAsync("REQUISITION_STATUS", route.Stage == "RETURNED" ? "RETURNED" : "DRAFT", ct);
            if (!i.Id.HasValue) db.Add(r);
            Stamp(r, !i.Id.HasValue); await db.SaveChangesAsync(ct);
            if (!i.Id.HasValue) { route.RequisitionId = r.Id; db.Add(route); }
            await SaveRequisitionVacancyDraftAsync(r, i, i.Action == "submit", ct, allowSalaryEntry: false);
        }
        else if (i.Action == "cancel")
        {
            if (r.CreatedBy != Actor || route.Stage is not ("DRAFT" or "RETURNED")) throw new EmployeeRuleException("Only your own draft or returned request can be cancelled.");
            route.Stage = "CANCELLED"; r.StatusId = await RefAsync("REQUISITION_STATUS", "CANCELLED", ct);
        }
        else if (i.Action == "reassign")
        {
            if (!await CanConfigureHrReviewAsync(ct)) throw new EmployeeRuleException("Approval configuration editing permission is required for reassignment.");
            if (r.CreatedBy == Actor) throw new EmployeeRuleException("You cannot reassign the HR reviewer on your own requisition. Another authorised administrator must make this change.");
            if (route.Stage is not ("PENDING_HR" or "PENDING_MANAGEMENT")) throw new EmployeeRuleException("Only pending requests can be reassigned.");
            if (string.IsNullOrWhiteSpace(i.ReassignmentReason) || i.ReassignmentReason.Length > 2000)
                throw new RecruitmentFieldRuleException("Input.ReassignmentReason", "Enter a reassignment reason of at most 2,000 characters.");
            if (!i.NewReviewerId.HasValue || i.NewReviewerId == r.CreatedBy || i.NewReviewerId == route.ManagementUserId
                || !await security.EligibleHrReviewerAsync(i.NewReviewerId.Value, ct)) throw new RecruitmentFieldRuleException("Input.NewReviewerId", "Choose a different eligible HR reviewer, not the requester or management approver.");
            if (i.NewReviewerId == route.ReviewerUserId) throw new RecruitmentFieldRuleException("Input.NewReviewerId", "Choose a different reviewer.");
            var previous = route.ReviewerUserId;
            route.ReviewerUserId = i.NewReviewerId; r.FirstApproverId = i.NewReviewerId;
            route.Stage = "PENDING_HR"; route.Revision++; route.ReviewedAt = null; route.ReviewedBy = null; route.ReviewNotesCiphertext = null;
            await AddHrEventAsync(r, route, i.Action, i.ReassignmentReason, ct, previous);
        }
        else
        {
            var hrTurn = route.Stage == "PENDING_HR" && route.ReviewerUserId == Actor && r.CreatedBy != Actor
                && route.ManagementUserId != Actor && await security.EligibleHrReviewerAsync(security.Actor, ct);
            var managementTurn = route.Stage == "PENDING_MANAGEMENT" && route.ManagementUserId == Actor
                && r.CreatedBy != Actor && route.ReviewerUserId != Actor && (await security.AccessAsync(module, ct)).CanApprove
                && await security.CanApproveRequestsAsync(security.Actor, ct);
            if (i.Action is "hr-save" or "hr-complete" or "hr-return")
            {
                if (!hrTurn) throw new EmployeeRuleException("Only the assigned eligible HR reviewer can review this request.");
                if (i.Action == "hr-return")
                {
                    RequireReviewReason(i); route.Stage = "RETURNED"; route.ReturnReason = i.ApprovalComment;
                    r.StatusId = await RefAsync("REQUISITION_STATUS", "RETURNED", ct);
                }
                else
                {
                    await SaveHrSalaryReviewAsync(r, route, i, i.Action == "hr-complete", ct);
                    if (i.Action == "hr-complete")
                    {
                        if (!route.ManagementUserId.HasValue || !await security.CanApproveRequestsAsync(route.ManagementUserId.Value, ct)) throw new EmployeeRuleException("The assigned management approver is unavailable. Contact an administrator.");
                        route.Stage = "PENDING_MANAGEMENT"; route.ReviewedBy = Actor; route.ReviewedAt = Now;
                    }
                }
            }
            else if (i.Action == "reject")
            {
                if (!hrTurn && !managementTurn) throw new EmployeeRuleException("Only the assigned eligible reviewer/approver can reject at this stage.");
                RequireReviewReason(i); route.Stage = "REJECTED"; r.StatusId = await RefAsync("REQUISITION_STATUS", "REJECTED", ct);
                if (managementTurn) db.Add(new JobRequisitionApproval { RequisitionId = r.Id, LevelNo = 2, ApproverUserId = security.Actor,
                    Decision = "REJECTED", Comment = i.ApprovalComment, DecidedAt = Now, CreatedAt = Now, CreatedBy = Actor });
            }
            else if (i.Action == "return-hr")
            {
                if (!managementTurn) throw new EmployeeRuleException("Only the assigned management approver can return this request to HR.");
                RequireReviewReason(i); route.Stage = "PENDING_HR"; route.Revision++; route.ReturnReason = i.ApprovalComment;
                route.ReviewedBy = null; route.ReviewedAt = null; route.ReviewNotesCiphertext = null;
            }
            else if (i.Action == "approve")
            {
                if (!managementTurn) throw new EmployeeRuleException("Only the assigned management approver can approve after HR review.");
                if (i.Vacancy.SalaryMinimum.HasValue || i.Vacancy.SalaryMaximum.HasValue) throw new EmployeeRuleException("Management approval cannot edit the proposed salary. Return the request to HR.");
                if (!route.ReviewedAt.HasValue) throw new EmployeeRuleException("HR must complete the current review first.");
                var draft = await db.Set<RequisitionVacancyDraft>().SingleAsync(d => d.RequisitionId == r.Id && d.CompanyId == Company, ct);
                await ValidateHrApprovedRequestAsync(r, ReadVacancyDraft(draft), ct);
                r.StatusId = await RefAsync("REQUISITION_STATUS", "APPROVED", ct); route.Stage = "APPROVED";
                db.Add(new JobRequisitionApproval { RequisitionId = r.Id, LevelNo = 2, ApproverUserId = security.Actor,
                    Decision = "APPROVED", Comment = i.ApprovalComment, DecidedAt = Now, CreatedAt = Now, CreatedBy = Actor });
                Stamp(r, false); await db.SaveChangesAsync(ct);
                await CreateApprovedRequisitionVacancyAsync(r, draft, ct);
            }
            else throw new EmployeeRuleException("This action is unavailable at the current stage.");
        }
        Stamp(route, !i.Id.HasValue); if (i.Id.HasValue) Stamp(r, false);
        await db.SaveChangesAsync(ct);
        if (i.Action != "reassign") await AddHrEventAsync(r, route, i.Action, i.ApprovalComment, ct);
        audit.Record("Recruitment requisition", AuditAction.Update, r.Id, "HR review workflow " + i.Action,
            new { companyId = Company, oldStage = old, route.Stage, route.Revision, route.ReviewerUserId, route.ManagementUserId });
        if (messaging != null && i.Action is not ("save" or "hr-save")) await messaging.HrRequisitionNoticeAsync(r, route, i.Action, ct);
        return r.Id;
    }

    private static void RequireReviewReason(RecruitmentWorkflowInput i)
    {
        if (string.IsNullOrWhiteSpace(i.ApprovalComment) || i.ApprovalComment.Length > 2000)
            throw new RecruitmentFieldRuleException("Input.ApprovalComment", "Enter a reason of at most 2,000 characters.");
    }

    private async Task FillHrRequestAsync(JobRequisition r, RecruitmentWorkflowInput i, bool submit, CancellationToken ct, string module)
    {
        var allowed = await security!.DepartmentsAsync(ct, module);
        var position = i.PositionId > 0 ? await PositionAsync(i.PositionId, ct) : null;
        if (position != null && !allowed.Contains(position.DepartmentId)) throw new RecruitmentFieldRuleException("Input.PositionId", "Choose a position in your department scope.");
        if (submit && position == null) throw new RecruitmentFieldRuleException("Input.PositionId", "Select a position before submitting.");
        if (i.Headcount is < 1 or > 10000) throw new RecruitmentFieldRuleException("Input.Headcount", "Headcount must be between 1 and 10,000.");
        if (submit && !i.TargetDate.HasValue || i.TargetDate.HasValue && i.TargetDate.Value.Year < 1900) throw new RecruitmentFieldRuleException("Input.TargetDate", "Enter a valid target start date.");
        if (i.Notes?.Length > 2000 || submit && string.IsNullOrWhiteSpace(i.Notes)) throw new RecruitmentFieldRuleException("Input.Notes", "Enter a comment of at most 2,000 characters.");
        if (i.ReasonId > 0)
        {
            try { await ValidateRefAsync(i.ReasonId, "REQUISITION_REASON", ct); }
            catch (EmployeeRuleException) { throw new RecruitmentFieldRuleException("Input.ReasonId", "Choose a valid request reason."); }
        }
        else if (submit) throw new RecruitmentFieldRuleException("Input.ReasonId", "Select the request reason.");
        r.PositionId = position?.Id; r.DepartmentId = position?.DepartmentId; r.Headcount = i.Headcount;
        r.ReasonId = i.ReasonId > 0 ? i.ReasonId : null; r.Justification = i.Notes ?? ""; r.TargetStartDate = i.TargetDate;
    }

    private async Task ValidateHrApprovedRequestAsync(JobRequisition r, RequisitionVacancyInput details, CancellationToken ct)
    {
        if (!r.PositionId.HasValue || !r.DepartmentId.HasValue || !r.ReasonId.HasValue || !r.TargetStartDate.HasValue || string.IsNullOrWhiteSpace(r.Justification)) throw new EmployeeRuleException("The submitted requisition is incomplete. Return it for correction.");
        var position = await PositionAsync(r.PositionId.Value, ct);
        if (position.DepartmentId != r.DepartmentId) throw new EmployeeRuleException("The position's department changed. Return the request for correction.");
        await ValidateRefAsync(r.ReasonId.Value, "REQUISITION_REASON", ct);
        await ValidateRequisitionVacancyAsync(details, true, ct, r.PositionId);
        if (!details.SalaryMinimum.HasValue || !details.SalaryMaximum.HasValue) throw new RecruitmentFieldRuleException("Input.Vacancy.SalaryMinimum", "Complete both proposed salary amounts before sending for approval.");
    }

    private async Task SaveHrSalaryReviewAsync(JobRequisition r, RequisitionHrRoute route, RecruitmentWorkflowInput i, bool complete, CancellationToken ct)
    {
        var draft = await db.Set<RequisitionVacancyDraft>().SingleAsync(d => d.RequisitionId == r.Id && d.CompanyId == Company, ct);
        var details = ReadVacancyDraft(draft);
        details.SalaryMinimum = i.Vacancy.SalaryMinimum; details.SalaryMaximum = i.Vacancy.SalaryMaximum;
        await ValidateRequisitionVacancyAsync(details, complete, ct, r.PositionId);
        if (i.ReviewNotes?.Length > 2000) throw new RecruitmentFieldRuleException("Input.ReviewNotes", "Use at most 2,000 characters for HR notes.");
        if (complete) await ValidateHrApprovedRequestAsync(r, details, ct);
        draft.DetailsCiphertext = protector.Encrypt(JsonSerializer.Serialize(details))!;
        draft.SalaryCompletedAt = details.SalaryMinimum.HasValue && details.SalaryMaximum.HasValue ? Now : null;
        draft.SalaryCompletedBy = draft.SalaryCompletedAt.HasValue ? Actor : null; draft.UpdatedAt = Now;
        route.ReviewNotesCiphertext = protector.Encrypt(i.ReviewNotes);
    }

    private async Task AddHrEventAsync(JobRequisition r, RequisitionHrRoute route, string action, string? reason, CancellationToken ct, long? previous = null)
    {
        var draft = await db.Set<RequisitionVacancyDraft>().SingleOrDefaultAsync(x => x.RequisitionId == r.Id && x.CompanyId == Company, ct);
        db.Add(new RequisitionHrEvent { CompanyId = Company, RequisitionId = r.Id, Revision = route.Revision, Action = action, Stage = route.Stage,
            Reason = reason, PreviousReviewerUserId = previous, ReviewerUserId = route.ReviewerUserId, ManagementUserId = route.ManagementUserId,
            RuleId = route.RuleId, RuleVersion = route.RuleVersion, CreatedAt = Now, CreatedBy = Actor,
            SnapshotCiphertext = protector.Encrypt(JsonSerializer.Serialize(new { Request = r, Route = route, Vacancy = draft == null ? null : ReadVacancyDraft(draft) }))! });
        await db.SaveChangesAsync(ct);
    }
}
