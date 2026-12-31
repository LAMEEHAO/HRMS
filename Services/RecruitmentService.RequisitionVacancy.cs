using System.Text.Json;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed partial class RecruitmentService
{
    public Task<bool> CombinedRequisitionReadyAsync(CancellationToken ct) => db.Database.SqlQueryRaw<bool>(
        """
        SELECT CAST(CASE WHEN OBJECT_ID(N'dbo.requisition_vacancy_drafts', N'U') IS NOT NULL
          AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.job_requisitions')
               AND name IN ('position_id','department_id','reason_id') AND is_nullable=1)=3
          THEN 1 ELSE 0 END AS bit) AS [Value]
        """).SingleAsync(ct);
    public Task<bool> CanEditVacancySalaryAsync(CancellationToken ct) => security?.CanEditVacancySalaryAsync(ct) ?? Task.FromResult(false);
    public Task<bool> CanViewVacancySalaryAsync(CancellationToken ct) => security?.CanViewVacancySalaryAsync(ct) ?? Task.FromResult(false);
    private RequisitionVacancyInput ReadVacancyDraft(RequisitionVacancyDraft draft)
    {
        try { return JsonSerializer.Deserialize<RequisitionVacancyInput>(protector.DecryptForAuthorizedView(draft.DetailsCiphertext))
            ?? throw new JsonException(); }
        catch (JsonException) { throw new EmployeeRuleException(Loc.T("Protected vacancy details are unavailable. Ask an administrator to review the encryption key; no details were overwritten.")); }
    }

    public async Task<(RequisitionVacancyInput? Details, bool SalaryComplete)> RequisitionVacancyAsync(long id, CancellationToken ct)
    {
        var access = await security!.AccessAsync(RecruitmentModuleSlugs.Requisitions, ct);
        var departments = await security.DepartmentsAsync(ct, RecruitmentModuleSlugs.Requisitions);
        var r = await db.Set<JobRequisition>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == id && r.CompanyId == Company && r.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Hiring request unavailable."));
        if (access.DataScope is not ("COMPANY" or "ORGANIZATION") && r.CreatedBy != Actor && r.FirstApproverId != Actor && r.SecondApproverId != Actor
            && !(r.DepartmentId.HasValue && departments.Contains(r.DepartmentId.Value)
                && !await db.ReferenceValues.AnyAsync(s => s.Id == r.StatusId && s.ValueCode == "DRAFT", ct))) throw new EmployeeRuleException(Loc.T("Hiring request unavailable in your scope."));
        var draft = await db.Set<RequisitionVacancyDraft>().AsNoTracking().SingleOrDefaultAsync(d => d.RequisitionId == id && d.CompanyId == Company, ct);
        if (draft == null) return (null, false);
        var details = ReadVacancyDraft(draft);
        var complete = draft.SalaryCompletedAt.HasValue && details.SalaryMinimum.HasValue && details.SalaryMaximum.HasValue;
        if (!await CanViewRequisitionSalaryAsync(r, ct)) details.SalaryMinimum = details.SalaryMaximum = null;
        return (details, complete);
    }

    private async Task ValidateRequisitionVacancyAsync(RequisitionVacancyInput i, bool submit, CancellationToken ct, long? positionId = null)
    {
        static void Error(string name, string message) => throw new RecruitmentFieldRuleException("Input.Vacancy." + name, message);
        if (i.Title?.Length > 200) Error(nameof(i.Title), Loc.T("Use at most 200 characters for the vacancy title."));
        if (i.PublicSummary?.Length > 2000) Error(nameof(i.PublicSummary), Loc.T("Use at most 2,000 characters for the role summary."));
        if (i.Description?.Length > 4000) Error(nameof(i.Description), Loc.T("Use at most 4,000 characters for the description."));
        if (i.Requirements?.Length > 4000) Error(nameof(i.Requirements), Loc.T("Use at most 4,000 characters for the requirements."));
        if (i.PublicBenefits?.Length > 4000) Error(nameof(i.PublicBenefits), Loc.T("Use at most 4,000 characters for the benefits."));
        if (i.HiringManagerId.HasValue && !await db.Employees.AnyAsync(e => e.Id == i.HiringManagerId && e.CompanyId == Company && e.IsActive && e.DeletedAt == null, ct))
            Error(nameof(i.HiringManagerId), Loc.T("Choose an active hiring manager in this company."));
        if (i.BranchId.HasValue && !await db.BranchSites.AnyAsync(b => b.Id == i.BranchId && b.CompanyId == Company && b.IsActive && b.DeletedAt == null, ct))
            Error(nameof(i.BranchId), Loc.T("Choose an active site in this company."));
        if (i.EmploymentTypeId.HasValue)
        {
            try { await OptionalReference(i.EmploymentTypeId, "EMPLOYMENT_TYPE", ct); }
            catch (EmployeeRuleException) { Error(nameof(i.EmploymentTypeId), Loc.T("Choose a valid employment type.")); }
        }
        if (i.OpeningDate.HasValue && i.OpeningDate.Value.Year < 1900) Error(nameof(i.OpeningDate), Loc.T("Enter a valid proposed opening date."));
        if (i.ClosingDate.HasValue && (i.ClosingDate.Value.Year < 1900 || i.ClosingDate < i.OpeningDate))
            Error(nameof(i.ClosingDate), Loc.T("Closing date must be on or after the opening date."));
        if (i.SalaryMinimum < 0 || i.SalaryMinimum > 999999999999m) Error(nameof(i.SalaryMinimum), Loc.T("Enter a non-negative salary within the supported range."));
        if (i.SalaryMaximum < 0 || i.SalaryMaximum > 999999999999m) Error(nameof(i.SalaryMaximum), Loc.T("Enter a non-negative salary within the supported range."));
        if (i.SalaryMinimum.HasValue && i.SalaryMaximum.HasValue && i.SalaryMaximum < i.SalaryMinimum)
            Error(nameof(i.SalaryMaximum), Loc.T("Maximum salary must be at least the minimum salary."));

        if (positionId.HasValue && positionId.Value > 0)
        {
            var pos = await db.Positions.AsNoTracking().FirstOrDefaultAsync(p => p.Id == positionId.Value && p.CompanyId == Company && p.DeletedAt == null, ct);
            if (pos != null)
            {
                var band = await db.CompanyJobGrades.AsNoTracking().FirstOrDefaultAsync(g => g.CompanyId == Company && g.JobGradeId == pos.JobGradeId && g.IsActive && g.DeletedAt == null, ct);
                if (band != null)
                {
                    if (i.SalaryMinimum.HasValue && i.SalaryMinimum.Value < band.MinimumSalary)
                        Error(nameof(i.SalaryMinimum), Loc.T("Proposed salary minimum cannot be less than the job grade minimum of RM {0:N2}.", band.MinimumSalary));
                    if (i.SalaryMaximum.HasValue && i.SalaryMaximum.Value > band.MaximumSalary)
                        Error(nameof(i.SalaryMaximum), Loc.T("Proposed salary maximum cannot exceed the job grade maximum of RM {0:N2}.", band.MaximumSalary));
                }
            }
        }

        if (!submit) return;
        if (string.IsNullOrWhiteSpace(i.Title)) Error(nameof(i.Title), Loc.T("Enter a vacancy title before submitting."));
        if (!i.OpeningDate.HasValue) Error(nameof(i.OpeningDate), Loc.T("Enter the proposed opening date before submitting."));
        if (string.IsNullOrWhiteSpace(i.Description)) Error(nameof(i.Description), Loc.T("Enter the job description before submitting."));
        if (string.IsNullOrWhiteSpace(i.Requirements)) Error(nameof(i.Requirements), Loc.T("Enter the job requirements before submitting."));
    }

    private async Task SaveRequisitionVacancyDraftAsync(JobRequisition r, RecruitmentWorkflowInput i, bool submit, CancellationToken ct, bool allowSalaryEntry = true)
    {
        var draft = await db.Set<RequisitionVacancyDraft>().SingleOrDefaultAsync(d => d.RequisitionId == r.Id && d.CompanyId == Company, ct);
        var prior = draft == null ? new RequisitionVacancyInput() : ReadVacancyDraft(draft);
        var canSalary = allowSalaryEntry && await security!.CanEditVacancySalaryAsync(ct, RecruitmentModuleSlugs.Requisitions);
        if (!canSalary)
        {
            if (i.Vacancy.SalaryMinimum.HasValue || i.Vacancy.SalaryMaximum.HasValue)
                throw new RecruitmentFieldRuleException("Input.Vacancy.SalaryMinimum", allowSalaryEntry
                    ? "Only authorised HR users can enter or change the salary range."
                    : "Salary can only be entered by the assigned HR reviewer during HR review.");
            i.Vacancy.SalaryMinimum = prior.SalaryMinimum;
            i.Vacancy.SalaryMaximum = prior.SalaryMaximum;
        }
        await ValidateRequisitionVacancyAsync(i.Vacancy, submit, ct, r.PositionId);
        if (draft == null)
        {
            draft = new() { RequisitionId = r.Id, CompanyId = Company, CreatedBy = Actor!.Value,
                CreationKey = i.CreationKey == Guid.Empty ? Guid.NewGuid() : i.CreationKey };
            db.Add(draft);
        }
        if (canSalary)
        {
            var complete = i.Vacancy.SalaryMinimum.HasValue && i.Vacancy.SalaryMaximum.HasValue;
            draft.SalaryCompletedBy = complete ? Actor : null;
            draft.SalaryCompletedAt = complete ? Now : null;
        }
        draft.DetailsCiphertext = protector.Encrypt(JsonSerializer.Serialize(i.Vacancy))!;
        draft.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
    }

    private async Task CompleteRequisitionSalaryAsync(JobRequisition r, RecruitmentWorkflowInput i, string status, CancellationToken ct)
    {
        if (!await security!.CanEditVacancySalaryAsync(ct, RecruitmentModuleSlugs.Requisitions)) throw new EmployeeRuleException(Loc.T("Only authorised HR users with recruitment editing and sensitive access can complete salary details."));
        var afterFirst = status == "SUBMITTED" && await db.Set<JobRequisitionApproval>().AnyAsync(a => a.RequisitionId == r.Id && a.LevelNo == 1 && a.Decision == "APPROVED" && a.DeletedAt == null, ct);
        var legacyCompletion = status == "APPROVED" && !await db.Set<JobVacancy>().AnyAsync(v => v.RequisitionId == r.Id, ct);
        if (!afterFirst && !legacyCompletion) throw new EmployeeRuleException(Loc.T("Salary completion is available after first approval and before final approval."));
        var draft = await db.Set<RequisitionVacancyDraft>().SingleOrDefaultAsync(d => d.RequisitionId == r.Id && d.CompanyId == Company, ct)
            ?? throw new EmployeeRuleException(Loc.T("Complete the vacancy details within this requisition first."));
        var details = ReadVacancyDraft(draft);
        details.SalaryMinimum = i.Vacancy.SalaryMinimum;
        details.SalaryMaximum = i.Vacancy.SalaryMaximum;
        await ValidateRequisitionVacancyAsync(details, true, ct, r.PositionId);
        if (!details.SalaryMinimum.HasValue || !details.SalaryMaximum.HasValue)
            throw new RecruitmentFieldRuleException("Input.Vacancy.SalaryMinimum", Loc.T("HR must complete both salary minimum and maximum before final approval."));
        draft.DetailsCiphertext = protector.Encrypt(JsonSerializer.Serialize(details))!;
        draft.SalaryCompletedBy = Actor; draft.SalaryCompletedAt = Now; draft.UpdatedAt = Now;
        audit.Record("Recruitment requisition", AuditAction.Update, r.Id, "HR salary range completed", new { companyId = Company });
        await db.SaveChangesAsync(ct);
        if (legacyCompletion) await CreateApprovedRequisitionVacancyAsync(r, draft, ct);
    }

    private async Task CreateApprovedRequisitionVacancyAsync(JobRequisition r, RequisitionVacancyDraft draft, CancellationToken ct)
    {
        if (await db.Set<JobVacancy>().AnyAsync(v => v.RequisitionId == r.Id, ct))
            throw new EmployeeRuleException(Loc.T("This requisition already has a vacancy. Existing records were preserved."));
        var details = ReadVacancyDraft(draft);
        await ValidateRequisitionVacancyAsync(details, true, ct, r.PositionId);
        if (!draft.SalaryCompletedAt.HasValue || !details.SalaryMinimum.HasValue || !details.SalaryMaximum.HasValue)
            throw new EmployeeRuleException(Loc.T("Pending HR completion: a valid salary range is required before final approval."));
        await VacancyAsync(new() { RequisitionId = r.Id, PositionId = r.PositionId ?? 0, Title = details.Title!, Openings = r.Headcount,
            OpeningDate = details.OpeningDate!.Value, ClosingDate = details.ClosingDate, TargetStartDate = r.TargetStartDate,
            HiringManagerId = details.HiringManagerId, VacancyBranchId = details.BranchId, VacancyEmploymentTypeId = details.EmploymentTypeId,
            PublicSummary = details.PublicSummary, Description = details.Description, Requirements = details.Requirements,
            PublicBenefits = details.PublicBenefits, SalaryMinimum = details.SalaryMinimum,
            SalaryMaximum = details.SalaryMaximum, Status = "DRAFT" }, ct, fromRequisition: true);
    }

    private async Task CompleteLegacyRequisitionVacancyAsync(JobRequisition r, RecruitmentWorkflowInput i, string status, CancellationToken ct)
    {
        await security!.RequireAsync("create", ct, RecruitmentModuleSlugs.Requisitions);
        if (status != "APPROVED" || await db.Set<JobVacancy>().AnyAsync(v => v.RequisitionId == r.Id, ct))
            throw new EmployeeRuleException(Loc.T("Only an approved requisition without a vacancy can use this completion action."));
        await SaveRequisitionVacancyDraftAsync(r, i, true, ct);
        var draft = await db.Set<RequisitionVacancyDraft>().SingleAsync(d => d.RequisitionId == r.Id, ct);
        if (draft.SalaryCompletedAt.HasValue) await CreateApprovedRequisitionVacancyAsync(r, draft, ct);
    }

    internal IQueryable<JobVacancy> ApprovedVacancies() => db.Set<JobVacancy>().Where(v => v.RequisitionId == null
        || db.Set<JobRequisition>().Any(r => r.Id == v.RequisitionId && r.CompanyId == v.CompanyId && r.DeletedAt == null
            && db.ReferenceValues.Any(s => s.Id == r.StatusId && (s.ValueCode == "APPROVED" || s.ValueCode == "FULFILLED"))));
}
