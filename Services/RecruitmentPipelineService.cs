using HrmsLogin.Services.Localization;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record PipelineStageItem(
    string StageCode,
    string StageName,
    string RouteSlug,
    int Count,
    bool IsCurrent = false);

public sealed record NeedsActionItem(
    string Id,
    string Title,
    string Category,
    string Stage,
    string NextStep,
    string ActionUrl,
    string Severity = "warning");

public sealed class RecruitmentPipelineService(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    RecruitmentSecurity security)
{
    public async Task<List<PipelineStageItem>> GetPipelineStagesAsync(
        ClaimsPrincipal user,
        long companyId,
        string? currentStageCode,
        CancellationToken ct = default)
    {
        var items = new List<PipelineStageItem>();

        // 1. Requisitions
        var reqAccess = await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.Requisitions, ct);
        if (RecruitmentStageAccess.HasCompanyScope(reqAccess))
        {
            var count = await db.Set<JobRequisition>()
                .AsNoTracking()
                .CountAsync(r => r.CompanyId == companyId && r.DeletedAt == null && r.ArchivedAt == null, ct);

            items.Add(new PipelineStageItem(
                "requisitions",
                Loc.T("Requisitions"),
                RecruitmentModuleSlugs.Requisitions,
                count,
                string.Equals(currentStageCode, "requisitions", StringComparison.OrdinalIgnoreCase)));
        }

        // 2. Vacancies
        var vacAccess = await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.Vacancies, ct);
        if (RecruitmentStageAccess.HasCompanyScope(vacAccess))
        {
            var count = await db.Set<JobVacancy>()
                .AsNoTracking()
                .CountAsync(v => v.CompanyId == companyId && v.DeletedAt == null && v.ArchivedAt == null, ct);

            items.Add(new PipelineStageItem(
                "vacancies",
                Loc.T("Vacancies"),
                RecruitmentModuleSlugs.Vacancies,
                count,
                string.Equals(currentStageCode, "vacancies", StringComparison.OrdinalIgnoreCase)));
        }

        // 3. Candidates
        var candAccess = await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.Candidates, ct);
        if (RecruitmentStageAccess.HasCompanyScope(candAccess))
        {
            var count = await db.Set<JobApplication>()
                .AsNoTracking()
                .CountAsync(a => a.AppliedCompanyId == companyId && a.DeletedAt == null && a.ArchivedAt == null, ct);

            items.Add(new PipelineStageItem(
                "candidates",
                Loc.T("Candidates"),
                RecruitmentModuleSlugs.Candidates,
                count,
                string.Equals(currentStageCode, "candidates", StringComparison.OrdinalIgnoreCase)));
        }

        // 4. Interviews
        var intAccess = await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.Interviews, ct);
        if (RecruitmentStageAccess.HasCompanyScope(intAccess))
        {
            var count = await (
                from i in db.Set<ApplicationInterview>().AsNoTracking()
                join a in db.Set<JobApplication>().AsNoTracking() on i.ApplicationId equals a.Id
                where a.AppliedCompanyId == companyId && a.DeletedAt == null && i.DeletedAt == null && i.ArchivedAt == null
                select i.Id
            ).CountAsync(ct);

            items.Add(new PipelineStageItem(
                "interviews",
                Loc.T("Interviews"),
                RecruitmentModuleSlugs.Interviews,
                count,
                string.Equals(currentStageCode, "interviews", StringComparison.OrdinalIgnoreCase)));
        }

        // 5. Offers
        var offAccess = await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.Offers, ct);
        if (RecruitmentStageAccess.HasCompanyScope(offAccess))
        {
            var offerStatusId = await db.ReferenceValues
                .Where(r => r.ReferenceType.TypeCode == "APPLICATION_STATUS" && r.ValueCode == "OFFER" && r.DeletedAt == null)
                .Select(r => (long?)r.Id)
                .FirstOrDefaultAsync(ct);

            var count = await db.Set<JobApplication>().AsNoTracking()
                .Where(a => a.AppliedCompanyId == companyId && a.DeletedAt == null && a.ArchivedAt == null
                    && ((offerStatusId.HasValue && a.StatusId == offerStatusId.Value)
                        || db.Set<JobOffer>().Any(o => o.ApplicationId == a.Id && o.DeletedAt == null && o.ArchivedAt == null)))
                .CountAsync(ct);

            items.Add(new PipelineStageItem(
                "offers",
                Loc.T("Offers"),
                RecruitmentModuleSlugs.Offers,
                count,
                string.Equals(currentStageCode, "offers", StringComparison.OrdinalIgnoreCase)));
        }

        return items;
    }

    public async Task<List<NeedsActionItem>> GetNeedsActionItemsAsync(
        ClaimsPrincipal user,
        long companyId,
        string roleDashboard,
        CancellationToken ct = default)
    {
        var items = new List<NeedsActionItem>();
        var actorId = security.Actor;

        // Pending HR Reviews on Requisitions
        var reqAccess = await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.Requisitions, ct);
        if (RecruitmentStageAccess.HasCompanyScope(reqAccess))
        {
            var isSystem = reqAccess?.IsSystemAccount == true;
            var pendingReviews = await (
                from r in db.Set<JobRequisition>().AsNoTracking()
                join route in db.Set<RequisitionHrRoute>().AsNoTracking() on r.Id equals route.RequisitionId
                join p in db.Positions.AsNoTracking() on r.PositionId equals p.Id
                where r.CompanyId == companyId && r.DeletedAt == null && r.ArchivedAt == null
                   && (route.ReviewerUserId == actorId || isSystem)
                   && route.Stage == "PENDING_HR"
                select new
                {
                    r.Id,
                    r.RequisitionNo,
                    PositionTitle = p.PositionTitle
                }
            ).Take(10).ToListAsync(ct);

            foreach (var rev in pendingReviews)
            {
                items.Add(new NeedsActionItem(
                    rev.RequisitionNo,
                    $"{rev.PositionTitle} ({rev.RequisitionNo})",
                    Loc.T("Requisition"),
                    Loc.T("HR Review"),
                    Loc.T("Review requisition and approve/assign recruiter"),
                    $"/Dashboard/{Uri.EscapeDataString(roleDashboard)}/recruitment-workflow/requisitions?id={rev.Id}",
                    "warning"));
            }

            // Pending Management Approvals on Requisitions
            var pendingApprovals = await (
                from r in db.Set<JobRequisition>().AsNoTracking()
                join route in db.Set<RequisitionHrRoute>().AsNoTracking() on r.Id equals route.RequisitionId
                join p in db.Positions.AsNoTracking() on r.PositionId equals p.Id
                where r.CompanyId == companyId && r.DeletedAt == null && r.ArchivedAt == null
                   && (route.ManagementUserId == actorId || isSystem)
                   && (route.Stage == "PENDING_MANAGEMENT" || route.Stage == "PENDING_MGMT")
                select new
                {
                    r.Id,
                    r.RequisitionNo,
                    PositionTitle = p.PositionTitle
                }
            ).Take(10).ToListAsync(ct);

            foreach (var app in pendingApprovals)
            {
                items.Add(new NeedsActionItem(
                    app.RequisitionNo,
                    $"{app.PositionTitle} ({app.RequisitionNo})",
                    Loc.T("Requisition"),
                    Loc.T("Management Approval"),
                    Loc.T("Review and approve requisition headcount request"),
                    $"/Dashboard/{Uri.EscapeDataString(roleDashboard)}/recruitment-workflow/requisitions?id={app.Id}",
                    "warning"));
            }
        }

        // Pending Offer Approvals
        var offAccess = await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.Offers, ct);
        if (RecruitmentStageAccess.HasCompanyScope(offAccess))
        {
            var pendingOffers = await (
                from o in db.Set<JobOffer>().AsNoTracking()
                join a in db.Set<JobApplication>().AsNoTracking() on o.ApplicationId equals a.Id
                join p in db.Set<ApplicantPersonalDetail>().AsNoTracking() on a.Id equals p.ApplicationId into per
                from p in per.DefaultIfEmpty()
                join st in db.ReferenceValues.AsNoTracking() on o.StatusId equals st.Id into sts
                from st in sts.DefaultIfEmpty()
                where a.AppliedCompanyId == companyId && a.DeletedAt == null && o.DeletedAt == null && o.ArchivedAt == null
                   && st != null && st.ValueCode == "PENDING_APPROVAL"
                select new
                {
                    o.Id,
                    CandidateName = p != null ? p.FullName : a.ApplicationNo,
                    StatusCode = st != null ? st.ValueCode : ""
                }
            ).Take(10).ToListAsync(ct);

            foreach (var off in pendingOffers)
            {
                items.Add(new NeedsActionItem(
                    $"OFF-{off.Id}",
                    Loc.T("Offer for {0}", off.CandidateName),
                    Loc.T("Offer"),
                    Loc.T("Approval Pending"),
                    Loc.T("Approve or reject job offer package"),
                    $"/Dashboard/{Uri.EscapeDataString(roleDashboard)}/recruitment/job-offers?mode=view&id={off.Id}",
                    "warning"));
            }
        }

        // Pending Fill-up forms
        var candAccess = await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.Candidates, ct);
        if (RecruitmentStageAccess.HasCompanyScope(candAccess))
        {
            var pendingForms = await (
                from f in db.Set<ApplicantFillUpForm>().AsNoTracking()
                join a in db.Set<JobApplication>().AsNoTracking() on f.ApplicationId equals a.Id
                join p in db.Set<ApplicantPersonalDetail>().AsNoTracking() on a.Id equals p.ApplicationId into per
                from p in per.DefaultIfEmpty()
                where a.AppliedCompanyId == companyId && a.DeletedAt == null && f.DeletedAt == null
                   && (f.Status == "FILLUP_INVITED" || f.Status == "FILLUP_IN_PROGRESS")
                select new
                {
                    f.Id,
                    CandidateName = p != null ? p.FullName : a.ApplicationNo,
                    f.InvitedAt
                }
            ).Take(10).ToListAsync(ct);

            foreach (var form in pendingForms)
            {
                items.Add(new NeedsActionItem(
                    $"FORM-{form.Id}",
                    Loc.T("Pre-interview questionnaire: {0}", form.CandidateName),
                    Loc.T("Candidate"),
                    Loc.T("Fill-Up Pending"),
                    Loc.T("Form invited, awaiting candidate completion"),
                    $"/Dashboard/RecruitmentCandidates?roleDashboard={roleDashboard}&filter=fill-up-pending",
                    "info"));
            }
        }

        // Pending Scorecards on Interviews
        var intAccess = await navigation.GetModuleAccessAsync(user, RecruitmentModuleSlugs.Interviews, ct);
        if (RecruitmentStageAccess.HasCompanyScope(intAccess))
        {
            var employeeId = await security.EmployeeIdAsync(ct);
            var pendingScorecards = await (
                from i in db.Set<ApplicationInterview>().AsNoTracking()
                join a in db.Set<JobApplication>().AsNoTracking() on i.ApplicationId equals a.Id
                join p in db.Set<ApplicantPersonalDetail>().AsNoTracking() on a.Id equals p.ApplicationId into per
                from p in per.DefaultIfEmpty()
                join inv in db.Set<ApplicationInterviewer>().AsNoTracking() on i.Id equals inv.InterviewId
                where a.AppliedCompanyId == companyId && a.DeletedAt == null && i.DeletedAt == null && inv.DeletedAt == null
                   && (inv.InterviewerEmployeeId == employeeId || inv.InterviewerUserId == actorId || intAccess.IsSystemAccount)
                   && i.ScheduledStart <= DateTimeOffset.UtcNow
                   && !db.Set<InterviewFeedback>().Any(fb => fb.InterviewId == i.Id && fb.InterviewerEmployeeId == inv.InterviewerEmployeeId && fb.DeletedAt == null && fb.SubmittedAt != null)
                select new
                {
                    i.Id,
                    CandidateName = p != null ? p.FullName : a.ApplicationNo,
                    i.RoundNo
                }
            ).Take(10).ToListAsync(ct);

            foreach (var sc in pendingScorecards)
            {
                items.Add(new NeedsActionItem(
                    $"INT-{sc.Id}",
                    Loc.T("Interview Round {0}: {1}", sc.RoundNo, sc.CandidateName),
                    Loc.T("Interview"),
                    Loc.T("Scorecard Due"),
                    Loc.T("Submit interview scorecard evaluation"),
                    $"/Dashboard/{Uri.EscapeDataString(roleDashboard)}/interviews?Tab=scorecard&Id={sc.Id}",
                    "danger"));
            }
        }

        return items;
    }
}
