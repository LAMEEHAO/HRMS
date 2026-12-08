using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class AssignUsersModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    ICourseAccessService courseAccess,
    IHrmsAuditWriter audit,
    ICourseVersionService? versionService = null,
    ICompanyTimeService? companyTime = null) : PageModel
{
    private readonly ICourseVersionService _versionService = versionService
        ?? new CourseVersionService(db, navigation, companyContext, audit);
    private readonly ICompanyTimeService _companyTime = companyTime
        ?? new CompanyTimeService(db, companyContext);

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
    public bool CanAssign { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanDelete { get; private set; }

    public List<CourseSelectOption> CourseOptions { get; private set; } = new();
    public SelectedCourseInfo? SelectedCourse { get; private set; }
    public List<DepartmentOption> Departments { get; private set; } = new();
    public List<EmployeePickerRow> Employees { get; private set; } = new();
    public List<RosterEnrollmentRow> Roster { get; private set; } = new();

    public long? CourseId { get; private set; }
    public long? VersionId { get; private set; }
    public long? DepartmentId { get; private set; }
    public string? Search { get; private set; }
    public bool IsPreAssignMode { get; private set; }
    public bool CanPreAssignToTargetDraft { get; private set; }
    public long? TargetVersionId { get; private set; }
    public int TargetVersionNo { get; private set; }
    public string TargetVersionStatus { get; private set; } = "Draft";
    public int DraftPreAssignedCount { get; private set; }
    public int LivePublishedEnrolledCount { get; private set; }
    public int PreviousCompletedLearnersCount { get; private set; }
    public bool IsTargetDraftEndDateInPast { get; private set; }
    public int OlderVersionInProgressCount { get; private set; }
    public bool CanAssignToLatestPublished { get; private set; }
    public bool HasPreviousVersions { get; private set; }
    public long? CopySourceVersionId { get; private set; }
    public int? CopySourceVersionNo { get; private set; }
    public int CopySourceTotalCount { get; private set; }
    public int CopyableAllCount { get; private set; }
    public int CopyableIncompleteCount { get; private set; }
    public int CopyableCompletedCount { get; private set; }
    public List<CopySourceVersionOption> CopySourceOptions { get; private set; } = new();
    public List<PreAssignedRow> PreAssignedRoster { get; private set; } = new();
    public bool HasOlderRosterEntries { get; private set; }

    public sealed record PreAssignedRow(
        long Id,
        long EmployeeId,
        string EmployeeNo,
        string FullName,
        string DepartmentName,
        int VersionNo,
        int? DueDaysOverride,
        DateOnly? ExplicitDueDate,
        DateTimeOffset CreatedAt
    );

    public sealed record CopySourceVersionOption(
        long VersionId,
        int VersionNo,
        int AllCount,
        int IncompleteCount,
        int CompletedCount,
        int TotalCount = 0
    );

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed record CourseSelectOption(
        long Id,
        string Title,
        string Status,
        bool IsShared,
        int LatestVersionNo,
        CourseAvailabilityState AvailabilityState,
        bool HasDraftRevision = false,
        int? DraftVersionNo = null
    );

    public sealed record SelectedCourseInfo(
        long Id,
        string Title,
        string? Category,
        string Status,
        bool IsShared,
        long? LatestPublishedVersionId,
        int? LatestPublishedVersionNo,
        int DisplayVersionNo,
        DateOnly? AvailableFrom,
        DateOnly? AvailableUntil,
        CourseAvailabilityState AvailabilityState,
        string TargetAudienceType,
        bool AutoEnroll,
        int? DueDays,
        List<long> SelectedDepartmentIds,
        long? DraftVersionId = null,
        int? DraftVersionNo = null,
        string? DraftStatus = null
    );

    public sealed record DepartmentOption(long Id, string Code, string Name);

    public sealed record EmployeePickerRow(
        long EmployeeId,
        string EmployeeNo,
        string FullName,
        long DepartmentId,
        string DepartmentName,
        string PickerStatus, // NotEnrolled, EnrolledCurrent, CompletedOlder, InProgressOlder, PreviouslyRemoved
        int? CompletedOlderVersionNo,
        int? ActiveOlderVersionNo
    );

    public sealed record RosterEnrollmentRow(
        long EnrollmentId,
        long EmployeeId,
        string EmployeeNo,
        string FullName,
        string DepartmentName,
        int VersionNo,
        long? CourseVersionId,
        string EffectiveStatus, // Upcoming, Expired, Overdue, In Progress, Completed
        string RawStatus,
        int ProgressPercentage,
        int? QuizScore,
        DateTimeOffset EnrolledAt,
        DateTimeOffset? DueDate,
        DateTimeOffset? CompletionDate,
        long? CertificateId,
        bool CanUnassign,
        bool IsCurrentVersion = true,
        bool IsSupersededIncomplete = false
    );

    public async Task<IActionResult> OnGetAsync(
        long? courseId,
        long? departmentId,
        string? search,
        string? roleDashboard,
        CancellationToken ct = default,
        long? versionId = null)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        if (assignAccess is null) return Forbid();

        var manageAccess = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        CanManage = manageAccess is not null && (manageAccess.CanCreate || manageAccess.CanEdit);
        CanAssign = assignAccess.CanCreate;
        CanEdit = assignAccess.CanEdit;
        CanDelete = assignAccess.CanDelete;

        DepartmentId = departmentId;
        Search = search;

        var today = await _companyTime.GetTodayForCompanyAsync(companyId.Value, ct);

        var allCandidateCourses = await db.Courses
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.Versions.Where(v => v.DeletedAt == null))
            .Include(c => c.AudienceCompanies)
            .Include(c => c.TargetDepartments)
            .Where(c => c.DeletedAt == null && c.Status != "Archived"
                && (c.CompanyId == companyId.Value || c.CompanyId == null))
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

        var visibleCourses = new List<Course>();
        foreach (var c in allCandidateCourses)
        {
            if (c.CompanyId == companyId.Value)
            {
                visibleCourses.Add(c);
            }
            else if (string.Equals(c.Status, "Published", StringComparison.OrdinalIgnoreCase) && (
                string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase) ||
                c.AudienceCompanies.Any(ac => ac.CompanyId == companyId.Value && ac.DeletedAt == null)))
            {
                visibleCourses.Add(c);
            }
        }

        CourseOptions = visibleCourses.Select(c =>
        {
            var pubVerOpt = c.LatestPublishedVersion;
            var draftVerOpt = c.CompanyId == companyId.Value
                ? c.Versions
                    .Where(v => v.DeletedAt == null && (string.Equals(v.Status, "Draft", StringComparison.OrdinalIgnoreCase) || string.Equals(v.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase)))
                    .OrderByDescending(v => v.VersionNo)
                    .FirstOrDefault()
                : null;
            var ver = pubVerOpt ?? draftVerOpt ?? c.LatestVersion;
            var state = ver != null
                ? _versionService.GetAvailabilityState(ver, today)
                : (string.Equals(c.Status, "Published", StringComparison.OrdinalIgnoreCase)
                    ? CourseAvailabilityState.Active
                    : CourseAvailabilityState.Draft);
            return new CourseSelectOption(
                c.Id,
                ver is not null ? ver.ResolveTitle(c) : c.Title,
                c.Status,
                c.CompanyId == null,
                ver?.VersionNo ?? 1,
                state,
                HasDraftRevision: pubVerOpt != null && draftVerOpt != null,
                DraftVersionNo: pubVerOpt != null ? draftVerOpt?.VersionNo : null
            );
        }).ToList();

        var selectedEntity = courseId.HasValue
            ? visibleCourses.FirstOrDefault(c => c.Id == courseId.Value)
            : visibleCourses.FirstOrDefault(c => c.Status == "Published") ?? visibleCourses.FirstOrDefault();

        if (selectedEntity is null)
        {
            CourseId = null;
            SelectedCourse = null;
            return Page();
        }

        CourseId = selectedEntity.Id;

        if (selectedEntity.CompanyId == companyId.Value && selectedEntity.Versions.Count == 0)
        {
            await _versionService.EnsureDefaultVersionAsync(selectedEntity.Id, ct);
            selectedEntity = await db.Courses
                .AsNoTracking()
                .AsSplitQuery()
                .Include(c => c.Versions.Where(v => v.DeletedAt == null))
                .Include(c => c.TargetDepartments)
                .FirstAsync(c => c.Id == selectedEntity.Id, ct);
        }

        var pubVer = selectedEntity.LatestPublishedVersion;
        var draftVer = selectedEntity.CompanyId == companyId.Value
            ? selectedEntity.Versions
                .Where(v => v.DeletedAt == null && (string.Equals(v.Status, "Draft", StringComparison.OrdinalIgnoreCase) || string.Equals(v.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(v => v.VersionNo)
                .FirstOrDefault()
            : null;

        CourseVersion? targetVer;
        bool isPreAssignMode;
        if (versionId.HasValue && draftVer != null && draftVer.Id == versionId.Value)
        {
            targetVer = draftVer;
            isPreAssignMode = true;
        }
        else if (versionId.HasValue && pubVer != null && pubVer.Id == versionId.Value)
        {
            targetVer = pubVer;
            isPreAssignMode = false;
        }
        else if (pubVer != null)
        {
            targetVer = pubVer;
            isPreAssignMode = false;
        }
        else if (draftVer != null)
        {
            targetVer = draftVer;
            isPreAssignMode = true;
        }
        else
        {
            targetVer = selectedEntity.LatestVersion;
            isPreAssignMode = false;
        }

        IsPreAssignMode = isPreAssignMode;
        TargetVersionId = targetVer?.Id;
        VersionId = targetVer?.Id;
        TargetVersionNo = targetVer?.VersionNo ?? 1;
        TargetVersionStatus = targetVer?.Status ?? selectedEntity.Status;

        var availState = targetVer != null
            ? _versionService.GetAvailabilityState(targetVer, today)
            : (string.Equals(selectedEntity.Status, "Published", StringComparison.OrdinalIgnoreCase)
                ? CourseAvailabilityState.Active
                : CourseAvailabilityState.Draft);

        IsTargetDraftEndDateInPast = isPreAssignMode
            && targetVer?.AvailableUntil.HasValue == true
            && today > targetVer.AvailableUntil.Value;

        CanAssignToLatestPublished = !isPreAssignMode
            && string.Equals(selectedEntity.Status, "Published", StringComparison.OrdinalIgnoreCase)
            && availState != CourseAvailabilityState.Expired
            && (selectedEntity.CompanyId == companyId.Value || string.Equals(selectedEntity.EnrolmentMode, "ASSIGNED_ONLY", StringComparison.OrdinalIgnoreCase));

        CanPreAssignToTargetDraft = isPreAssignMode
            && selectedEntity.CompanyId == companyId.Value
            && draftVer != null;

        SelectedCourse = new SelectedCourseInfo(
            selectedEntity.Id,
            targetVer is not null ? targetVer.ResolveTitle(selectedEntity) : selectedEntity.Title,
            targetVer is not null ? targetVer.ResolveCategory(selectedEntity) : selectedEntity.Category,
            selectedEntity.Status,
            selectedEntity.CompanyId == null,
            pubVer?.Id,
            pubVer?.VersionNo,
            targetVer?.VersionNo ?? 1,
            targetVer?.AvailableFrom,
            targetVer?.AvailableUntil,
            availState,
            selectedEntity.CompanyId == null ? (selectedEntity.EnrolmentMode ?? "SELF") : (selectedEntity.TargetAudienceType ?? "ASSIGNED_ONLY"),
            selectedEntity.AutoEnroll,
            selectedEntity.DueDays,
            selectedEntity.TargetDepartments.Where(td => td.DeletedAt == null).Select(td => td.DepartmentId).ToList(),
            draftVer?.Id,
            draftVer?.VersionNo,
            draftVer?.Status
        );

        Departments = await db.Departments
            .AsNoTracking()
            .Where(d => d.CompanyId == companyId.Value && d.DeletedAt == null && d.IsActive)
            .OrderBy(d => d.DepartmentName)
            .Select(d => new DepartmentOption(d.Id, d.DepartmentCode, d.DepartmentName))
            .ToListAsync(ct);

        var empQuery = db.Employees
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId.Value && e.DeletedAt == null && e.IsActive);

        if (departmentId.HasValue && departmentId.Value > 0)
        {
            empQuery = empQuery.Where(e => e.DepartmentId == departmentId.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            empQuery = empQuery.Where(e =>
                (e.FullName != null && e.FullName.Contains(term)) ||
                (e.EmployeeNo != null && e.EmployeeNo.Contains(term)));
        }

        var activeEmployees = await empQuery
            .OrderBy(e => e.FullName)
            .Select(e => new
            {
                e.Id,
                e.EmployeeNo,
                e.FullName,
                e.DepartmentId,
                DepartmentName = e.Department != null ? e.Department.DepartmentName : null
            })
            .ToListAsync(ct);

        var courseEnrollments = await db.CourseEnrollments
            .AsNoTracking()
            .AsSplitQuery()
            .Include(e => e.Employee)
                .ThenInclude(emp => emp!.Department)
            .Include(e => e.Version)
            .Include(e => e.Certificates)
            .Where(e => e.CourseId == selectedEntity.Id && e.CompanyId == companyId.Value && e.DeletedAt == null)
            .OrderByDescending(e => e.Version != null ? e.Version.VersionNo : 1)
            .ThenByDescending(e => e.EnrolledAt)
            .ToListAsync(ct);

        List<CourseVersionPreAssignment> activePreAssignments = [];
        if (isPreAssignMode && draftVer != null)
        {
            activePreAssignments = await db.CourseVersionPreAssignments
                .AsNoTracking()
                .Include(p => p.Employee)
                    .ThenInclude(emp => emp!.Department)
                .Where(p => p.CourseId == selectedEntity.Id
                    && p.CourseVersionId == draftVer.Id
                    && p.CompanyId == companyId.Value
                    && p.DeletedAt == null
                    && p.Employee != null
                    && p.Employee.DeletedAt == null
                    && p.Employee.IsActive)
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync(ct);

            DraftPreAssignedCount = activePreAssignments.Count;
            PreAssignedRoster = activePreAssignments.Select(p => new PreAssignedRow(
                p.Id,
                p.EmployeeId,
                p.Employee?.EmployeeNo ?? $"EMP-{p.EmployeeId}",
                p.Employee?.FullName ?? Loc.T("Unknown Employee"),
                p.Employee?.Department?.DepartmentName ?? Loc.T("General"),
                draftVer.VersionNo,
                p.DueDaysOverride,
                p.ExplicitDueDate,
                p.CreatedAt
            )).ToList();
        }
        else if (draftVer != null)
        {
            DraftPreAssignedCount = await db.CourseVersionPreAssignments
                .AsNoTracking()
                .CountAsync(p => p.CourseId == selectedEntity.Id
                    && p.CourseVersionId == draftVer.Id
                    && p.CompanyId == companyId.Value
                    && p.DeletedAt == null
                    && p.Employee != null
                    && p.Employee.DeletedAt == null
                    && p.Employee.IsActive, ct);
        }

        var preAssignedEmpIds = activePreAssignments.Select(p => p.EmployeeId).ToHashSet();
        var enrollmentsByEmp = courseEnrollments
            .GroupBy(e => e.EmployeeId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var targetVersionKey = isPreAssignMode ? draftVer?.Id : pubVer?.Id;

        Employees = activeEmployees.Select(emp =>
        {
            enrollmentsByEmp.TryGetValue(emp.Id, out var empEnrs);
            empEnrs ??= [];

            if (isPreAssignMode)
            {
                var preCompletedOlder = empEnrs
                    .Where(e => !e.RemovedByHr && e.Status == "Completed")
                    .OrderByDescending(e => e.Version?.VersionNo ?? 1)
                    .FirstOrDefault();
                var preInProgressOlder = empEnrs
                    .Where(e => !e.RemovedByHr && e.Status != "Completed")
                    .OrderByDescending(e => e.Version?.VersionNo ?? 1)
                    .FirstOrDefault();

                var preStatus = preAssignedEmpIds.Contains(emp.Id)
                    ? "PreAssignedCurrent"
                    : preCompletedOlder is not null
                        ? "CompletedOlder"
                        : preInProgressOlder is not null
                            ? "InProgressOlder"
                            : "NotEnrolled";

                return new EmployeePickerRow(
                    emp.Id,
                    emp.EmployeeNo ?? "",
                    emp.FullName ?? "",
                    emp.DepartmentId,
                    emp.DepartmentName ?? "General",
                    preStatus,
                    preCompletedOlder?.Version?.VersionNo ?? (preCompletedOlder != null ? 1 : null),
                    preInProgressOlder?.Version?.VersionNo ?? (preInProgressOlder != null ? 1 : null)
                );
            }

            var currentVerEnr = empEnrs.FirstOrDefault(e => e.CourseVersionId == targetVersionKey && !e.RemovedByHr);
            var removedCurrent = empEnrs.FirstOrDefault(e => e.CourseVersionId == targetVersionKey && e.RemovedByHr);
            var completedOlder = empEnrs
                .Where(e => !e.RemovedByHr && e.CourseVersionId != targetVersionKey && e.Status == "Completed")
                .OrderByDescending(e => e.Version?.VersionNo ?? 1)
                .FirstOrDefault();
            var inProgressOlder = empEnrs
                .Where(e => !e.RemovedByHr && e.CourseVersionId != targetVersionKey && e.Status != "Completed")
                .OrderByDescending(e => e.Version?.VersionNo ?? 1)
                .FirstOrDefault();

            string status;
            if (currentVerEnr is not null)
            {
                status = "EnrolledCurrent";
            }
            else if (completedOlder is not null)
            {
                status = "CompletedOlder";
            }
            else if (inProgressOlder is not null)
            {
                status = "InProgressOlder";
            }
            else if (removedCurrent is not null)
            {
                status = "PreviouslyRemoved";
            }
            else
            {
                status = "NotEnrolled";
            }

            return new EmployeePickerRow(
                emp.Id,
                emp.EmployeeNo ?? "",
                emp.FullName ?? "",
                emp.DepartmentId,
                emp.DepartmentName ?? "General",
                status,
                completedOlder?.Version?.VersionNo ?? (completedOlder != null ? 1 : null),
                inProgressOlder?.Version?.VersionNo ?? (inProgressOlder != null ? 1 : null)
            );
        }).ToList();

        var now = DateTimeOffset.UtcNow;
        var activeRoster = courseEnrollments.Where(e => !e.RemovedByHr).ToList();

        LivePublishedEnrolledCount = pubVer == null
            ? 0
            : activeRoster.Count(e => e.CourseVersionId == pubVer.Id || (e.CourseVersionId == null && pubVer.VersionNo == 1));
        PreviousCompletedLearnersCount = activeRoster
            .Where(e => string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.EmployeeId)
            .Distinct()
            .Count();

        var copyTargetVer = isPreAssignMode ? draftVer : pubVer;
        if (copyTargetVer != null)
        {
            var candidatePrevVersions = selectedEntity.Versions
                .Where(v => v.DeletedAt == null && v.Id != copyTargetVer.Id && v.VersionNo < copyTargetVer.VersionNo)
                .OrderByDescending(v => v.VersionNo)
                .ToList();

            HasPreviousVersions = candidatePrevVersions.Count > 0;

            if (candidatePrevVersions.Count > 0)
            {
                var isFilteredEmployees = (departmentId.HasValue && departmentId.Value > 0) || !string.IsNullOrWhiteSpace(search);
                var activeCompanyEmpIds = isFilteredEmployees
                    ? await db.Employees
                        .AsNoTracking()
                        .Where(e => e.CompanyId == companyId.Value && e.DeletedAt == null && e.IsActive)
                        .Select(e => e.Id)
                        .ToHashSetAsync(ct)
                    : activeEmployees.Select(e => e.Id).ToHashSet();

                var alreadyTargetedEmpIds = isPreAssignMode
                    ? preAssignedEmpIds
                    : activeRoster
                        .Where(e => e.CourseVersionId == pubVer!.Id)
                        .Select(e => e.EmployeeId)
                        .ToHashSet();

                foreach (var candidateVer in candidatePrevVersions)
                {
                    var allVerByEmp = activeRoster
                        .Where(e => activeCompanyEmpIds.Contains(e.EmployeeId)
                            && (e.CourseVersionId == candidateVer.Id || (candidateVer.VersionNo == 1 && e.CourseVersionId == null)))
                        .GroupBy(e => e.EmployeeId)
                        .ToList();

                    var totalCnt = allVerByEmp.Count;
                    if (totalCnt == 0)
                    {
                        continue;
                    }

                    var remainingByEmp = allVerByEmp
                        .Where(g => !alreadyTargetedEmpIds.Contains(g.Key))
                        .ToList();

                    var compCnt = remainingByEmp.Count(g => g.Any(e => string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase)));
                    var incCnt = remainingByEmp.Count(g => !g.Any(e => string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase)));
                    var allCnt = compCnt + incCnt;

                    CopySourceOptions.Add(new CopySourceVersionOption(candidateVer.Id, candidateVer.VersionNo, allCnt, incCnt, compCnt, totalCnt));
                }

                var primaryCopySource = CopySourceOptions.FirstOrDefault(o => o.AllCount > 0)
                    ?? CopySourceOptions.FirstOrDefault();
                if (primaryCopySource != null)
                {
                    CopySourceVersionId = primaryCopySource.VersionId;
                    CopySourceVersionNo = primaryCopySource.VersionNo;
                    CopySourceTotalCount = primaryCopySource.TotalCount;
                    CopyableCompletedCount = primaryCopySource.CompletedCount;
                    CopyableIncompleteCount = primaryCopySource.IncompleteCount;
                    CopyableAllCount = primaryCopySource.AllCount;
                }
                else
                {
                    CopySourceVersionId = candidatePrevVersions[0].Id;
                    CopySourceVersionNo = candidatePrevVersions[0].VersionNo;
                    CopySourceTotalCount = 0;
                    CopyableCompletedCount = 0;
                    CopyableIncompleteCount = 0;
                    CopyableAllCount = 0;
                }
            }
        }

        OlderVersionInProgressCount = pubVer is null
            ? 0
            : activeRoster.Count(e => e.Status != "Completed" && (e.CourseVersionId == null || e.CourseVersionId != pubVer.Id));

        Roster = activeRoster.Select(e =>
        {
            var enrVer = e.Version ?? selectedEntity.Versions.FirstOrDefault(v => v.Id == e.CourseVersionId);
            var enrAvailState = enrVer != null
                ? _versionService.GetAvailabilityState(enrVer, today)
                : CourseAvailabilityState.Active;

            var isCurrentVersion = pubVer == null
                || e.CourseVersionId == pubVer.Id
                || (e.CourseVersionId == null && pubVer.VersionNo == 1);
            var isSupersededIncomplete = CourseVersionService.IsSupersededIncompleteEnrollment(e, selectedEntity);

            string effectiveStatus;
            if (string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                effectiveStatus = "Completed";
            }
            else if (isSupersededIncomplete)
            {
                effectiveStatus = "Superseded";
            }
            else if (enrAvailState == CourseAvailabilityState.Scheduled)
            {
                effectiveStatus = "Upcoming";
            }
            else if (enrAvailState == CourseAvailabilityState.Expired)
            {
                effectiveStatus = "Expired";
            }
            else if (e.DueDate.HasValue && e.DueDate.Value < now)
            {
                effectiveStatus = "Overdue";
            }
            else
            {
                effectiveStatus = e.Status;
            }

            var activeCert = e.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);

            return new RosterEnrollmentRow(
                e.Id,
                e.EmployeeId,
                e.Employee?.EmployeeNo ?? $"EMP-{e.EmployeeId}",
                e.Employee?.FullName ?? Loc.T("Unknown Employee"),
                e.Employee?.Department?.DepartmentName ?? Loc.T("General"),
                enrVer?.VersionNo ?? 1,
                e.CourseVersionId,
                effectiveStatus,
                e.Status,
                e.ProgressPercentage,
                e.QuizScore,
                e.EnrolledAt,
                e.DueDate,
                e.CompletionDate,
                activeCert?.Id,
                !isSupersededIncomplete && !string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase),
                isCurrentVersion,
                isSupersededIncomplete
            );
        }).ToList();

        HasOlderRosterEntries = Roster.Any(r => !r.IsCurrentVersion);

        return Page();
    }

    public async Task<IActionResult> OnPostPreAssignAsync(
        long courseId,
        long versionId,
        List<long> selectedEmployeeIds,
        int? dueDaysOverride,
        DateOnly? explicitDueDate,
        string? roleDashboard,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        if (assignAccess is null || !assignAccess.CanCreate) return Forbid();

        if (selectedEmployeeIds is null || selectedEmployeeIds.Count == 0)
        {
            ErrorMessage = Loc.T("Please select at least one employee to pre-assign.");
            return RedirectToPage(new { courseId, versionId, roleDashboard });
        }

        var (course, draftVersion, error) = await ValidateDraftVersionForPreAssignAsync(courseId, versionId, companyId.Value, ct);
        if (error is not null || course is null || draftVersion is null)
        {
            ErrorMessage = error;
            return RedirectToPage(new { courseId, versionId, roleDashboard });
        }

        var stageResult = await StagePreAssignmentsAsync(
            course,
            draftVersion,
            companyId.Value,
            selectedEmployeeIds,
            dueDaysOverride,
            explicitDueDate,
            auditActionName: "pre_assign",
            sourceVersionNo: null,
            ct);

        if (!stageResult.Succeeded)
        {
            ErrorMessage = stageResult.Message;
        }
        else
        {
            Message = stageResult.Message;
        }

        return RedirectToPage(new { courseId, versionId, roleDashboard });
    }

    public async Task<IActionResult> OnPostCopyPreAssignFromVersionAsync(
        long courseId,
        long versionId,
        long sourceVersionId,
        string? copyMode,
        int? dueDaysOverride,
        DateOnly? explicitDueDate,
        string? roleDashboard,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        if (assignAccess is null || !assignAccess.CanCreate) return Forbid();

        var (course, draftVersion, error) = await ValidateDraftVersionForPreAssignAsync(courseId, versionId, companyId.Value, ct);
        if (error is not null || course is null || draftVersion is null)
        {
            ErrorMessage = error;
            return RedirectToPage(new { courseId, versionId, roleDashboard });
        }

        var sourceVersion = course.Versions.FirstOrDefault(v => v.Id == sourceVersionId && v.DeletedAt == null);
        if (sourceVersion is null || sourceVersion.Id == draftVersion.Id || sourceVersion.VersionNo >= draftVersion.VersionNo)
        {
            ErrorMessage = Loc.T("No previous course version available to copy assignments from.");
            return RedirectToPage(new { courseId, versionId, roleDashboard });
        }

        var sourceRows = await db.CourseEnrollments
            .AsNoTracking()
            .Where(e => e.CourseId == courseId
                && e.CompanyId == companyId.Value
                && e.DeletedAt == null
                && !e.RemovedByHr
                && (e.CourseVersionId == sourceVersion.Id || (sourceVersion.VersionNo == 1 && e.CourseVersionId == null))
                && e.Employee != null
                && e.Employee.DeletedAt == null
                && e.Employee.IsActive)
            .Select(e => new { e.EmployeeId, e.Status })
            .ToListAsync(ct);

        var mode = (copyMode ?? "all").Trim().ToLowerInvariant();
        var employeeIds = (mode switch
        {
            "incomplete" => sourceRows
                .GroupBy(x => x.EmployeeId)
                .Where(g => !g.Any(x => string.Equals(x.Status, "Completed", StringComparison.OrdinalIgnoreCase)))
                .Select(g => g.Key),
            "completed" => sourceRows
                .Where(x => string.Equals(x.Status, "Completed", StringComparison.OrdinalIgnoreCase))
                .Select(x => x.EmployeeId),
            _ => sourceRows.Select(x => x.EmployeeId)
        }).Distinct().ToList();

        if (employeeIds.Count == 0)
        {
            Message = Loc.T("All matching employees from v{0} are already pre-assigned to Draft v{1}.", sourceVersion.VersionNo, draftVersion.VersionNo);
            return RedirectToPage(new { courseId, versionId, roleDashboard });
        }

        var stageResult = await StagePreAssignmentsAsync(
            course,
            draftVersion,
            companyId.Value,
            employeeIds,
            dueDaysOverride,
            explicitDueDate,
            auditActionName: "copy_pre_assign_from_version",
            sourceVersionNo: sourceVersion.VersionNo,
            ct);

        if (!stageResult.Succeeded)
        {
            ErrorMessage = stageResult.Message;
        }
        else
        {
            Message = stageResult.Message;
        }

        return RedirectToPage(new { courseId, versionId, roleDashboard });
    }

    public async Task<IActionResult> OnPostRemovePreAssignmentAsync(
        long courseId,
        long versionId,
        long preAssignmentId,
        string? roleDashboard,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        if (assignAccess is null || (!assignAccess.CanDelete && !assignAccess.CanCreate)) return Forbid();

        var preAssign = await db.CourseVersionPreAssignments
            .Include(p => p.Employee)
            .Include(p => p.Course)
            .Include(p => p.Version)
            .FirstOrDefaultAsync(p =>
                p.Id == preAssignmentId &&
                p.CourseId == courseId &&
                p.CourseVersionId == versionId &&
                p.CompanyId == companyId.Value &&
                p.DeletedAt == null, ct);

        if (preAssign is null)
        {
            ErrorMessage = Loc.T("Pre-assignment record not found.");
            return RedirectToPage(new { courseId, versionId, roleDashboard });
        }

        if (preAssign.Course?.CompanyId == null && !await courseAccess.IsAuthorizedPlatformManagerAsync(User, ct))
        {
            return Forbid();
        }

        var now = DateTimeOffset.UtcNow;
        preAssign.DeletedAt = now;
        preAssign.UpdatedAt = now;

        var empName = preAssign.Employee?.FullName ?? $"EMP-{preAssign.EmployeeId}";
        var versionNo = preAssign.Version?.VersionNo ?? 1;

        audit.Record(
            "CourseVersionPreAssignment",
            AuditAction.Delete,
            preAssign.Id,
            $"Removed pre-assignment for {empName} from '{preAssign.Course?.Title ?? "Course"}' (Draft v{versionNo})",
            new
            {
                action = "remove_pre_assign",
                preAssignmentId = preAssign.Id,
                courseId = preAssign.CourseId,
                versionId = preAssign.CourseVersionId,
                versionNo,
                employeeId = preAssign.EmployeeId,
                companyId = companyId.Value
            }
        );

        await db.SaveChangesAsync(ct);
        Message = Loc.T("Removed {0} from Draft v{1} pre-assignment queue.", empName, versionNo);
        return RedirectToPage(new { courseId, versionId, roleDashboard });
    }

    public async Task<IActionResult> OnPostClearPreAssignmentsAsync(
        long courseId,
        long versionId,
        string? roleDashboard,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        if (assignAccess is null || (!assignAccess.CanDelete && !assignAccess.CanCreate)) return Forbid();

        var (course, draftVersion, error) = await ValidateDraftVersionForPreAssignAsync(courseId, versionId, companyId.Value, ct);
        if (error is not null || course is null || draftVersion is null)
        {
            ErrorMessage = error;
            return RedirectToPage(new { courseId, versionId, roleDashboard });
        }

        var activeRows = await db.CourseVersionPreAssignments
            .Where(p => p.CourseId == courseId
                && p.CourseVersionId == draftVersion.Id
                && p.CompanyId == companyId.Value
                && p.DeletedAt == null)
            .ToListAsync(ct);

        if (activeRows.Count == 0)
        {
            Message = Loc.T("Pre-assignment queue for Draft v{0} is already empty.", draftVersion.VersionNo);
            return RedirectToPage(new { courseId, versionId, roleDashboard });
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var row in activeRows)
        {
            row.DeletedAt = now;
            row.UpdatedAt = now;
        }

        audit.Record(
            "CourseVersionPreAssignment",
            AuditAction.Delete,
            draftVersion.Id,
            $"Cleared {activeRows.Count} pre-assignment(s) from '{course.Title}' (Draft v{draftVersion.VersionNo})",
            new
            {
                action = "clear_pre_assign",
                courseId = course.Id,
                versionId = draftVersion.Id,
                versionNo = draftVersion.VersionNo,
                clearedCount = activeRows.Count,
                companyId = companyId.Value
            }
        );

        await db.SaveChangesAsync(ct);
        Message = Loc.T("Cleared {0} pre-assignment(s) from Draft v{1}.", activeRows.Count, draftVersion.VersionNo);
        return RedirectToPage(new { courseId, versionId, roleDashboard });
    }

    private async Task<(Course? Course, CourseVersion? DraftVersion, string? Error)> ValidateDraftVersionForPreAssignAsync(
        long courseId,
        long versionId,
        long companyId,
        CancellationToken ct)
    {
        var course = await db.Courses
            .AsNoTracking()
            .Include(c => c.Versions.Where(v => v.DeletedAt == null))
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null || course.CompanyId != companyId)
        {
            return (null, null, Loc.T("Pre-assignment is only available for courses owned by your active company."));
        }

        var targetVersion = course.Versions.FirstOrDefault(v => v.Id == versionId && v.DeletedAt == null);
        if (targetVersion is null)
        {
            return (course, null, Loc.T("Target draft version not found."));
        }

        var isDraft = string.Equals(targetVersion.Status, "Draft", StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetVersion.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase);
        if (!isDraft)
        {
            return (course, null, Loc.T("Pre-assignment only applies to Draft or Pending Approval course versions. Use direct assignment for Published versions."));
        }

        return (course, targetVersion, null);
    }

    private async Task<(bool Succeeded, string Message)> StagePreAssignmentsAsync(
        Course course,
        CourseVersion draftVersion,
        long companyId,
        List<long> employeeIds,
        int? dueDaysOverride,
        DateOnly? explicitDueDate,
        string auditActionName,
        int? sourceVersionNo,
        CancellationToken ct)
    {
        if (dueDaysOverride.HasValue && (dueDaysOverride.Value < 1 || dueDaysOverride.Value > 365))
        {
            return (false, Loc.T("Due window must be between 1 and 365 days."));
        }

        var distinctEmpIds = employeeIds.Where(id => id > 0).Distinct().ToList();
        if (distinctEmpIds.Count == 0)
        {
            return (false, Loc.T("Please select at least one employee to pre-assign."));
        }

        var validEmployees = await db.Employees
            .AsNoTracking()
            .Where(e => distinctEmpIds.Contains(e.Id) && e.CompanyId == companyId && e.DeletedAt == null && e.IsActive)
            .Select(e => new { e.Id, e.FullName })
            .ToListAsync(ct);

        if (validEmployees.Count != distinctEmpIds.Count)
        {
            return (false, Loc.T("All selected employees must belong to the active company."));
        }

        var existingEmpIds = await db.CourseVersionPreAssignments
            .AsNoTracking()
            .Where(p => p.CourseVersionId == draftVersion.Id && p.DeletedAt == null)
            .Select(p => p.EmployeeId)
            .ToHashSetAsync(ct);

        var toAdd = validEmployees.Where(e => !existingEmpIds.Contains(e.Id)).ToList();
        if (toAdd.Count == 0)
        {
            var alreadyMsg = sourceVersionNo.HasValue
                ? Loc.T("All matching employees from v{0} are already pre-assigned to Draft v{1}.", sourceVersionNo.Value, draftVersion.VersionNo)
                : Loc.T("Selected employees are already pre-assigned to Draft v{0}.", draftVersion.VersionNo);
            return (true, alreadyMsg);
        }

        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorUserId);
        var now = DateTimeOffset.UtcNow;
        var effectiveDueDays = explicitDueDate.HasValue ? null : dueDaysOverride;

        foreach (var emp in toAdd)
        {
            db.CourseVersionPreAssignments.Add(new CourseVersionPreAssignment
            {
                CompanyId = companyId,
                CourseId = course.Id,
                CourseVersionId = draftVersion.Id,
                EmployeeId = emp.Id,
                DueDaysOverride = effectiveDueDays,
                ExplicitDueDate = explicitDueDate,
                AssignedByUserId = actorUserId > 0 ? actorUserId : null,
                CreatedAt = now
            });
        }

        audit.Record(
            "CourseVersionPreAssignment",
            AuditAction.Create,
            draftVersion.Id,
            sourceVersionNo.HasValue
                ? $"Pre-assigned {toAdd.Count} learner(s) from v{sourceVersionNo.Value} to '{course.Title}' (Draft v{draftVersion.VersionNo})"
                : $"Pre-assigned {toAdd.Count} learner(s) to '{course.Title}' (Draft v{draftVersion.VersionNo})",
            new
            {
                action = auditActionName,
                courseId = course.Id,
                versionId = draftVersion.Id,
                versionNo = draftVersion.VersionNo,
                sourceVersionNo,
                addedCount = toAdd.Count,
                dueDaysOverride = effectiveDueDays,
                explicitDueDate = explicitDueDate?.ToString("yyyy-MM-dd"),
                companyId
            }
        );

        await db.SaveChangesAsync(ct);

        var successMsg = sourceVersionNo.HasValue
            ? Loc.T("Pre-assigned {0} learner(s) from v{1} to Draft v{2}. They will be enrolled automatically when v{2} is published.", toAdd.Count, sourceVersionNo.Value, draftVersion.VersionNo)
            : Loc.T("Pre-assigned {0} employee(s) to Draft v{1}. They will be enrolled automatically when v{1} is published.", toAdd.Count, draftVersion.VersionNo);

        return (true, successMsg);
    }

    public async Task<IActionResult> OnPostAssignAsync(
        long courseId,
        List<long> selectedEmployeeIds,
        int? dueDaysOverride,
        DateOnly? explicitDueDate,
        string? roleDashboard,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        if (assignAccess is null || !assignAccess.CanCreate) return Forbid();

        if (selectedEmployeeIds == null || selectedEmployeeIds.Count == 0)
        {
            ErrorMessage = Loc.T("Please select at least one employee to assign.");
            return RedirectToPage(new { courseId, roleDashboard });
        }

        var explicitDueUtc = await ResolveExplicitDueUtcAsync(companyId.Value, explicitDueDate, ct);

        var publishedVersionId = await db.CourseVersions
            .AsNoTracking()
            .Where(v => v.CourseId == courseId && v.Status == "Published" && v.DeletedAt == null)
            .OrderByDescending(v => v.VersionNo)
            .Select(v => (long?)v.Id)
            .FirstOrDefaultAsync(ct);

        var result = await courseAccess.AssignEmployeesAsync(
            courseId,
            selectedEmployeeIds,
            User,
            publishedVersionId,
            dueDaysOverride,
            explicitDueUtc,
            ct
        );

        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
        }
        else if (result.AssignedCount == 0)
        {
            Message = result.Message;
        }
        else
        {
            Message = result.Message;
        }

        return RedirectToPage(new { courseId, roleDashboard });
    }

    public async Task<IActionResult> OnPostUnassignAsync(
        long courseId,
        long enrollmentId,
        string? roleDashboard,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        if (assignAccess is null || !assignAccess.CanDelete) return Forbid();

        var enr = await db.CourseEnrollments
            .Include(e => e.Employee)
            .Include(e => e.Course)
            .FirstOrDefaultAsync(e =>
                e.Id == enrollmentId &&
                e.CourseId == courseId &&
                e.CompanyId == companyId.Value &&
                e.DeletedAt == null, ct);

        if (enr is null)
        {
            ErrorMessage = Loc.T("Enrollment record not found.");
            return RedirectToPage(new { courseId, roleDashboard });
        }

        if (string.Equals(enr.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            ErrorMessage = Loc.T("Completed enrollments cannot be unassigned so learner history and certificates remain intact.");
            return RedirectToPage(new { courseId, roleDashboard });
        }

        var now = DateTimeOffset.UtcNow;
        enr.RemovedByHr = true;
        enr.RemovalReason = "Unassigned by HR";
        enr.UpdatedAt = now;

        audit.Record(
            "CourseEnrollment",
            AuditAction.Update,
            enr.Id,
            $"Unassigned {enr.Employee?.FullName ?? $"EMP-{enr.EmployeeId}"} from '{enr.Course?.Title ?? "Course"}'",
            new
            {
                action = "unassign",
                enrollmentId = enr.Id,
                courseId = enr.CourseId,
                employeeId = enr.EmployeeId,
                versionId = enr.CourseVersionId,
                companyId = companyId.Value
            }
        );

        await db.SaveChangesAsync(ct);
        Message = Loc.T("Removed {0} from the course roster.", enr.Employee?.FullName ?? $"EMP-{enr.EmployeeId}");
        return RedirectToPage(new { courseId, roleDashboard });
    }

    public async Task<IActionResult> OnPostCopyFromPreviousVersionAsync(
        long courseId,
        long sourceVersionId,
        string? copyMode,
        int? dueDaysOverride,
        DateOnly? explicitDueDate,
        string? roleDashboard,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        if (assignAccess is null || !assignAccess.CanCreate) return Forbid();

        var course = await db.Courses
            .AsNoTracking()
            .Include(c => c.Versions.Where(v => v.DeletedAt == null))
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null || (course.CompanyId.HasValue && course.CompanyId.Value != companyId.Value))
        {
            ErrorMessage = Loc.T("Course not found.");
            return RedirectToPage(new { courseId, roleDashboard });
        }

        var latestPublished = course.LatestPublishedVersion;
        var sourceVersion = course.Versions.FirstOrDefault(v => v.Id == sourceVersionId && v.DeletedAt == null);
        if (latestPublished is null || sourceVersion is null || sourceVersion.Id == latestPublished.Id)
        {
            ErrorMessage = Loc.T("No previous course version available to copy assignments from.");
            return RedirectToPage(new { courseId, roleDashboard });
        }

        var mode = (copyMode ?? "all").Trim().ToLowerInvariant();
        var alreadyOnTargetEmpIds = await db.CourseEnrollments
            .AsNoTracking()
            .Where(e => e.CourseId == courseId
                && e.CompanyId == companyId.Value
                && e.CourseVersionId == latestPublished.Id
                && e.DeletedAt == null
                && !e.RemovedByHr)
            .Select(e => e.EmployeeId)
            .ToHashSetAsync(ct);

        var sourceRows = await db.CourseEnrollments
            .AsNoTracking()
            .Where(e => e.CourseId == courseId
                && e.CompanyId == companyId.Value
                && e.DeletedAt == null
                && !e.RemovedByHr
                && (e.CourseVersionId == sourceVersion.Id || (sourceVersion.VersionNo == 1 && e.CourseVersionId == null))
                && e.Employee != null
                && e.Employee.DeletedAt == null
                && e.Employee.IsActive)
            .Select(e => new { e.EmployeeId, e.Status })
            .ToListAsync(ct);

        IEnumerable<long> filteredIds = mode switch
        {
            "incomplete" => sourceRows
                .GroupBy(x => x.EmployeeId)
                .Where(g => !g.Any(x => string.Equals(x.Status, "Completed", StringComparison.OrdinalIgnoreCase)))
                .Select(g => g.Key),
            "completed" => sourceRows
                .Where(x => string.Equals(x.Status, "Completed", StringComparison.OrdinalIgnoreCase))
                .Select(x => x.EmployeeId),
            _ => sourceRows.Select(x => x.EmployeeId)
        };

        var employeeIds = filteredIds
            .Where(empId => !alreadyOnTargetEmpIds.Contains(empId))
            .Distinct()
            .ToList();

        if (employeeIds.Count == 0)
        {
            Message = Loc.T("All matching employees from v{0} are already assigned to v{1}.", sourceVersion.VersionNo, latestPublished.VersionNo);
            return RedirectToPage(new { courseId, roleDashboard });
        }

        var explicitDueUtc = await ResolveExplicitDueUtcAsync(companyId.Value, explicitDueDate, ct);
        var result = await courseAccess.AssignEmployeesAsync(
            courseId,
            employeeIds,
            User,
            latestPublished.Id,
            dueDaysOverride,
            explicitDueUtc,
            ct
        );

        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
        }
        else
        {
            Message = Loc.T("Copied {0} assignment(s) from v{1} to v{2}.", result.AssignedCount, sourceVersion.VersionNo, latestPublished.VersionNo);
        }

        return RedirectToPage(new { courseId, roleDashboard });
    }

    private async Task<DateTimeOffset?> ResolveExplicitDueUtcAsync(long companyId, DateOnly? explicitDueDate, CancellationToken ct)
    {
        if (!explicitDueDate.HasValue) return null;
        var tzId = await db.Companies.AsNoTracking()
            .Where(c => c.Id == companyId && c.DeletedAt == null)
            .Select(c => c.Timezone)
            .SingleOrDefaultAsync(ct);
        var zone = CompanyTimeService.Resolve(tzId);
        return CourseVersionService.ToEndOfDayUtc(explicitDueDate.Value, zone);
    }

    public async Task<IActionResult> OnPostMoveToLatestVersionAsync(
        long courseId,
        string? roleDashboard,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        if (assignAccess is null || !assignAccess.CanEdit) return Forbid();

        var result = await _versionService.MoveInProgressLearnersToLatestVersionAsync(courseId, User, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
        }
        else
        {
            Message = result.Message;
        }

        return RedirectToPage(new { courseId, roleDashboard });
    }

    public async Task<IActionResult> OnPostUpdateAudienceRulesAsync(
        long courseId,
        string targetAudienceType,
        List<long> selectedDepartmentIds,
        bool autoEnroll,
        int? dueDays,
        string? roleDashboard,
        CancellationToken ct = default,
        long? versionId = null)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        if (assignAccess is null || !assignAccess.CanEdit) return Forbid();

        var course = await db.Courses
            .Include(c => c.TargetDepartments)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null || course.CompanyId != companyId.Value)
        {
            ErrorMessage = Loc.T("Audience visibility settings can only be changed on company-owned courses.");
            return RedirectToPage(new { courseId, roleDashboard });
        }

        var normalizedType = (targetAudienceType ?? "ASSIGNED_ONLY").Trim().ToUpperInvariant() switch
        {
            "ALL" => "ALL",
            "DEPARTMENT" => "DEPARTMENT",
            _ => "ASSIGNED_ONLY"
        };

        if (normalizedType == "DEPARTMENT")
        {
            var distinctDepts = (selectedDepartmentIds ?? []).Distinct().ToList();
            if (distinctDepts.Count == 0)
            {
                ErrorMessage = Loc.T("At least one department must be selected when visibility is set to By Department.");
                return RedirectToPage(new { courseId, roleDashboard });
            }

            var validDeptsCount = await db.Departments
                .CountAsync(d => d.CompanyId == companyId.Value && d.DeletedAt == null && distinctDepts.Contains(d.Id), ct);

            if (validDeptsCount != distinctDepts.Count)
            {
                ErrorMessage = Loc.T("All selected departments must belong to the active company.");
                return RedirectToPage(new { courseId, roleDashboard });
            }
        }

        if (dueDays.HasValue && (dueDays.Value < 1 || dueDays.Value > 365))
        {
            ErrorMessage = Loc.T("Due window must be between 1 and 365 days.");
            return RedirectToPage(new { courseId, roleDashboard });
        }

        var now = DateTimeOffset.UtcNow;
        course.TargetAudienceType = normalizedType;
        course.AutoEnroll = normalizedType != "ASSIGNED_ONLY" && autoEnroll;
        course.DueDays = dueDays;
        course.UpdatedAt = now;

        // Sync target departments
        var targetDeptSet = normalizedType == "DEPARTMENT"
            ? (selectedDepartmentIds ?? []).Distinct().ToHashSet()
            : new HashSet<long>();

        foreach (var existing in course.TargetDepartments)
        {
            if (targetDeptSet.Contains(existing.DepartmentId))
            {
                existing.DeletedAt = null;
                targetDeptSet.Remove(existing.DepartmentId);
            }
            else if (existing.DeletedAt == null)
            {
                existing.DeletedAt = now;
            }
        }

        foreach (var deptId in targetDeptSet)
        {
            db.CourseTargetDepartments.Add(new CourseTargetDepartment
            {
                CourseId = course.Id,
                DepartmentId = deptId,
                CreatedAt = now
            });
        }

        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorUserId);
        course.UpdatedBy = actorUserId > 0 ? actorUserId : null;

        audit.Record(
            "Course",
            AuditAction.Update,
            course.Id,
            $"Updated catalogue visibility & auto-enroll rules for '{course.Title}' ({normalizedType}, AutoEnroll: {course.AutoEnroll})",
            new
            {
                action = "update_audience_rules",
                courseId = course.Id,
                targetAudienceType = normalizedType,
                autoEnroll = course.AutoEnroll,
                dueDays = course.DueDays,
                companyId = companyId.Value
            }
        );

        await db.SaveChangesAsync(ct);

        var syncedCount = 0;
        if (string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase) && course.AutoEnroll)
        {
            syncedCount = await courseAccess.AutoEnrollCourseAsync(course.Id, ct);
        }

        Message = syncedCount > 0
            ? Loc.T("Visibility rules updated and {0} eligible employee(s) auto-enrolled.", syncedCount)
            : Loc.T("Visibility and auto-enroll rules updated.");

        return RedirectToPage(new { courseId, versionId, roleDashboard });
    }

    public async Task<IActionResult> OnPostSyncEligibleAsync(
        long courseId,
        string? roleDashboard,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        if (assignAccess is null || !assignAccess.CanCreate) return Forbid();

        var course = await db.Courses.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);
        if (course is null) return NotFound();
        if (course.CompanyId != companyId && (course.CompanyId.HasValue ||
            !await courseAccess.IsAuthorizedPlatformManagerAsync(User, ct))) return Forbid();

        var synced = await courseAccess.AutoEnrollCourseAsync(courseId, ct);
        Message = synced > 0
            ? Loc.T("Synchronized and enrolled {0} eligible employee(s).", synced)
            : Loc.T("All eligible employees are already enrolled or the course is not currently open for auto-enrollment.");

        return RedirectToPage(new { courseId, roleDashboard });
    }
}
