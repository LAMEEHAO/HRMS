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
    public string HrReviewerName { get; private set; } = "Not assigned";
    public string HrCompanyName { get; private set; } = "";
    public string? HrRouteIssue { get; private set; }
    public RequisitionHrRoute? HrRoute { get; private set; }
    public List<RequisitionHrEvent> HrEvents { get; private set; } = [];
    public bool ShowRequisitionSalaryFields => CanViewSalary && (!UseHrReview
        || HrRoute != null && HrRoute.Stage is not ("DRAFT" or "RETURNED" or "CANCELLED"));
    public string[] WorkflowSteps => UseHrReview ? ["Draft", "Submitted", "HR review", "Management approval", "Approved"]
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
            return new JsonResult(new { assignment.ReviewerName, assignment.CompanyName, assignment.Issue });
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
            HrReviewerName = assignment.ReviewerName; HrCompanyName = assignment.CompanyName; HrRouteIssue = assignment.Issue;
        }
        else
        {
            HrReviewerName = await service.ReviewerNameAsync(HrRoute.ReviewerUserId, ct);
            HrCompanyName = await db.Companies.Where(c => c.Id == security.Company).Select(c => c.CompanyName).SingleAsync(ct);
            if (!HrRoute.ReviewerUserId.HasValue || !await security.EligibleHrReviewerAsync(HrRoute.ReviewerUserId.Value, ct))
                HrRouteIssue = "The assigned HR reviewer is no longer eligible. An authorised administrator must reassign this request.";
        }
        if (request == null) return;
        CanEditRequisition = request.ArchivedAt == null && request.CreatedBy == security.Actor && HrRoute!.Stage is "DRAFT" or "RETURNED";
        CanReviewHr = request.ArchivedAt == null && HrRoute!.Stage == "PENDING_HR" && HrRoute.ReviewerUserId == security.Actor
            && request.CreatedBy != security.Actor && HrRoute.ManagementUserId != security.Actor && await security.EligibleHrReviewerAsync(security.Actor, ct);
        CanApproveManagement = request.ArchivedAt == null && HrRoute!.Stage == "PENDING_MANAGEMENT" && HrRoute.ManagementUserId == security.Actor
            && request.CreatedBy != security.Actor && HrRoute.ReviewerUserId != security.Actor && Access.CanApprove && await security.CanApproveRequestsAsync(security.Actor, ct);
        CanDecideRequisition = false; CanCompleteSalary = CanReviewHr; CanCompleteLegacyVacancy = false;
        CanViewSalary = await service.CanViewRequisitionSalaryAsync(request, ct);
        CanReassignHr = request.ArchivedAt == null && request.CreatedBy != security.Actor
            && CanConfigureHrReview && HrRoute!.Stage is "PENDING_HR" or "PENDING_MANAGEMENT";
        if (CanReassignHr)
        {
            Users.Clear();
            foreach (var id in await db.Users.Where(u=>u.IsActive&&u.DeletedAt==null&&u.Id!=request.CreatedBy&&u.Id!=HrRoute!.ManagementUserId).Select(u=>u.Id).ToListAsync(ct))
                if(await security.EligibleHrReviewerAsync(id,ct)) Users.Add(new(id,await service.ReviewerNameAsync(id,ct)));
        }
        if (CanViewSalary && HrRoute!.ReviewNotesCiphertext != null) Input.ReviewNotes = service.ReadHrReviewNotes(HrRoute);
        HrEvents = await db.Set<RequisitionHrEvent>().AsNoTracking().Where(x => x.RequisitionId == request.Id && x.CompanyId == security.Company)
            .OrderBy(x => x.Id).ToListAsync(ct);
    }
    private int HrActiveStep => HrRoute?.Stage switch { "DRAFT" or "RETURNED" or "CANCELLED" => 0, "PENDING_MANAGEMENT" => 3, "APPROVED" => 4,
        "REJECTED" => HrRoute.ReviewedAt.HasValue ? 3 : 2, _ => Input.Id.HasValue ? 2 : 0 };
    public string HrProgressText => HrRoute?.Stage switch {
        "PENDING_HR" => "Pending HR review — " + HrReviewerName,
        "PENDING_MANAGEMENT" => "HR review completed · pending management approval — " + SecondApproverEmail,
        "RETURNED" => "Returned for changes — " + HrRoute.ReturnReason,
        "REJECTED" => "Request rejected · open review history for the reason.",
        "APPROVED" => "Approved · authorised HR may open/publish the linked vacancy separately.",
        "CANCELLED" => "Request cancelled.", _ => "Draft · complete details and submit for HR review." };
}
