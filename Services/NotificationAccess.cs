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

    private readonly Dictionary<(string Type, long Entity, long User, long Company), bool> inboxEntityVisibility = [];
    private readonly Dictionary<(Guid AnnouncementId, long User, long Company), bool> inboxAnnouncementVisibility = [];

    internal async Task PrimeInboxEntitiesAsync(
        long userId, long companyId, IReadOnlyList<NotificationRecipient> rows, CancellationToken ct)
    {
        inboxEntityVisibility.Clear();
        inboxAnnouncementVisibility.Clear();
        var principal = await PrincipalAsync(userId, companyId, ct);
        if (principal is null) return;
        var employeeId = long.TryParse(principal.FindFirstValue("employee_id"), out var employee) ? (long?)employee : null;
        foreach (var group in rows.GroupBy(row => row.EntityType))
        {
            if (group.Key == nameof(CommunicationItem))
            {
                var itemIds = group
                    .Select(row => Guid.TryParse(row.State, out var gid) ? (Guid?)gid : null)
                    .Where(id => id.HasValue)
                    .Select(id => id!.Value)
                    .Distinct()
                    .ToArray();
                if (itemIds.Length == 0) continue;

                var now = DateTimeOffset.UtcNow;
                var allowedItems = (await db.Set<CommunicationItem>().AsNoTracking()
                    .Where(i => itemIds.Contains(i.Id) && i.CompanyId == companyId &&
                        i.Kind == CommunicationsService.Announcements && i.Phase == "Published" &&
                        i.StartsAt <= now && (i.EndsAt == null || i.EndsAt > now) &&
                        i.Audience.Any(a => a.CompanyId == companyId &&
                            (!a.Departments.Any() || db.Employees.Any(e =>
                                e.CompanyId == companyId && e.IsActive && e.DeletedAt == null &&
                                db.Users.Any(u => u.Id == userId && u.EmployeeId == e.Id && u.IsActive && u.DeletedAt == null) &&
                                a.Departments.Any(d => d.DepartmentId == e.DepartmentId)))))
                    .Select(i => i.Id)
                    .Distinct()
                    .ToListAsync(ct)).ToHashSet();
                foreach (var id in itemIds)
                    inboxAnnouncementVisibility[(id, userId, companyId)] = allowedItems.Contains(id);
                continue;
            }

            IQueryable<long>? visible = group.Key switch
            {
                "Course" => CourseEntities(userId, companyId, employeeId),
                nameof(Payslip) => PayslipEntities(companyId, employeeId),
                nameof(AssetAssignment) => AssetAssignmentEntities(companyId, employeeId),
                _ => null,
            };
            if (visible is null) continue;

            var ids = group.Select(row => row.EntityId).Distinct().ToArray();
            var allowed = (await visible.Where(id => ids.Contains(id)).Distinct().ToListAsync(ct)).ToHashSet();
            foreach (var id in ids)
                inboxEntityVisibility[(group.Key, id, userId, companyId)] = allowed.Contains(id);
        }
    }

    internal void ClearInboxEntities()
    {
        inboxEntityVisibility.Clear();
        inboxAnnouncementVisibility.Clear();
    }

    private IQueryable<long> CourseEntities(long userId, long companyId, long? employeeId) =>
        db.CourseEnrollments.Where(x => x.CompanyId == companyId && x.DeletedAt == null
            && (x.UserId == userId || (employeeId != 0 && x.EmployeeId == employeeId)))
            .Select(x => x.CourseId);

    private IQueryable<long> PayslipEntities(long companyId, long? employeeId) =>
        db.Payslips.Where(x => x.EmployeeID == employeeId
            && db.Employees.Any(emp => emp.Id == x.EmployeeID && emp.CompanyId == companyId && emp.DeletedAt == null)
            && db.PayrollRuns.Any(run => run.PayrollRunID == x.PayrollRunID && run.CompanyId == companyId && run.Status == "Paid"))
            .Select(x => (long)x.PayslipID);

    private IQueryable<long> AssetAssignmentEntities(long companyId, long? employeeId) =>
        db.Set<AssetAssignment>().Where(x => x.EmployeeId == employeeId
            && db.Set<CompanyAsset>().Any(asset => asset.Id == x.AssetId && asset.CompanyId == companyId && asset.DeletedAt == null))
            .Select(x => x.Id);

    public void Reset()
    {
        principals.Clear();
        permissions.Clear();
        inboxEntityVisibility.Clear();
        inboxAnnouncementVisibility.Clear();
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
            .SingleOrDefaultAsync(x => x.Id == user && x.IsActive && x.DeletedAt == null && x.LockedAt == null, ct);
        if (
            account == null
            || !(await companies.GetAllowedAsync(user, ct)).Any(x => x.Id == company)
        )
            return principals[(user, company)] = null;
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.ToString()),
            new(ClaimTypes.Email, account.Email),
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
        if (r.EntityType is "OnboardingTask" or "OnboardingCase") return false;
        var principal = await PrincipalAsync(r.UserId, r.CompanyId, ct);
        if (principal == null)
            return false;
        if (r.EntityType == nameof(ScheduledEmployeeAssignment))
        {
            var assignment = await navigation.GetModuleAccessAsync(principal, RetiredModuleSlugs.EmploymentManagementSlug, ct);
            return assignment?.CanEdit == true &&
                await db.Modules.AnyAsync(m => m.Id == assignment.ModuleId && m.DataScope != "SELF" && m.DataScope != "TEAM", ct) &&
                await db.Employees.AnyAsync(e => e.Id == r.EntityId && e.CompanyId == r.CompanyId && e.DeletedAt == null, ct);
        }
        // Historical notifications keep their original module for audit. Resolve their
        // effective recruitment stage after the combined modules have been retired.
        var module = r.ModuleSlug is RecruitmentModuleSlugs.Canonical or RecruitmentModuleSlugs.Tools
            ? r.EntityType switch
            {
                nameof(JobRequisition) => RecruitmentModuleSlugs.Requisitions,
                nameof(JobApplication) => RecruitmentModuleSlugs.Candidates,
                nameof(ApplicationInterview) => RecruitmentModuleSlugs.Interviews,
                                _ => r.ModuleSlug
            } : r.ModuleSlug;
        var permissionKey = (r.UserId, r.CompanyId, module);
        if (!permissions.TryGetValue(permissionKey, out var permission))
            permissions[permissionKey] = permission = await navigation.GetRecruitmentAccessAsync(principal, module, ct);
        if (permission == null && r.EntityType != nameof(ApplicationInterview) && r.EntityType != "Course") return false;
        long? employeeId = long.TryParse(principal.FindFirstValue("employee_id"), out var employee) ? employee : null;
        long? department = null;
        if (inboxEntityVisibility.TryGetValue((r.EntityType, r.EntityId, r.UserId, r.CompanyId), out var entityVisible))
            return entityVisible;

        switch (r.EntityType)
        {
            case nameof(CommunicationItem):
            {
                if (!Guid.TryParse(r.State, out var announcementId)) return false;
                if (inboxAnnouncementVisibility.TryGetValue((announcementId, r.UserId, r.CompanyId), out var cachedVisible))
                    return cachedVisible;
                var now = DateTimeOffset.UtcNow;
                var visible = await db.Set<CommunicationItem>().AsNoTracking()
                    .Where(i => i.Id == announcementId && i.CompanyId == r.CompanyId &&
                        i.Kind == CommunicationsService.Announcements && i.Phase == "Published" &&
                        i.StartsAt <= now && (i.EndsAt == null || i.EndsAt > now) &&
                        i.Audience.Any(a => a.CompanyId == r.CompanyId &&
                            (!a.Departments.Any() || db.Employees.Any(e =>
                                e.CompanyId == r.CompanyId && e.IsActive && e.DeletedAt == null &&
                                db.Users.Any(u => u.Id == r.UserId && u.EmployeeId == e.Id && u.IsActive && u.DeletedAt == null) &&
                                a.Departments.Any(d => d.DepartmentId == e.DepartmentId)))))
                    .AnyAsync(ct);
                return visible;
            }
            case "Course":
                return await CourseEntities(r.UserId, r.CompanyId, employeeId).AnyAsync(id => id == r.EntityId, ct);
            case FeedbackNotificationPolicy.ReadyType:
            case nameof(FeedbackSummary):
                return await FeedbackNotificationPolicy.MilestoneVisibleAsync(db, r, permission, employeeId, ct);
            case nameof(FeedbackAssignment):
                return await FeedbackNotificationPolicy.VisibleAsync(db, r, permission, employeeId, ct);
            case nameof(AppraisalTask):
                if (employeeId is not long staff) return false;
                var task = await db.Set<AppraisalTask>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == r.EntityId && x.CompanyId == r.CompanyId, ct);
                if (task?.AssignerId == null || task.Status == "CANCELLED") return false;
                if (r.ModuleSlug == AppraisalTaskService.PersonalSlug) return task.EmployeeId == staff;
                if (r.ModuleSlug != AppraisalTaskService.TeamSlug || permission?.CanApprove != true) return false;
                return AppraisalTaskService.Reports(await AppraisalTaskService.PeopleAsync(db, r.CompanyId, ct), staff).Contains(task.EmployeeId);
            case AppraisalEmail.AssignmentType:
                return await AppraisalNotificationPolicy.AssignmentNoticeVisibleAsync(db, r, permission, employeeId, ct);
            case nameof(Appraisal):
                return await AppraisalNotificationPolicy.VisibleAsync(db,r,permission,employeeId,ct);
            case nameof(JobRequisition):
                var req = await db.Set<JobRequisition>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == r.EntityId && x.CompanyId == r.CompanyId && x.DeletedAt == null, ct);
                if (req == null) return false;
                if (r.RequiresAction && !r.State.StartsWith("RETURNED:") && !permission.CanApprove) return false;
                if (req.CreatedBy != r.UserId && req.FirstApproverId != r.UserId && req.SecondApproverId != r.UserId
                    && !await db.Set<JobVacancy>().AnyAsync(x => x.RequisitionId == req.Id && x.RecruiterUserId == r.UserId && x.DeletedAt == null, ct)) return false;
                // The requisition page expressly permits the requester/assigned
                // approvers across departments. Do not require an unrelated HR scope.
                return permission.DataScope is "COMPANY" or "ORGANIZATION" or "DEPARTMENT";
            case nameof(JobApplication):
                var app = await db.Set<JobApplication>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == r.EntityId && x.AppliedCompanyId == r.CompanyId && x.DeletedAt == null, ct);
                if (app == null) return false;
                var recruiter = await db.Set<JobVacancy>().AnyAsync(x => x.Id == app.VacancyId && x.RecruiterUserId == r.UserId && x.DeletedAt == null, ct);
                var formRecruiter = await db.Set<ApplicantFillUpForm>().AnyAsync(x => x.ApplicationId == app.Id && x.AssignedRecruiterUserId == r.UserId && x.DeletedAt == null, ct);
                if (!recruiter && !formRecruiter) return false;
                if (!permission.CanViewSensitive) return false; // Detail pages require the same sensitive capability.
                if(r.State.StartsWith("decision:")&&!permission.CanApprove)return false;
                if (r.RequiresAction && !r.State.StartsWith("decision:") && !permission.CanEdit) return false;
                department = await db.Positions.Where(x => x.Id == app.AppliedPositionId).Select(x => (long?)x.DepartmentId).SingleOrDefaultAsync(ct);
                break;
            case nameof(ApplicationInterview):
                var interview = await db.Set<ApplicationInterview>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == r.EntityId && x.DeletedAt == null, ct);
                if (interview == null || !await db.Set<JobApplication>().AnyAsync(x => x.Id == interview.ApplicationId && x.AppliedCompanyId == r.CompanyId && x.DeletedAt == null, ct)) return false;
                if (!await db.Set<ApplicationInterviewer>().AnyAsync(x => x.InterviewId == interview.Id && (x.InterviewerUserId == r.UserId || x.InterviewerEmployeeId == employeeId), ct)) return false;
                // An active panel assignment is the narrow permission to evaluate.
                return true;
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
                return await PayslipEntities(r.CompanyId, employeeId).AnyAsync(id => id == r.EntityId, ct);
            case nameof(PayrollRun):
                var email = principal.FindFirstValue(ClaimTypes.Email);
                return permission.DataScope is "COMPANY" or "ORGANIZATION"
                    && !string.IsNullOrWhiteSpace(email)
                    && await db.PayrollRuns.AnyAsync(x => x.PayrollRunID == r.EntityId
                        && x.CompanyId == r.CompanyId && x.CreatedBy == email, ct);
            case nameof(AssetAssignment):
                return await AssetAssignmentEntities(r.CompanyId, employeeId).AnyAsync(id => id == r.EntityId, ct);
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

    public async Task<bool> IsOpenAsync(NotificationRecipient r, CancellationToken ct)
    {
        if (!r.RequiresAction || r.ResolvedAt != null)
            return false;
        if (r.EntityType == FeedbackNotificationPolicy.ReadyType)
            return await CanViewAsync(r, ct);
        if (r.EntityType == nameof(FeedbackAssignment))
        {
            var principal = await PrincipalAsync(r.UserId, r.CompanyId, ct);
            if (principal == null) return false;
            var grant = await navigation.GetModuleAccessAsync(principal, r.ModuleSlug, ct);
            var employee = await db.Users.Where(u => u.Id == r.UserId).Select(u => u.EmployeeId).SingleOrDefaultAsync(ct);
            return await FeedbackNotificationPolicy.OpenAsync(db, r, grant, employee, ct);
        }
        if (r.EntityType == nameof(AppraisalTask))
        {
            if (!await CanViewAsync(r, ct)) return false;
            var status = await db.Set<AppraisalTask>().Where(x => x.Id == r.EntityId && x.CompanyId == r.CompanyId)
                .Select(x => x.Status).SingleOrDefaultAsync(ct);
            return r.State == "submit" ? status == "SUBMITTED" : status != null && AppraisalTaskService.IsOpen(status);
        }
        if (r.EntityType == nameof(Appraisal))
        {
            var principal = await PrincipalAsync(r.UserId,r.CompanyId,ct);
            if (principal == null) return false;
            var appraisalPermission = await navigation.GetModuleAccessAsync(principal,r.ModuleSlug,ct);
            var appraisalEmployee = await db.Users.Where(u=>u.Id==r.UserId).Select(u=>u.EmployeeId).SingleOrDefaultAsync(ct);
            return await AppraisalNotificationPolicy.OpenAsync(db,r,appraisalPermission,appraisalEmployee,ct);
        }
        switch (r.EntityType)
        {
            case nameof(JobRequisition):
                var req = await db.Set<JobRequisition>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == r.EntityId && x.DeletedAt == null && x.ArchivedAt == null, ct);
                if (req == null) return false;
                var hasHr = await db.Database.SqlQueryRaw<bool>("SELECT CAST(CASE WHEN OBJECT_ID('dbo.requisition_hr_routes','U') IS NULL THEN 0 ELSE 1 END AS bit) AS [Value]").SingleAsync(ct);
                var hr = hasHr ? await db.Set<RequisitionHrRoute>().AsNoTracking().SingleOrDefaultAsync(x => x.RequisitionId == req.Id && x.CompanyId == req.CompanyId, ct) : null;
                if (hr != null) return r.State == hr.Stage + ":" + hr.Revision && (hr.Stage switch {
                    "PENDING_HR" => hr.ReviewerUserId == r.UserId, "PENDING_MANAGEMENT" => hr.ManagementUserId == r.UserId,
                    "RETURNED" => req.CreatedBy == r.UserId, _ => false });
                if (!await db.ReferenceValues.AnyAsync(x => x.Id == req.StatusId && x.ValueCode == "SUBMITTED", ct)) return false;
                var first = await db.Set<JobRequisitionApproval>().AsNoTracking().FirstOrDefaultAsync(x => x.RequisitionId == req.Id && x.LevelNo == 1 && x.DeletedAt == null, ct);
                return r.State == "FIRST" ? first == null && req.FirstApproverId == r.UserId
                    : r.State == "FINAL" && first?.Decision == "APPROVED" && req.SecondApproverId == r.UserId
                        && !await db.Set<JobRequisitionApproval>().AnyAsync(x => x.RequisitionId == req.Id && x.LevelNo == 2 && x.DeletedAt == null, ct);
            case nameof(JobApplication):
                if (r.State.StartsWith("decision:") && long.TryParse(r.State[9..], out var decisionInterview))
                    return await db.Set<ApplicationInterview>().AnyAsync(x => x.Id == decisionInterview && x.ApplicationId == r.EntityId && x.DeletedAt == null && x.ArchivedAt == null && x.FeedbackLockedAt == null
                        && db.ReferenceValues.Any(v => v.Id == x.StatusId && v.ValueCode == "COMPLETED")
                        && db.Set<JobApplication>().Any(a => a.Id == x.ApplicationId && a.DeletedAt == null && a.ArchivedAt == null && db.ReferenceValues.Any(v => v.Id == a.StatusId && v.ValueCode == "INTERVIEW")
                            && db.Set<JobVacancy>().Any(v => v.Id == a.VacancyId && v.RecruiterUserId == r.UserId && v.DeletedAt == null))
                        && x.OnHoldAt == null && x.EvaluationsReleasedAt != null
                        && db.Set<ApplicationInterviewer>().Any(a => a.InterviewId == x.Id && a.DeletedAt == null)
                        && !db.Set<ApplicationInterviewer>().Any(a => a.InterviewId == x.Id && a.DeletedAt == null && a.WaivedAt == null
                            && !db.Set<InterviewFeedback>().Any(f => f.InterviewId == x.Id && f.InterviewerEmployeeId == a.InterviewerEmployeeId && f.DeletedAt == null && f.SubmittedAt != null)), ct);
                return r.State == "employee-fill-up-forms"
                    ? await db.Set<ApplicantFillUpForm>().AnyAsync(x => x.ApplicationId == r.EntityId && x.Status == "FILLUP_SUBMITTED" && x.DeletedAt == null && x.ArchivedAt == null
                        && (x.AssignedRecruiterUserId == r.UserId || (x.AssignedRecruiterUserId == null && db.Set<JobApplication>().Any(a => a.Id == x.ApplicationId && db.Set<JobVacancy>().Any(v => v.Id == a.VacancyId && v.RecruiterUserId == r.UserId && v.DeletedAt == null)))), ct)
                    : await db.Set<JobApplication>().AnyAsync(x => x.Id == r.EntityId && x.DeletedAt == null && x.ArchivedAt == null && db.ReferenceValues.Any(v => v.Id == x.StatusId && (v.ValueCode == "NEW" || v.ValueCode == "SUBMITTED"))
                        && db.Set<JobVacancy>().Any(v => v.Id == x.VacancyId && v.RecruiterUserId == r.UserId && v.DeletedAt == null), ct);
            case nameof(ApplicationInterview):
                var employee = await db.Users.Where(x => x.Id == r.UserId).Select(x => x.EmployeeId).SingleOrDefaultAsync(ct);
                if (!int.TryParse(r.State.Split(':').LastOrDefault(), out var sequence)) return false;
                return await db.Set<ApplicationInterview>().AnyAsync(x => x.Id == r.EntityId && x.DeletedAt == null && x.ArchivedAt == null && x.FeedbackLockedAt == null
                    && x.CalendarSequence == sequence
                    && x.OnHoldAt == null && !db.ReferenceValues.Any(v => v.Id == x.StatusId && (v.ValueCode == "CANCELLED" || v.ValueCode == "NO_SHOW"))
                    && db.Set<ApplicationInterviewer>().Any(a => a.InterviewId == x.Id && a.DeletedAt == null && a.WaivedAt == null && (a.InterviewerUserId == r.UserId || a.InterviewerEmployeeId == employee))
                    && !db.Set<InterviewFeedback>().Any(f => f.InterviewId == x.Id && f.InterviewerEmployeeId == employee && f.DeletedAt == null && f.SubmittedAt != null), ct);
            case nameof(LeaveApplication): return await db.LeaveApplications.AnyAsync(x => x.Id == r.EntityId && x.Status == "Pending" && x.ApproverUserId == r.UserId.ToString(), ct);
            case nameof(AssetAssignment): return await db.Set<AssetAssignment>().AnyAsync(x => x.Id == r.EntityId && x.ReturnDate == null && db.Users.Any(u => u.Id == r.UserId && u.EmployeeId == x.EmployeeId), ct);
            case "Course":
                var emp = await db.Users.Where(x => x.Id == r.UserId).Select(x => x.EmployeeId).SingleOrDefaultAsync(ct);
                return await db.CourseEnrollments.AnyAsync(
                    x => x.CourseId == r.EntityId
                        && (x.UserId == r.UserId || (emp.HasValue && x.EmployeeId == emp.Value))
                        && x.CompanyId == r.CompanyId
                        && x.DeletedAt == null
                        && x.Status != "Completed",
                    ct
                );
            default: return false;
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
            nameof(CommunicationItem) => root + "/communications/announcements/" + Uri.EscapeDataString(r.State) + "?workspace=employee",
            nameof(ScheduledEmployeeAssignment) => root + "/employee-lifecycle/assignment?id=" + r.EntityId + "#assignment-history-heading",
            FeedbackNotificationPolicy.ReadyType => root + "/feedback/appraisal-360" + (FeedbackNotificationPolicy.RoundId(r.State) is long round ? "?Id=" + round : ""),
            nameof(FeedbackSummary) => root + "/appraisal/my-appraisal" + (long.TryParse(r.State, out var appraisal) ? "?Mode=view&Id=" + appraisal : ""),
            nameof(FeedbackAssignment) => root + "/feedback/" + Uri.EscapeDataString(r.ModuleSlug) + "?Review=" + r.EntityId,
            nameof(AppraisalTask) => root + "/tasks/" + Uri.EscapeDataString(r.ModuleSlug) + "?Id=" + r.EntityId,
            AppraisalEmail.AssignmentType => root + "/appraisal/" + Uri.EscapeDataString(r.ModuleSlug),
            nameof(Appraisal) => root + "/appraisal/" + Uri.EscapeDataString(r.ModuleSlug) + "?Mode=view&Id=" + r.EntityId,
            nameof(JobRequisition) => root + "/recruitment-workflow/requisitions?mode=view&id=" + r.EntityId,
            nameof(JobApplication) => root + "/recruitment/candidates-applicants?mode=view&id=" + r.EntityId,
            nameof(ApplicationInterview) => root + "/interviews?id=" + r.EntityId,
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
            "Course" => "/Learning/MyTraining",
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
            return valid ? (parts[0] is "decision" or "interviews" ? "/Dashboard/"+Uri.EscapeDataString(role)+"/interviews?id="+recordId : root + parts[0] + "?mode=view&id=" + recordId) : RecordUrl(r, role);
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
