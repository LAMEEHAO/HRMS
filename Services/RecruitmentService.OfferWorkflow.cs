using System.Net;
using System.Text;
using System.Text.Json;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed record OfferContextSummary(
    long ApplicationId,
    string ApplicationNo,
    string CandidateName,
    string CandidateEmail,
    long VacancyId,
    string VacancyCode,
    string VacancyTitle,
    long PositionId,
    string PositionTitle,
    string DepartmentName,
    string CompanyName,
    long? BranchId,
    string BranchName,
    long? HiringManagerId,
    string HiringManagerName,
    long? EmploymentTypeId,
    string EmploymentTypeName,
    decimal? GradeMinSalary,
    decimal? GradeMaxSalary,
    decimal? ExpectedSalary);

public sealed record OfferApprovalStepView(
    long TaskId,
    int StepOrder,
    string StepName,
    string ApproverSelectionMethod,
    long? AssignedUserId,
    string? AssignedUserEmail,
    string? AssignedRoleCode,
    bool IsRequired,
    string Status,
    long? DecidedByUserId,
    string? DecidedByEmail,
    DateTimeOffset? DecidedAt,
    string? DecisionComment,
    string? ReassignReason,
    IReadOnlyList<RecruitmentModel.Choice> EligibleApprovers,
    bool MissingEligibleApprover);

public sealed record OfferApprovalStateView(
    long OfferId,
    string OfferStatus,
    ApprovalRequest? ActiveRequest,
    IReadOnlyList<OfferApprovalStepView> Steps,
    IReadOnlyList<ApprovalRequest> HistoricalRequests,
    bool CanCurrentActorDecide,
    OfferApprovalStepView? CurrentActorTask,
    bool HasMissingApproverWarning,
    string? MissingApproverMessage,
    JobOfferDocumentVersion? LatestDocumentVersion,
    IReadOnlyList<JobOfferDocumentVersion> DocumentVersions,
    string EmailDeliveryStatus,
    string? EmailDeliveryError,
    DateTimeOffset? EmailSentAt,
    string? OfferPdfFileKey = null,
    string? OfferPdfFileName = null,
    DateTimeOffset? OfferPdfUploadedAt = null,
    string? SignedOfferPdfFileKey = null,
    string? SignedOfferPdfFileName = null,
    DateTimeOffset? SignedOfferPdfUploadedAt = null,
    string? SignedOfferPdfUploadedByKind = null);

public sealed partial class RecruitmentService
{
    public const string JobOfferProcessCode = "JOB_OFFER";

    public async Task<OfferContextSummary?> GetOfferContextSummaryAsync(long applicationId, long? positionIdOverride, CancellationToken ct)
    {
        var app = await db.Set<JobApplication>().AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == applicationId && a.AppliedCompanyId == Company && a.DeletedAt == null, ct);
        if (app == null) return null;

        var personal = await db.Set<ApplicantPersonalDetail>().AsNoTracking()
            .SingleOrDefaultAsync(p => p.ApplicationId == app.Id && p.DeletedAt == null, ct);
        var vacancy = await db.Set<JobVacancy>().AsNoTracking()
            .SingleOrDefaultAsync(v => v.Id == app.VacancyId && v.CompanyId == Company && v.DeletedAt == null, ct);

        var targetPosId = positionIdOverride.HasValue && positionIdOverride.Value > 0 ? positionIdOverride.Value : app.AppliedPositionId;
        var position = await db.Positions.AsNoTracking()
            .Include(p => p.Department)
            .SingleOrDefaultAsync(p => p.Id == targetPosId && p.CompanyId == Company && p.DeletedAt == null, ct);

        var companyName = await db.Companies.AsNoTracking()
            .Where(c => c.Id == Company && c.DeletedAt == null)
            .Select(c => c.CompanyName)
            .FirstOrDefaultAsync(ct) ?? "Company";

        var branchId = vacancy?.BranchId ?? position?.Department?.BranchId;
        var branchName = branchId.HasValue
            ? await db.BranchSites.AsNoTracking().Where(b => b.Id == branchId.Value).Select(b => b.SiteName).FirstOrDefaultAsync(ct) ?? "—"
            : "—";

        var hiringManagerId = vacancy?.HiringManagerId;
        var hiringManagerName = hiringManagerId.HasValue
            ? await db.Employees.AsNoTracking().Where(e => e.Id == hiringManagerId.Value).Select(e => e.FullName ?? e.EmployeeNo).FirstOrDefaultAsync(ct) ?? "—"
            : "—";

        var empTypeId = vacancy?.EmploymentTypeId;
        var empTypeName = empTypeId.HasValue
            ? await db.ReferenceValues.AsNoTracking().Where(r => r.Id == empTypeId.Value).Select(r => r.ValueName).FirstOrDefaultAsync(ct) ?? "Permanent"
            : "Permanent";

        CompanyJobGrade? gradeBand = null;
        if (position != null)
        {
            gradeBand = await db.CompanyJobGrades.AsNoTracking()
                .SingleOrDefaultAsync(g => g.CompanyId == Company && g.JobGradeId == position.JobGradeId && g.IsActive && g.DeletedAt == null, ct);
        }

        return new OfferContextSummary(
            app.Id,
            app.ApplicationNo,
            personal?.FullName ?? app.ApplicationNo,
            personal?.PersonalEmail ?? "",
            vacancy?.Id ?? 0,
            vacancy?.VacancyCode ?? "",
            vacancy?.Title ?? "",
            position?.Id ?? targetPosId,
            position?.PositionTitle ?? "—",
            position?.Department?.DepartmentName ?? "—",
            companyName,
            branchId,
            branchName,
            hiringManagerId,
            hiringManagerName,
            empTypeId,
            empTypeName,
            gradeBand?.MinimumSalary,
            gradeBand?.MaximumSalary,
            app.ExpectedSalary);
    }

    public async Task<IReadOnlyList<RecruitmentModel.Choice>> ResolveEligibleApproversAsync(
        long companyId,
        string selectionMethod,
        long? specificUserId,
        string? roleCode,
        IReadOnlyCollection<long> excludedUserIds,
        CancellationToken ct)
    {
        var today = await TodayAsync(ct);
        var method = (selectionMethod ?? "ROLE").Trim().ToUpperInvariant();
        var results = new List<RecruitmentModel.Choice>();

        if (method == "SPECIFIC_USER")
        {
            if (!specificUserId.HasValue || excludedUserIds.Contains(specificUserId.Value))
                return results;

            var user = await db.Users.AsNoTracking()
                .SingleOrDefaultAsync(u => u.Id == specificUserId.Value && u.IsActive && u.DeletedAt == null, ct);
            if (user == null) return results;

            var hasAccess = security != null
                ? await security.CanApproveRequestsAsync(user.Id, ct)
                : await UserHasCompanyAccessAsync(user.Id, companyId, today, ct);
            if (hasAccess)
                results.Add(new RecruitmentModel.Choice(user.Id, user.Email));
            return results;
        }

        var normalizedRole = (roleCode ?? "").Trim().ToUpperInvariant();
        List<(long Id, string Email)> candidateUsers;
        if (string.IsNullOrEmpty(normalizedRole) || normalizedRole == "ANY_APPROVER")
        {
            var allUsers = await db.Users.AsNoTracking()
                .Where(u => u.IsActive && u.DeletedAt == null && !excludedUserIds.Contains(u.Id))
                .OrderBy(u => u.Id)
                .Select(u => new { u.Id, u.Email })
                .ToListAsync(ct);
            candidateUsers = allUsers.Select(u => (u.Id, u.Email)).ToList();
        }
        else
        {
            var roleUsers = await (from ur in db.UserRoles.AsNoTracking()
                                   join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
                                   join u in db.Users.AsNoTracking() on ur.UserId equals u.Id
                                   where r.RoleCode == normalizedRole && r.IsActive && r.DeletedAt == null
                                       && u.IsActive && u.DeletedAt == null
                                       && !excludedUserIds.Contains(u.Id)
                                       && ur.ValidFrom <= today && (ur.ValidUntil == null || ur.ValidUntil >= today)
                                   orderby ur.IsPrimary descending, u.Id
                                   select new { u.Id, u.Email }).ToListAsync(ct);
            candidateUsers = roleUsers.Select(u => (u.Id, u.Email)).DistinctBy(u => u.Id).ToList();
        }

        foreach (var cand in candidateUsers)
        {
            var canApprove = security != null
                ? await security.CanApproveRequestsAsync(cand.Id, ct)
                : await UserHasCompanyAccessAsync(cand.Id, companyId, today, ct);
            if (canApprove)
                results.Add(new RecruitmentModel.Choice(cand.Id, cand.Email));
        }

        return results;
    }

    private async Task<bool> UserHasCompanyAccessAsync(long userId, long companyId, DateOnly today, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId && u.IsActive && u.DeletedAt == null, ct);
        if (user == null) return false;
        if (user.EmployeeId.HasValue && await db.Employees.AnyAsync(e => e.Id == user.EmployeeId.Value && e.CompanyId == companyId && e.IsActive && e.DeletedAt == null, ct))
            return true;
        return await db.UserCompanyAccesses.AnyAsync(a => a.UserId == userId && a.CompanyId == companyId
            && (a.ValidFrom == null || a.ValidFrom <= today)
            && (a.ValidUntil == null || a.ValidUntil >= today), ct);
    }

    public Task<long> SaveOfferApprovalWorkflowAsync(OfferWorkflowConfigInput input, CancellationToken ct)
        => lifecycle.TransactionAsync(async () =>
        {
            if (security != null)
            {
                var access = await security.AccessAsync(RecruitmentModuleSlugs.OfferApprovalSetup, ct);
                if (access.RouteSlug == RecruitmentModuleSlugs.Canonical ? !access.CanApprove : !access.CanEdit)
                    throw new EmployeeRuleException(Loc.T("Offer approval setup editing permission is required."));
            }
            if (string.IsNullOrWhiteSpace(input.WorkflowName) || input.WorkflowName.Trim().Length > 200)
                throw new EmployeeRuleException(Loc.T("Enter a workflow name up to 200 characters."));
            if (input.EffectiveFrom.HasValue && input.EffectiveTo.HasValue && input.EffectiveTo < input.EffectiveFrom)
                throw new EmployeeRuleException(Loc.T("Workflow effective end date must be on or after the effective start date."));
            if (input.DepartmentId.HasValue && !await db.Departments.AnyAsync(d => d.Id == input.DepartmentId.Value && d.CompanyId == Company && d.IsActive && d.DeletedAt == null, ct))
                throw new EmployeeRuleException(Loc.T("The selected department is unavailable in this company."));
            if (input.Steps == null || input.Steps.Count == 0)
                throw new EmployeeRuleException(Loc.T("Configure at least one approval step for the job offer workflow."));
            if (!input.Steps.Any(s => s.IsRequired))
                throw new EmployeeRuleException(Loc.T("At least one approval step must be marked as required."));

            var orderedSteps = input.Steps.OrderBy(s => s.StepOrder).ToList();
            for (var idx = 0; idx < orderedSteps.Count; idx++)
            {
                var step = orderedSteps[idx];
                step.StepOrder = idx + 1;
                if (string.IsNullOrWhiteSpace(step.StepName))
                    step.StepName = $"Step {step.StepOrder}";
                var method = (step.ApproverSelectionMethod ?? "").Trim().ToUpperInvariant();
                if (method is not ("SPECIFIC_USER" or "ROLE"))
                    throw new EmployeeRuleException(Loc.T("Step {0}: choose either Specific User or Role-Based approver selection.", step.StepOrder));
                step.ApproverSelectionMethod = method;
                if (method == "SPECIFIC_USER")
                {
                    if (!step.ApproverUserId.HasValue || step.ApproverUserId.Value <= 0)
                        throw new EmployeeRuleException(Loc.T("Step {0}: select a designated approver user.", step.StepOrder));
                    var eligible = await ResolveEligibleApproversAsync(Company, "SPECIFIC_USER", step.ApproverUserId, null, [], ct);
                    if (eligible.Count == 0)
                        throw new EmployeeRuleException(Loc.T("Step {0}: the selected user does not have active company access and offer approval permission.", step.StepOrder));
                    step.ApproverRoleCode = null;
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(step.ApproverRoleCode))
                        throw new EmployeeRuleException(Loc.T("Step {0}: specify the approval role code.", step.StepOrder));
                    step.ApproverRoleCode = step.ApproverRoleCode.Trim().ToUpperInvariant();
                    step.ApproverUserId = null;
                }
                if (step.MinSalaryThreshold.HasValue && step.MinSalaryThreshold.Value < 0)
                    throw new EmployeeRuleException(Loc.T("Step {0}: salary threshold cannot be negative.", step.StepOrder));
            }

            // Separation of duties check on multi-step specific-user configuration
            var specificUsers = orderedSteps.Where(s => s.ApproverSelectionMethod == "SPECIFIC_USER" && s.ApproverUserId.HasValue).Select(s => s.ApproverUserId!.Value).ToList();
            if (specificUsers.Count != specificUsers.Distinct().Count())
                throw new EmployeeRuleException(Loc.T("Separation of duties: the same specific user cannot be assigned to multiple sequential approval steps in the same workflow."));

            ApprovalWorkflowDefinition? existing = null;
            if (input.Id.HasValue && input.Id.Value > 0)
            {
                existing = await db.Set<ApprovalWorkflowDefinition>()
                    .SingleOrDefaultAsync(w => w.Id == input.Id.Value && w.CompanyId == Company && w.ProcessCode == JobOfferProcessCode && w.DeletedAt == null, ct)
                    ?? throw new EmployeeRuleException(Loc.T("Approval workflow configuration is unavailable."));
            }

            var hasHistoricalRequests = existing != null && await db.Set<ApprovalRequest>()
                .AnyAsync(r => r.WorkflowDefinitionId == existing.Id && r.DeletedAt == null, ct);

            if (input.IsActive)
            {
                var otherActive = await db.Set<ApprovalWorkflowDefinition>()
                    .Where(w => w.CompanyId == Company && w.ProcessCode == JobOfferProcessCode && w.DepartmentId == input.DepartmentId && w.IsActive && w.DeletedAt == null && w.Id != (existing != null ? existing.Id : 0))
                    .ToListAsync(ct);
                foreach (var old in otherActive)
                {
                    old.IsActive = false;
                    Stamp(old, false);
                }
            }

            ApprovalWorkflowDefinition target;
            if (existing == null || hasHistoricalRequests)
            {
                var nextVersion = 1 + (await db.Set<ApprovalWorkflowDefinition>()
                    .Where(w => w.CompanyId == Company && w.ProcessCode == JobOfferProcessCode && w.DeletedAt == null)
                    .MaxAsync(w => (int?)w.VersionNo, ct) ?? 0);

                if (existing != null)
                {
                    existing.IsActive = false;
                    Stamp(existing, false);
                }

                target = new ApprovalWorkflowDefinition
                {
                    CompanyId = Company,
                    DepartmentId = input.DepartmentId,
                    ProcessCode = JobOfferProcessCode,
                    WorkflowName = input.WorkflowName.Trim(),
                    VersionNo = nextVersion,
                    IsActive = input.IsActive,
                    EffectiveFrom = input.EffectiveFrom,
                    EffectiveTo = input.EffectiveTo
                };
                Stamp(target, true);
                db.Add(target);
                await db.SaveChangesAsync(ct);
            }
            else
            {
                target = existing;
                target.DepartmentId = input.DepartmentId;
                target.WorkflowName = input.WorkflowName.Trim();
                target.IsActive = input.IsActive;
                target.EffectiveFrom = input.EffectiveFrom;
                target.EffectiveTo = input.EffectiveTo;
                Stamp(target, false);

                var oldSteps = await db.Set<ApprovalWorkflowStep>()
                    .Where(s => s.WorkflowDefinitionId == target.Id && s.DeletedAt == null)
                    .ToListAsync(ct);
                foreach (var os in oldSteps)
                {
                    os.DeletedAt = Now;
                    Stamp(os, false);
                }
                await db.SaveChangesAsync(ct);
            }

            foreach (var step in orderedSteps)
            {
                var stepEntity = new ApprovalWorkflowStep
                {
                    WorkflowDefinitionId = target.Id,
                    StepOrder = step.StepOrder,
                    StepName = step.StepName.Trim(),
                    ApproverSelectionMethod = step.ApproverSelectionMethod,
                    ApproverUserId = step.ApproverUserId,
                    ApproverRoleCode = step.ApproverRoleCode,
                    IsRequired = step.IsRequired,
                    MinSalaryThreshold = step.MinSalaryThreshold
                };
                Stamp(stepEntity, true);
                db.Add(stepEntity);
            }

            await db.SaveChangesAsync(ct);
            audit.Record("Approval workflow definition", existing == null ? AuditAction.Create : AuditAction.Update, target.Id,
                $"Configured Job Offer approval workflow v{target.VersionNo} ({target.WorkflowName})",
                new { companyId = Company, target.VersionNo, target.IsActive, stepCount = orderedSteps.Count });
            return target.Id;
        }, ct);

    private async Task InitiateOfferApprovalWorkflowAsync(JobApplication app, JobOffer offer, CancellationToken ct)
    {
        var today = await TodayAsync(ct);

        // Cancel any prior pending approval request for this offer before initiating a new one
        var priorPending = await db.Set<ApprovalRequest>()
            .Where(r => r.CompanyId == Company && r.ProcessCode == JobOfferProcessCode && r.EntityId == offer.Id && r.Status == "PENDING" && r.DeletedAt == null)
            .ToListAsync(ct);
        foreach (var oldReq in priorPending)
        {
            oldReq.Status = "CANCELLED";
            oldReq.CompletedAt = Now;
            oldReq.CancellationReason = "Superseded by new offer submission.";
            Stamp(oldReq, false);
            var oldTasks = await db.Set<ApprovalTask>().Where(t => t.ApprovalRequestId == oldReq.Id && t.DeletedAt == null && (t.Status == "PENDING" || t.Status == "QUEUED")).ToListAsync(ct);
            foreach (var ot in oldTasks)
            {
                ot.Status = "CANCELLED";
                Stamp(ot, false);
            }
        }

        long? deptId = null;
        if (app.AppliedPositionId > 0)
        {
            deptId = await db.Positions.Where(p => p.Id == app.AppliedPositionId).Select(p => p.DepartmentId).FirstOrDefaultAsync(ct);
        }
        if (!deptId.HasValue && app.VacancyId > 0)
        {
            deptId = await (from v in db.Set<JobVacancy>()
                            join pos in db.Positions on v.PositionId equals pos.Id
                            where v.Id == app.VacancyId
                            select pos.DepartmentId).FirstOrDefaultAsync(ct);
        }

        var activeWorkflows = await db.Set<ApprovalWorkflowDefinition>().AsNoTracking()
            .Where(w => w.CompanyId == Company && w.ProcessCode == JobOfferProcessCode && w.IsActive && w.DeletedAt == null
                && (w.EffectiveFrom == null || w.EffectiveFrom <= today)
                && (w.EffectiveTo == null || w.EffectiveTo >= today))
            .OrderByDescending(w => w.VersionNo)
            .ThenByDescending(w => w.Id)
            .ToListAsync(ct);

        var workflow = (deptId.HasValue ? activeWorkflows.FirstOrDefault(w => w.DepartmentId == deptId.Value) : null)
            ?? activeWorkflows.FirstOrDefault(w => w.DepartmentId == null);

        if (workflow == null)
            throw new EmployeeRuleException(Loc.T("Cannot submit job offer for approval: there is no active job offer approval workflow configured for this company. Please configure and activate an approval workflow before submitting."));

        var configuredSteps = await db.Set<ApprovalWorkflowStep>().AsNoTracking()
            .Where(s => s.WorkflowDefinitionId == workflow.Id && s.DeletedAt == null)
            .OrderBy(s => s.StepOrder)
            .ToListAsync(ct);

        // Filter steps by conditional rules (e.g., MinSalaryThreshold and IsRequired)
        var applicableSteps = configuredSteps
            .Where(s => s.IsRequired && (!s.MinSalaryThreshold.HasValue || offer.BasicSalary >= s.MinSalaryThreshold.Value))
            .OrderBy(s => s.StepOrder)
            .ToList();

        if (applicableSteps.Count == 0)
            throw new EmployeeRuleException(Loc.T("Cannot submit job offer for approval: the active approval workflow has no required approval steps configured."));

        var preparerIds = new HashSet<long>();
        if (offer.CreatedBy.HasValue) preparerIds.Add(offer.CreatedBy.Value);
        if (offer.SubmittedBy.HasValue) preparerIds.Add(offer.SubmittedBy.Value);
        if (Actor.HasValue) preparerIds.Add(Actor.Value);

        // Build tasks; skip optional steps that have no eligible approvers
        var taskDrafts = new List<(int StepOrder, string StepName, string Method, long? UserId, string? RoleCode, bool IsRequired, IReadOnlyList<RecruitmentModel.Choice> Eligible)>();
        var seq = 1;
        foreach (var step in applicableSteps)
        {
            var eligible = await ResolveEligibleApproversAsync(Company, step.ApproverSelectionMethod, step.ApproverUserId, step.ApproverRoleCode, preparerIds, ct);
            if (!step.IsRequired && eligible.Count == 0)
                continue;
            taskDrafts.Add((seq++, step.StepName, step.ApproverSelectionMethod, step.ApproverUserId, step.ApproverRoleCode, step.IsRequired, eligible));
        }

        if (taskDrafts.Count == 0)
            throw new EmployeeRuleException(Loc.T("Cannot submit job offer for approval: no eligible approver users were found for the workflow steps."));

        var request = new ApprovalRequest
        {
            CompanyId = Company,
            ProcessCode = JobOfferProcessCode,
            EntityId = offer.Id,
            ApplicationId = app.Id,
            WorkflowDefinitionId = workflow?.Id,
            WorkflowNameSnapshot = workflow?.WorkflowName ?? "Default Company Offer Approval Workflow",
            WorkflowVersionSnapshot = workflow?.VersionNo ?? 1,
            Status = "PENDING",
            CurrentStepOrder = taskDrafts[0].StepOrder,
            SubmittedByUserId = Actor ?? offer.SubmittedBy ?? offer.CreatedBy ?? 0,
            SubmittedAt = Now,
            TermsHashSnapshot = offer.TermsHash ?? ""
        };
        Stamp(request, true);
        db.Add(request);
        await db.SaveChangesAsync(ct);

        ApprovalTask? firstTask = null;
        IReadOnlyList<RecruitmentModel.Choice> firstStepEligible = [];
        foreach (var td in taskDrafts)
        {
            var isFirst = td.StepOrder == request.CurrentStepOrder;
            var task = new ApprovalTask
            {
                ApprovalRequestId = request.Id,
                OfferId = offer.Id,
                StepOrder = td.StepOrder,
                StepName = td.StepName,
                ApproverSelectionMethod = td.Method,
                AssignedUserId = td.UserId,
                AssignedRoleCode = td.RoleCode,
                IsRequired = td.IsRequired,
                Status = isFirst ? "PENDING" : "QUEUED"
            };
            Stamp(task, true);
            db.Add(task);
            if (isFirst)
            {
                firstTask = task;
                firstStepEligible = td.Eligible;
            }
        }
        await db.SaveChangesAsync(ct);

        audit.Record("Offer approval request", AuditAction.Create, request.Id,
            $"Approval request created for offer {offer.OfferNo} ({request.WorkflowNameSnapshot} v{request.WorkflowVersionSnapshot})",
            new
            {
                companyId = Company,
                offerId = offer.Id,
                workflowId = workflow?.Id,
                workflowVersion = request.WorkflowVersionSnapshot,
                stepCount = taskDrafts.Count,
                firstStepEligibleCount = firstStepEligible.Count
            });

        if (firstTask != null && firstStepEligible.Count > 0 && messaging != null)
        {
            await messaging.OfferApprovalNoticeAsync(Company, app, offer, request, firstTask, firstStepEligible.Select(e => e.Id).ToList(), ct);
        }
        else if (firstStepEligible.Count == 0)
        {
            audit.Record("Offer approval request", AuditAction.Update, request.Id,
                "Escalation warning: no eligible approver found for Step 1. Offer remains pending approval.",
                new { companyId = Company, offerId = offer.Id, stepOrder = 1 });
        }
    }

    public Task<bool> DecideOfferApprovalAsync(OfferApprovalDecisionInput input, CancellationToken ct)
        => lifecycle.TransactionAsync(async () =>
        {
            if (security == null) throw new EmployeeRuleException(Loc.T("Offer approval requires authorization."));
            await security.RequireAsync("approve", ct, RecruitmentModuleSlugs.Offers);
            await security.RequireAsync("sensitive", ct, RecruitmentModuleSlugs.Offers);

            var offer = await db.Set<JobOffer>().SingleOrDefaultAsync(o => o.Id == input.OfferId && o.DeletedAt == null && o.ArchivedAt == null, ct)
                ?? throw new EmployeeRuleException(Loc.T("Job offer is unavailable."));
            var app = await ApplicationAsync(offer.ApplicationId, ct);
            Version(offer, input.RowVersion);

            var offerStatus = await CodeAsync(offer.StatusId, ct);
            if (offerStatus != "PENDING_APPROVAL")
                throw new EmployeeRuleException(Loc.T("This job offer is not currently pending approval."));

            var decision = (input.Decision ?? "").Trim().ToUpperInvariant();
            if (decision is not ("APPROVE" or "REJECT" or "RETURN_FOR_REVISION"))
                throw new EmployeeRuleException(Loc.T("Choose a valid approval decision (Approve, Reject, or Return for Revision)."));

            if (decision is "REJECT" or "RETURN_FOR_REVISION")
                InterviewReason(input.Comment);

            // Separation of duties: preparer/submitter can never approve their own offer
            var actorId = Actor ?? throw new EmployeeRuleException(Loc.T("Sign in before continuing."));
            if (offer.CreatedBy == actorId || offer.SubmittedBy == actorId)
                throw new EmployeeRuleException(Loc.T("Separation of duties: the user who prepared or submitted this job offer cannot approve or decide on it."));

            var request = await db.Set<ApprovalRequest>()
                .Where(r => r.CompanyId == Company && r.ProcessCode == JobOfferProcessCode && r.EntityId == offer.Id && r.Status == "PENDING" && r.DeletedAt == null)
                .OrderByDescending(r => r.Id)
                .FirstOrDefaultAsync(ct)
                ?? throw new EmployeeRuleException(Loc.T("No active approval request was found for this offer."));

            var tasks = await db.Set<ApprovalTask>()
                .Where(t => t.ApprovalRequestId == request.Id && t.DeletedAt == null)
                .OrderBy(t => t.StepOrder)
                .ToListAsync(ct);

            var activeTask = tasks.FirstOrDefault(t => t.StepOrder == request.CurrentStepOrder && t.Status == "PENDING")
                ?? throw new EmployeeRuleException(Loc.T("The current approval step has already been decided or is unavailable."));

            // Separation of duties across sequential steps: same person cannot satisfy multiple steps
            var priorApprovedUserIds = tasks
                .Where(t => t.Status == "APPROVED" && t.DecidedByUserId.HasValue)
                .Select(t => t.DecidedByUserId!.Value)
                .ToHashSet();
            if (priorApprovedUserIds.Contains(actorId))
                throw new EmployeeRuleException(Loc.T("Separation of duties: you have already approved an earlier step in this approval workflow."));

            var excludedIds = new HashSet<long>(priorApprovedUserIds);
            if (offer.CreatedBy.HasValue) excludedIds.Add(offer.CreatedBy.Value);
            if (offer.SubmittedBy.HasValue) excludedIds.Add(offer.SubmittedBy.Value);

            var eligibleForStep = await ResolveEligibleApproversAsync(
                Company,
                activeTask.ApproverSelectionMethod,
                activeTask.AssignedUserId,
                activeTask.AssignedRoleCode,
                excludedIds,
                ct);

            if (!eligibleForStep.Any(u => u.Id == actorId))
                throw new EmployeeRuleException(Loc.T("You are not an authorized approver for the current approval step."));

            activeTask.DecidedByUserId = actorId;
            activeTask.DecidedAt = Now;
            activeTask.DecisionComment = input.Comment?.Trim();

            if (decision == "APPROVE")
            {
                activeTask.Status = "APPROVED";
                Stamp(activeTask, false);

                var nextTask = tasks
                    .Where(t => t.StepOrder > activeTask.StepOrder && t.Status == "QUEUED" && t.IsRequired)
                    .OrderBy(t => t.StepOrder)
                    .FirstOrDefault();

                if (nextTask != null)
                {
                    nextTask.Status = "PENDING";
                    request.CurrentStepOrder = nextTask.StepOrder;
                    Stamp(nextTask, false);
                    Stamp(request, false);
                    Stamp(offer, false);
                    await db.SaveChangesAsync(ct);

                    var nextExcluded = new HashSet<long>(excludedIds) { actorId };
                    var nextEligible = await ResolveEligibleApproversAsync(
                        Company,
                        nextTask.ApproverSelectionMethod,
                        nextTask.AssignedUserId,
                        nextTask.AssignedRoleCode,
                        nextExcluded,
                        ct);

                    if (nextEligible.Count > 0 && messaging != null)
                        await messaging.OfferApprovalNoticeAsync(Company, app, offer, request, nextTask, nextEligible.Select(e => e.Id).ToList(), ct);

                    audit.Record("Job offer", AuditAction.Update, offer.Id,
                        $"Offer approval Step {activeTask.StepOrder} ({activeTask.StepName}) approved; advanced to Step {nextTask.StepOrder}",
                        new { companyId = Company, offerId = offer.Id, requestId = request.Id, stepOrder = activeTask.StepOrder, nextStepOrder = nextTask.StepOrder });
                    return true;
                }

                // All required sequential steps are now approved! Verify vacancy openings before final approval.
                var vacancy = await db.Set<JobVacancy>().SingleAsync(v => v.Id == app.VacancyId && v.CompanyId == Company && v.DeletedAt == null, ct);
                var otherCommitted = await db.Set<JobApplication>().CountAsync(a2 => a2.VacancyId == vacancy.Id && a2.DeletedAt == null && a2.Id != app.Id
                    && (a2.ConvertedEmployeeId != null || db.Set<JobOffer>().Any(off => off.ApplicationId == a2.Id && off.DeletedAt == null && (off.AcceptedAt != null || db.ReferenceValues.Any(r => r.Id == off.StatusId && (r.ValueCode == "SENT" || r.ValueCode == "APPROVED"))))), ct);
                if (otherCommitted >= vacancy.Openings)
                    throw new EmployeeRuleException(Loc.T("All {0} opening(s) for this vacancy are already filled or reserved by active offers.", vacancy.Openings));

                request.Status = "APPROVED";
                request.CompletedAt = Now;
                Stamp(request, false);

                offer.StatusId = await RefAsync("OFFER_STATUS", "APPROVED", ct);
                offer.ApprovedBy = actorId;
                offer.ApprovedAt = Now;
                offer.ReturnedReason = null;
                offer.TermsHash = ComputeOfferTermsHashFromEntity(offer);
                Stamp(offer, false);
                Stamp(app, false);

                AddHistory(app.Id, offer.Id, "PENDING_APPROVAL", "APPROVED", input.Comment?.Trim() ?? $"Approved at final step ({activeTask.StepName})");
                audit.Record("Job offer", AuditAction.Update, offer.Id, "Offer approved after completing all required workflow steps",
                    new { companyId = Company, offerId = offer.Id, requestId = request.Id, finalStepOrder = activeTask.StepOrder });

                if (messaging != null)
                {
                    await messaging.RecruiterNoticeAsync(Company, app, "OFFER_APPROVED", $"offer-approved:{offer.Id}:{request.Id}",
                        $"Job offer {offer.OfferNo} has completed all required approvals and is ready for HR to review and send.", ct,new Dictionary<string,string>{{"OfferNo",offer.OfferNo}});
                }
            }
            else if (decision == "RETURN_FOR_REVISION")
            {
                activeTask.Status = "RETURNED_FOR_REVISION";
                Stamp(activeTask, false);

                foreach (var queued in tasks.Where(t => t.Status == "QUEUED"))
                {
                    queued.Status = "CANCELLED";
                    Stamp(queued, false);
                }

                request.Status = "RETURNED_FOR_REVISION";
                request.CompletedAt = Now;
                Stamp(request, false);

                offer.StatusId = await RefAsync("OFFER_STATUS", "RETURNED_FOR_REVISION", ct);
                offer.ReturnedReason = input.Comment!.Trim();
                offer.ApprovedBy = null;
                offer.ApprovedAt = null;
                Stamp(offer, false);
                Stamp(app, false);

                AddHistory(app.Id, offer.Id, "PENDING_APPROVAL", "RETURNED_FOR_REVISION", input.Comment.Trim());
                audit.Record("Job offer", AuditAction.Update, offer.Id, "Offer returned for revision by approver",
                    new { companyId = Company, offerId = offer.Id, requestId = request.Id, stepOrder = activeTask.StepOrder, reason = input.Comment.Trim() });

                if (messaging != null)
                {
                    await messaging.RecruiterNoticeAsync(Company, app, "OFFER_RETURNED", $"offer-returned:{offer.Id}:{request.Id}",
                        $"Job offer {offer.OfferNo} was returned for revision: {input.Comment.Trim()}", ct,new Dictionary<string,string>{{"OfferNo",offer.OfferNo},{"DecisionReason",input.Comment.Trim()}});
                }
            }
            else // REJECT
            {
                activeTask.Status = "REJECTED";
                Stamp(activeTask, false);

                foreach (var queued in tasks.Where(t => t.Status == "QUEUED"))
                {
                    queued.Status = "CANCELLED";
                    Stamp(queued, false);
                }

                request.Status = "REJECTED";
                request.CompletedAt = Now;
                Stamp(request, false);

                offer.StatusId = await RefAsync("OFFER_STATUS", "REJECTED", ct);
                offer.RejectedAt = Now;
                offer.RejectionReason = input.Comment!.Trim();
                offer.ApprovedBy = null;
                offer.ApprovedAt = null;
                Stamp(offer, false);
                Stamp(app, false);

                AddHistory(app.Id, offer.Id, "PENDING_APPROVAL", "REJECTED", input.Comment.Trim());
                audit.Record("Job offer", AuditAction.Update, offer.Id, "Offer approval rejected",
                    new { companyId = Company, offerId = offer.Id, requestId = request.Id, stepOrder = activeTask.StepOrder, reason = input.Comment.Trim() });

                if (messaging != null)
                {
                    await messaging.RecruiterNoticeAsync(Company, app, "OFFER_APPROVAL_REJECTED", $"offer-rejected:{offer.Id}:{request.Id}",
                        $"Job offer {offer.OfferNo} was rejected during approval: {input.Comment.Trim()}", ct,new Dictionary<string,string>{{"OfferNo",offer.OfferNo},{"DecisionReason",input.Comment.Trim()}});
                }
            }

            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

    public Task<bool> ReassignOfferApprovalTaskAsync(OfferApprovalReassignInput input, CancellationToken ct)
        => lifecycle.TransactionAsync(async () =>
        {
            if (security == null) throw new EmployeeRuleException(Loc.T("Reassignment requires authorization."));
            await security.RequireAsync("approve", ct, RecruitmentModuleSlugs.Offers);
            await security.RequireAsync("sensitive", ct, RecruitmentModuleSlugs.Offers);
            InterviewReason(input.Reason);

            var offer = await db.Set<JobOffer>().SingleOrDefaultAsync(o => o.Id == input.OfferId && o.DeletedAt == null && o.ArchivedAt == null, ct)
                ?? throw new EmployeeRuleException(Loc.T("Job offer is unavailable."));
            var app = await ApplicationAsync(offer.ApplicationId, ct);

            var task = await db.Set<ApprovalTask>().SingleOrDefaultAsync(t => t.Id == input.TaskId && t.OfferId == offer.Id && t.DeletedAt == null, ct)
                ?? throw new EmployeeRuleException(Loc.T("Approval task is unavailable."));
            if (task.Status is not ("PENDING" or "QUEUED"))
                throw new EmployeeRuleException(Loc.T("Only a pending or queued approval task can be reassigned."));

            var request = await db.Set<ApprovalRequest>().SingleAsync(r => r.Id == task.ApprovalRequestId && r.CompanyId == Company, ct);
            var priorApprovedUsers = await db.Set<ApprovalTask>()
                .Where(t => t.ApprovalRequestId == request.Id && t.DeletedAt == null && t.Status == "APPROVED" && t.DecidedByUserId.HasValue)
                .Select(t => t.DecidedByUserId!.Value)
                .ToListAsync(ct);

            var excluded = new HashSet<long>(priorApprovedUsers);
            if (offer.CreatedBy.HasValue) excluded.Add(offer.CreatedBy.Value);
            if (offer.SubmittedBy.HasValue) excluded.Add(offer.SubmittedBy.Value);

            if (excluded.Contains(input.NewApproverUserId))
                throw new EmployeeRuleException(Loc.T("Separation of duties: cannot reassign the approval task to the offer preparer or a user who already approved an earlier step."));

            var eligible = await ResolveEligibleApproversAsync(Company, "SPECIFIC_USER", input.NewApproverUserId, null, excluded, ct);
            if (eligible.Count == 0)
                throw new EmployeeRuleException(Loc.T("The selected user does not have active company access and offer approval permission."));

            var previousUser = task.AssignedUserId;
            task.ReassignedFromUserId = previousUser;
            task.ReassignedByUserId = Actor;
            task.ReassignedAt = Now;
            task.ReassignReason = input.Reason!.Trim();
            task.ApproverSelectionMethod = "SPECIFIC_USER";
            task.AssignedUserId = input.NewApproverUserId;
            task.AssignedRoleCode = null;
            Stamp(task, false);
            await db.SaveChangesAsync(ct);

            audit.Record("Approval task", AuditAction.Update, task.Id, "Approval task reassigned",
                new { companyId = Company, offerId = offer.Id, taskId = task.Id, previousUser, newApproverUserId = input.NewApproverUserId, reason = input.Reason.Trim() });

            if (task.Status == "PENDING" && messaging != null)
            {
                await messaging.OfferApprovalNoticeAsync(Company, app, offer, request, task, [input.NewApproverUserId], ct);
            }
            return true;
        }, ct);

    public async Task<JobOfferDocumentVersion> SendApprovedOfferAsync(long offerId, string? rowVersion, CancellationToken ct)
    {
        var outcome = await lifecycle.TransactionAsync(async () =>
        {
            if (security != null)
            {
                await security.RequireAsync("edit", ct, RecruitmentModuleSlugs.Offers);
                await security.RequireAsync("sensitive", ct, RecruitmentModuleSlugs.Offers);
            }

            var offer = await db.Set<JobOffer>().SingleOrDefaultAsync(o => o.Id == offerId && o.DeletedAt == null && o.ArchivedAt == null, ct)
                ?? throw new EmployeeRuleException(Loc.T("Job offer is unavailable."));
            var app = await ApplicationAsync(offer.ApplicationId, ct);
            if (!string.IsNullOrWhiteSpace(rowVersion))
                Version(offer, rowVersion);

            var status = await CodeAsync(offer.StatusId, ct);
            if (status == "SENT")
                throw new EmployeeRuleException(Loc.T("This job offer has already been sent to the candidate."));
            if (status != "APPROVED" || !offer.ApprovedAt.HasValue || !offer.ApprovedBy.HasValue)
                throw new EmployeeRuleException(Loc.T("Only a fully approved job offer can be sent to the candidate."));

            var currentHash = ComputeOfferTermsHashFromEntity(offer);
            if (!string.IsNullOrEmpty(offer.TermsHash) && offer.TermsHash != currentHash)
                throw new EmployeeRuleException(Loc.T("The offer terms were modified after approval. Re-submit the offer for approval before sending."));

            var latestRequest = await db.Set<ApprovalRequest>().AsNoTracking()
                .Where(r => r.CompanyId == Company && r.ProcessCode == JobOfferProcessCode && r.EntityId == offer.Id && r.DeletedAt == null)
                .OrderByDescending(r => r.Id)
                .FirstOrDefaultAsync(ct);
            if (latestRequest != null)
            {
                if (latestRequest.Status != "APPROVED")
                    throw new EmployeeRuleException(Loc.T("All mandatory approval steps must be completed before sending the offer."));
                var unapprovedRequired = await db.Set<ApprovalTask>().AnyAsync(t => t.ApprovalRequestId == latestRequest.Id && t.DeletedAt == null && t.IsRequired && t.Status != "APPROVED", ct);
                if (unapprovedRequired)
                    throw new EmployeeRuleException(Loc.T("All mandatory approval steps must be completed before sending the offer."));
            }

            var personal = await db.Set<ApplicantPersonalDetail>().AsNoTracking()
                .SingleOrDefaultAsync(p => p.ApplicationId == app.Id && p.DeletedAt == null, ct)
                ?? throw new EmployeeRuleException(Loc.T("Applicant personal details are unavailable."));
            if (string.IsNullOrWhiteSpace(personal.PersonalEmail))
                throw new EmployeeRuleException(Loc.T("Record the candidate's verified personal email address before sending the offer."));

            // Reuse an existing unsent document version for the exact same approved request/terms if retrying a failed send,
            // or create a new version snapshot.
            var docVersion = await db.Set<JobOfferDocumentVersion>()
                .Where(d => d.OfferId == offer.Id && d.DeletedAt == null && d.SentAt == null)
                .OrderByDescending(d => d.VersionNo)
                .FirstOrDefaultAsync(ct);

            var (subject, html, snapshotJson) = await RenderOfferLetterAsync(app, offer, ct);
            if ((string.Equals(offer.OfferTemplateCode, "UPLOADED_PDF", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(html))
                && string.IsNullOrWhiteSpace(offer.OfferPdfFileKey))
                throw new EmployeeRuleException(Loc.T("Upload the formal Offer Letter PDF before sending this offer to the candidate."));

            if (docVersion == null)
            {
                var nextVer = 1 + (await db.Set<JobOfferDocumentVersion>()
                    .Where(d => d.OfferId == offer.Id)
                    .MaxAsync(d => (int?)d.VersionNo, ct) ?? 0);
                docVersion = new JobOfferDocumentVersion
                {
                    OfferId = offer.Id,
                    ApplicationId = app.Id,
                    VersionNo = nextVer,
                    TemplateCode = offer.OfferTemplateCode,
                    OfferNo = offer.OfferNo,
                    Subject = subject,
                    DocumentHtml = html,
                    TermsSnapshotJson = snapshotJson,
                    ApprovalRequestId = latestRequest?.Id,
                    GeneratedByUserId = Actor,
                    GeneratedAt = Now,
                    SentToEmail = personal.PersonalEmail,
                    OfferPdfFileKey = offer.OfferPdfFileKey,
                    OfferPdfFileName = offer.OfferPdfFileName,
                    OfferPdfChecksum = offer.OfferPdfChecksum
                };
                Stamp(docVersion, true);
                db.Add(docVersion);
                await db.SaveChangesAsync(ct);
            }
            else
            {
                docVersion.Subject = subject;
                docVersion.DocumentHtml = html;
                docVersion.TermsSnapshotJson = snapshotJson;
                docVersion.SentToEmail = personal.PersonalEmail;
                docVersion.OfferPdfFileKey = offer.OfferPdfFileKey;
                docVersion.OfferPdfFileName = offer.OfferPdfFileName;
                docVersion.OfferPdfChecksum = offer.OfferPdfChecksum;
                Stamp(docVersion, false);
                await db.SaveChangesAsync(ct);
            }

            if (messaging == null)
                throw new EmployeeRuleException(Loc.T("Email messaging infrastructure is not configured."));

            var delivery = await messaging.DeliverApprovedOfferAsync(Company, app, offer, docVersion, ct);
            docVersion.EmailOutboxId = delivery.OutboxId;

            if (delivery.Success)
            {
                docVersion.SentAt = Now;
                Stamp(docVersion, false);

                offer.StatusId = await RefAsync("OFFER_STATUS", "SENT", ct);
                offer.SentBy = Actor;
                offer.SentAt = Now;
                Stamp(offer, false);
                Stamp(app, false);

                AddHistory(app.Id, offer.Id, "APPROVED", "SENT", $"Offer letter v{docVersion.VersionNo} sent to {personal.PersonalEmail}");
                audit.Record("Job offer", AuditAction.Update, offer.Id, $"Offer sent successfully (Document v{docVersion.VersionNo})",
                    new { companyId = Company, offerId = offer.Id, documentVersion = docVersion.VersionNo, outboxId = delivery.OutboxId });
            }
            else
            {
                // Retain APPROVED status when sending fails so HR can retry safely
                Stamp(docVersion, false);
                audit.Record("Job offer", AuditAction.Update, offer.Id, $"Offer sending failed: {delivery.Error}",
                    new { companyId = Company, offerId = offer.Id, documentVersion = docVersion.VersionNo, outboxId = delivery.OutboxId, error = delivery.Error });
            }

            await db.SaveChangesAsync(ct);
            return (delivery.Success, delivery.Error, docVersion);
        }, ct);

        if (!outcome.Success)
            throw new EmployeeRuleException(Loc.T("Offer email delivery failed: {0}. The offer remains Approved and can be retried safely.", outcome.Error));

        return outcome.docVersion;
    }

    public Task<JobOfferDocumentVersion> RetrySendOfferAsync(long offerId, string? rowVersion, CancellationToken ct)
        => SendApprovedOfferAsync(offerId, rowVersion, ct);

    public static string BuildOfferLetterHtml(
        string candidateName,
        string positionTitle,
        string companyName,
        string departmentName,
        string branchName,
        string managerName,
        string employmentTypeName,
        string offerNo,
        DateOnly offerDate,
        decimal basicSalary,
        string salaryFrequency,
        DateOnly? proposedStartDate,
        int probationMonths,
        DateOnly? contractEndDate,
        DateOnly? expiryDate,
        string? templateCode,
        string? specialTerms)
    {
        var encodedCandidate = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(candidateName) ? "Candidate" : candidateName);
        var encodedPosition = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(positionTitle) ? "Position" : positionTitle);
        var encodedCompany = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(companyName) ? "Company" : companyName);
        var encodedDept = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(departmentName) ? "Department" : departmentName);
        var encodedBranch = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(branchName) ? "Head Office" : branchName);
        var encodedManager = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(managerName) ? "Department Head" : managerName);
        var encodedEmpType = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(employmentTypeName) ? "Permanent" : employmentTypeName);

        var startDateText = proposedStartDate?.ToString("dd MMM yyyy") ?? "To be confirmed";
        var expiryDateText = expiryDate?.ToString("dd MMM yyyy") ?? "To be confirmed";
        var contractEndText = contractEndDate?.ToString("dd MMM yyyy");
        var normalizedFrequency = string.IsNullOrWhiteSpace(salaryFrequency) ? "monthly" : salaryFrequency.ToLowerInvariant();
        var salaryText = $"RM {basicSalary:N2} ({normalizedFrequency})";
        var probationText = probationMonths == 0 ? "No probation period" : $"{probationMonths} month(s)";
        var templateTitle = WebUtility.HtmlEncode(RecruitmentRules.OfferTemplateTitle(templateCode));
        var specialTermsHtml = string.IsNullOrWhiteSpace(specialTerms)
            ? "<p><em>Standard company terms and benefits apply as stated in the Employee Handbook.</em></p>"
            : $"<p>{WebUtility.HtmlEncode(specialTerms).Replace("\n", "<br/>")}</p>";

        var contractRowHtml = !string.IsNullOrWhiteSpace(contractEndText)
            ? $"<tr><th style=\"text-align:left;padding:8px 12px;border-bottom:1px solid #e2e8f0;color:#475569;\">Contract End Date</th><td style=\"padding:8px 12px;border-bottom:1px solid #e2e8f0;\">{WebUtility.HtmlEncode(contractEndText)}</td></tr>"
            : "";

        return $"""
            <div class="offer-letter-document" style="font-family:Inter,system-ui,sans-serif;color:#0f172a;line-height:1.6;max-width:760px;">
                <header style="border-bottom:2px solid #1e293b;padding-bottom:14px;margin-bottom:20px;display:flex;justify-content:space-between;align-items:flex-start;">
                    <div>
                        <p style="margin:0;font-size:0.78rem;text-transform:uppercase;letter-spacing:0.08em;color:#64748b;font-weight:700;">{encodedCompany}</p>
                        <h2 style="margin:4px 0 0;font-size:1.35rem;color:#0f172a;">{templateTitle}</h2>
                    </div>
                    <div style="text-align:right;font-size:0.85rem;color:#475569;">
                        <strong>Ref: {WebUtility.HtmlEncode(offerNo)}</strong><br/>
                        <span>Date: {offerDate:dd MMM yyyy}</span>
                    </div>
                </header>
                <p>Dear <strong>{encodedCandidate}</strong>,</p>
                <p>We are pleased to offer you employment with <strong>{encodedCompany}</strong> for the position of <strong>{encodedPosition}</strong> in the <strong>{encodedDept}</strong> department. Below is a summary of your principal employment terms:</p>
                <table style="width:100%;border-collapse:collapse;margin:16px 0;font-size:0.92rem;background:#f8fafc;border:1px solid #e2e8f0;border-radius:8px;">
                    <tbody>
                        <tr><th style="text-align:left;padding:8px 12px;border-bottom:1px solid #e2e8f0;color:#475569;width:38%;">Candidate</th><td style="padding:8px 12px;border-bottom:1px solid #e2e8f0;"><strong>{encodedCandidate}</strong></td></tr>
                        <tr><th style="text-align:left;padding:8px 12px;border-bottom:1px solid #e2e8f0;color:#475569;">Position &amp; Department</th><td style="padding:8px 12px;border-bottom:1px solid #e2e8f0;">{encodedPosition} · {encodedDept}</td></tr>
                        <tr><th style="text-align:left;padding:8px 12px;border-bottom:1px solid #e2e8f0;color:#475569;">Employing Company &amp; Location</th><td style="padding:8px 12px;border-bottom:1px solid #e2e8f0;">{encodedCompany} ({encodedBranch})</td></tr>
                        <tr><th style="text-align:left;padding:8px 12px;border-bottom:1px solid #e2e8f0;color:#475569;">Reporting / Hiring Manager</th><td style="padding:8px 12px;border-bottom:1px solid #e2e8f0;">{encodedManager}</td></tr>
                        <tr><th style="text-align:left;padding:8px 12px;border-bottom:1px solid #e2e8f0;color:#475569;">Employment Type</th><td style="padding:8px 12px;border-bottom:1px solid #e2e8f0;">{encodedEmpType}</td></tr>
                        <tr><th style="text-align:left;padding:8px 12px;border-bottom:1px solid #e2e8f0;color:#475569;">Basic Salary</th><td style="padding:8px 12px;border-bottom:1px solid #e2e8f0;"><strong>{WebUtility.HtmlEncode(salaryText)}</strong></td></tr>
                        <tr><th style="text-align:left;padding:8px 12px;border-bottom:1px solid #e2e8f0;color:#475569;">Proposed Start Date</th><td style="padding:8px 12px;border-bottom:1px solid #e2e8f0;">{WebUtility.HtmlEncode(startDateText)}</td></tr>
                        <tr><th style="text-align:left;padding:8px 12px;border-bottom:1px solid #e2e8f0;color:#475569;">Probation Period</th><td style="padding:8px 12px;border-bottom:1px solid #e2e8f0;">{WebUtility.HtmlEncode(probationText)}</td></tr>
                        {contractRowHtml}
                        <tr><th style="text-align:left;padding:8px 12px;color:#475569;">Offer Expiry Date</th><td style="padding:8px 12px;"><strong>{WebUtility.HtmlEncode(expiryDateText)}</strong></td></tr>
                    </tbody>
                </table>
                <h4 style="margin:16px 0 6px;font-size:0.95rem;color:#1e293b;">Special Terms / Remarks</h4>
                {specialTermsHtml}
                <p style="margin-top:16px;font-size:0.88rem;color:#475569;">Please confirm your acceptance or decline of this offer on or before <strong>{WebUtility.HtmlEncode(expiryDateText)}</strong>.</p>
            </div>
            """;
    }

    public async Task<(string Subject, string Html, string SnapshotJson)> RenderOfferLetterAsync(JobApplication app, JobOffer offer, CancellationToken ct)
    {
        var summary = await GetOfferContextSummaryAsync(app.Id, offer.PositionId, ct);

        var empTypeId = offer.EmploymentTypeId ?? summary?.EmploymentTypeId;
        var empTypeName = empTypeId.HasValue
            ? await db.ReferenceValues.AsNoTracking().Where(r => r.Id == empTypeId.Value).Select(r => r.ValueName).FirstOrDefaultAsync(ct) ?? "Permanent"
            : (summary?.EmploymentTypeName ?? "Permanent");

        var html = BuildOfferLetterHtml(
            summary?.CandidateName ?? "Candidate",
            summary?.PositionTitle ?? "Position",
            summary?.CompanyName ?? "Company",
            summary?.DepartmentName ?? "Department",
            summary?.BranchName ?? "Head Office",
            summary?.HiringManagerName ?? "Department Head",
            empTypeName,
            offer.OfferNo,
            offer.OfferDate,
            offer.BasicSalary,
            offer.SalaryFrequency,
            offer.ProposedStartDate,
            offer.ProbationMonths,
            offer.ContractEndDate,
            offer.ExpiryDate,
            offer.OfferTemplateCode,
            offer.SpecialTerms);

        var snapshotJson = JsonSerializer.Serialize(new
        {
            offer.OfferNo,
            offer.OfferDate,
            CandidateName = summary?.CandidateName,
            CandidateEmail = summary?.CandidateEmail,
            CompanyName = summary?.CompanyName,
            PositionId = offer.PositionId,
            PositionTitle = summary?.PositionTitle,
            DepartmentName = summary?.DepartmentName,
            BranchName = summary?.BranchName,
            HiringManagerName = summary?.HiringManagerName,
            EmploymentTypeId = empTypeId,
            EmploymentTypeName = empTypeName,
            offer.BasicSalary,
            offer.SalaryFrequency,
            offer.ProposedStartDate,
            offer.ProbationMonths,
            offer.ContractEndDate,
            offer.ExpiryDate,
            offer.OfferTemplateCode,
            offer.SpecialTerms
        });

        var subject = $"Employment Offer · {summary?.PositionTitle ?? "Position"} at {summary?.CompanyName ?? "Company"} ({offer.OfferNo})";
        return (subject, html, snapshotJson);
    }

    public async Task<OfferApprovalStateView> GetOfferApprovalStateAsync(long offerId, CancellationToken ct)
    {
        var offer = await db.Set<JobOffer>().AsNoTracking()
            .SingleAsync(o => o.Id == offerId && o.DeletedAt == null, ct);
        var status = await CodeAsync(offer.StatusId, ct);

        var requests = await db.Set<ApprovalRequest>().AsNoTracking()
            .Where(r => r.CompanyId == Company && r.ProcessCode == JobOfferProcessCode && r.EntityId == offer.Id && r.DeletedAt == null)
            .OrderByDescending(r => r.Id)
            .ToListAsync(ct);

        var activeReq = requests.FirstOrDefault(r => r.Status == "PENDING") ?? requests.FirstOrDefault();
        var stepViews = new List<OfferApprovalStepView>();
        var canActorDecide = false;
        OfferApprovalStepView? currentActorTask = null;
        var hasMissingApprover = false;
        string? missingMessage = null;

        if (activeReq != null)
        {
            var tasks = await db.Set<ApprovalTask>().AsNoTracking()
                .Where(t => t.ApprovalRequestId == activeReq.Id && t.DeletedAt == null)
                .OrderBy(t => t.StepOrder)
                .ToListAsync(ct);

            var userIds = tasks
                .SelectMany(t => new[] { t.AssignedUserId, t.DecidedByUserId })
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .Distinct()
                .ToArray();
            var userEmails = await db.Users.AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Email, ct);

            var excluded = new HashSet<long>();
            if (offer.CreatedBy.HasValue) excluded.Add(offer.CreatedBy.Value);
            if (offer.SubmittedBy.HasValue) excluded.Add(offer.SubmittedBy.Value);
            foreach (var approved in tasks.Where(t => t.Status == "APPROVED" && t.DecidedByUserId.HasValue))
                excluded.Add(approved.DecidedByUserId!.Value);

            var currentActor = Actor;
            foreach (var t in tasks)
            {
                IReadOnlyList<RecruitmentModel.Choice> eligible = [];
                var missing = false;
                if (t.Status is "PENDING" or "QUEUED")
                {
                    eligible = await ResolveEligibleApproversAsync(Company, t.ApproverSelectionMethod, t.AssignedUserId, t.AssignedRoleCode, excluded, ct);
                    missing = t.IsRequired && eligible.Count == 0;
                    if (missing && t.Status == "PENDING")
                    {
                        hasMissingApprover = true;
                        missingMessage = $"Step {t.StepOrder} ({t.StepName}) has no eligible approver with active company access who satisfies separation-of-duties rules. An administrator can reassign this step or update the company workflow.";
                    }
                }

                var view = new OfferApprovalStepView(
                    t.Id,
                    t.StepOrder,
                    t.StepName,
                    t.ApproverSelectionMethod,
                    t.AssignedUserId,
                    t.AssignedUserId.HasValue ? userEmails.GetValueOrDefault(t.AssignedUserId.Value) : null,
                    t.AssignedRoleCode,
                    t.IsRequired,
                    t.Status,
                    t.DecidedByUserId,
                    t.DecidedByUserId.HasValue ? userEmails.GetValueOrDefault(t.DecidedByUserId.Value) : null,
                    t.DecidedAt,
                    t.DecisionComment,
                    t.ReassignReason,
                    eligible,
                    missing);
                stepViews.Add(view);

                if (status == "PENDING_APPROVAL" && activeReq.Status == "PENDING" && t.Status == "PENDING" && t.StepOrder == activeReq.CurrentStepOrder
                    && currentActor.HasValue && eligible.Any(e => e.Id == currentActor.Value))
                {
                    canActorDecide = true;
                    currentActorTask = view;
                }
            }
        }

        var docVersions = await db.Set<JobOfferDocumentVersion>().AsNoTracking()
            .Where(d => d.OfferId == offer.Id && d.DeletedAt == null)
            .OrderByDescending(d => d.VersionNo)
            .ToListAsync(ct);
        var latestDoc = docVersions.FirstOrDefault();

        var latestMail = await db.Set<RecruitmentEmail>().AsNoTracking()
            .Where(m => m.ApplicationId == offer.ApplicationId && m.TemplateCode == "OFFER" && m.DeletedAt == null)
            .OrderByDescending(m => m.Id)
            .Select(m => new { m.Status, m.LastError, m.SentAt })
            .FirstOrDefaultAsync(ct);

        return new OfferApprovalStateView(
            offer.Id,
            status,
            activeReq,
            stepViews,
            requests,
            canActorDecide,
            currentActorTask,
            hasMissingApprover,
            missingMessage,
            latestDoc,
            docVersions,
            latestMail?.Status ?? "NOT SENT",
            latestMail?.LastError,
            latestMail?.SentAt ?? offer.SentAt,
            offer.OfferPdfFileKey,
            offer.OfferPdfFileName,
            offer.OfferPdfUploadedAt,
            offer.SignedOfferPdfFileKey,
            offer.SignedOfferPdfFileName,
            offer.SignedOfferPdfUploadedAt,
            offer.SignedOfferPdfUploadedByKind);
    }

    public Task<bool> ReplaceSignedOfferPdfAsync(
        long offerId,
        string? rowVersion,
        StoredRecruitmentFile signedPdf,
        string reason,
        CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        if (security != null)
        {
            await security.RequireAsync("edit", ct, RecruitmentModuleSlugs.Offers);
            await security.RequireAsync("sensitive", ct, RecruitmentModuleSlugs.Offers);
        }
        InterviewReason(reason);

        var offer = await db.Set<JobOffer>().SingleOrDefaultAsync(o => o.Id == offerId && o.DeletedAt == null && o.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Job offer is unavailable."));
        var app = await ApplicationAsync(offer.ApplicationId, ct);
        if (app.ConvertedEmployeeId.HasValue)
            throw new EmployeeRuleException(Loc.T("Cannot replace the signed offer PDF after the candidate has been converted to an employee."));
        if (!string.IsNullOrWhiteSpace(rowVersion))
            Version(offer, rowVersion);
        if (await CodeAsync(offer.StatusId, ct) != "ACCEPTED")
            throw new EmployeeRuleException(Loc.T("A signed offer PDF can only be replaced on an accepted job offer."));

        offer.SignedOfferPdfFileKey = signedPdf.Key;
        offer.SignedOfferPdfFileName = signedPdf.Name;
        offer.SignedOfferPdfChecksum = signedPdf.Checksum;
        offer.SignedOfferPdfUploadedAt = Now;
        offer.SignedOfferPdfUploadedBy = Actor;
        offer.SignedOfferPdfUploadedByKind = "HR";
        Stamp(offer, false);
        Stamp(app, false);

        var latestDoc = await db.Set<JobOfferDocumentVersion>()
            .Where(d => d.OfferId == offer.Id && d.DeletedAt == null)
            .OrderByDescending(d => d.VersionNo)
            .FirstOrDefaultAsync(ct);
        if (latestDoc != null)
        {
            latestDoc.SignedOfferPdfFileKey = signedPdf.Key;
            latestDoc.SignedOfferPdfFileName = signedPdf.Name;
            latestDoc.SignedOfferPdfChecksum = signedPdf.Checksum;
            latestDoc.SignedOfferPdfUploadedAt = Now;
            Stamp(latestDoc, false);
        }

        await SupersedeSignedOfferApplicantDocumentsAsync(app.Id, offer.Id, ct);

        db.Add(new ApplicantDocument
        {
            ApplicationId = app.Id,
            FileObjectKey = signedPdf.Key,
            Checksum = signedPdf.Checksum,
            Metadata = JsonSerializer.Serialize(new
            {
                kind = "SIGNED_OFFER_LETTER",
                offerId = offer.Id,
                offerNo = offer.OfferNo,
                fileName = signedPdf.Name,
                contentType = signedPdf.ContentType,
                scan = signedPdf.Scan,
                replacedByHr = true,
                reason = reason.Trim()
            }),
            UploadedAt = Now,
            CreatedAt = Now,
            CreatedBy = Actor
        });

        AddHistory(app.Id, offer.Id, "ACCEPTED", "ACCEPTED", $"HR replaced signed offer letter PDF: {reason.Trim()}");
        audit.Record("Job offer", AuditAction.Update, offer.Id, $"HR replaced signed offer letter PDF ({offer.OfferNo})",
            new { companyId = Company, offerId = offer.Id, fileName = signedPdf.Name, checksum = signedPdf.Checksum, reason = reason.Trim() });
        await db.SaveChangesAsync(ct);
        return true;
    }, ct);

    public Task<bool> RequestSignedOfferReuploadAsync(
        long offerId,
        string? rowVersion,
        string? hrNote,
        CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        if (security != null)
        {
            await security.RequireAsync("edit", ct, RecruitmentModuleSlugs.Offers);
            await security.RequireAsync("sensitive", ct, RecruitmentModuleSlugs.Offers);
        }

        var offer = await db.Set<JobOffer>().SingleOrDefaultAsync(o => o.Id == offerId && o.DeletedAt == null && o.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Job offer is unavailable."));
        var app = await ApplicationAsync(offer.ApplicationId, ct);
        if (app.ConvertedEmployeeId.HasValue)
            throw new EmployeeRuleException(Loc.T("Cannot request a signed-offer re-upload after the candidate has been converted to an employee."));
        if (!string.IsNullOrWhiteSpace(rowVersion))
            Version(offer, rowVersion);
        if (await CodeAsync(offer.StatusId, ct) != "ACCEPTED")
            throw new EmployeeRuleException(Loc.T("Signed-offer re-upload requests are only available for accepted offers."));
        if (messaging == null)
            throw new EmployeeRuleException(Loc.T("Email messaging infrastructure is not configured."));

        await messaging.OfferSignedReuploadRequestedAsync(Company, app, offer, hrNote, ct);
        Stamp(offer, false);
        var trimmedNote = string.IsNullOrWhiteSpace(hrNote) ? null : hrNote.Trim();
        AddHistory(app.Id, offer.Id, "ACCEPTED", "ACCEPTED", trimmedNote == null
            ? "HR requested candidate to re-upload signed offer letter PDF"
            : $"HR requested candidate to re-upload signed offer letter PDF: {trimmedNote}");
        audit.Record("Job offer", AuditAction.Update, offer.Id, $"HR requested candidate to re-upload signed offer PDF ({offer.OfferNo})",
            new { companyId = Company, offerId = offer.Id, hasNote = trimmedNote != null });
        await db.SaveChangesAsync(ct);
        return true;
    }, ct);

    public async Task<(byte[] Bytes, string FileName, string ContentType)> ReadOfferPdfForHrAsync(
        long offerId,
        string kind,
        long? versionId,
        IRecruitmentFileStorage storage,
        CancellationToken ct)
    {
        if (security != null)
        {
            await security.RequireAsync("view", ct, RecruitmentModuleSlugs.Offers);
            await security.RequireAsync("sensitive", ct, RecruitmentModuleSlugs.Offers);
        }

        var offer = await db.Set<JobOffer>().AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == offerId && o.DeletedAt == null
                && db.Set<JobApplication>().Any(a => a.Id == o.ApplicationId && a.AppliedCompanyId == Company && a.DeletedAt == null), ct)
            ?? throw new EmployeeRuleException(Loc.T("Job offer is unavailable."));

        string? key;
        string? name;
        string? checksum;
        var normalizedKind = (kind ?? "offer").Trim().ToLowerInvariant();
        if (versionId.HasValue)
        {
            var dv = await db.Set<JobOfferDocumentVersion>().AsNoTracking()
                .SingleOrDefaultAsync(d => d.Id == versionId.Value && d.OfferId == offer.Id && d.DeletedAt == null, ct)
                ?? throw new EmployeeRuleException(Loc.T("Offer document version is unavailable."));
            if (normalizedKind == "signed")
            {
                key = dv.SignedOfferPdfFileKey;
                name = dv.SignedOfferPdfFileName;
                checksum = dv.SignedOfferPdfChecksum;
            }
            else
            {
                key = dv.OfferPdfFileKey;
                name = dv.OfferPdfFileName;
                checksum = dv.OfferPdfChecksum;
            }
        }
        else if (normalizedKind == "signed")
        {
            key = offer.SignedOfferPdfFileKey;
            name = offer.SignedOfferPdfFileName;
            checksum = offer.SignedOfferPdfChecksum;
        }
        else
        {
            key = offer.OfferPdfFileKey;
            name = offer.OfferPdfFileName;
            checksum = offer.OfferPdfChecksum;
        }

        if (string.IsNullOrWhiteSpace(key))
            throw new FileNotFoundException("Offer PDF is not attached.");

        var bytes = await storage.ReadVerifiedBytesAsync(key, checksum, ct);
        var safeName = Path.GetFileName((name ?? $"{offer.OfferNo}-{normalizedKind}.pdf").Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(safeName)) safeName = $"{offer.OfferNo}-{normalizedKind}.pdf";

        await lifecycle.TransactionAsync(async () =>
        {
            audit.Record("Job offer", AuditAction.Update, offer.Id, $"Viewed/downloaded {normalizedKind} offer PDF ({offer.OfferNo})",
                new { companyId = Company, offerId = offer.Id, kind = normalizedKind, versionId });
            await Task.CompletedTask;
            return true;
        }, ct);

        return (bytes, safeName, "application/pdf");
    }

    private async Task SupersedeSignedOfferApplicantDocumentsAsync(long applicationId, long offerId, CancellationToken ct)
    {
        var docs = await db.Set<ApplicantDocument>()
            .Where(d => d.ApplicationId == applicationId && d.DeletedAt == null)
            .ToListAsync(ct);

        foreach (var doc in docs)
        {
            if (string.IsNullOrWhiteSpace(doc.Metadata)) continue;
            try
            {
                using var json = JsonDocument.Parse(doc.Metadata);
                if (json.RootElement.ValueKind != JsonValueKind.Object) continue;
                if (!json.RootElement.TryGetProperty("kind", out var kindEl)) continue;
                if (!string.Equals(kindEl.GetString(), "SIGNED_OFFER_LETTER", StringComparison.OrdinalIgnoreCase)) continue;
                if (json.RootElement.TryGetProperty("offerId", out var offerIdEl) && offerIdEl.TryGetInt64(out var docOfferId) && docOfferId != offerId) continue;

                doc.DeletedAt = Now;
                Stamp(doc, false);
            }
            catch (JsonException)
            {
                // Non-JSON legacy metadata is left untouched.
            }
        }
    }

    internal static string ComputeOfferTermsHashFromEntity(JobOffer o) =>
        RecruitmentRules.ComputeOfferTermsHash(
            o.PositionId,
            o.EmploymentTypeId,
            o.BasicSalary,
            o.SalaryFrequency,
            o.ProposedStartDate,
            o.ProbationMonths,
            o.ContractEndDate,
            o.OfferTemplateCode,
            o.SpecialTerms,
            o.OfferPdfChecksum);
}
