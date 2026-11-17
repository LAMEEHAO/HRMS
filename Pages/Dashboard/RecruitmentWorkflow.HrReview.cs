using HrmsLogin.Services.Localization;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

public sealed partial class RecruitmentWorkflowModel
{
    public bool UseHrReview { get; private set; }
    public bool CanConfigureHrReview { get; private set; }
    public bool CanReviewHr { get; private set; }
    public bool CanApproveManagement { get; private set; }
    public bool CanReassignHr { get; private set; }
    public string HrReviewerName { get; private set; } = Loc.T("Not assigned");
    public string HrCompanyName { get; private set; } = "";
    public string? HrRouteIssue { get; private set; }
    public string Step1GroupName { get; private set; } = "";
    public string Step2GroupName { get; private set; } = "";
    public string SecondApproverName { get; private set; } = "";
    public RequisitionHrRoute? HrRoute { get; private set; }
    public List<RequisitionHrEvent> HrEvents { get; private set; } = [];
    public bool ShowRequisitionSalaryFields => CanViewSalary && (!UseHrReview
        || HrRoute != null && HrRoute.Stage is not ("DRAFT" or "RETURNED" or "CANCELLED"));
    public string[] WorkflowSteps => UseHrReview ? ["Draft", "Submitted", "Step 1 review", "Step 2 approval", "Approved"]
        : ["Draft", "Submitted", "First approval", "Final Super Admin approval", "Approved"];

    public async Task<IActionResult> OnGetHrAssignmentAsync(long positionId, CancellationToken ct)
    {
        try
        {
            await AuthorizeAsync(ct);
            if (Section is not ("requisitions" or "hiring-requests")) return BadRequest();
            var departments = await security.DepartmentsAsync(ct, Module);
            if (positionId > 0 && !await db.Positions.AnyAsync(p => p.Id == positionId && p.CompanyId == security.Company && departments.Contains(p.DepartmentId) && p.IsActive && p.DeletedAt == null, ct)) return Forbid();
            var final = await security.DefaultSuperAdminApproverAsync(ct, security.Actor);
            var assignment = await service.ResolveHrReviewerAsync(positionId, security.Actor, final?.Id, ct);
            return new JsonResult(new {
                reviewerName = assignment.ReviewerName,
                companyName = assignment.CompanyName,
                issue = assignment.Issue,
                step1GroupName = assignment.Step1RoleName,
                step2GroupName = assignment.Step2RoleName,
                managementName = assignment.ManagementName
            });
        }
        catch (EmployeeRuleException) { return Forbid(); }
    }

    private async Task LoadHrReviewAsync(CancellationToken ct, JobRequisition? request = null)
    {
        CanConfigureHrReview = await service.CanConfigureHrReviewAsync(ct);
        if (!await service.HrReviewReadyAsync(ct)) { UseHrReview = false; return; }
        HrRoute = request == null ? null : await db.Set<RequisitionHrRoute>().AsNoTracking().SingleOrDefaultAsync(x => x.RequisitionId == request.Id && x.CompanyId == security.Company, ct);
        UseHrReview = request == null || HrRoute != null;
        if (!UseHrReview) return;
        if (request == null || HrRoute!.Stage is "DRAFT" or "RETURNED")
        {
            var final = await security.DefaultSuperAdminApproverAsync(ct, request?.CreatedBy ?? security.Actor);
            var assignment = await service.ResolveHrReviewerAsync(Input.PositionId, request?.CreatedBy ?? security.Actor, final?.Id, ct);
            HrReviewerName = assignment.ReviewerName;
            HrCompanyName = assignment.CompanyName;
            HrRouteIssue = assignment.Issue;
            Step1GroupName = assignment.Step1RoleName ?? Loc.T("Step 1 Review");
            Step2GroupName = assignment.Step2RoleName ?? Loc.T("Step 2 Approval");
            SecondApproverName = assignment.ManagementName ?? Loc.T("Management Approver");
        }
        else
        {
            Step1GroupName = HrRoute.Step1RoleId.HasValue
                ? await db.Roles.Where(r => r.Id == HrRoute.Step1RoleId.Value).Select(r => r.RoleName).FirstOrDefaultAsync(ct) ?? Loc.T("Step 1 Review")
                : Loc.T("Step 1 Review");
            Step2GroupName = HrRoute.Step2RoleId.HasValue
                ? await db.Roles.Where(r => r.Id == HrRoute.Step2RoleId.Value).Select(r => r.RoleName).FirstOrDefaultAsync(ct) ?? Loc.T("Step 2 Approval")
                : Loc.T("Step 2 Approval");
            HrReviewerName = HrRoute.ReviewerUserId.HasValue
                ? await service.ReviewerNameAsync(HrRoute.ReviewerUserId, ct)
                : Loc.T("Any member of {0}", Step1GroupName);
            SecondApproverName = HrRoute.ManagementUserId.HasValue
                ? await service.ReviewerNameAsync(HrRoute.ManagementUserId, ct)
                : Loc.T("Any member of {0}", Step2GroupName);
            HrCompanyName = await db.Companies.Where(c => c.Id == security.Company).Select(c => c.CompanyName).SingleAsync(ct);
            if (HrRoute.ReviewerUserId.HasValue && !await security.CanUserReviewStep1Async(HrRoute.ReviewerUserId.Value, HrRoute.Step1RoleId, ct))
                HrRouteIssue = Loc.T("The assigned Step 1 reviewer is no longer eligible. An authorised administrator must reassign this request.");
        }
        if (request == null) return;
        CanEditRequisition = request.ArchivedAt == null && request.CreatedBy == security.Actor && HrRoute!.Stage is "DRAFT" or "RETURNED";
        CanReviewHr = request.ArchivedAt == null && HrRoute!.Stage == "PENDING_HR"
            && request.CreatedBy != security.Actor && (HrRoute.Step1RoleId.HasValue
                ? await security.CanUserReviewStep1Async(security.Actor, HrRoute.Step1RoleId.Value, ct)
                : (HrRoute.ReviewerUserId == security.Actor && await security.EligibleHrReviewerAsync(security.Actor, ct)));
        CanApproveManagement = request.ArchivedAt == null && HrRoute!.Stage == "PENDING_MANAGEMENT"
            && request.CreatedBy != security.Actor && HrRoute.ReviewedBy != security.Actor
            && (HrRoute.Step2RoleId.HasValue
                ? await security.CanUserApproveStep2Async(security.Actor, HrRoute.Step2RoleId.Value, ct)
                : (HrRoute.ManagementUserId == security.Actor && await security.CanUserApproveStep2Async(security.Actor, null, ct)));
        CanDecideRequisition = false; CanCompleteSalary = CanReviewHr; CanCompleteLegacyVacancy = false;
        CanViewSalary = await service.CanViewRequisitionSalaryAsync(request, ct);
        CanReassignHr = request.ArchivedAt == null && request.CreatedBy != security.Actor
            && CanConfigureHrReview && HrRoute!.Stage is "PENDING_HR" or "PENDING_MANAGEMENT";
        if (CanReassignHr)
        {
            Users.Clear();
            foreach (var id in await db.Users.Where(u=>u.IsActive&&u.DeletedAt==null&&u.Id!=request.CreatedBy&&u.Id!=HrRoute!.ManagementUserId).Select(u=>u.Id).ToListAsync(ct))
                if(await security.CanUserReviewStep1Async(id, HrRoute.Step1RoleId, ct)) Users.Add(new(id,await service.ReviewerNameAsync(id,ct)));
        }
        if (CanViewSalary && HrRoute!.ReviewNotesCiphertext != null) Input.ReviewNotes = service.ReadHrReviewNotes(HrRoute);
        HrEvents = await db.Set<RequisitionHrEvent>().AsNoTracking().Where(x => x.RequisitionId == request.Id && x.CompanyId == security.Company)
            .OrderBy(x => x.Id).ToListAsync(ct);
    }
    private int HrActiveStep => HrRoute?.Stage switch { "DRAFT" or "RETURNED" or "CANCELLED" => 0, "PENDING_MANAGEMENT" => 3, "APPROVED" => 4,
        "REJECTED" => HrRoute.ReviewedAt.HasValue ? 3 : 2, _ => Input.Id.HasValue ? 2 : 0 };
    public string HrProgressText => HrRoute?.Stage switch {
        "PENDING_HR" => Loc.T("Pending Step 1 review ({0}) — {1}", Step1GroupName, HrReviewerName),
        "PENDING_MANAGEMENT" => Loc.T("Step 1 completed · pending management approval ({0}) — {1}", Step2GroupName, SecondApproverName),
        "RETURNED" => Loc.T("Returned for changes — {0}", HrRoute.ReturnReason),
        "REJECTED" => Loc.T("Request rejected · open review history for the reason."),
        "APPROVED" => Loc.T("Approved · authorised HR may open/publish the linked vacancy separately."),
        "CANCELLED" => Loc.T("Request cancelled."), _ => Loc.T("Draft · complete details and submit for review.") };
}
