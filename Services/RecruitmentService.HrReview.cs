using System.Text.Json;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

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

    public sealed record HrAssignment(
        long? ReviewerId,
        string ReviewerName,
        string CompanyName,
        string? Issue,
        long? RuleId = null,
        int? RuleVersion = null,
        long? Step1RoleId = null,
        string? Step1RoleName = null,
        long? ManagementId = null,
        string? ManagementName = null,
        long? Step2RoleId = null,
        string? Step2RoleName = null);

    public async Task<HrAssignment> ResolveHrReviewerAsync(long positionId, long requesterId, long? finalId, CancellationToken ct)
    {
        var companyName = await db.Companies.Where(c => c.Id == Company).Select(c => c.CompanyName).SingleAsync(ct);
        HrAssignment Error(string message, long? s1RoleId = null, string? s1RoleName = null, long? s2RoleId = null, string? s2RoleName = null, long? mgmtId = null, string? mgmtName = null)
            => new(null, Loc.T("Not assigned"), companyName, message, null, null, s1RoleId, s1RoleName, mgmtId, mgmtName, s2RoleId, s2RoleName);
        if (!await HrReviewReadyAsync(ct)) return Error(Loc.T("Automatic HR review is awaiting administrator-approved database setup."));
        var department = await db.Positions.Where(p => p.Id == positionId && p.CompanyId == Company && p.IsActive && p.DeletedAt == null)
            .Select(p => (long?)p.DepartmentId).SingleOrDefaultAsync(ct);
        if (!department.HasValue) return Error(Loc.T("Select a position to see the assigned HR reviewer."));
        var rule = await db.Set<RequisitionHrRule>().AsNoTracking().Where(x => x.CompanyId == Company && x.DeletedAt == null && x.IsActive
                && (x.DepartmentId == department || x.DepartmentId == null))
            .OrderByDescending(x => x.DepartmentId != null).FirstOrDefaultAsync(ct);
        if (rule == null) return Error(Loc.T("No HR review route is configured for this company/department. Contact an authorised administrator."));

        string? step1RoleName = rule.Step1RoleId.HasValue
            ? await db.Roles.Where(r => r.Id == rule.Step1RoleId.Value).Select(r => r.RoleName).FirstOrDefaultAsync(ct)
            : "HR Review";
        string? step2RoleName = rule.Step2RoleId.HasValue
            ? await db.Roles.Where(r => r.Id == rule.Step2RoleId.Value).Select(r => r.RoleName).FirstOrDefaultAsync(ct)
            : Loc.T("Management Approver");

        // Resolve Step 1 Reviewer
        long? resolvedReviewerId = null;
        string? resolvedReviewerName = null;
        var step1Candidates = new long?[] { rule.ReviewerUserId, rule.AlternateUserId }.Where(x => x.HasValue).Select(x => x!.Value);
        foreach (var id in step1Candidates)
        {
            if (id == requesterId || id == finalId) continue;
            if (rule.Step1RoleId.HasValue)
            {
                if (!await security!.IsUserInRoleAsync(id, rule.Step1RoleId.Value, ct)) continue;
            }
            else
            {
                if (!await security!.EligibleHrReviewerAsync(id, ct)) continue;
            }
            resolvedReviewerId = id;
            resolvedReviewerName = await ReviewerNameAsync(id, ct);
            break;
        }

        if (resolvedReviewerId == null && !rule.ReviewerUserId.HasValue)
        {
            resolvedReviewerName = Loc.T("Any member of {0}", step1RoleName);
        }

        // Resolve Step 2 Approver
        long? resolvedManagementId = null;
        string? resolvedManagementName = null;
        var step2Candidates = new long?[] { rule.Step2ReviewerUserId, rule.Step2AlternateUserId }.Where(x => x.HasValue).Select(x => x!.Value);
        foreach (var id in step2Candidates)
        {
            if (id == requesterId || id == resolvedReviewerId) continue;
            if (rule.Step2RoleId.HasValue)
            {
                if (!await security!.IsUserInRoleAsync(id, rule.Step2RoleId.Value, ct)) continue;
            }
            else
            {
                if (!await security!.CanApproveRequestsAsync(id, ct)) continue;
            }
            resolvedManagementId = id;
            resolvedManagementName = await ReviewerNameAsync(id, ct);
            break;
        }

        if (resolvedManagementId == null)
        {
            if (!rule.Step2ReviewerUserId.HasValue && rule.Step2RoleId.HasValue)
            {
                resolvedManagementName = Loc.T("Any member of {0}", step2RoleName);
            }
            else if (finalId.HasValue)
            {
                resolvedManagementId = finalId;
                resolvedManagementName = await ReviewerNameAsync(finalId, ct);
            }
        }

        if (rule.ReviewerUserId.HasValue && resolvedReviewerId == null)
        {
            return Error(Loc.T("The configured Step 1 reviewer and alternate are unavailable, unauthorised, or would review their own request. Correct the approval setup."),
                rule.Step1RoleId, step1RoleName, rule.Step2RoleId, step2RoleName, resolvedManagementId, resolvedManagementName);
        }

        if (rule.Step2ReviewerUserId.HasValue && resolvedManagementId == null)
        {
            return Error(Loc.T("The configured Step 2 approver and alternate are unavailable, unauthorised, or would approve their own request. Correct the approval setup."),
                rule.Step1RoleId, step1RoleName, rule.Step2RoleId, step2RoleName, resolvedManagementId, resolvedManagementName);
        }

        return new(
            resolvedReviewerId,
            resolvedReviewerName ?? Loc.T("Any member of {0}", step1RoleName),
            companyName,
            null,
            rule.Id,
            rule.Version,
            rule.Step1RoleId,
            step1RoleName,
            resolvedManagementId,
            resolvedManagementName ?? Loc.T("Any member of {0}", step2RoleName),
            rule.Step2RoleId,
            step2RoleName
        );
    }

    public async Task<string> ReviewerNameAsync(long? id, CancellationToken ct) => await db.Users.Where(u => u.Id == id)
        .Select(u => db.Employees.Where(e => e.Id == u.EmployeeId).Select(e => e.FullName).FirstOrDefault() ?? u.Email)
        .SingleOrDefaultAsync(ct) ?? "Unavailable reviewer";

    public async Task<long> SaveHrRuleAsync(
        long? id, string? version, long? departmentId,
        long step1RoleId, long? reviewerId, long? alternateId,
        long step2RoleId, long? step2ReviewerId, long? step2AlternateId,
        bool active, CancellationToken ct)
        => await lifecycle.TransactionAsync(async () =>
    {
        if (!await CanConfigureHrReviewAsync(ct)) throw new EmployeeRuleException(Loc.T("Approval configuration editing permission in this company is required."));
        if (!await HrReviewReadyAsync(ct)) throw new EmployeeRuleException(Loc.T("HR review database setup is pending approval."));
        if (departmentId.HasValue && !await db.Departments.AnyAsync(d => d.Id == departmentId && d.CompanyId == Company && d.IsActive && d.DeletedAt == null, ct))
            throw new RecruitmentFieldRuleException("DepartmentId", Loc.T("Select an active department in this company."));

        if (step1RoleId <= 0 || !await db.Roles.AnyAsync(r => r.Id == step1RoleId && r.IsActive && r.DeletedAt == null, ct))
            throw new RecruitmentFieldRuleException("Step1RoleId", Loc.T("Select an active user group for Step 1."));
        if (step2RoleId <= 0 || !await db.Roles.AnyAsync(r => r.Id == step2RoleId && r.IsActive && r.DeletedAt == null, ct))
            throw new RecruitmentFieldRuleException("Step2RoleId", Loc.T("Select an active user group for Step 2."));

        if (reviewerId.HasValue)
        {
            if (!await security!.UserAssignedAsync(reviewerId.Value, ct) || !await security.IsUserInRoleAsync(reviewerId.Value, step1RoleId, ct))
                throw new RecruitmentFieldRuleException("ReviewerId", Loc.T("The primary reviewer must belong to the selected Step 1 user group."));
        }
        if (alternateId.HasValue)
        {
            if (alternateId == reviewerId) throw new RecruitmentFieldRuleException("AlternateId", Loc.T("The alternate must be different from the primary reviewer."));
            if (!await security!.UserAssignedAsync(alternateId.Value, ct) || !await security.IsUserInRoleAsync(alternateId.Value, step1RoleId, ct))
                throw new RecruitmentFieldRuleException("AlternateId", Loc.T("The alternate reviewer must belong to the selected Step 1 user group."));
        }

        if (step2ReviewerId.HasValue)
        {
            if (!await security!.UserAssignedAsync(step2ReviewerId.Value, ct) || !await security.IsUserInRoleAsync(step2ReviewerId.Value, step2RoleId, ct))
                throw new RecruitmentFieldRuleException("Step2ReviewerId", Loc.T("The primary approver must belong to the selected Step 2 user group."));
        }
        if (step2AlternateId.HasValue)
        {
            if (step2AlternateId == step2ReviewerId) throw new RecruitmentFieldRuleException("Step2AlternateId", Loc.T("The alternate approver must be different from the primary approver."));
            if (!await security!.UserAssignedAsync(step2AlternateId.Value, ct) || !await security.IsUserInRoleAsync(step2AlternateId.Value, step2RoleId, ct))
                throw new RecruitmentFieldRuleException("Step2AlternateId", Loc.T("The alternate approver must belong to the selected Step 2 user group."));
        }

        var rule = id.HasValue ? await db.Set<RequisitionHrRule>().SingleOrDefaultAsync(x => x.Id == id && x.CompanyId == Company && x.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Approval rule unavailable.")) : new RequisitionHrRule { CompanyId = Company };
        if (id.HasValue) Version(rule, version);
        if (await db.Set<RequisitionHrRule>().AnyAsync(x => x.CompanyId == Company && x.DepartmentId == departmentId && x.Id != rule.Id, ct))
            throw new RecruitmentFieldRuleException("DepartmentId", Loc.T("A rule already exists for this scope. Edit that rule instead."));
        rule.DepartmentId = departmentId;
        rule.Step1RoleId = step1RoleId;
        rule.ReviewerUserId = reviewerId;
        rule.AlternateUserId = alternateId;
        rule.Step2RoleId = step2RoleId;
        rule.Step2ReviewerUserId = step2ReviewerId;
        rule.Step2AlternateUserId = step2AlternateId;
        rule.IsActive = active;
        if (id.HasValue) rule.Version++; else db.Add(rule);
        Stamp(rule, !id.HasValue); await db.SaveChangesAsync(ct);
        audit.Record("Requisition approval setup", AuditAction.Update, rule.Id, "HR approval route configured", new {
            companyId = Company, rule.DepartmentId, rule.Step1RoleId, rule.ReviewerUserId, rule.AlternateUserId,
            rule.Step2RoleId, rule.Step2ReviewerUserId, rule.Step2AlternateUserId, rule.Version, rule.IsActive });
        return rule.Id;
    }, ct);

    public async Task<long> SaveHrRuleAsync(long? id, string? version, long? departmentId, long reviewerId, long? alternateId, bool active, CancellationToken ct)
    {
        var hrRole = await db.Roles.FirstOrDefaultAsync(r => r.RoleCode == "HR_MANAGER" && r.IsActive && r.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("HR Manager role is required."));
        var saRole = await db.Roles.FirstOrDefaultAsync(r => r.RoleCode == "SUPER_ADMIN" && r.IsActive && r.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Super Admin role is required."));
        return await SaveHrRuleAsync(id, version, departmentId, hrRole.Id, reviewerId, alternateId, saRole.Id, null, null, active, ct);
    }

    public async Task<bool> CanViewRequisitionSalaryAsync(JobRequisition r, CancellationToken ct)
    {
        var route = await HrReviewReadyAsync(ct) ? await db.Set<RequisitionHrRoute>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.RequisitionId == r.Id && x.CompanyId == Company, ct) : null;
        if (route?.Stage is "DRAFT" or "RETURNED" or "CANCELLED") return false;
        if (await security!.CanViewVacancySalaryAsync(ct, RecruitmentModuleSlugs.Requisitions)) return true;
        if (route != null)
        {
            if (route.Step2RoleId.HasValue && await security.IsUserInRoleAsync(security.Actor, route.Step2RoleId.Value, ct))
                return true;
            if (route.ManagementUserId == Actor)
                return true;
        }
        if (r.SecondApproverId != Actor || route == null) return false;
        var access = await security.AccessAsync(RecruitmentModuleSlugs.Requisitions, ct);
        return access.CanViewSensitive && access.DataScope is "COMPANY" or "ORGANIZATION"
            && await security.UserAssignedAsync(security.Actor, ct);
    }

    private async Task<long> HrReviewRequisitionAsync(RecruitmentWorkflowInput i, CancellationToken ct, string module)
    {
        if (module is not (RecruitmentModuleSlugs.Canonical or RecruitmentModuleSlugs.Tools or RecruitmentModuleSlugs.Requisitions or "hiring-requests")) throw new EmployeeRuleException(Loc.T("Invalid request scope."));
        await security!.AccessAsync(module, ct);
        if (i.Action is not ("save" or "submit" or "cancel" or "hr-save" or "hr-complete" or "hr-return" or "reject" or "approve" or "return-hr" or "reassign"))
            throw new EmployeeRuleException(Loc.T("Choose a valid HR review action."));
        if (!i.Id.HasValue)
        {
            if (i.Action is not ("save" or "submit") || i.CreationKey == Guid.Empty) throw new EmployeeRuleException(Loc.T("Reload the new requisition form before saving."));
            var replay = await db.Set<RequisitionVacancyDraft>().AsNoTracking().SingleOrDefaultAsync(d => d.CompanyId == Company && d.CreatedBy == Actor && d.CreationKey == i.CreationKey, ct);
            if (replay != null) return replay.RequisitionId;
        }
        var r = i.Id.HasValue ? await db.Set<JobRequisition>().SingleOrDefaultAsync(x => x.Id == i.Id && x.CompanyId == Company && x.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Hiring request unavailable.")) : new JobRequisition { CompanyId = Company,
                RequisitionNo = await lifecycle.NumberAsync("REQUISITION_NO", "REQ", ct), RequestedByEmployeeId = await security.EmployeeIdAsync(ct) };
        if (i.Id.HasValue) Version(r, i.RowVersion);
        if (r.ArchivedAt.HasValue) throw new EmployeeRuleException(Loc.T("Archived requests are read-only."));
        var route = i.Id.HasValue ? await db.Set<RequisitionHrRoute>().SingleAsync(x => x.RequisitionId == r.Id && x.CompanyId == Company, ct)
            : new RequisitionHrRoute { CompanyId = Company };
        var old = route.Stage;
        if (i.Action is "save" or "submit")
        {
            if (route.Stage is not ("DRAFT" or "RETURNED") || (i.Id.HasValue && r.CreatedBy != Actor)) throw new EmployeeRuleException(Loc.T("Only the requester can edit a draft or returned request."));
            await FillHrRequestAsync(r, i, i.Action == "submit", ct, module);
            var final = await security.DefaultSuperAdminApproverAsync(ct, Actor);
            var assignment = await ResolveHrReviewerAsync(i.PositionId, security.Actor, final?.Id, ct);
            r.ApprovalLevels = 2;
            r.FirstApproverId = assignment.ReviewerId;
            r.SecondApproverId = assignment.ManagementId ?? final?.Id;
            if (i.Action == "submit")
            {
                if (assignment.Issue != null) throw new RecruitmentFieldRuleException("Input.FirstApproverId", assignment.Issue);
                var targetManagementId = assignment.ManagementId ?? final?.Id;
                if (targetManagementId.HasValue)
                {
                    await security.EnsureFinalApproverCompanyAccessAsync(targetManagementId.Value, ct);
                }
                else if (assignment.Step2RoleId == null)
                {
                    throw new EmployeeRuleException(Loc.T("An active Super Admin account is required for management approval."));
                }
                // Resolve again inside this serializable transaction; posted IDs never determine routing.
                route.Revision++; route.RuleId = assignment.RuleId; route.RuleVersion = assignment.RuleVersion;
                route.Step1RoleId = assignment.Step1RoleId;
                route.Step2RoleId = assignment.Step2RoleId;
                route.ReviewerUserId = assignment.ReviewerId;
                route.ManagementUserId = targetManagementId;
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
            if (r.CreatedBy != Actor || route.Stage is not ("DRAFT" or "RETURNED")) throw new EmployeeRuleException(Loc.T("Only your own draft or returned request can be cancelled."));
            route.Stage = "CANCELLED"; r.StatusId = await RefAsync("REQUISITION_STATUS", "CANCELLED", ct);
        }
        else if (i.Action == "reassign")
        {
            if (!await CanConfigureHrReviewAsync(ct)) throw new EmployeeRuleException(Loc.T("Approval configuration editing permission is required for reassignment."));
            if (r.CreatedBy == Actor) throw new EmployeeRuleException(Loc.T("You cannot reassign the HR reviewer on your own requisition. Another authorised administrator must make this change."));
            if (route.Stage is not ("PENDING_HR" or "PENDING_MANAGEMENT")) throw new EmployeeRuleException(Loc.T("Only pending requests can be reassigned."));
            if (string.IsNullOrWhiteSpace(i.ReassignmentReason) || i.ReassignmentReason.Length > 2000)
                throw new RecruitmentFieldRuleException("Input.ReassignmentReason", Loc.T("Enter a reassignment reason of at most 2,000 characters."));
            if (!i.NewReviewerId.HasValue || i.NewReviewerId == r.CreatedBy || i.NewReviewerId == route.ManagementUserId)
                throw new RecruitmentFieldRuleException("Input.NewReviewerId", Loc.T("Choose a different eligible reviewer, not the requester or management approver."));
            if (route.Step1RoleId.HasValue)
            {
                if (!await security.CanUserReviewStep1Async(i.NewReviewerId.Value, route.Step1RoleId.Value, ct))
                    throw new RecruitmentFieldRuleException("Input.NewReviewerId", Loc.T("Choose an eligible member of the Step 1 user group."));
            }
            else
            {
                if (!await security.EligibleHrReviewerAsync(i.NewReviewerId.Value, ct))
                    throw new RecruitmentFieldRuleException("Input.NewReviewerId", Loc.T("Choose a different eligible HR reviewer, not the requester or management approver."));
            }
            if (i.NewReviewerId == route.ReviewerUserId) throw new RecruitmentFieldRuleException("Input.NewReviewerId", Loc.T("Choose a different reviewer."));
            var previous = route.ReviewerUserId;
            route.ReviewerUserId = i.NewReviewerId; r.FirstApproverId = i.NewReviewerId;
            route.Stage = "PENDING_HR"; route.Revision++; route.ReviewedAt = null; route.ReviewedBy = null; route.ReviewNotesCiphertext = null;
            await AddHrEventAsync(r, route, i.Action, i.ReassignmentReason, ct, previous);
        }
        else
        {
            var hrTurn = route.Stage == "PENDING_HR" && r.CreatedBy != Actor
                && route.ManagementUserId != Actor
                && (route.Step1RoleId.HasValue
                    ? await security.CanUserReviewStep1Async(security.Actor, route.Step1RoleId.Value, ct)
                    : (route.ReviewerUserId == Actor && await security.EligibleHrReviewerAsync(security.Actor, ct)));
            var managementTurn = route.Stage == "PENDING_MANAGEMENT" && r.CreatedBy != Actor
                && route.ReviewedBy != Actor
                && (route.Step2RoleId.HasValue
                    ? await security.CanUserApproveStep2Async(security.Actor, route.Step2RoleId.Value, ct)
                    : (route.ManagementUserId == Actor && (await security.AccessAsync(module, ct)).CanApprove && await security.CanApproveRequestsAsync(security.Actor, ct)));
            if (i.Action is "hr-save" or "hr-complete" or "hr-return")
            {
                if (!hrTurn) throw new EmployeeRuleException(Loc.T("Only the assigned eligible HR reviewer can review this request."));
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
                        if (!route.Step2RoleId.HasValue && (!route.ManagementUserId.HasValue || !await security.CanApproveRequestsAsync(route.ManagementUserId.Value, ct)))
                            throw new EmployeeRuleException(Loc.T("The assigned management approver is unavailable. Contact an administrator."));
                        route.Stage = "PENDING_MANAGEMENT"; route.ReviewedBy = Actor; route.ReviewedAt = Now;
                    }
                }
            }
            else if (i.Action == "reject")
            {
                if (!hrTurn && !managementTurn) throw new EmployeeRuleException(Loc.T("Only the assigned eligible reviewer/approver can reject at this stage."));
                RequireReviewReason(i); route.Stage = "REJECTED"; r.StatusId = await RefAsync("REQUISITION_STATUS", "REJECTED", ct);
                if (managementTurn) db.Add(new JobRequisitionApproval { RequisitionId = r.Id, LevelNo = 2, ApproverUserId = security.Actor,
                    Decision = "REJECTED", Comment = i.ApprovalComment, DecidedAt = Now, CreatedAt = Now, CreatedBy = Actor });
            }
            else if (i.Action == "return-hr")
            {
                if (!managementTurn) throw new EmployeeRuleException(Loc.T("Only the assigned management approver can return this request to HR."));
                RequireReviewReason(i); route.Stage = "PENDING_HR"; route.Revision++; route.ReturnReason = i.ApprovalComment;
                route.ReviewedBy = null; route.ReviewedAt = null; route.ReviewNotesCiphertext = null;
            }
            else if (i.Action == "approve")
            {
                if (!managementTurn) throw new EmployeeRuleException(Loc.T("Only the assigned management approver can approve after HR review."));
                if (i.Vacancy.SalaryMinimum.HasValue || i.Vacancy.SalaryMaximum.HasValue) throw new EmployeeRuleException(Loc.T("Management approval cannot edit the proposed salary. Return the request to HR."));
                if (!route.ReviewedAt.HasValue) throw new EmployeeRuleException(Loc.T("HR must complete the current review first."));
                var draft = await db.Set<RequisitionVacancyDraft>().SingleAsync(d => d.RequisitionId == r.Id && d.CompanyId == Company, ct);
                await ValidateHrApprovedRequestAsync(r, ReadVacancyDraft(draft), ct);
                r.StatusId = await RefAsync("REQUISITION_STATUS", "APPROVED", ct); route.Stage = "APPROVED";
                db.Add(new JobRequisitionApproval { RequisitionId = r.Id, LevelNo = 2, ApproverUserId = security.Actor,
                    Decision = "APPROVED", Comment = i.ApprovalComment, DecidedAt = Now, CreatedAt = Now, CreatedBy = Actor });
                Stamp(r, false); await db.SaveChangesAsync(ct);
                await CreateApprovedRequisitionVacancyAsync(r, draft, ct);
            }
            else throw new EmployeeRuleException(Loc.T("This action is unavailable at the current stage."));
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
            throw new RecruitmentFieldRuleException("Input.ApprovalComment", Loc.T("Enter a reason of at most 2,000 characters."));
    }

    private async Task FillHrRequestAsync(JobRequisition r, RecruitmentWorkflowInput i, bool submit, CancellationToken ct, string module)
    {
        var allowed = await security!.DepartmentsAsync(ct, module);
        var position = i.PositionId > 0 ? await PositionAsync(i.PositionId, ct) : null;
        if (position != null && !allowed.Contains(position.DepartmentId)) throw new RecruitmentFieldRuleException("Input.PositionId", Loc.T("Choose a position in your department scope."));
        if (submit && position == null) throw new RecruitmentFieldRuleException("Input.PositionId", Loc.T("Select a position before submitting."));
        if (i.Headcount is < 1 or > 10000) throw new RecruitmentFieldRuleException("Input.Headcount", Loc.T("Headcount must be between 1 and 10,000."));
        if (submit && !i.TargetDate.HasValue || i.TargetDate.HasValue && i.TargetDate.Value.Year < 1900) throw new RecruitmentFieldRuleException("Input.TargetDate", Loc.T("Enter a valid target start date."));
        if (i.Notes?.Length > 2000 || submit && string.IsNullOrWhiteSpace(i.Notes)) throw new RecruitmentFieldRuleException("Input.Notes", Loc.T("Enter a comment of at most 2,000 characters."));
        if (i.ReasonId > 0)
        {
            try { await ValidateRefAsync(i.ReasonId, "REQUISITION_REASON", ct); }
            catch (EmployeeRuleException) { throw new RecruitmentFieldRuleException("Input.ReasonId", Loc.T("Choose a valid request reason.")); }
        }
        else if (submit) throw new RecruitmentFieldRuleException("Input.ReasonId", Loc.T("Select the request reason."));
        r.PositionId = position?.Id; r.DepartmentId = position?.DepartmentId; r.Headcount = i.Headcount;
        r.ReasonId = i.ReasonId > 0 ? i.ReasonId : null; r.Justification = i.Notes ?? ""; r.TargetStartDate = i.TargetDate;
    }

    private async Task ValidateHrApprovedRequestAsync(JobRequisition r, RequisitionVacancyInput details, CancellationToken ct)
    {
        if (!r.PositionId.HasValue || !r.DepartmentId.HasValue || !r.ReasonId.HasValue || !r.TargetStartDate.HasValue || string.IsNullOrWhiteSpace(r.Justification)) throw new EmployeeRuleException(Loc.T("The submitted requisition is incomplete. Return it for correction."));
        var position = await PositionAsync(r.PositionId.Value, ct);
        if (position.DepartmentId != r.DepartmentId) throw new EmployeeRuleException(Loc.T("The position's department changed. Return the request for correction."));
        await ValidateRefAsync(r.ReasonId.Value, "REQUISITION_REASON", ct);
        await ValidateRequisitionVacancyAsync(details, true, ct, r.PositionId);
        if (!details.SalaryMinimum.HasValue || !details.SalaryMaximum.HasValue) throw new RecruitmentFieldRuleException("Input.Vacancy.SalaryMinimum", Loc.T("Complete both proposed salary amounts before sending for approval."));
    }

    private async Task SaveHrSalaryReviewAsync(JobRequisition r, RequisitionHrRoute route, RecruitmentWorkflowInput i, bool complete, CancellationToken ct)
    {
        var draft = await db.Set<RequisitionVacancyDraft>().SingleAsync(d => d.RequisitionId == r.Id && d.CompanyId == Company, ct);
        var details = ReadVacancyDraft(draft);
        details.SalaryMinimum = i.Vacancy.SalaryMinimum; details.SalaryMaximum = i.Vacancy.SalaryMaximum;
        await ValidateRequisitionVacancyAsync(details, complete, ct, r.PositionId);
        if (i.ReviewNotes?.Length > 2000) throw new RecruitmentFieldRuleException("Input.ReviewNotes", Loc.T("Use at most 2,000 characters for HR notes."));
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
