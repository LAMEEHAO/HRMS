using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class NotificationAccess(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICompanyContextService companies
)
{
    private readonly Dictionary<(long User, long Company), ClaimsPrincipal?> principals = [];
    private readonly Dictionary<
        (long User, long Company, string Module),
        ModuleAccess?
    > permissions = [];

    public void Reset()
    {
        principals.Clear();
        permissions.Clear();
    }

    public async Task<ClaimsPrincipal?> PrincipalAsync(
        long user,
        long company,
        CancellationToken ct
    )
    {
        if (principals.TryGetValue((user, company), out var cached))
            return cached;
        var account = await db
            .Users.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == user && x.IsActive && x.DeletedAt == null, ct);
        if (
            account == null
            || !(await companies.GetAllowedAsync(user, ct)).Any(x => x.Id == company)
        )
            return null;
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.ToString()),
            new(CompanyClaims.CompanyId, company.ToString()),
        };
        if (account.EmployeeId.HasValue)
            claims.Add(new("employee_id", account.EmployeeId.Value.ToString()));
        return principals[(user, company)] = new ClaimsPrincipal(
            new ClaimsIdentity(claims, "notification-permission-check")
        );
    }

    public async Task<bool> CanViewAsync(NotificationRecipient r, CancellationToken ct)
    {
        var principal = await PrincipalAsync(r.UserId, r.CompanyId, ct);
        if (principal == null)
            return false;
        var permissionKey = (r.UserId, r.CompanyId, r.ModuleSlug);
        if (!permissions.TryGetValue(permissionKey, out var permission))
            permissions[permissionKey] = permission = await navigation.GetModuleAccessAsync(
                principal,
                r.ModuleSlug,
                ct
            );
        if (permission == null)
            return false;
        var employeeId = await db
            .Users.Where(x => x.Id == r.UserId)
            .Select(x => x.EmployeeId)
            .SingleAsync(ct);
        long? department = null;
        switch (r.EntityType)
        {
            case nameof(JobRequisition):
                var req = await db.Set<JobRequisition>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        x =>
                            x.Id == r.EntityId && x.CompanyId == r.CompanyId && x.DeletedAt == null,
                        ct
                    );
                if (req == null)
                    return false;
                if (r.RequiresAction && !permission.CanApprove)
                    return false;
                if (
                    req.CreatedBy != r.UserId
                    && req.FirstApproverId != r.UserId
                    && req.SecondApproverId != r.UserId
                    && !await db.Set<JobVacancy>()
                        .AnyAsync(
                            x =>
                                x.RequisitionId == req.Id
                                && x.RecruiterUserId == r.UserId
                                && x.DeletedAt == null,
                            ct
                        )
                )
                    return false;
                // The requisition page expressly permits the requester/assigned
                // approvers across departments. Do not require an unrelated HR scope.
                return permission.DataScope is "COMPANY" or "ORGANIZATION" or "DEPARTMENT";
            case nameof(JobApplication):
                var app = await db.Set<JobApplication>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        x =>
                            x.Id == r.EntityId
                            && x.AppliedCompanyId == r.CompanyId
                            && x.DeletedAt == null,
                        ct
                    );
                if (app == null)
                    return false;
                var recruiter = await db.Set<JobVacancy>()
                    .AnyAsync(
                        x =>
                            x.Id == app.VacancyId
                            && x.RecruiterUserId == r.UserId
                            && x.DeletedAt == null,
                        ct
                    );
                var formRecruiter = await db.Set<ApplicantFillUpForm>()
                    .AnyAsync(
                        x =>
                            x.ApplicationId == app.Id
                            && x.AssignedRecruiterUserId == r.UserId
                            && x.DeletedAt == null,
                        ct
                    );
                if (!recruiter && !formRecruiter)
                    return false;
                if (!permission.CanViewSensitive)
                    return false; // Detail pages require the same sensitive capability.
                if (r.RequiresAction && !permission.CanEdit)
                    return false;
                department = await db
                    .Positions.Where(x => x.Id == app.AppliedPositionId)
                    .Select(x => (long?)x.DepartmentId)
                    .SingleOrDefaultAsync(ct);
                break;
            case nameof(ApplicationInterview):
                var interview = await db.Set<ApplicationInterview>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == r.EntityId && x.DeletedAt == null, ct);
                if (
                    interview == null
                    || !await db.Set<JobApplication>()
                        .AnyAsync(
                            x =>
                                x.Id == interview.ApplicationId
                                && x.AppliedCompanyId == r.CompanyId
                                && x.DeletedAt == null,
                            ct
                        )
                )
                    return false;
                if (
                    !await db.Set<ApplicationInterviewer>()
                        .AnyAsync(
                            x =>
                                x.InterviewId == interview.Id
                                && (
                                    x.InterviewerUserId == r.UserId
                                    || x.InterviewerEmployeeId == employeeId
                                ),
                            ct
                        )
                )
                    return false;
                if (!permission.CanViewSensitive)
                    return false;
                if (r.RequiresAction && !permission.CanEdit)
                    return false;
                department = await (
                    from a in db.Set<JobApplication>()
                    join p in db.Positions on a.AppliedPositionId equals p.Id
                    where a.Id == interview.ApplicationId
                    select (long?)p.DepartmentId
                ).SingleOrDefaultAsync(ct);
                break;
            case nameof(OnboardingTask):
                var task = await db.Set<OnboardingTask>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        x =>
                            x.Id == r.EntityId
                            && x.DeletedAt == null
                            && x.AssignedToUserId == r.UserId,
                        ct
                    );
                if (task == null || !await CaseInCompany(task.OnboardingCaseId, r.CompanyId, ct))
                    return false;
                if (!permission.CanViewSensitive)
                    return false;
                if (r.RequiresAction && !permission.CanEdit)
                    return false;
                // Existing onboarding service supports company-level scope only.
                return permission.DataScope is "COMPANY" or "ORGANIZATION";
            case nameof(OnboardingCase):
                if (
                    !await db.Set<OnboardingCase>()
                        .AnyAsync(
                            x =>
                                x.Id == r.EntityId
                                && x.AssignedHrUserId == r.UserId
                                && x.DeletedAt == null,
                            ct
                        ) || !await CaseInCompany(r.EntityId, r.CompanyId, ct)
                )
                    return false;
                return permission.CanViewSensitive
                    && (!r.RequiresAction || permission.CanEdit)
                    && permission.DataScope is "COMPANY" or "ORGANIZATION";
            case nameof(LeaveApplication):
                var leave = await db
                    .LeaveApplications.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == r.EntityId, ct);
                if (leave == null)
                    return false;
                var own = leave.UserId == r.UserId.ToString();
                if (
                    !own
                    && (
                        leave.ApproverUserId != r.UserId.ToString()
                        || r.ModuleSlug != "leave-approval"
                    )
                )
                    return false;
                if (r.RequiresAction && !permission.CanApprove)
                    return false;
                return await (
                    from u in db.Users
                    join emp in db.Employees on u.EmployeeId equals emp.Id
                    where
                        u.Id.ToString() == leave.UserId
                        && emp.CompanyId == r.CompanyId
                        && emp.DeletedAt == null
                    select emp.Id
                ).AnyAsync(ct);
            case nameof(Payslip):
                return await db.Payslips.AnyAsync(
                    x =>
                        x.PayslipID == r.EntityId
                        && x.EmployeeID == employeeId
                        && db.Employees.Any(emp =>
                            emp.Id == x.EmployeeID
                            && emp.CompanyId == r.CompanyId
                            && emp.DeletedAt == null
                        )
                        && db.PayrollRuns.Any(run =>
                            run.PayrollRunID == x.PayrollRunID && run.Status == "Paid"
                        ),
                    ct
                );
            case nameof(PayrollRun):
                var email = await db
                    .Users.Where(x => x.Id == r.UserId)
                    .Select(x => x.Email)
                    .SingleAsync(ct);
                if (
                    !await db.PayrollRuns.AnyAsync(
                        x => x.PayrollRunID == r.EntityId && x.CreatedBy == email,
                        ct
                    )
                )
                    return false;
                var runCompanies = await (
                    from item in db.PayrollItems
                    join emp in db.Employees on item.EmployeeId equals emp.Id
                    where item.PayrollRunId == r.EntityId && emp.DeletedAt == null
                    select emp.CompanyId
                )
                    .Distinct()
                    .Take(2)
                    .ToListAsync(ct);
                return runCompanies.Count == 1
                    && runCompanies[0] == r.CompanyId
                    && permission.DataScope is "COMPANY" or "ORGANIZATION";
            case nameof(AssetAssignment):
                return await db.Set<AssetAssignment>()
                    .AnyAsync(
                        x =>
                            x.Id == r.EntityId
                            && x.EmployeeId == employeeId
                            && db.Set<CompanyAsset>()
                                .Any(a =>
                                    a.Id == x.AssetId
                                    && a.CompanyId == r.CompanyId
                                    && a.DeletedAt == null
                                ),
                        ct
                    );
            case nameof(AssetMaintenance):
                var maintenance = await db.Set<AssetMaintenance>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == r.EntityId && x.CreatedBy == r.UserId, ct);
                if (maintenance == null)
                    return false;
                return permission.DataScope is "COMPANY" or "ORGANIZATION"
                    && await db.Set<CompanyAsset>()
                        .AnyAsync(
                            x =>
                                x.Id == maintenance.AssetId
                                && x.CompanyId == r.CompanyId
                                && x.DeletedAt == null,
                            ct
                        );
            case nameof(EmployeeOvertimePay):
                var otRow = await db.Set<EmployeeOvertimePay>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.EmployeeOvertimeID == r.EntityId, ct);
                return otRow != null
                    && await ApplicationVisibleAsync(
                        r,
                        permission,
                        employeeId,
                        otRow.EmployeeID,
                        "overtime-claim",
                        "overtime-approval",
                        ct
                    );
            case nameof(ClaimApplication):
                var claimRow = await db.Set<ClaimApplication>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == r.EntityId, ct);
                return claimRow != null
                    && await ApplicationVisibleAsync(
                        r,
                        permission,
                        employeeId,
                        claimRow.EmployeeId,
                        "my-claims",
                        "claims-approval",
                        ct
                    );
            case nameof(PayrollErrorReport):
                var rep = await db
                    .PayrollErrorReports.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == r.EntityId, ct);
                return rep != null
                    && await ApplicationVisibleAsync(
                        r,
                        permission,
                        employeeId,
                        rep.EmployeeId,
                        "my-payroll",
                        "payroll-run",
                        ct
                    );
            case nameof(PayrollItem):
                var pi = await db
                    .PayrollItems.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == r.EntityId, ct);
                return pi != null
                    && r.ModuleSlug == "my-payroll"
                    && pi.EmployeeId == employeeId
                    && await db.Employees.AnyAsync(
                        x =>
                            x.Id == pi.EmployeeId
                            && x.CompanyId == r.CompanyId
                            && x.DeletedAt == null,
                        ct
                    );
            default:
                return false;
        }
        if (permission.DataScope is "COMPANY" or "ORGANIZATION")
            return true;
        if (department == null || permission.DataScope is "SELF" or "TEAM" or "ASSIGNED")
            return false;
        var ownDepartment = await db
            .Employees.Where(x =>
                x.Id == employeeId && x.CompanyId == r.CompanyId && x.DeletedAt == null
            )
            .Select(x => (long?)x.DepartmentId)
            .SingleOrDefaultAsync(ct);
        var rows = await db
            .Departments.Where(x => x.CompanyId == r.CompanyId && x.IsActive && x.DeletedAt == null)
            .Select(x => new { x.Id, x.ParentDepartmentId })
            .ToListAsync(ct);
        var allowed = new HashSet<long>();
        if (ownDepartment.HasValue)
            allowed.Add(ownDepartment.Value);
        bool changed;
        do
        {
            changed = false;
            foreach (var row in rows)
                if (
                    row.ParentDepartmentId.HasValue
                    && allowed.Contains(row.ParentDepartmentId.Value)
                )
                    changed |= allowed.Add(row.Id);
        } while (changed);
        return allowed.Contains(department.Value);
    }

    private async Task<bool> CaseInCompany(long id, long company, CancellationToken ct) =>
        await db.Set<OnboardingCase>()
            .AnyAsync(
                x =>
                    x.Id == id
                    && x.DeletedAt == null
                    && (
                        db.Employees.Any(emp =>
                            emp.Id == x.EmployeeId
                            && emp.CompanyId == company
                            && emp.DeletedAt == null
                        )
                        || db.Set<JobApplication>()
                            .Any(a =>
                                a.Id == x.ApplicationId
                                && a.AppliedCompanyId == company
                                && a.DeletedAt == null
                            )
                    ),
                ct
            );

    public async Task<bool> IsOpenAsync(NotificationRecipient r, CancellationToken ct)
    {
        if (!r.RequiresAction || r.ResolvedAt != null)
            return false;
        switch (r.EntityType)
        {
            case nameof(JobRequisition):
                var req = await db.Set<JobRequisition>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == r.EntityId && x.DeletedAt == null, ct);
                if (
                    req == null
                    || !await db.ReferenceValues.AnyAsync(
                        x => x.Id == req.StatusId && x.ValueCode == "SUBMITTED",
                        ct
                    )
                )
                    return false;
                var first = await db.Set<JobRequisitionApproval>()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        x => x.RequisitionId == req.Id && x.LevelNo == 1 && x.DeletedAt == null,
                        ct
                    );
                return r.State == "FIRST"
                    ? first == null && req.FirstApproverId == r.UserId
                    : r.State == "FINAL"
                        && first?.Decision == "APPROVED"
                        && req.SecondApproverId == r.UserId
                        && !await db.Set<JobRequisitionApproval>()
                            .AnyAsync(
                                x =>
                                    x.RequisitionId == req.Id
                                    && x.LevelNo == 2
                                    && x.DeletedAt == null,
                                ct
                            );
            case nameof(JobApplication):
                if (
                    r.State.StartsWith("decision:")
                    && long.TryParse(r.State[9..], out var decisionInterview)
                )
                    return await db.Set<ApplicationInterview>()
                        .AnyAsync(
                            x =>
                                x.Id == decisionInterview
                                && x.ApplicationId == r.EntityId
                                && x.DeletedAt == null
                                && x.FeedbackLockedAt == null
                                && db.ReferenceValues.Any(v =>
                                    v.Id == x.StatusId && v.ValueCode == "COMPLETED"
                                )
                                && db.Set<JobApplication>()
                                    .Any(a =>
                                        a.Id == x.ApplicationId
                                        && a.DeletedAt == null
                                        && db.ReferenceValues.Any(v =>
                                            v.Id == a.StatusId && v.ValueCode == "INTERVIEW"
                                        )
                                        && db.Set<JobVacancy>()
                                            .Any(v =>
                                                v.Id == a.VacancyId
                                                && v.RecruiterUserId == r.UserId
                                                && v.DeletedAt == null
                                            )
                                    )
                                && db.Set<ApplicationInterviewer>().Any(a => a.InterviewId == x.Id)
                                && db.Set<InterviewFeedback>()
                                    .Count(f => f.InterviewId == x.Id && f.DeletedAt == null)
                                    >= db.Set<ApplicationInterviewer>()
                                        .Count(a => a.InterviewId == x.Id),
                            ct
                        );
                return r.State == "employee-fill-up-forms"
                    ? await db.Set<ApplicantFillUpForm>()
                        .AnyAsync(
                            x =>
                                x.ApplicationId == r.EntityId
                                && x.Status == "FILLUP_SUBMITTED"
                                && x.DeletedAt == null
                                && (
                                    x.AssignedRecruiterUserId == r.UserId
                                    || (
                                        x.AssignedRecruiterUserId == null
                                        && db.Set<JobApplication>()
                                            .Any(a =>
                                                a.Id == x.ApplicationId
                                                && db.Set<JobVacancy>()
                                                    .Any(v =>
                                                        v.Id == a.VacancyId
                                                        && v.RecruiterUserId == r.UserId
                                                        && v.DeletedAt == null
                                                    )
                                            )
                                    )
                                ),
                            ct
                        )
                    : await db.Set<JobApplication>()
                        .AnyAsync(
                            x =>
                                x.Id == r.EntityId
                                && x.DeletedAt == null
                                && db.ReferenceValues.Any(v =>
                                    v.Id == x.StatusId
                                    && (v.ValueCode == "NEW" || v.ValueCode == "SUBMITTED")
                                )
                                && db.Set<JobVacancy>()
                                    .Any(v =>
                                        v.Id == x.VacancyId
                                        && v.RecruiterUserId == r.UserId
                                        && v.DeletedAt == null
                                    ),
                            ct
                        );
            case nameof(ApplicationInterview):
                var employee = await db
                    .Users.Where(x => x.Id == r.UserId)
                    .Select(x => x.EmployeeId)
                    .SingleOrDefaultAsync(ct);
                if (!int.TryParse(r.State.Split(':').LastOrDefault(), out var sequence))
                    return false;
                return await db.Set<ApplicationInterview>()
                    .AnyAsync(
                        x =>
                            x.Id == r.EntityId
                            && x.DeletedAt == null
                            && x.FeedbackLockedAt == null
                            && x.CalendarSequence == sequence
                            && !db.ReferenceValues.Any(v =>
                                v.Id == x.StatusId && v.ValueCode == "CANCELLED"
                            )
                            && db.Set<ApplicationInterviewer>()
                                .Any(a =>
                                    a.InterviewId == x.Id
                                    && (
                                        a.InterviewerUserId == r.UserId
                                        || a.InterviewerEmployeeId == employee
                                    )
                                )
                            && !db.Set<InterviewFeedback>()
                                .Any(f =>
                                    f.InterviewId == x.Id
                                    && f.InterviewerEmployeeId == employee
                                    && f.DeletedAt == null
                                ),
                        ct
                    );
            case nameof(OnboardingTask):
                return await db.Set<OnboardingTask>()
                    .AnyAsync(
                        x =>
                            x.Id == r.EntityId
                            && x.DeletedAt == null
                            && x.CompletedAt == null
                            && x.AssignedToUserId == r.UserId
                            && db.Set<OnboardingCase>()
                                .Any(o =>
                                    o.Id == x.OnboardingCaseId
                                    && o.CompletedAt == null
                                    && o.DeletedAt == null
                                ),
                        ct
                    );
            case nameof(OnboardingCase):
                return await db.Set<OnboardingCase>()
                    .AnyAsync(
                        x =>
                            x.Id == r.EntityId
                            && x.DeletedAt == null
                            && x.CompletedAt == null
                            && x.AssignedHrUserId == r.UserId,
                        ct
                    );
            case nameof(LeaveApplication):
                return await db.LeaveApplications.AnyAsync(
                    x =>
                        x.Id == r.EntityId
                        && x.Status == "Pending"
                        && x.ApproverUserId == r.UserId.ToString(),
                    ct
                );
            case nameof(AssetAssignment):
                return await db.Set<AssetAssignment>()
                    .AnyAsync(
                        x =>
                            x.Id == r.EntityId
                            && x.ReturnDate == null
                            && db.Users.Any(u => u.Id == r.UserId && u.EmployeeId == x.EmployeeId),
                        ct
                    );
            case nameof(EmployeeOvertimePay):
                return await db.Set<EmployeeOvertimePay>()
                    .AnyAsync(x => x.EmployeeOvertimeID == r.EntityId && x.Status == "Pending", ct);
            case nameof(ClaimApplication):
                return await db.Set<ClaimApplication>()
                    .AnyAsync(x => x.Id == r.EntityId && x.Status == "Pending", ct);
            case nameof(PayrollErrorReport):
                return await db.PayrollErrorReports.AnyAsync(
                    x => x.Id == r.EntityId && x.Status == "Pending",
                    ct
                );
            case nameof(PayrollItem):
                return await (
                    from i in db.PayrollItems
                    join run in db.PayrollRuns on i.PayrollRunId equals run.PayrollRunID
                    where
                        i.Id == r.EntityId
                        && i.EmployeeViewedAt == null
                        && PayrollReview.OpenStatuses.Contains(run.Status!)
                    select i.Id
                ).AnyAsync(ct);
            default:
                return false;
        }
    }

    private async Task<bool> ApplicationVisibleAsync(
        NotificationRecipient r,
        ModuleAccess permission,
        long? viewerEmployee,
        long ownerEmployee,
        string ownerModule,
        string approverModule,
        CancellationToken ct
    )
    {
        if (
            !await db.Employees.AnyAsync(
                x => x.Id == ownerEmployee && x.CompanyId == r.CompanyId && x.DeletedAt == null,
                ct
            )
        )
            return false;
        if (r.ModuleSlug == ownerModule)
            return viewerEmployee == ownerEmployee;
        if (r.ModuleSlug != approverModule)
            return false;
        if (r.RequiresAction && !permission.CanApprove)
            return false;
        return permission.DataScope is "COMPANY" or "ORGANIZATION";
    }

    public static string RecordUrl(NotificationRecipient r, string role)
    {
        var root = "/Dashboard/" + Uri.EscapeDataString(role);
        return r.EntityType switch
        {
            nameof(JobRequisition) => root
                + "/recruitment-workflow/requisitions?mode=view&id="
                + r.EntityId,
            nameof(JobApplication) => root
                + "/recruitment/candidates-applicants?mode=view&id="
                + r.EntityId,
            nameof(ApplicationInterview) => root
                + "/recruitment/interviews?mode=view&id="
                + r.EntityId,
            nameof(OnboardingTask) => root
                + "/recruitment-workflow/onboarding-tasks?mode=view&id="
                + r.EntityId,
            nameof(OnboardingCase) => root + "/onboarding/" + r.EntityId,
            nameof(LeaveApplication) => r.ModuleSlug == "my-leave"
                ? "/Leave/MyLeave"
                : "/Leave/LeaveApproval",
            nameof(Payslip) => "/Payroll/MyPayslip",
            nameof(PayrollRun) => "/Payroll/PayrollRun?batchId=" + r.EntityId,
            nameof(AssetAssignment) => root + "/asset-management/my-assets",
            nameof(AssetMaintenance) => root + "/asset-management/asset-maintenance",
            nameof(EmployeeOvertimePay) => r.ModuleSlug == "overtime-claim"
                ? "/Payroll/OvertimeClaim"
                : "/Payroll/OvertimeApproval",
            nameof(ClaimApplication) => r.ModuleSlug == "my-claims"
                ? "/Payroll/MyClaims"
                : "/Payroll/ClaimsApproval",
            nameof(PayrollErrorReport) => r.ModuleSlug == "my-payroll"
                ? "/Payroll/MyPayroll"
                : "/Payroll/PayrollRun",
            nameof(PayrollItem) => "/Payroll/MyPayroll",
            _ => root,
        };
    }

    public async Task<string> RecordUrlAsync(
        NotificationRecipient r,
        string role,
        CancellationToken ct
    )
    {
        if (r.EntityType != nameof(JobApplication))
            return RecordUrl(r, role);
        var root = "/Dashboard/" + Uri.EscapeDataString(role) + "/recruitment/";
        var parts = r.State.Split(':');
        if (parts.Length == 2 && long.TryParse(parts[1], out var recordId))
        {
            var valid = parts[0] switch
            {
                "job-offers" => await db.Set<JobOffer>()
                    .AnyAsync(
                        x =>
                            x.Id == recordId
                            && x.ApplicationId == r.EntityId
                            && x.DeletedAt == null,
                        ct
                    ),
                "interviews" => await db.Set<ApplicationInterview>()
                    .AnyAsync(
                        x =>
                            x.Id == recordId
                            && x.ApplicationId == r.EntityId
                            && x.DeletedAt == null,
                        ct
                    ),
                "decision" => await db.Set<ApplicationInterview>()
                    .AnyAsync(
                        x =>
                            x.Id == recordId
                            && x.ApplicationId == r.EntityId
                            && x.DeletedAt == null,
                        ct
                    ),
                _ => false,
            };
            return valid
                ? (
                    parts[0] == "decision"
                        ? root + "candidates-applicants?mode=view&id=" + r.EntityId
                        : root + parts[0] + "?mode=view&id=" + recordId
                )
                : RecordUrl(r, role);
        }
        long? target = r.State switch
        {
            "employee-fill-up-forms" => await db.Set<ApplicantFillUpForm>()
                .Where(x => x.ApplicationId == r.EntityId && x.DeletedAt == null)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(ct),
            "job-offers" => await db.Set<JobOffer>()
                .Where(x => x.ApplicationId == r.EntityId && x.DeletedAt == null)
                .OrderByDescending(x => x.Id)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(ct),
            "interviews" => await db.Set<ApplicationInterview>()
                .Where(x => x.ApplicationId == r.EntityId && x.DeletedAt == null)
                .OrderByDescending(x => x.Id)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(ct),
            _ => null,
        };
        return target.HasValue
            ? root + r.State + "?mode=view&id=" + target.Value
            : RecordUrl(r, role);
    }
}
