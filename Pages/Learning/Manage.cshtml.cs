using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class ManageModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    IHrmsAuditWriter audit,
    ICourseAccessService? courseAccess = null,
    ICourseVersionService? versionService = null,
    ICompanyTimeService? companyTime = null) : PageModel
{
    private readonly ICourseAccessService _courseAccess = courseAccess ?? new CourseAccessService(db, navigation, companyContext, audit);
    private readonly ICourseVersionService _versionService = versionService ?? new CourseVersionService(db, navigation, companyContext, audit, courseAccess: courseAccess ?? new CourseAccessService(db, navigation, companyContext, audit));
    private readonly ICompanyTimeService _companyTime = companyTime ?? new CompanyTimeService(db, companyContext);

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
    public bool CanAssignUsers { get; private set; }
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanDelete { get; private set; }

    public string CurrentTab { get; private set; } = "courses";
    public long? SelectedCourseId { get; private set; }
    public string? StatusFilter { get; private set; }
    public string? SearchQuery { get; private set; }
    public int ArchivedCoursesCount { get; private set; }
    public bool ViewingArchived => string.Equals(StatusFilter, "Archived", StringComparison.OrdinalIgnoreCase);

    public List<AdminCourseView> AdminCourses { get; private set; } = new();
    public List<AdminCourseView> DisplayRows { get; private set; } = new();
    public List<EmployeeOption> AvailableEmployees { get; private set; } = new();
    public List<CompanyCourseReportItem> CourseReports { get; private set; } = new();
    public List<CompanyLearnerProgressItem> LearnerProgress { get; private set; } = new();

    public int TotalCourses { get; private set; }
    public int PublishedCourses { get; private set; }
    public int DraftCourses { get; private set; }
    public int TotalEnrollments { get; private set; }

    public int ReportTotalEligible => CourseReports.Sum(r => r.EligibleStaff);
    public int ReportTotalEnrolled => CourseReports.Sum(r => r.EnrolledCount);
    public int ReportInProgress => CourseReports.Sum(r => r.InProgressCount);
    public int ReportCompleted => CourseReports.Sum(r => r.CompletedCount);
    public int ReportOverdue => CourseReports.Sum(r => r.OverdueCount);
    public int ReportCompletionRate => ReportTotalEnrolled > 0 ? (int)Math.Round((double)ReportCompleted / ReportTotalEnrolled * 100) : 0;

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed record EmployeeOption(long Id, string FullName, string? EmployeeNo, string? DepartmentCode);

    public sealed record CompanyCourseReportItem(
        long CourseId,
        string CourseTitle,
        string TargetAudienceType,
        string AudienceSummary,
        int EligibleStaff,
        int EnrolledCount,
        int InProgressCount,
        int CompletedCount,
        int OverdueCount,
        int CompletionRate
    );

    public sealed record CompanyLearnerProgressItem(
        long EnrollmentId,
        long EmployeeId,
        string EmployeeNo,
        string FullName,
        string? DepartmentName,
        long CourseId,
        string CourseTitle,
        string Status,
        int ProgressPercentage,
        int? QuizScore,
        DateTimeOffset EnrolledAt,
        DateTimeOffset? DueDate,
        DateTimeOffset? CompletionDate,
        bool IsOverdue,
        string? CertificateCode,
        long? CertificateId
    );

    public sealed record AdminCourseView(
        long Id,
        string Title,
        string? Category,
        string Status,
        bool IsMandatory,
        string TrainingType,
        int ModulesCount,
        bool HasQuiz,
        int EnrollmentsCount,
        DateTimeOffset CreatedAt,
        string TargetAudienceType,
        string AudienceSummary,
        bool AutoEnroll,
        bool IsShared,
        long? CompanyId,
        string? EnrolmentMode = null,
        bool CanAssignStaff = false,
        int ActiveVersionNo = 1,
        bool HasDraftVersion = false,
        DateOnly? AvailableFrom = null,
        DateOnly? AvailableUntil = null,
        CourseAvailabilityState AvailabilityState = CourseAvailabilityState.Draft,
        int? QuizQuestionsToDraw = null,
        int QuizBankCount = 0,
        bool CanUnpublish = true,
        bool IsArchived = false,
        DateTimeOffset? ArchivedAt = null,
        int PreviousCompletedCount = 0,
        long? ActiveVersionId = null,
        bool IsDraftRevisionRow = false,
        DraftRevisionInfo? DraftRevision = null,
        int PreAssignedCount = 0
    );

    public sealed record DraftRevisionInfo(
        long VersionId,
        int VersionNo,
        string Status,
        int ModulesCount,
        bool HasQuiz,
        int? QuizQuestionsToDraw,
        int QuizBankCount,
        DateOnly? AvailableFrom,
        DateOnly? AvailableUntil,
        CourseAvailabilityState AvailabilityState,
        int PreAssignedCount = 0,
        string? Title = null,
        string? Category = null,
        bool? IsMandatory = null,
        string? TrainingType = null
    );

    public async Task<IActionResult> OnGetAsync(
        string? roleDashboard,
        string? tab = null,
        long? courseId = null,
        string? status = null,
        string? q = null,
        CancellationToken ct = default)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null) return Forbid();

        CanCreate = access.CanCreate;
        CanEdit = access.CanEdit;
        CanDelete = access.CanDelete;
        CanManage = access.CanCreate || access.CanEdit;
        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        CanAssignUsers = assignAccess is not null;

        CurrentTab = string.Equals(tab, "report", StringComparison.OrdinalIgnoreCase) ? "report" : "courses";
        SelectedCourseId = courseId;
        StatusFilter = status;
        SearchQuery = q;

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        // B.4: CourseEdit and Manage must load courses filtered by company.
        // Shared courses (CompanyId NULL) are visible as read-only if Published and available to active company.
        var activeCoursesQuery = db.Courses
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && (
                c.CompanyId == companyId.Value ||
                (c.CompanyId == null && c.Status == "Published" && (
                    c.AudienceScope == "ALL" ||
                    c.AudienceCompanies.Any(ac => ac.CompanyId == companyId.Value && ac.DeletedAt == null)
                ))
            ))
            .OrderByDescending(c => c.CreatedAt);

        var courses = CurrentTab == "report"
            ? await LoadCourseReportProjectionsAsync(activeCoursesQuery, companyId.Value, ct)
            : await LoadCourseSummaryProjectionsAsync(activeCoursesQuery, companyId.Value, ct);

        var today = await _companyTime.GetTodayForCompanyAsync(companyId.Value, ct);

        var allAdminCourses = courses
            .Select(c => BuildAdminCourseView(c, companyId.Value, today))
            .ToList();

        TotalCourses = allAdminCourses.Count;
        PublishedCourses = allAdminCourses.Count(c => string.Equals(c.Status, "Published", StringComparison.OrdinalIgnoreCase));
        DraftCourses = allAdminCourses.Count(c =>
            string.Equals(c.Status, "Draft", StringComparison.OrdinalIgnoreCase)
            || c.HasDraftVersion);
        TotalEnrollments = allAdminCourses.Sum(c => c.EnrollmentsCount);
        ArchivedCoursesCount = await db.Courses
            .AsNoTracking()
            .CountAsync(c => c.DeletedAt != null && c.CompanyId == companyId.Value, ct);

        if (ViewingArchived)
        {
            var archivedCourses = await LoadCourseSummaryProjectionsAsync(
                db.Courses
                    .AsNoTracking()
                    .Where(c => c.DeletedAt != null && c.CompanyId == companyId.Value)
                    .OrderByDescending(c => c.DeletedAt),
                companyId.Value,
                ct);

            IEnumerable<AdminCourseView> filteredArchived = archivedCourses
                .Select(c => BuildAdminCourseView(c, companyId.Value, today));

            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                var term = SearchQuery.Trim();
                filteredArchived = filteredArchived.Where(c => MatchesSearch(c, term));
            }

            AdminCourses = filteredArchived.ToList();
            DisplayRows = AdminCourses;
        }
        else
        {
            IEnumerable<AdminCourseView> filteredCourses = allAdminCourses;
            if (!string.IsNullOrWhiteSpace(StatusFilter))
            {
                var st = StatusFilter.Trim();
                filteredCourses = st.ToUpperInvariant() switch
                {
                    "PUBLISHED" => filteredCourses.Where(c => string.Equals(c.Status, "Published", StringComparison.OrdinalIgnoreCase)),
                    "DRAFT" => filteredCourses.Where(c => string.Equals(c.Status, "Draft", StringComparison.OrdinalIgnoreCase)),
                    "SCHEDULED" => filteredCourses.Where(c => c.AvailabilityState == CourseAvailabilityState.Scheduled),
                    "EXPIRED" => filteredCourses.Where(c => c.AvailabilityState == CourseAvailabilityState.Expired),
                    _ => filteredCourses
                };
            }

            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                var term = SearchQuery.Trim();
                filteredCourses = filteredCourses.Where(c => MatchesSearch(c, term));
            }

            AdminCourses = filteredCourses.ToList();

            var expandedRows = new List<AdminCourseView>(allAdminCourses.Count);
            foreach (var item in allAdminCourses)
            {
                expandedRows.Add(item);
                if (item.DraftRevision is { } d)
                {
                    expandedRows.Add(item with
                    {
                        Title = !string.IsNullOrWhiteSpace(d.Title) ? d.Title : item.Title,
                        Category = !string.IsNullOrWhiteSpace(d.Title) ? d.Category : item.Category,
                        IsMandatory = d.IsMandatory ?? item.IsMandatory,
                        TrainingType = !string.IsNullOrWhiteSpace(d.TrainingType) ? d.TrainingType : item.TrainingType,
                        Status = d.Status,
                        ActiveVersionNo = d.VersionNo,
                        ActiveVersionId = d.VersionId,
                        ModulesCount = d.ModulesCount,
                        HasQuiz = d.HasQuiz,
                        QuizQuestionsToDraw = d.QuizQuestionsToDraw,
                        QuizBankCount = d.QuizBankCount,
                        AvailableFrom = d.AvailableFrom,
                        AvailableUntil = d.AvailableUntil,
                        AvailabilityState = d.AvailabilityState,
                        EnrollmentsCount = 0,
                        PreviousCompletedCount = 0,
                        PreAssignedCount = d.PreAssignedCount,
                        HasDraftVersion = false,
                        CanUnpublish = false,
                        CanAssignStaff = true,
                        IsDraftRevisionRow = true,
                        DraftRevision = null
                    });
                }
            }

            IEnumerable<AdminCourseView> filteredDisplay = expandedRows;
            if (!string.IsNullOrWhiteSpace(StatusFilter))
            {
                var st = StatusFilter.Trim();
                filteredDisplay = st.ToUpperInvariant() switch
                {
                    "PUBLISHED" => filteredDisplay.Where(c => string.Equals(c.Status, "Published", StringComparison.OrdinalIgnoreCase)),
                    "DRAFT" => filteredDisplay.Where(c =>
                        string.Equals(c.Status, "Draft", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(c.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase)),
                    "SCHEDULED" => filteredDisplay.Where(c => c.AvailabilityState == CourseAvailabilityState.Scheduled),
                    "EXPIRED" => filteredDisplay.Where(c => c.AvailabilityState == CourseAvailabilityState.Expired),
                    _ => filteredDisplay
                };
            }

            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                var term = SearchQuery.Trim();
                filteredDisplay = filteredDisplay.Where(c => MatchesSearch(c, term));
            }

            DisplayRows = filteredDisplay.ToList();
        }

        if (CurrentTab == "report")
        {
            var activeEmployees = await db.Employees
                .AsNoTracking()
                .Where(e => e.CompanyId == companyId.Value && e.DeletedAt == null && e.IsActive)
                .Select(e => new { e.Id, e.CompanyId, e.DepartmentId })
                .ToListAsync(ct);

            var now = DateTimeOffset.UtcNow;

            var courseById = courses.ToDictionary(c => c.Id);
            var courseIds = courses.Select(c => c.Id).ToList();
            var rawEnrollments = await db.CourseEnrollments
                .AsNoTracking()
                .AsSplitQuery()
                .Where(e => courseIds.Contains(e.CourseId) && e.CompanyId == companyId.Value && e.DeletedAt == null && !e.RemovedByHr)
                .Select(e => new
                {
                    e.Id,
                    e.EmployeeId,
                    EmployeeNo = e.Employee != null ? e.Employee.EmployeeNo : null,
                    FullName = e.Employee != null ? e.Employee.FullName : null,
                    DepartmentName = e.Employee != null && e.Employee.Department != null ? e.Employee.Department.DepartmentName : null,
                    e.CourseId,
                    e.CourseVersionId,
                    e.Status,
                    e.ProgressPercentage,
                    e.QuizScore,
                    e.EnrolledAt,
                    e.DueDate,
                    e.CompletionDate,
                    ActiveCerts = e.Certificates
                        .Where(c => c.DeletedAt == null && c.SupersededAt == null)
                        .Select(c => new { c.Id, c.CertificateCode })
                        .ToList()
                })
                .ToListAsync(ct);

            var enrollments = rawEnrollments
                .Where(e =>
                {
                    if (!courseById.TryGetValue(e.CourseId, out var crs)) return true;
                    return !CourseVersionService.IsSupersededIncompleteEnrollment(
                        e.Status,
                        e.CourseVersionId,
                        crs.FindVersionDescriptor(e.CourseVersionId),
                        crs.VersionDescriptors);
                })
                .ToList();

            var reportList = new List<CompanyCourseReportItem>();
            foreach (var c in courses)
            {
                int eligibleCount;
                var isShared = c.CompanyId == null;

                if (isShared)
                {
                    var isAll = string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase);
                    var audComp = c.AudienceCompanies.FirstOrDefault(ac => ac.CompanyId == companyId.Value);
                    if (isAll || (audComp != null && audComp.AllDepartments))
                    {
                        eligibleCount = activeEmployees.Count;
                    }
                    else if (audComp != null)
                    {
                        var compDeptIds = c.AudienceDepartments
                            .Where(ad => ad.CompanyId == companyId.Value)
                            .Select(ad => ad.DepartmentId)
                            .ToHashSet();
                        eligibleCount = activeEmployees.Count(e => compDeptIds.Contains(e.DepartmentId));
                    }
                    else
                    {
                        eligibleCount = 0;
                    }
                }
                else
                {
                    var audType = c.TargetAudienceType ?? "ASSIGNED_ONLY";
                    if (audType == "ALL")
                    {
                        eligibleCount = activeEmployees.Count;
                    }
                    else if (audType == "DEPARTMENT")
                    {
                        var deptIds = c.TargetDepartments.Select(td => td.DepartmentId).ToHashSet();
                        eligibleCount = activeEmployees.Count(e => deptIds.Contains(e.DepartmentId));
                    }
                    else if (audType == "INDIVIDUAL")
                    {
                        var empIds = c.TargetEmployeeIds.ToHashSet();
                        eligibleCount = activeEmployees.Count(e => empIds.Contains(e.Id));
                    }
                    else // ASSIGNED_ONLY
                    {
                        eligibleCount = enrollments.Count(e => e.CourseId == c.Id);
                    }
                }

                var courseEnr = enrollments.Where(e => e.CourseId == c.Id).ToList();
                var enrolledCount = courseEnr.Count;
                var completedCount = courseEnr.Count(e => e.Status == "Completed");
                var inProgressCount = courseEnr.Count(e => e.Status != "Completed");
                var overdueCount = courseEnr.Count(e => e.Status != "Completed" && e.DueDate.HasValue && e.DueDate.Value < now);
                var completionRate = enrolledCount > 0 ? (int)Math.Round((double)completedCount / enrolledCount * 100) : 0;

                var audSummary = isShared
                    ? (string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase) ? Loc.T("All Employees (Shared)") : Loc.T("Selected Departments (Shared)"))
                    : (c.TargetAudienceType switch
                    {
                        "ALL" => Loc.T("All Employees"),
                        "DEPARTMENT" => FormatDeptSummary(c.TargetDepartments),
                        "INDIVIDUAL" => Loc.T("{0} Staff", c.TargetEmployeeIds.Count),
                        _ => Loc.T("Assigned Only")
                    });

                reportList.Add(new CompanyCourseReportItem(
                    c.Id,
                    c.Title,
                    isShared ? (c.AudienceScope ?? "ALL") : (c.TargetAudienceType ?? "ALL"),
                    audSummary,
                    eligibleCount,
                    enrolledCount,
                    inProgressCount,
                    completedCount,
                    overdueCount,
                    completionRate
                ));
            }

            if (courseId.HasValue && courseId.Value > 0)
            {
                CourseReports = reportList.Where(r => r.CourseId == courseId.Value).ToList();
            }
            else
            {
                CourseReports = reportList;
            }

            var filteredEnr = enrollments.AsEnumerable();
            if (courseId.HasValue && courseId.Value > 0)
            {
                filteredEnr = filteredEnr.Where(e => e.CourseId == courseId.Value);
            }
            if (!string.IsNullOrWhiteSpace(status))
            {
                if (string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase))
                {
                    filteredEnr = filteredEnr.Where(e => e.Status == "Completed");
                }
                else if (string.Equals(status, "In Progress", StringComparison.OrdinalIgnoreCase))
                {
                    filteredEnr = filteredEnr.Where(e => e.Status != "Completed");
                }
                else if (string.Equals(status, "Overdue", StringComparison.OrdinalIgnoreCase))
                {
                    filteredEnr = filteredEnr.Where(e => e.Status != "Completed" && e.DueDate.HasValue && e.DueDate.Value < now);
                }
            }
            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim();
                filteredEnr = filteredEnr.Where(e =>
                    (e.FullName != null && e.FullName.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                    (e.EmployeeNo != null && e.EmployeeNo.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                    (courseById.TryGetValue(e.CourseId, out var crs) && (
                        crs.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                        crs.ResolveVersionTitle(e.CourseVersionId).Contains(term, StringComparison.OrdinalIgnoreCase)
                    ))
                );
            }

            LearnerProgress = filteredEnr
                .OrderByDescending(e => e.EnrolledAt)
                .Select(e =>
                {
                    var isOverdue = e.Status != "Completed" && e.DueDate.HasValue && e.DueDate.Value < now;
                    var activeCert = e.ActiveCerts.FirstOrDefault();
                    courseById.TryGetValue(e.CourseId, out var crs);

                    return new CompanyLearnerProgressItem(
                        e.Id,
                        e.EmployeeId,
                        e.EmployeeNo ?? $"EMP-{e.EmployeeId}",
                        e.FullName ?? Loc.T("Unknown Employee"),
                        e.DepartmentName,
                        e.CourseId,
                        crs?.ResolveVersionTitle(e.CourseVersionId) ?? Loc.T("Course"),
                        e.Status,
                        e.ProgressPercentage,
                        e.QuizScore,
                        e.EnrolledAt,
                        e.DueDate,
                        e.CompletionDate,
                        isOverdue,
                        activeCert?.CertificateCode,
                        activeCert?.Id
                    );
                })
                .ToList();
        }

        return Page();
    }

    private static string FormatDeptSummary(List<TargetDepartmentProjection> targets)
    {
        if (targets.Count == 0) return Loc.T("No Depts");
        if (targets.Count <= 2)
            return string.Join(", ", targets.Select(d => d.DepartmentCode));
        return Loc.T("{0} Depts", targets.Count);
    }

    public async Task<IActionResult> OnPostTogglePublishAsync(long courseId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null || !access.CanEdit) return Forbid();

        var course = await db.Courses
            .AsSplitQuery()
            .Include(c => c.Versions)
            .Include(c => c.TargetDepartments)
            .Include(c => c.TargetEmployees)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null)
        {
            ErrorMessage = Loc.T("Course not found.");
            return RedirectToPage();
        }

        // B.4: Shared courses (CompanyId NULL) are read-only for company users.
        if (course.CompanyId != companyId.Value)
        {
            ErrorMessage = Loc.T("Shared courses are read-only and cannot be modified by company users.");
            return RedirectToPage();
        }

        var now = DateTimeOffset.UtcNow;

        if (string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase))
        {
            var publishedVer = course.Versions
                .Where(v => v.DeletedAt == null && string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(v => v.VersionNo)
                .FirstOrDefault();

            var hasDraft = course.Versions.Any(v =>
                v.DeletedAt == null &&
                (string.Equals(v.Status, "Draft", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(v.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase)));
            if (hasDraft)
            {
                ErrorMessage = Loc.T("Cannot unpublish '{0}' while a draft version already exists. Edit or publish the draft version instead.", course.Title);
                return RedirectToPage();
            }

            var hasEnrollments = await db.CourseEnrollments
                .AsNoTracking()
                .AnyAsync(e =>
                    e.CourseId == course.Id
                    && e.DeletedAt == null
                    && (!e.RemovedByHr || e.Status == "Completed")
                    && (publishedVer == null || e.CourseVersionId == publishedVer.Id || e.CourseVersionId == null), ct);

            if (hasEnrollments)
            {
                ErrorMessage = Loc.T("Cannot unpublish '{0}' because learners are already enrolled on this version. Create a new version to edit content or quiz, or set an Availability End Date to stop new learners.", course.Title);
                return RedirectToPage();
            }

            course.Status = "Draft";
            course.UpdatedAt = now;
            if (publishedVer is not null)
            {
                publishedVer.Status = "Draft";
                publishedVer.UpdatedAt = now;
            }

            audit.Record(
                "Course",
                AuditAction.Update,
                course.Id,
                $"Unpublished course '{course.Title}' to draft",
                new
                {
                    action = "unpublish",
                    courseTitle = course.Title,
                    isPublished = false,
                    status = course.Status,
                    targetAudience = course.TargetAudienceType,
                    companyId = companyId.Value
                }
            );

            await db.SaveChangesAsync(ct);

            Message = Loc.T("Course '{0}' is now marked as {1}.", course.Title, Loc.T(course.Status));
            return RedirectToPage();
        }
        else
        {
            var draftVer = course.Versions
                .Where(v => v.DeletedAt == null &&
                    (string.Equals(v.Status, "Draft", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(v.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(v => v.VersionNo)
                .FirstOrDefault();

            if (draftVer is null && !course.Versions.Any(v => v.DeletedAt == null))
            {
                draftVer = await _versionService.EnsureDefaultVersionAsync(course.Id, ct);
            }

            if (draftVer is null)
            {
                ErrorMessage = Loc.T("No draft version is available to publish.");
                return RedirectToPage();
            }

            var pubRes = await _versionService.PublishVersionAsync(course.Id, draftVer.Id, User, ct);
            if (!pubRes.Succeeded)
            {
                ErrorMessage = pubRes.Message;
            }
            else
            {
                Message = pubRes.PreAssignedEnrolledCount > 0
                    ? Loc.T("Course '{0}' is now marked as {1}. {2} pre-assigned learner(s) enrolled.", course.Title, Loc.T("Published"), pubRes.PreAssignedEnrolledCount)
                    : Loc.T("Course '{0}' is now marked as {1}.", course.Title, Loc.T("Published"));
            }

            return RedirectToPage();
        }
    }

    public async Task<IActionResult> OnPostPublishVersionAsync(long courseId, long versionId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null || !access.CanEdit) return Forbid();

        var pubRes = await _versionService.PublishVersionAsync(courseId, versionId, User, ct);
        if (!pubRes.Succeeded)
        {
            ErrorMessage = pubRes.Message;
        }
        else
        {
            Message = pubRes.Message;
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDiscardDraftAsync(long courseId, long versionId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null || (!access.CanEdit && !access.CanDelete)) return Forbid();

        var discardRes = await _versionService.DiscardDraftVersionAsync(courseId, versionId, User, ct);
        if (!discardRes.Succeeded)
        {
            ErrorMessage = discardRes.Message;
        }
        else
        {
            Message = discardRes.Message;
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostArchiveAsync(long courseId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null || !access.CanDelete) return Forbid();

        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);
        if (course is null)
        {
            ErrorMessage = Loc.T("Course not found.");
            return RedirectToPage();
        }

        if (course.CompanyId != companyId.Value)
        {
            ErrorMessage = Loc.T("Shared courses cannot be archived by company users.");
            return RedirectToPage();
        }

        course.DeletedAt = DateTimeOffset.UtcNow;
        audit.Record(
            "Course",
            AuditAction.Delete,
            course.Id,
            $"Archived course '{course.Title}'",
            new
            {
                action = "archive",
                courseTitle = course.Title,
                companyId = companyId.Value
            }
        );
        await db.SaveChangesAsync(ct);

        Message = Loc.T("Course '{0}' has been archived.", course.Title);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRestoreAsync(long courseId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null || (!access.CanEdit && !access.CanDelete)) return Forbid();

        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt != null, ct);
        if (course is null)
        {
            ErrorMessage = Loc.T("Archived course not found.");
            return RedirectToPage(new { status = "Archived" });
        }

        if (course.CompanyId != companyId.Value)
        {
            ErrorMessage = Loc.T("Shared courses cannot be restored by company users.");
            return RedirectToPage(new { status = "Archived" });
        }

        course.DeletedAt = null;
        course.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Record(
            "Course",
            AuditAction.Update,
            course.Id,
            $"Restored archived course '{course.Title}'",
            new
            {
                action = "restore",
                courseTitle = course.Title,
                status = course.Status,
                companyId = companyId.Value
            }
        );
        await db.SaveChangesAsync(ct);

        Message = Loc.T("Course '{0}' has been restored.", course.Title);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDuplicateAsync(long courseId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null || !access.CanCreate) return Forbid();

        var source = await db.Courses
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.Versions)
                .ThenInclude(v => v.Modules)
                    .ThenInclude(m => m.Blocks)
            .Include(c => c.Versions)
                .ThenInclude(v => v.Quiz)
                    .ThenInclude(q => q!.Questions)
                        .ThenInclude(q => q.Options)
            .Include(c => c.Quizzes)
                .ThenInclude(q => q.Questions)
                    .ThenInclude(q => q.Options)
            .Include(c => c.Modules)
                .ThenInclude(m => m.Blocks)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (source is null)
        {
            ErrorMessage = Loc.T("Source course not found.");
            return RedirectToPage();
        }

        // Global shared courses cannot be duplicated into company workspaces
        if (source.CompanyId == null)
        {
            ErrorMessage = Loc.T("Global courses cannot be duplicated into company workspaces.");
            return RedirectToPage();
        }

        if (source.CompanyId != companyId.Value)
        {
            ErrorMessage = Loc.T("You can only duplicate courses belonging to your own company.");
            return RedirectToPage();
        }

        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var currentUserId);
        var now = DateTimeOffset.UtcNow;

        var sourceVersion = source.LatestPublishedVersion ?? source.LatestVersion;
        var sourceTitle = sourceVersion is not null ? sourceVersion.ResolveTitle(source) : source.Title;

        var copy = new Course
        {
            CompanyId = companyId.Value,
            Title = $"{sourceTitle} (Copy)",
            Category = sourceVersion is not null ? sourceVersion.ResolveCategory(source) : source.Category,
            Description = sourceVersion is not null ? sourceVersion.ResolveDescription(source) : source.Description,
            Skills = sourceVersion is not null ? sourceVersion.ResolveSkills(source) : source.Skills,
            DurationMinutes = sourceVersion is not null ? sourceVersion.ResolveDurationMinutes(source) : source.DurationMinutes,
            IsMandatory = sourceVersion is not null ? sourceVersion.ResolveIsMandatory(source) : source.IsMandatory,
            TrainingType = sourceVersion is not null ? sourceVersion.ResolveTrainingType(source) : source.TrainingType,
            Status = "Draft",
            ThumbnailUrl = sourceVersion is not null ? sourceVersion.ResolveThumbnailUrl(source) : source.ThumbnailUrl,
            CertificateValidityMonths = sourceVersion is not null ? sourceVersion.ResolveCertificateValidityMonths(source) : source.CertificateValidityMonths,
            TargetAudienceType = "ASSIGNED_ONLY",
            AutoEnroll = false,
            DueDays = source.DueDays,
            CopiedFromCourseId = source.Id,
            CreatedAt = now,
            CreatedBy = currentUserId > 0 ? currentUserId : null
        };

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            db.Courses.Add(copy);
            await db.SaveChangesAsync(ct);

            var v1 = new CourseVersion
            {
                CourseId = copy.Id,
                VersionNo = 1,
                Status = "Draft",
                ChangeNote = $"Duplicated from course '{sourceTitle}'",
                AvailableFrom = sourceVersion?.AvailableFrom,
                AvailableUntil = sourceVersion?.AvailableUntil,
                CreatedAt = now,
                CreatedBy = currentUserId > 0 ? currentUserId : null
            };
            v1.CopyMetadataFrom(copy);
            db.CourseVersions.Add(v1);
            await db.SaveChangesAsync(ct);

            var sourceModules = (sourceVersion != null && sourceVersion.Modules.Any(m => m.DeletedAt == null)
                ? sourceVersion.Modules
                : source.Modules)
                .Where(m => m.DeletedAt == null)
                .OrderBy(m => m.SortOrder)
                .ToList();

            // Copy modules and blocks
            foreach (var sm in sourceModules)
            {
                var modCopy = new CourseModule
                {
                    CourseId = copy.Id,
                    CourseVersionId = v1.Id,
                    Title = sm.Title,
                    DurationMinutes = sm.DurationMinutes,
                    SortOrder = sm.SortOrder,
                    CreatedAt = now
                };
                db.CourseModules.Add(modCopy);
                await db.SaveChangesAsync(ct);

                foreach (var sb in sm.Blocks.Where(b => b.DeletedAt == null).OrderBy(b => b.SortOrder))
                {
                    db.CourseContentBlocks.Add(new CourseContentBlock
                    {
                        ModuleId = modCopy.Id,
                        BlockType = sb.BlockType,
                        Content = sb.Content,
                        SortOrder = sb.SortOrder,
                        CreatedAt = now
                    });
                }
            }

            // Copy quiz if present
            var sourceQuiz = sourceVersion?.Quiz ?? source.LatestPublishedVersion?.Quiz ?? source.LatestVersion?.Quiz ?? source.Quiz ?? source.Quizzes.FirstOrDefault(q => q.DeletedAt == null);
            if (sourceQuiz is not null && sourceQuiz.DeletedAt == null)
            {
                var quizCopy = new CourseQuiz
                {
                    CourseId = copy.Id,
                    CourseVersionId = v1.Id,
                    Title = sourceQuiz.Title,
                    PassingScore = sourceQuiz.PassingScore,
                    DurationMinutes = sourceQuiz.DurationMinutes,
                    MaxAttempts = sourceQuiz.MaxAttempts,
                    RetakeCooldownMinutes = sourceQuiz.RetakeCooldownMinutes,
                    QuestionsToDraw = sourceQuiz.QuestionsToDraw,
                    ShuffleQuestions = sourceQuiz.ShuffleQuestions,
                    ShuffleOptions = sourceQuiz.ShuffleOptions,
                    CreatedAt = now
                };
                db.CourseQuizzes.Add(quizCopy);
                await db.SaveChangesAsync(ct);

                foreach (var sq in sourceQuiz.Questions.Where(q => q.DeletedAt == null).OrderBy(q => q.SortOrder))
                {
                    var qCopy = new QuizQuestion
                    {
                        QuizId = quizCopy.Id,
                        QuestionText = sq.QuestionText,
                        CorrectOptionIndex = sq.CorrectOptionIndex,
                        SortOrder = sq.SortOrder,
                        CreatedAt = now
                    };
                    db.QuizQuestions.Add(qCopy);
                    await db.SaveChangesAsync(ct);

                    foreach (var so in sq.Options.Where(o => o.DeletedAt == null).OrderBy(o => o.OptionIndex))
                    {
                        db.QuizOptions.Add(new QuizOption
                        {
                            QuestionId = qCopy.Id,
                            OptionText = so.OptionText,
                            OptionIndex = so.OptionIndex,
                            CreatedAt = now
                        });
                    }
                }
            }

            audit.Record(
                "Course",
                AuditAction.Create,
                copy.Id,
                $"Duplicated course '{source.Title}' into company workspace as draft '{copy.Title}'",
                new
                {
                    action = "duplicate",
                    sourceCourseId = source.Id,
                    newCourseId = copy.Id,
                    courseTitle = copy.Title,
                    companyId = companyId.Value
                }
            );

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });

        Message = Loc.T("Course '{0}' duplicated into your company as Draft '{1}'.", source.Title, copy.Title);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostAssignStaffAsync(long courseId, List<long> selectedEmployeeIds, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null || (!access.CanCreate && !access.CanEdit)) return Forbid();

        if (selectedEmployeeIds == null || selectedEmployeeIds.Count == 0)
        {
            ErrorMessage = Loc.T("Please select at least one employee to assign.");
            return RedirectToPage();
        }

        var result = await _courseAccess.AssignEmployeesAsync(courseId, selectedEmployeeIds, User, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
            return RedirectToPage();
        }

        Message = Loc.T("Successfully assigned {0} employee(s).", result.AssignedCount);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSyncEnrollmentsAsync(long courseId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var course = await db.Courses
            .AsSplitQuery()
            .Include(c => c.TargetDepartments)
            .Include(c => c.TargetEmployees)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null || (course.CompanyId != null && course.CompanyId != companyId.Value))
        {
            ErrorMessage = Loc.T("Course not found in active company.");
            return RedirectToPage();
        }

        var addedCount = await RunAutoEnrollAsync(course, companyId.Value, ct);
        audit.Record(
            "Course",
            AuditAction.Update,
            course.Id,
            $"Assigned target audience & enrolled {addedCount} employee(s) for course '{course.Title}'",
            new
            {
                action = "assign",
                courseTitle = course.Title,
                targetAudience = course.TargetAudienceType,
                enrolledCount = addedCount,
                companyId = companyId.Value
            }
        );
        await db.SaveChangesAsync(ct);

        Message = addedCount > 0
            ? Loc.T("Successfully assigned and enrolled {0} target employee(s) in '{1}'.", addedCount, course.Title)
            : Loc.T("All targeted employees are already enrolled in '{0}'.", course.Title);

        return RedirectToPage();
    }

    private async Task<int> RunAutoEnrollAsync(Course course, long companyId, CancellationToken ct)
    {
        List<long> targetEmployeeIds = new();

        if (course.TargetAudienceType == "ALL")
        {
            targetEmployeeIds = await db.Employees
                .Where(e => e.CompanyId == companyId && e.DeletedAt == null && e.IsActive)
                .Select(e => e.Id)
                .ToListAsync(ct);
        }
        else if (course.TargetAudienceType == "DEPARTMENT")
        {
            var deptIds = course.TargetDepartments
                .Where(td => td.DeletedAt == null)
                .Select(td => td.DepartmentId)
                .ToList();

            if (deptIds.Count > 0)
            {
                targetEmployeeIds = await db.Employees
                    .Where(e => e.CompanyId == companyId && e.DeletedAt == null && e.IsActive && deptIds.Contains(e.DepartmentId))
                    .Select(e => e.Id)
                    .ToListAsync(ct);
            }
        }
        else if (course.TargetAudienceType == "INDIVIDUAL")
        {
            targetEmployeeIds = course.TargetEmployees
                .Where(te => te.DeletedAt == null)
                .Select(te => te.EmployeeId)
                .ToList();
        }

        if (targetEmployeeIds.Count == 0) return 0;

        var alreadyEnrolled = await db.CourseEnrollments
            .Where(e => e.CourseId == course.Id && targetEmployeeIds.Contains(e.EmployeeId) && (e.DeletedAt == null || e.RemovedByHr))
            .Select(e => e.EmployeeId)
            .ToHashSetAsync(ct);

        var newTargetIds = targetEmployeeIds.Where(id => !alreadyEnrolled.Contains(id)).ToList();
        var dueDate = course.DueDays.HasValue && course.DueDays.Value > 0
            ? (DateTimeOffset?)DateTimeOffset.UtcNow.AddDays(course.DueDays.Value)
            : null;

        var usersByEmp = await db.Users
            .Where(u => newTargetIds.Contains(u.EmployeeId ?? 0) && u.DeletedAt == null)
            .ToDictionaryAsync(u => u.EmployeeId!.Value, u => u.Id, ct);

        var now = DateTimeOffset.UtcNow;
        NotificationEvent? notifEvent = null;
        if (usersByEmp.Count > 0)
        {
            notifEvent = new NotificationEvent
            {
                OperationId = Guid.NewGuid(),
                EntityType = "Course",
                EntityId = course.Id,
                State = "ASSIGNMENT",
                CreatedAt = now,
                Status = "PROCESSED",
                Attempts = 1,
                NextAttemptAt = now
            };
            db.NotificationEvents.Add(notifEvent);
            await db.SaveChangesAsync(ct);
        }

        foreach (var empId in newTargetIds)
        {
            usersByEmp.TryGetValue(empId, out var uid);
            db.CourseEnrollments.Add(new CourseEnrollment
            {
                CompanyId = companyId,
                CourseId = course.Id,
                EmployeeId = empId,
                UserId = uid > 0 ? uid : null,
                Status = "In Progress",
                ProgressPercentage = 0,
                CompletedItemsCsv = "",
                EnrolledAt = now,
                DueDate = dueDate,
                CreatedAt = now
            });

            if (uid > 0 && notifEvent is not null)
            {
                db.NotificationRecipients.Add(new NotificationRecipient
                {
                    EventId = notifEvent.Id,
                    UserId = uid,
                    CompanyId = companyId,
                    Category = "LEARNING",
                    Kind = "ASSIGNMENT",
                    Title = "New Training Course Assigned",
                    Summary = $"You have been assigned to complete the training course '{course.Title}'.",
                    ModuleSlug = "my-training",
                    EntityType = "Course",
                    EntityId = course.Id,
                    State = "ASSIGNMENT",
                    RequiresAction = true,
                    InAppVisible = true,
                    CreatedAt = now
                });
            }
        }

        return newTargetIds.Count;
    }

    private sealed record VersionAdminProjection(
        long Id,
        int VersionNo,
        string Status,
        DateOnly? AvailableFrom,
        DateOnly? AvailableUntil,
        int ModulesCount,
        bool HasQuiz,
        int? QuizQuestionsToDraw,
        int QuizBankCount,
        int PreAssignedCount = 0,
        string? Title = null,
        string? Category = null,
        bool? IsMandatory = null,
        string? TrainingType = null
    )
    {
        public CourseVersionDescriptor ToDescriptor() => new(Id, VersionNo, Status, AvailableFrom, AvailableUntil);
    }

    private sealed record LegacyQuizProjection(
        long? CourseVersionId,
        int? QuestionsToDraw,
        int BankCount
    );

    private sealed record EnrollmentAdminProjection(
        long CompanyId,
        long? CourseVersionId,
        string Status,
        bool RemovedByHr
    );

    private sealed record TargetDepartmentProjection(
        long DepartmentId,
        string DepartmentCode
    );

    private sealed record AudienceCompanyProjection(
        long CompanyId,
        bool AllDepartments
    );

    private sealed record AudienceDepartmentProjection(
        long CompanyId,
        long DepartmentId
    );

    private sealed class CourseAdminProjection
    {
        public long Id { get; init; }
        public string Title { get; init; } = string.Empty;
        public string? Category { get; init; }
        public string Status { get; init; } = string.Empty;
        public bool IsMandatory { get; init; }
        public string TrainingType { get; init; } = "ONLINE";
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset? DeletedAt { get; init; }
        public long? CompanyId { get; init; }
        public string? EnrolmentMode { get; init; }
        public string? AudienceScope { get; init; }
        public string? TargetAudienceType { get; init; }
        public bool AutoEnroll { get; init; }
        public List<VersionAdminProjection> Versions { get; init; } = new();
        public int LegacyModulesCount { get; init; }
        public List<LegacyQuizProjection> LegacyQuizzes { get; init; } = new();
        public List<EnrollmentAdminProjection> Enrollments { get; init; } = new();
        public List<AudienceCompanyProjection> AudienceCompanies { get; init; } = new();
        public List<AudienceDepartmentProjection> AudienceDepartments { get; init; } = new();
        public List<TargetDepartmentProjection> TargetDepartments { get; init; } = new();
        public int TargetEmployeesCount { get; init; }
        public List<long> TargetEmployeeIds { get; init; } = new();

        private List<CourseVersionDescriptor>? _descriptors;
        public List<CourseVersionDescriptor> VersionDescriptors =>
            _descriptors ??= Versions.Select(v => v.ToDescriptor()).ToList();

        public CourseVersionDescriptor? FindVersionDescriptor(long? versionId)
        {
            if (versionId.HasValue)
            {
                return VersionDescriptors.FirstOrDefault(v => v.Id == versionId.Value);
            }
            return VersionDescriptors.FirstOrDefault(v => v.VersionNo == 1);
        }

        public string ResolveVersionTitle(long? versionId)
        {
            var ver = versionId.HasValue
                ? Versions.FirstOrDefault(v => v.Id == versionId.Value)
                : Versions.FirstOrDefault(v => v.VersionNo == 1);
            return ver != null && !string.IsNullOrWhiteSpace(ver.Title) ? ver.Title : Title;
        }
    }

    private static Task<List<CourseAdminProjection>> LoadCourseSummaryProjectionsAsync(IQueryable<Course> query, long companyId, CancellationToken ct) =>
        query
            .AsSplitQuery()
            .Select(c => new CourseAdminProjection
            {
                Id = c.Id,
                Title = c.Title,
                Category = c.Category,
                Status = c.Status,
                IsMandatory = c.IsMandatory,
                TrainingType = c.TrainingType,
                CreatedAt = c.CreatedAt,
                DeletedAt = c.DeletedAt,
                CompanyId = c.CompanyId,
                EnrolmentMode = c.EnrolmentMode,
                AudienceScope = c.AudienceScope,
                TargetAudienceType = c.TargetAudienceType,
                AutoEnroll = c.AutoEnroll,
                Versions = c.Versions
                    .Where(v => v.DeletedAt == null)
                    .OrderByDescending(v => v.VersionNo)
                    .Select(v => new VersionAdminProjection(
                        v.Id,
                        v.VersionNo,
                        v.Status,
                        v.AvailableFrom,
                        v.AvailableUntil,
                        v.Modules.Count(m => m.DeletedAt == null),
                        v.Quiz != null && v.Quiz.DeletedAt == null,
                        v.Quiz != null && v.Quiz.DeletedAt == null ? v.Quiz.QuestionsToDraw : null,
                        v.Quiz != null && v.Quiz.DeletedAt == null ? v.Quiz.Questions.Count(qn => qn.DeletedAt == null) : 0,
                        v.PreAssignments.Count(p => p.DeletedAt == null && p.CompanyId == companyId && p.Employee != null && p.Employee.DeletedAt == null && p.Employee.IsActive),
                        v.Title,
                        v.Category,
                        v.IsMandatory,
                        v.TrainingType
                    ))
                    .ToList(),
                LegacyModulesCount = c.Modules.Count(m => m.DeletedAt == null),
                LegacyQuizzes = c.Quizzes
                    .Where(q => q.DeletedAt == null)
                    .OrderBy(q => q.Id)
                    .Select(q => new LegacyQuizProjection(
                        q.CourseVersionId,
                        q.QuestionsToDraw,
                        q.Questions.Count(qn => qn.DeletedAt == null)
                    ))
                    .ToList(),
                Enrollments = c.Enrollments
                    .Where(e => e.DeletedAt == null)
                    .Select(e => new EnrollmentAdminProjection(e.CompanyId, e.CourseVersionId, e.Status, e.RemovedByHr))
                    .ToList(),
                TargetDepartments = c.TargetDepartments
                    .Where(td => td.DeletedAt == null && td.Department != null)
                    .Select(td => new TargetDepartmentProjection(td.DepartmentId, td.Department!.DepartmentCode))
                    .ToList(),
                TargetEmployeesCount = c.TargetEmployees.Count(te => te.DeletedAt == null)
            })
            .ToListAsync(ct);

    private static Task<List<CourseAdminProjection>> LoadCourseReportProjectionsAsync(IQueryable<Course> query, long companyId, CancellationToken ct) =>
        query
            .AsSplitQuery()
            .Select(c => new CourseAdminProjection
            {
                Id = c.Id,
                Title = c.Title,
                Category = c.Category,
                Status = c.Status,
                IsMandatory = c.IsMandatory,
                TrainingType = c.TrainingType,
                CreatedAt = c.CreatedAt,
                DeletedAt = c.DeletedAt,
                CompanyId = c.CompanyId,
                EnrolmentMode = c.EnrolmentMode,
                AudienceScope = c.AudienceScope,
                TargetAudienceType = c.TargetAudienceType,
                AutoEnroll = c.AutoEnroll,
                Versions = c.Versions
                    .Where(v => v.DeletedAt == null)
                    .OrderByDescending(v => v.VersionNo)
                    .Select(v => new VersionAdminProjection(
                        v.Id,
                        v.VersionNo,
                        v.Status,
                        v.AvailableFrom,
                        v.AvailableUntil,
                        v.Modules.Count(m => m.DeletedAt == null),
                        v.Quiz != null && v.Quiz.DeletedAt == null,
                        v.Quiz != null && v.Quiz.DeletedAt == null ? v.Quiz.QuestionsToDraw : null,
                        v.Quiz != null && v.Quiz.DeletedAt == null ? v.Quiz.Questions.Count(qn => qn.DeletedAt == null) : 0,
                        v.PreAssignments.Count(p => p.DeletedAt == null && p.CompanyId == companyId && p.Employee != null && p.Employee.DeletedAt == null && p.Employee.IsActive),
                        v.Title,
                        v.Category,
                        v.IsMandatory,
                        v.TrainingType
                    ))
                    .ToList(),
                LegacyModulesCount = c.Modules.Count(m => m.DeletedAt == null),
                LegacyQuizzes = c.Quizzes
                    .Where(q => q.DeletedAt == null)
                    .OrderBy(q => q.Id)
                    .Select(q => new LegacyQuizProjection(
                        q.CourseVersionId,
                        q.QuestionsToDraw,
                        q.Questions.Count(qn => qn.DeletedAt == null)
                    ))
                    .ToList(),
                Enrollments = c.Enrollments
                    .Where(e => e.DeletedAt == null)
                    .Select(e => new EnrollmentAdminProjection(e.CompanyId, e.CourseVersionId, e.Status, e.RemovedByHr))
                    .ToList(),
                AudienceCompanies = c.AudienceCompanies
                    .Where(ac => ac.DeletedAt == null)
                    .Select(ac => new AudienceCompanyProjection(ac.CompanyId, ac.AllDepartments))
                    .ToList(),
                AudienceDepartments = c.AudienceDepartments
                    .Where(ad => ad.DeletedAt == null)
                    .Select(ad => new AudienceDepartmentProjection(ad.CompanyId, ad.DepartmentId))
                    .ToList(),
                TargetDepartments = c.TargetDepartments
                    .Where(td => td.DeletedAt == null && td.Department != null)
                    .Select(td => new TargetDepartmentProjection(td.DepartmentId, td.Department!.DepartmentCode))
                    .ToList(),
                TargetEmployeesCount = c.TargetEmployees.Count(te => te.DeletedAt == null),
                TargetEmployeeIds = c.TargetEmployees
                    .Where(te => te.DeletedAt == null)
                    .Select(te => te.EmployeeId)
                    .ToList()
            })
            .ToListAsync(ct);

    private AdminCourseView BuildAdminCourseView(CourseAdminProjection c, long companyId, DateOnly today)
    {
        var isShared = c.CompanyId == null;
        var isArchived = c.DeletedAt.HasValue;
        var mode = c.EnrolmentMode ?? "SELF";
        var audType = isShared ? (c.AudienceScope ?? "ALL") : (c.TargetAudienceType ?? "ASSIGNED_ONLY");
        var audSummary = isShared
            ? (string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase) ? Loc.T("All Group Companies") : Loc.T("Selected Companies"))
            : (audType switch
            {
                "ALL" => Loc.T("All Employees"),
                "DEPARTMENT" => FormatDeptSummary(c.TargetDepartments),
                "INDIVIDUAL" => Loc.T("{0} Staff", c.TargetEmployeesCount),
                _ => Loc.T("Assigned Only")
            });

        var canAssignStaff = isShared
            ? string.Equals(mode, "ASSIGNED_ONLY", StringComparison.OrdinalIgnoreCase)
            : true;

        var versionDescriptors = c.VersionDescriptors;

        var validEnrollments = c.Enrollments
            .Where(e =>
                (c.CompanyId == null ? e.CompanyId == companyId : true) &&
                !e.RemovedByHr &&
                !CourseVersionService.IsSupersededIncompleteEnrollment(
                    e.Status,
                    e.CourseVersionId,
                    c.FindVersionDescriptor(e.CourseVersionId),
                    versionDescriptors))
            .ToList();
        var enrolledCount = validEnrollments.Count(e => CourseVersionService.IsCurrentVersionEnrollment(e.CourseVersionId, versionDescriptors));
        var previousCompletedCount = validEnrollments.Count(e =>
            !CourseVersionService.IsCurrentVersionEnrollment(e.CourseVersionId, versionDescriptors) &&
            string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase));

        var pubVer = c.Versions.FirstOrDefault(v => string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase));
        var latestVer = c.Versions.FirstOrDefault();
        var displayVer = pubVer ?? latestVer;
        var hasDraft = !isShared && c.Versions.Any(v => v.Status == "Draft" || v.Status == "PendingApproval");
        var hasPublishedEnrollments = pubVer != null
            ? c.Enrollments.Any(e =>
                (!e.RemovedByHr || string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase))
                && (e.CourseVersionId == pubVer.Id || e.CourseVersionId == null))
            : c.Enrollments.Any(e =>
                !e.RemovedByHr || string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase));
        var canUnpublish = !isArchived
            && string.Equals(c.Status, "Published", StringComparison.OrdinalIgnoreCase)
            && !hasPublishedEnrollments
            && !hasDraft;

        var modulesCount = displayVer != null
            ? displayVer.ModulesCount
            : c.LegacyModulesCount;

        var hasQuiz = displayVer?.HasQuiz == true;
        int? quizQuestionsToDraw = hasQuiz ? displayVer!.QuizQuestionsToDraw : null;
        int quizBankCount = hasQuiz ? displayVer!.QuizBankCount : 0;

        if (!hasQuiz)
        {
            var fallbackVer = pubVer?.HasQuiz == true
                ? pubVer
                : (latestVer?.HasQuiz == true ? latestVer : null);
            if (fallbackVer != null)
            {
                hasQuiz = true;
                quizQuestionsToDraw = fallbackVer.QuizQuestionsToDraw;
                quizBankCount = fallbackVer.QuizBankCount;
            }
            else if (c.LegacyQuizzes.FirstOrDefault() is { } legacyQuiz)
            {
                hasQuiz = true;
                quizQuestionsToDraw = legacyQuiz.QuestionsToDraw;
                quizBankCount = legacyQuiz.BankCount;
            }
        }

        var availState = displayVer != null
            ? CourseVersionService.ResolveAvailabilityState(displayVer.Status, displayVer.AvailableFrom, displayVer.AvailableUntil, today)
            : (string.Equals(c.Status, "Published", StringComparison.OrdinalIgnoreCase)
                ? CourseAvailabilityState.Active
                : CourseAvailabilityState.Draft);

        DraftRevisionInfo? draftRevision = null;
        if (!isArchived && !isShared && pubVer != null)
        {
            var draftVer = c.Versions
                .FirstOrDefault(v => v.Id != pubVer.Id
                    && (string.Equals(v.Status, "Draft", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(v.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase)));

            if (draftVer != null)
            {
                var hasDraftMeta = !string.IsNullOrWhiteSpace(draftVer.Title);
                draftRevision = new DraftRevisionInfo(
                    draftVer.Id,
                    draftVer.VersionNo,
                    draftVer.Status,
                    draftVer.ModulesCount,
                    draftVer.HasQuiz,
                    draftVer.HasQuiz ? draftVer.QuizQuestionsToDraw : null,
                    draftVer.HasQuiz ? draftVer.QuizBankCount : 0,
                    draftVer.AvailableFrom,
                    draftVer.AvailableUntil,
                    CourseVersionService.ResolveAvailabilityState(draftVer.Status, draftVer.AvailableFrom, draftVer.AvailableUntil, today),
                    draftVer.PreAssignedCount,
                    hasDraftMeta ? draftVer.Title : c.Title,
                    hasDraftMeta ? draftVer.Category : c.Category,
                    hasDraftMeta ? (draftVer.IsMandatory ?? c.IsMandatory) : c.IsMandatory,
                    hasDraftMeta ? (draftVer.TrainingType ?? c.TrainingType) : c.TrainingType
                );
            }
        }

        var hasDisplayMeta = displayVer != null && !string.IsNullOrWhiteSpace(displayVer.Title);
        return new AdminCourseView(
            c.Id,
            hasDisplayMeta ? displayVer!.Title! : c.Title,
            hasDisplayMeta ? displayVer!.Category : c.Category,
            c.Status,
            hasDisplayMeta ? (displayVer!.IsMandatory ?? c.IsMandatory) : c.IsMandatory,
            hasDisplayMeta ? (displayVer!.TrainingType ?? c.TrainingType) : c.TrainingType,
            modulesCount,
            hasQuiz,
            enrolledCount,
            c.CreatedAt,
            audType,
            audSummary,
            c.AutoEnroll,
            isShared,
            c.CompanyId,
            mode,
            canAssignStaff,
            displayVer?.VersionNo ?? 1,
            hasDraft && pubVer != null,
            displayVer?.AvailableFrom,
            displayVer?.AvailableUntil,
            availState,
            quizQuestionsToDraw,
            quizBankCount,
            canUnpublish,
            isArchived,
            c.DeletedAt,
            previousCompletedCount,
            displayVer?.Id,
            IsDraftRevisionRow: false,
            DraftRevision: draftRevision,
            PreAssignedCount: displayVer?.PreAssignedCount ?? 0
        );
    }

    private static bool MatchesSearch(AdminCourseView c, string term) =>
        c.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        (!string.IsNullOrWhiteSpace(c.Category) && c.Category.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
        c.AudienceSummary.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        $"v{c.ActiveVersionNo}".Contains(term, StringComparison.OrdinalIgnoreCase) ||
        (c.IsShared && "shared".Contains(term, StringComparison.OrdinalIgnoreCase));
}
