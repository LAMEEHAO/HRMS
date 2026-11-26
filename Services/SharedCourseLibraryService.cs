using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HrmsLogin.Services;

public interface ISharedCourseLibraryService
{
    Task<bool> IsAuthorizedAsync(ClaimsPrincipal user, CancellationToken ct = default);
    Task<ModuleAccess?> GetAccessAsync(ClaimsPrincipal user, CancellationToken ct = default);
    Task<List<SharedCourseListItem>> ListCoursesAsync(string? search, string? status, CancellationToken ct = default);
    Task<int> GetArchivedCoursesCountAsync(CancellationToken ct = default);
    Task<Course?> GetCourseAsync(long id, CancellationToken ct = default);
    Task<SharedCourseOperationResult> SaveCourseAsync(SharedCourseInput input, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> UpdateCourseAudienceAsync(SharedCourseAudienceInput input, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> ClearDraftAudiencePlanAsync(long courseId, long versionId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> SyncRequiredEnrolmentsAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<List<SharedCourseAggregateReportItem>> GetPlannedAudienceBreakdownAsync(long courseId, DraftAudiencePlan plan, CancellationToken ct = default);
    Task<SharedCourseOperationResult> SubmitVersionAsync(long courseId, long versionId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> PublishVersionAsync(long courseId, long versionId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> RetireVersionAsync(long courseId, long versionId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> CreateDraftFromPublishedAsync(long courseId, ClaimsPrincipal user, string? changeNote, CancellationToken ct = default);
    Task<SharedCourseOperationResult> CreateDraftFromVersionAsync(long courseId, long? sourceVersionId, ClaimsPrincipal user, string? changeNote, CancellationToken ct = default);
    Task<SharedCourseOperationResult> DiscardDraftVersionAsync(long courseId, long versionId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> MoveLearnersToLatestVersionAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> ArchiveCourseAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> RestoreCourseAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> DeleteCourseAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<List<SharedCourseAggregateReportItem>> GetAggregateReportAsync(
        long? courseId = null,
        string? versionFilter = null,
        CancellationToken ct = default,
        long? companyId = null,
        string? status = null,
        string? search = null);
    Task<List<SharedCourseLearnerReportItem>> GetLearnerReportAsync(
        long? courseId = null,
        long? companyId = null,
        string? status = null,
        string? search = null,
        string? versionFilter = null,
        CancellationToken ct = default);
    Task<List<AuditLog>> GetPlatformAuditLogsAsync(CancellationToken ct = default);
    Task<bool> GetRequireSeparateApproverSettingAsync(CancellationToken ct = default);
}

public sealed record SharedCourseListItem(
    long Id,
    string Title,
    string? Category,
    int? DurationMinutes,
    string EnrolmentMode,
    string AudienceScope,
    int AudienceCompaniesCount,
    int CurrentVersionNo,
    string CurrentVersionStatus,
    string CourseStatus,
    int TotalEnrolments,
    int CompletedCount,
    DateTimeOffset CreatedAt,
    long CurrentVersionId = 0,
    long? PublishedVersionId = null,
    int? PublishedVersionNo = null,
    bool HasDraftVersion = false,
    long? DraftVersionId = null,
    int? DraftVersionNo = null,
    string? DraftVersionStatus = null,
    DateOnly? AvailableFrom = null,
    DateOnly? AvailableUntil = null,
    CourseAvailabilityState AvailabilityState = CourseAvailabilityState.Draft,
    int ModulesCount = 0,
    bool HasQuiz = false,
    int? QuizQuestionsToDraw = null,
    int QuizBankCount = 0,
    bool IsArchived = false,
    DateTimeOffset? ArchivedAt = null,
    int PreviousCompletedCount = 0,
    SharedDraftRevisionInfo? DraftRevision = null,
    int PreAssignedCount = 0
);

public sealed record SharedDraftRevisionInfo(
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
    int? DurationMinutes,
    string? Title = null,
    string? Category = null,
    bool HasMetadataSnapshot = false,
    int PreAssignedCount = 0,
    bool HasPlannedAudience = false,
    string? PlannedEnrolmentMode = null,
    string? PlannedAudienceScope = null,
    int PlannedAudienceCompaniesCount = 0
);

public sealed record DraftAudiencePlan(
    string EnrolmentMode,
    int? DueDays,
    string AudienceScope,
    List<long> SelectedCompanyIds,
    List<long> AllDepartmentsCompanyIds,
    List<CompanyDepartmentSelection> SelectedDepartments
);

public sealed record SharedCourseInput(
    long? CourseId,
    long? VersionId,
    string Title,
    string? Category,
    string? Description,
    int? DurationMinutes,
    int? CertificateValidityMonths,
    int? DueDays,
    string EnrolmentMode, // SELF, REQUIRED, ASSIGNED_ONLY
    string AudienceScope, // ALL, SELECTED
    List<long>? SelectedCompanyIds,
    List<long>? AllDepartmentsCompanyIds,
    List<CompanyDepartmentSelection>? SelectedDepartments,
    string? ChangeNote,
    List<ModuleContentInput>? Modules = null,
    QuizContentInput? Quiz = null,
    string? Skills = null,
    DateOnly? AvailableFrom = null,
    DateOnly? AvailableUntil = null,
    string? ThumbnailUrl = null
);

public sealed record SharedCourseAudienceInput(
    long CourseId,
    string EnrolmentMode, // ASSIGNED_ONLY, SELF, REQUIRED
    int? DueDays,
    string AudienceScope, // ALL, SELECTED
    List<long>? SelectedCompanyIds,
    List<long>? AllDepartmentsCompanyIds,
    List<CompanyDepartmentSelection>? SelectedDepartments,
    long? VersionId = null
);

public sealed record CompanyDepartmentSelection(
    long CompanyId,
    long DepartmentId
);

public sealed record SharedCourseOperationResult(
    bool Succeeded,
    string Message,
    long? CourseId = null,
    long? VersionId = null,
    int PreAssignedEnrolledCount = 0
)
{
    public static SharedCourseOperationResult Ok(string message, long? courseId = null, long? versionId = null, int preAssignedEnrolledCount = 0)
        => new(true, message, courseId, versionId, preAssignedEnrolledCount);

    public static SharedCourseOperationResult Fail(string message)
        => new(false, message);
}

public sealed record SharedCourseAggregateReportItem(
    long CourseId,
    string CourseTitle,
    long CompanyId,
    string CompanyName,
    string CompanyCode,
    int EligibleCount,
    int EnrolledCount,
    int InProgressCount,
    int CompletedCount,
    int OverdueCount,
    int ExpiredCertCount = 0,
    int ActiveVersionNo = 1,
    string? Category = null,
    string CourseStatus = "Published"
)
{
    public int CompletionPercentage => EnrolledCount > 0 ? (int)Math.Round((double)CompletedCount / EnrolledCount * 100) : 0;
}

public sealed record SharedCourseLearnerReportItem(
    long EnrollmentId,
    long EmployeeId,
    string EmployeeNo,
    string FullName,
    long CompanyId,
    string CompanyName,
    string CompanyCode,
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
    string? CertificateCode = null,
    long? CertificateId = null,
    int VersionNo = 1,
    DateOnly? AvailableFrom = null,
    DateOnly? AvailableUntil = null,
    CourseAvailabilityState AvailabilityState = CourseAvailabilityState.Active,
    bool? QuizPassed = null,
    bool IsCertificateExpired = false,
    string? CertificateExpiryDateDisplay = null,
    string EnrolledDateDisplay = "",
    string? DueDateDisplay = null,
    string? CompletionDateDisplay = null,
    string? Category = null
)
{
    public bool IsCompletedValid => string.Equals(Status, "Completed", StringComparison.OrdinalIgnoreCase) && !IsCertificateExpired;
    public bool IsActiveInProgress => !string.Equals(Status, "Completed", StringComparison.OrdinalIgnoreCase)
        && AvailabilityState != CourseAvailabilityState.Scheduled
        && AvailabilityState != CourseAvailabilityState.Expired;
}

public sealed class SharedCourseLibraryService(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICourseAccessService courseAccess,
    IHrmsAuditWriter audit,
    ILogger<SharedCourseLibraryService>? logger = null,
    ICourseContentService? courseContent = null) : ISharedCourseLibraryService
{
    private readonly ICourseContentService _courseContent = courseContent ?? new CourseContentService(db);
    public async Task<bool> IsAuthorizedAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        return await courseAccess.IsAuthorizedPlatformManagerAsync(user, ct);
    }

    public async Task<ModuleAccess?> GetAccessAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        return await navigation.GetModuleAccessAsync(user, "shared-course-library", ct);
    }

    public Task<int> GetArchivedCoursesCountAsync(CancellationToken ct = default)
        => db.Courses.AsNoTracking().CountAsync(c => c.CompanyId == null && c.DeletedAt != null, ct);

    public async Task<List<SharedCourseListItem>> ListCoursesAsync(string? search, string? status, CancellationToken ct = default)
    {
        var viewingArchived = string.Equals(status?.Trim(), "Archived", StringComparison.OrdinalIgnoreCase);

        var projectedRaw = await (viewingArchived
                ? db.Courses
                    .AsNoTracking()
                    .AsSplitQuery()
                    .Where(c => c.CompanyId == null && c.DeletedAt != null)
                    .OrderByDescending(c => c.DeletedAt)
                : db.Courses
                    .AsNoTracking()
                    .AsSplitQuery()
                    .Where(c => c.CompanyId == null && c.DeletedAt == null)
                    .OrderByDescending(c => c.CreatedAt))
            .Select(c => new
            {
                c.Id,
                c.Title,
                c.Category,
                c.DurationMinutes,
                c.EnrolmentMode,
                c.AudienceScope,
                c.Status,
                c.CreatedAt,
                c.DeletedAt,
                AudienceCompaniesCount = c.AudienceCompanies.Count(ac => ac.DeletedAt == null),
                Versions = c.Versions
                    .Where(v => v.DeletedAt == null)
                    .OrderByDescending(v => v.VersionNo)
                    .Select(v => new
                    {
                        v.Id,
                        v.VersionNo,
                        v.Status,
                        v.Title,
                        v.Category,
                        v.DurationMinutes,
                        v.AvailableFrom,
                        v.AvailableUntil,
                        v.PlannedAudienceJson,
                        ModulesCount = v.Modules.Count(m => m.DeletedAt == null),
                        ModulesDuration = v.Modules
                            .Where(m => m.DeletedAt == null && m.DurationMinutes > 0)
                            .Sum(m => (int?)m.DurationMinutes) ?? 0,
                        HasQuiz = v.Quiz != null && v.Quiz.DeletedAt == null,
                        QuizQuestionsToDraw = v.Quiz != null && v.Quiz.DeletedAt == null ? v.Quiz.QuestionsToDraw : null,
                        QuizBankCount = v.Quiz != null && v.Quiz.DeletedAt == null
                            ? v.Quiz.Questions.Count(qn => qn.DeletedAt == null)
                            : 0,
                        PreAssignedCount = v.PreAssignments.Count(p =>
                            p.DeletedAt == null && p.Employee != null && p.Employee.DeletedAt == null && p.Employee.IsActive)
                    })
                    .ToList(),
                LegacyModulesCount = c.Modules.Count(m => m.DeletedAt == null && m.CourseVersionId == null),
                LegacyQuizzes = c.Quizzes
                    .Where(q => q.DeletedAt == null && q.CourseVersionId == null)
                    .OrderBy(q => q.Id)
                    .Select(q => new
                    {
                        q.QuestionsToDraw,
                        BankCount = q.Questions.Count(qn => qn.DeletedAt == null)
                    })
                    .ToList(),
                Enrollments = c.Enrollments
                    .Where(e => e.DeletedAt == null)
                    .Select(e => new
                    {
                        e.CourseVersionId,
                        e.Status,
                        e.RemovedByHr
                    })
                    .ToList()
            })
            .ToListAsync(ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var projected = projectedRaw.Select(c =>
        {
            var activeVersions = c.Versions;
            var descriptors = activeVersions
                .Select(v => new CourseVersionDescriptor(v.Id, v.VersionNo, v.Status, v.AvailableFrom, v.AvailableUntil))
                .ToList();
            var descriptorById = descriptors.ToDictionary(d => d.Id);

            var latestVersion = activeVersions.FirstOrDefault();
            var publishedVersion = activeVersions.FirstOrDefault(v =>
                string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase));
            var draftVersion = activeVersions.FirstOrDefault(v =>
                string.Equals(v.Status, "Draft", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(v.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase));
            var displayVersion = publishedVersion ?? latestVersion;
            var availState = displayVersion != null
                ? CourseVersionService.ResolveAvailabilityState(displayVersion.Status, displayVersion.AvailableFrom, displayVersion.AvailableUntil, today)
                : CourseAvailabilityState.Draft;

            var modulesCount = displayVersion?.ModulesCount ?? 0;
            if (modulesCount == 0 && (displayVersion == null || displayVersion.VersionNo == 1))
            {
                modulesCount = c.LegacyModulesCount;
            }

            var hasQuiz = displayVersion?.HasQuiz == true;
            int? quizQuestionsToDraw = hasQuiz ? displayVersion!.QuizQuestionsToDraw : null;
            int quizBankCount = hasQuiz ? displayVersion!.QuizBankCount : 0;
            if (!hasQuiz && (displayVersion == null || displayVersion.VersionNo == 1))
            {
                var legacyQuiz = c.LegacyQuizzes.FirstOrDefault();
                if (legacyQuiz != null)
                {
                    hasQuiz = true;
                    quizQuestionsToDraw = legacyQuiz.QuestionsToDraw;
                    quizBankCount = legacyQuiz.BankCount;
                }
            }

            var activeEnrollments = c.Enrollments
                .Where(e => !e.RemovedByHr
                    && !CourseVersionService.IsSupersededIncompleteEnrollment(
                        e.Status,
                        e.CourseVersionId,
                        e.CourseVersionId.HasValue ? descriptorById.GetValueOrDefault(e.CourseVersionId.Value) : null,
                        descriptors))
                .ToList();
            var currentEnrollments = activeEnrollments
                .Where(e => CourseVersionService.IsCurrentVersionEnrollment(e.CourseVersionId, descriptors))
                .ToList();
            var totalEnr = currentEnrollments.Count;
            var completed = currentEnrollments.Count(e => e.Status == "Completed");
            var previousCompleted = activeEnrollments.Count(e =>
                !CourseVersionService.IsCurrentVersionEnrollment(e.CourseVersionId, descriptors) &&
                string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase));

            SharedDraftRevisionInfo? draftRevision = null;
            if (!c.DeletedAt.HasValue && publishedVersion != null && draftVersion != null && draftVersion.Id != publishedVersion.Id)
            {
                var hasMeta = !string.IsNullOrWhiteSpace(draftVersion.Title);
                var plannedAud = TryParseDraftAudiencePlan(draftVersion.PlannedAudienceJson);
                draftRevision = new SharedDraftRevisionInfo(
                    draftVersion.Id,
                    draftVersion.VersionNo,
                    draftVersion.Status,
                    draftVersion.ModulesCount,
                    draftVersion.HasQuiz,
                    draftVersion.HasQuiz ? draftVersion.QuizQuestionsToDraw : null,
                    draftVersion.HasQuiz ? draftVersion.QuizBankCount : 0,
                    draftVersion.AvailableFrom,
                    draftVersion.AvailableUntil,
                    CourseVersionService.ResolveAvailabilityState(draftVersion.Status, draftVersion.AvailableFrom, draftVersion.AvailableUntil, today),
                    draftVersion.ModulesDuration > 0 ? draftVersion.ModulesDuration : (hasMeta ? (draftVersion.DurationMinutes ?? c.DurationMinutes) : c.DurationMinutes),
                    hasMeta ? draftVersion.Title : c.Title,
                    hasMeta ? draftVersion.Category : c.Category,
                    hasMeta,
                    draftVersion.PreAssignedCount,
                    HasPlannedAudience: plannedAud is not null,
                    PlannedEnrolmentMode: plannedAud?.EnrolmentMode,
                    PlannedAudienceScope: plannedAud?.AudienceScope,
                    PlannedAudienceCompaniesCount: plannedAud?.SelectedCompanyIds?.Count ?? 0
                );
            }

            var hasDisplayMeta = displayVersion != null && !string.IsNullOrWhiteSpace(displayVersion.Title);
            var displayTitle = hasDisplayMeta ? displayVersion!.Title! : c.Title;
            var displayCategory = hasDisplayMeta ? displayVersion!.Category : c.Category;
            var displayDuration = displayVersion != null && displayVersion.ModulesDuration > 0
                ? displayVersion.ModulesDuration
                : (hasDisplayMeta ? (displayVersion!.DurationMinutes ?? c.DurationMinutes) : c.DurationMinutes);

            return new SharedCourseListItem(
                c.Id,
                displayTitle,
                displayCategory,
                displayDuration,
                c.EnrolmentMode ?? "SELF",
                c.AudienceScope ?? "ALL",
                c.AudienceCompaniesCount,
                latestVersion?.VersionNo ?? 1,
                latestVersion?.Status ?? c.Status,
                c.Status,
                totalEnr,
                completed,
                c.CreatedAt,
                CurrentVersionId: latestVersion?.Id ?? 0,
                PublishedVersionId: publishedVersion?.Id,
                PublishedVersionNo: publishedVersion?.VersionNo,
                HasDraftVersion: draftVersion != null,
                DraftVersionId: draftVersion?.Id,
                DraftVersionNo: draftVersion?.VersionNo,
                DraftVersionStatus: draftVersion?.Status,
                AvailableFrom: displayVersion?.AvailableFrom,
                AvailableUntil: displayVersion?.AvailableUntil,
                AvailabilityState: availState,
                ModulesCount: modulesCount,
                HasQuiz: hasQuiz,
                QuizQuestionsToDraw: quizQuestionsToDraw,
                QuizBankCount: quizBankCount,
                IsArchived: c.DeletedAt.HasValue,
                ArchivedAt: c.DeletedAt,
                PreviousCompletedCount: previousCompleted,
                DraftRevision: draftRevision,
                PreAssignedCount: displayVersion?.PreAssignedCount ?? 0
            );
        }).AsEnumerable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            projected = projected.Where(item =>
                item.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(item.Category) && item.Category.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                item.EnrolmentMode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.AudienceScope.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (item.DraftRevision is { } dr && (
                    (!string.IsNullOrWhiteSpace(dr.Title) && dr.Title.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(dr.Category) && dr.Category.Contains(term, StringComparison.OrdinalIgnoreCase))
                )));
        }

        if (!viewingArchived && !string.IsNullOrWhiteSpace(status))
        {
            var s = status.Trim();
            if (string.Equals(s, "Scheduled", StringComparison.OrdinalIgnoreCase))
            {
                projected = projected.Where(item => item.AvailabilityState == CourseAvailabilityState.Scheduled);
            }
            else if (string.Equals(s, "Expired", StringComparison.OrdinalIgnoreCase))
            {
                projected = projected.Where(item => item.AvailabilityState == CourseAvailabilityState.Expired);
            }
            else
            {
                projected = projected.Where(item =>
                    string.Equals(item.CourseStatus, s, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(item.CurrentVersionStatus, s, StringComparison.OrdinalIgnoreCase));
            }
        }

        return projected.ToList();
    }

    public async Task<Course?> GetCourseAsync(long id, CancellationToken ct = default)
    {
        return await db.Courses
            .AsSplitQuery()
            .Include(c => c.Versions.OrderByDescending(v => v.VersionNo))
                .ThenInclude(v => v.Modules.OrderBy(m => m.SortOrder))
                    .ThenInclude(m => m.Blocks.OrderBy(b => b.SortOrder))
            .Include(c => c.Versions)
                .ThenInclude(v => v.Quiz)
                    .ThenInclude(q => q!.Questions.OrderBy(x => x.SortOrder))
                        .ThenInclude(q => q.Options.OrderBy(o => o.OptionIndex))
            .Include(c => c.AudienceCompanies)
                .ThenInclude(ac => ac.Company)
            .Include(c => c.AudienceDepartments)
                .ThenInclude(ad => ad.Department)
            .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == null && c.DeletedAt == null, ct);
    }

    private async Task<(SharedCourseOperationResult? Error, string Mode, string Scope)> ValidateAudienceRulesAsync(
        string? enrolmentMode,
        int? dueDays,
        string? audienceScope,
        List<long>? selectedCompanyIds,
        List<CompanyDepartmentSelection>? selectedDepartments,
        CancellationToken ct)
    {
        var validModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "SELF", "REQUIRED", "ASSIGNED_ONLY" };
        if (string.IsNullOrWhiteSpace(enrolmentMode) || !validModes.Contains(enrolmentMode.Trim()))
        {
            return (SharedCourseOperationResult.Fail(Loc.T("Enrolment mode must be one of: SELF, REQUIRED, ASSIGNED_ONLY.")), "", "");
        }
        var mode = enrolmentMode.Trim().ToUpperInvariant();

        var validScopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ALL", "SELECTED" };
        if (string.IsNullOrWhiteSpace(audienceScope) || !validScopes.Contains(audienceScope.Trim()))
        {
            return (SharedCourseOperationResult.Fail(Loc.T("Audience scope must be one of: ALL, SELECTED.")), mode, "");
        }
        var scope = audienceScope.Trim().ToUpperInvariant();

        if (mode == "REQUIRED" && (!dueDays.HasValue || dueDays.Value <= 0))
        {
            return (SharedCourseOperationResult.Fail(Loc.T("Courses with REQUIRED enrolment mode must specify due days greater than 0.")), mode, scope);
        }

        if (dueDays.HasValue && (dueDays.Value < 1 || dueDays.Value > 365))
        {
            return (SharedCourseOperationResult.Fail(Loc.T("Due days must be between 1 and 365.")), mode, scope);
        }

        if (scope == "SELECTED")
        {
            var companyIds = selectedCompanyIds?.Distinct().ToList() ?? [];
            if (companyIds.Count == 0)
            {
                return (SharedCourseOperationResult.Fail(Loc.T("At least one company must be selected when audience scope is SELECTED.")), mode, scope);
            }

            var activeCompanyCount = await db.Companies.CountAsync(c => companyIds.Contains(c.Id) && c.DeletedAt == null && c.IsActive, ct);
            if (activeCompanyCount != companyIds.Count)
            {
                return (SharedCourseOperationResult.Fail(Loc.T("One or more selected companies are invalid or inactive.")), mode, scope);
            }

            var deptSelections = selectedDepartments ?? [];
            if (deptSelections.Count > 0)
            {
                var deptIds = deptSelections.Select(d => d.DepartmentId).Distinct().ToList();
                var validDepts = await db.Departments
                    .Where(d => deptIds.Contains(d.Id) && d.DeletedAt == null && d.IsActive)
                    .Select(d => new { d.Id, d.CompanyId })
                    .ToListAsync(ct);

                if (validDepts.Count != deptIds.Count)
                {
                    return (SharedCourseOperationResult.Fail(Loc.T("One or more selected departments are invalid.")), mode, scope);
                }

                foreach (var sel in deptSelections)
                {
                    var match = validDepts.FirstOrDefault(d => d.Id == sel.DepartmentId);
                    if (match == null || match.CompanyId != sel.CompanyId)
                    {
                        return (SharedCourseOperationResult.Fail(Loc.T("Selected department does not belong to the chosen company.")), mode, scope);
                    }
                }
            }
        }

        return (null, mode, scope);
    }

    public async Task<SharedCourseOperationResult> SaveCourseAsync(SharedCourseInput input, ClaimsPrincipal user, CancellationToken ct = default)
    {
        return await ExecuteInTransactionAsync(async ct =>
        {
            var access = await GetAccessAsync(user, ct);
            if (access is null || (!access.CanCreate && !access.CanEdit))
            {
                return SharedCourseOperationResult.Fail(Loc.T("You are not authorized to create or edit shared courses."));
            }

            if (string.IsNullOrWhiteSpace(input.Title))
            {
                return SharedCourseOperationResult.Fail(Loc.T("Course title is required."));
            }

            var (audienceError, mode, scope) = await ValidateAudienceRulesAsync(
                input.EnrolmentMode, input.DueDays, input.AudienceScope,
                input.SelectedCompanyIds, input.SelectedDepartments, ct);
            if (audienceError != null)
            {
                return audienceError;
            }
            var isMandatory = string.Equals(mode, "REQUIRED", StringComparison.OrdinalIgnoreCase);

            // 5. Pre-validate dates and content if provided
            if (input.AvailableFrom.HasValue && input.AvailableUntil.HasValue && input.AvailableUntil.Value < input.AvailableFrom.Value)
            {
                return SharedCourseOperationResult.Fail(Loc.T("End date cannot be earlier than start date."));
            }

            if (!string.IsNullOrWhiteSpace(input.ThumbnailUrl) && !LearningUrlValidator.IsValidResourceUrl(input.ThumbnailUrl))
            {
                return SharedCourseOperationResult.Fail(Loc.T("Thumbnail URL must use https (or a safe local upload path)."));
            }

            if (input.Modules != null || input.Quiz != null)
            {
                var contentErrors = _courseContent.ValidateContent(input.Modules ?? [], input.Quiz);
                if (contentErrors.Count > 0)
                {
                    return SharedCourseOperationResult.Fail(string.Join("; ", contentErrors.Select(e => e.Message)));
                }
            }

            var userIdStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
            long.TryParse(userIdStr, out var userId);
            var now = DateTimeOffset.UtcNow;

            Course course;
            CourseVersion version;
            var preserveExistingAudience = false;

            if (!input.CourseId.HasValue || input.CourseId.Value == 0)
            {
                if (!access.CanCreate)
                {
                    return SharedCourseOperationResult.Fail(Loc.T("You do not have permission to create courses."));
                }

                var moduleDuration = input.Modules?.Sum(m => Math.Max(0, m.DurationMinutes)) ?? 0;
                var effectiveDuration = moduleDuration > 0 ? moduleDuration : input.DurationMinutes;

                // Create new shared course
                course = new Course
                {
                    CompanyId = null,
                    Title = input.Title.Trim(),
                    Category = input.Category?.Trim(),
                    Description = input.Description?.Trim(),
                    Skills = input.Skills?.Trim(),
                    ThumbnailUrl = string.IsNullOrWhiteSpace(input.ThumbnailUrl) ? null : input.ThumbnailUrl.Trim(),
                    DurationMinutes = effectiveDuration,
                    CertificateValidityMonths = input.CertificateValidityMonths,
                    DueDays = input.DueDays,
                    EnrolmentMode = mode,
                    IsMandatory = isMandatory,
                    AudienceScope = scope,
                    Status = "Draft",
                    CreatedAt = now,
                    CreatedBy = userId > 0 ? userId : null
                };
                db.Courses.Add(course);
                await db.SaveChangesAsync(ct);

                version = new CourseVersion
                {
                    CourseId = course.Id,
                    VersionNo = 1,
                    Status = "Draft",
                    ChangeNote = input.ChangeNote?.Trim() ?? "Initial draft version",
                    AvailableFrom = input.AvailableFrom,
                    AvailableUntil = input.AvailableUntil,
                    CreatedAt = now,
                    CreatedBy = userId > 0 ? userId : null
                };
                version.CopyMetadataFrom(course);
                db.CourseVersions.Add(version);
                await db.SaveChangesAsync(ct);

                audit.Record(
                    db,
                    "SharedCourse",
                    AuditAction.Create,
                    course.Id,
                    $"Created shared course '{course.Title}' (Version 1)",
                    new { courseId = course.Id, title = course.Title, mode, scope, versionNo = 1 }
                );
            }
            else
            {
                if (!access.CanEdit)
                {
                    return SharedCourseOperationResult.Fail(Loc.T("You do not have permission to edit courses."));
                }

                course = await db.Courses
                    .AsSplitQuery()
                    .Include(c => c.Versions)
                    .Include(c => c.AudienceCompanies)
                    .Include(c => c.AudienceDepartments)
                    .FirstOrDefaultAsync(c => c.Id == input.CourseId.Value && c.CompanyId == null && c.DeletedAt == null, ct);

                if (course is null)
                {
                    return SharedCourseOperationResult.Fail(Loc.T("Course not found."));
                }

                // Resolve version
                var targetVersionId = input.VersionId;
                var currentVersion = course.Versions
                    .FirstOrDefault(v => v.Id == targetVersionId && v.DeletedAt == null)
                    ?? course.Versions.Where(v => v.DeletedAt == null).OrderByDescending(v => v.VersionNo).FirstOrDefault();

                if (currentVersion is null)
                {
                    currentVersion = new CourseVersion
                    {
                        CourseId = course.Id,
                        VersionNo = 1,
                        Status = "Draft",
                        CreatedAt = now,
                        CreatedBy = userId > 0 ? userId : null
                    };
                    db.CourseVersions.Add(currentVersion);
                    await db.SaveChangesAsync(ct);
                }

                // "Only a Draft or PendingApproval version may be edited; a Published or Retired version is read-only and shows a 'Create new draft' button."
                if (string.Equals(currentVersion.Status, "Published", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(currentVersion.Status, "Retired", StringComparison.OrdinalIgnoreCase))
                {
                    return SharedCourseOperationResult.Fail(Loc.T("Version {0} is {1} and cannot be edited. Please create a new draft.", currentVersion.VersionNo, Loc.T(currentVersion.Status)));
                }

                var moduleDuration = input.Modules?.Sum(m => Math.Max(0, m.DurationMinutes)) ?? 0;
                var effectiveDuration = moduleDuration > 0 ? moduleDuration : input.DurationMinutes;
                var trimmedTitle = input.Title.Trim();
                var trimmedCategory = input.Category?.Trim();
                var trimmedDesc = input.Description?.Trim();
                var trimmedSkills = input.Skills?.Trim();
                var trimmedThumb = string.IsNullOrWhiteSpace(input.ThumbnailUrl) ? null : input.ThumbnailUrl.Trim();

                var hasOtherReleasedVersion = course.Versions.Any(v =>
                    v.Id != currentVersion.Id
                    && v.DeletedAt == null
                    && (string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(v.Status, "Retired", StringComparison.OrdinalIgnoreCase)));
                preserveExistingAudience = hasOtherReleasedVersion;

                var effectiveIsMandatory = hasOtherReleasedVersion
                    ? string.Equals(course.EnrolmentMode, "REQUIRED", StringComparison.OrdinalIgnoreCase)
                    : isMandatory;

                // Save per-version metadata snapshot on the draft version
                currentVersion.Title = trimmedTitle;
                currentVersion.Category = trimmedCategory;
                currentVersion.Description = trimmedDesc;
                currentVersion.Skills = trimmedSkills;
                currentVersion.ThumbnailUrl = trimmedThumb;
                currentVersion.DurationMinutes = effectiveDuration;
                currentVersion.CertificateValidityMonths = input.CertificateValidityMonths;
                currentVersion.IsMandatory = effectiveIsMandatory;
                currentVersion.TrainingType = course.TrainingType;

                if (!hasOtherReleasedVersion)
                {
                    course.Title = trimmedTitle;
                    course.Category = trimmedCategory;
                    course.Description = trimmedDesc;
                    course.Skills = trimmedSkills;
                    course.ThumbnailUrl = trimmedThumb;
                    course.DurationMinutes = effectiveDuration;
                    course.CertificateValidityMonths = input.CertificateValidityMonths;
                    course.IsMandatory = effectiveIsMandatory;
                    course.DueDays = input.DueDays;
                    course.EnrolmentMode = mode;
                    course.AudienceScope = scope;
                }

                course.UpdatedAt = now;
                course.UpdatedBy = userId > 0 ? userId : null;

                if (!string.IsNullOrWhiteSpace(input.ChangeNote))
                {
                    currentVersion.ChangeNote = input.ChangeNote.Trim();
                }

                currentVersion.AvailableFrom = input.AvailableFrom;
                currentVersion.AvailableUntil = input.AvailableUntil;
                currentVersion.UpdatedAt = now;

                version = currentVersion;

                audit.Record(
                    db,
                    "SharedCourse",
                    AuditAction.Update,
                    course.Id,
                    $"Updated shared course '{trimmedTitle}' (Version {version.VersionNo})",
                    new
                    {
                        courseId = course.Id,
                        title = trimmedTitle,
                        mode = hasOtherReleasedVersion ? course.EnrolmentMode : mode,
                        scope = hasOtherReleasedVersion ? course.AudienceScope : scope,
                        versionNo = version.VersionNo
                    }
                );
            }

            // Save module and quiz content if provided
            if (input.Modules != null || input.Quiz != null)
            {
                var contentResult = await _courseContent.SaveVersionContentAsync(
                    course.Id,
                    version.Id,
                    input.Modules,
                    input.Quiz,
                    userId,
                    ct
                );

                if (!contentResult.Succeeded)
                {
                    return SharedCourseOperationResult.Fail(contentResult.Message);
                }
            }

            // Only update course-level audience rules when creating or editing standalone Draft v1;
            // editing a Draft v2+ revision must not mutate the live published course's audience or trigger live auto-enroll.
            if (!preserveExistingAudience)
            {
                await UpdateAudienceAsync(course.Id, scope, input.SelectedCompanyIds, input.AllDepartmentsCompanyIds, input.SelectedDepartments, ct);
            }

            await db.SaveChangesAsync(ct);

            // If standalone course is somehow Published and mode is REQUIRED, enrol any newly eligible employees
            if (!preserveExistingAudience
                && string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase)
                && string.Equals(mode, "REQUIRED", StringComparison.OrdinalIgnoreCase))
            {
                await courseAccess.AutoEnrollCourseAsync(course.Id, db, ct);
            }

            return SharedCourseOperationResult.Ok(Loc.T("Course saved successfully."), course.Id, version.Id);
        }, ct);
    }

    private static readonly JsonSerializerOptions DraftAudienceJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static DraftAudiencePlan? TryParseDraftAudiencePlan(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var plan = JsonSerializer.Deserialize<DraftAudiencePlan>(json, DraftAudienceJsonOptions);
            if (plan is null || string.IsNullOrWhiteSpace(plan.EnrolmentMode)) return null;
            return new DraftAudiencePlan(
                plan.EnrolmentMode.Trim().ToUpperInvariant(),
                plan.DueDays,
                string.IsNullOrWhiteSpace(plan.AudienceScope) ? "ALL" : plan.AudienceScope.Trim().ToUpperInvariant(),
                plan.SelectedCompanyIds?.Distinct().ToList() ?? [],
                plan.AllDepartmentsCompanyIds?.Distinct().ToList() ?? [],
                plan.SelectedDepartments ?? []
            );
        }
        catch
        {
            return null;
        }
    }

    public static string SerializeDraftAudiencePlan(DraftAudiencePlan plan)
        => JsonSerializer.Serialize(plan, DraftAudienceJsonOptions);

    public async Task<SharedCourseOperationResult> UpdateCourseAudienceAsync(SharedCourseAudienceInput input, ClaimsPrincipal user, CancellationToken ct = default)
    {
        return await ExecuteInTransactionAsync(async ct =>
        {
            var access = await GetAccessAsync(user, ct);
            if (access is null || (!access.CanEdit && !access.CanCreate))
            {
                return SharedCourseOperationResult.Fail(Loc.T("You are not authorized to create or edit shared courses."));
            }

            var (audienceError, mode, scope) = await ValidateAudienceRulesAsync(
                input.EnrolmentMode, input.DueDays, input.AudienceScope,
                input.SelectedCompanyIds, input.SelectedDepartments, ct);
            if (audienceError != null)
            {
                return audienceError;
            }

            var course = await db.Courses
                .AsSplitQuery()
                .Include(c => c.Versions)
                .Include(c => c.AudienceCompanies)
                .Include(c => c.AudienceDepartments)
                .FirstOrDefaultAsync(c => c.Id == input.CourseId && c.CompanyId == null && c.DeletedAt == null, ct);

            if (course is null)
            {
                return SharedCourseOperationResult.Fail(Loc.T("Course not found."));
            }

            var userIdStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
            long.TryParse(userIdStr, out var userId);
            var now = DateTimeOffset.UtcNow;
            var isMandatoryMode = string.Equals(mode, "REQUIRED", StringComparison.OrdinalIgnoreCase);

            // Check whether caller is pre-managing audience for a specific Draft / PendingApproval version
            if (input.VersionId.HasValue && input.VersionId.Value > 0)
            {
                var targetVersion = course.Versions.FirstOrDefault(v => v.Id == input.VersionId.Value && v.DeletedAt == null);
                if (targetVersion is null)
                {
                    return SharedCourseOperationResult.Fail(Loc.T("Target course version not found."));
                }

                if (string.Equals(targetVersion.Status, "Retired", StringComparison.OrdinalIgnoreCase))
                {
                    return SharedCourseOperationResult.Fail(Loc.T("Retired versions cannot have their audience modified."));
                }

                var isTargetDraft = string.Equals(targetVersion.Status, "Draft", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(targetVersion.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase);

                if (isTargetDraft)
                {
                    var normalizedSelectedCompanies = string.Equals(scope, "ALL", StringComparison.OrdinalIgnoreCase)
                        ? []
                        : (input.SelectedCompanyIds?.Distinct().ToList() ?? []);
                    var normalizedAllDepts = string.Equals(scope, "ALL", StringComparison.OrdinalIgnoreCase)
                        ? []
                        : (input.AllDepartmentsCompanyIds?.Where(id => normalizedSelectedCompanies.Contains(id)).Distinct().ToList() ?? []);
                    var normalizedSelectedDepts = string.Equals(scope, "ALL", StringComparison.OrdinalIgnoreCase)
                        ? []
                        : (input.SelectedDepartments?.Where(d => normalizedSelectedCompanies.Contains(d.CompanyId) && !normalizedAllDepts.Contains(d.CompanyId)).ToList() ?? []);

                    var plan = new DraftAudiencePlan(
                        mode,
                        input.DueDays,
                        scope,
                        normalizedSelectedCompanies,
                        normalizedAllDepts,
                        normalizedSelectedDepts
                    );

                    targetVersion.PlannedAudienceJson = SerializeDraftAudiencePlan(plan);
                    targetVersion.IsMandatory = isMandatoryMode;
                    targetVersion.UpdatedAt = now;

                    var hasOtherReleasedVersion = course.Versions.Any(v =>
                        v.Id != targetVersion.Id
                        && v.DeletedAt == null
                        && (string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(v.Status, "Retired", StringComparison.OrdinalIgnoreCase)));

                    // For standalone Draft v1 (not yet published), keep course-level audience tables in sync too (zero learners enrolled while unpublished).
                    // For Draft v2+ while a live version exists, keep live course audience 100% isolated until Draft v2+ is published!
                    if (!hasOtherReleasedVersion)
                    {
                        course.EnrolmentMode = mode;
                        course.IsMandatory = isMandatoryMode;
                        course.DueDays = input.DueDays;
                        course.AudienceScope = scope;
                        course.UpdatedAt = now;
                        course.UpdatedBy = userId > 0 ? userId : null;
                        await UpdateAudienceAsync(course.Id, scope, normalizedSelectedCompanies, normalizedAllDepts, normalizedSelectedDepts, ct);
                    }

                    var draftTitle = targetVersion.ResolveTitle(course);
                    audit.Record(
                        db,
                        "SharedCourse",
                        AuditAction.Update,
                        course.Id,
                        $"Pre-managed planned audience & enrolment rules for shared course '{draftTitle}' (Draft v{targetVersion.VersionNo})",
                        new
                        {
                            action = "pre_manage_audience",
                            courseId = course.Id,
                            versionId = targetVersion.Id,
                            versionNo = targetVersion.VersionNo,
                            mode,
                            scope,
                            dueDays = input.DueDays,
                            companies = normalizedSelectedCompanies.Count,
                            departments = normalizedSelectedDepts.Count,
                            isolatedFromLive = hasOtherReleasedVersion
                        }
                    );

                    await db.SaveChangesAsync(ct);

                    var publishedVerNo = course.LatestPublishedVersion?.VersionNo;
                    var msg = hasOtherReleasedVersion && publishedVerNo.HasValue
                        ? Loc.T("Saved planned audience & rules for Draft v{0}. Live v{1} is unchanged and these rules will take effect when v{0} is published.", targetVersion.VersionNo, publishedVerNo.Value)
                        : Loc.T("Saved planned audience & rules for Draft v{0}. They will take effect when v{0} is published.", targetVersion.VersionNo);
                    return SharedCourseOperationResult.Ok(msg, course.Id, targetVersion.Id);
                }
            }

            if (string.Equals(course.Status, "Retired", StringComparison.OrdinalIgnoreCase))
            {
                return SharedCourseOperationResult.Fail(Loc.T("Retired courses cannot have their audience modified. Create and publish a new version first."));
            }

            course.EnrolmentMode = mode;
            course.IsMandatory = isMandatoryMode;
            course.DueDays = input.DueDays;
            course.AudienceScope = scope;
            course.UpdatedAt = now;
            course.UpdatedBy = userId > 0 ? userId : null;

            // Keep published version and any non-customized draft version's IsMandatory aligned with EnrolmentMode
            foreach (var v in course.Versions.Where(v => v.DeletedAt == null && !string.Equals(v.Status, "Retired", StringComparison.OrdinalIgnoreCase)))
            {
                if (string.IsNullOrWhiteSpace(v.PlannedAudienceJson))
                {
                    v.IsMandatory = isMandatoryMode;
                }
            }

            await UpdateAudienceAsync(course.Id, scope, input.SelectedCompanyIds, input.AllDepartmentsCompanyIds, input.SelectedDepartments, ct);

            audit.Record(
                db,
                "SharedCourse",
                AuditAction.Update,
                course.Id,
                $"Updated audience & enrolment rules for shared course '{course.Title}'",
                new
                {
                    courseId = course.Id,
                    mode,
                    scope,
                    dueDays = input.DueDays,
                    companies = input.SelectedCompanyIds?.Count ?? 0,
                    departments = input.SelectedDepartments?.Count ?? 0
                }
            );

            await db.SaveChangesAsync(ct);

            if (string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase)
                && string.Equals(mode, "REQUIRED", StringComparison.OrdinalIgnoreCase))
            {
                await courseAccess.AutoEnrollCourseAsync(course.Id, db, ct);
            }

            return SharedCourseOperationResult.Ok(Loc.T("Audience and enrolment rules updated successfully."), course.Id);
        }, ct);
    }

    public async Task<SharedCourseOperationResult> ClearDraftAudiencePlanAsync(long courseId, long versionId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(user, ct);
        if (access is null || (!access.CanEdit && !access.CanCreate))
        {
            return SharedCourseOperationResult.Fail(Loc.T("You are not authorized to create or edit shared courses."));
        }

        var version = await db.CourseVersions
            .Include(v => v.Course)
            .FirstOrDefaultAsync(v => v.Id == versionId && v.CourseId == courseId && v.DeletedAt == null && v.Course != null && v.Course.CompanyId == null && v.Course.DeletedAt == null, ct);

        if (version is null || version.Course is null)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Draft version not found."));
        }

        var isDraft = string.Equals(version.Status, "Draft", StringComparison.OrdinalIgnoreCase)
            || string.Equals(version.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase);
        if (!isDraft)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Only Draft or Pending Approval versions can reset their planned audience."));
        }

        var now = DateTimeOffset.UtcNow;
        version.PlannedAudienceJson = null;
        version.IsMandatory = string.Equals(version.Course.EnrolmentMode, "REQUIRED", StringComparison.OrdinalIgnoreCase);
        version.UpdatedAt = now;

        audit.Record(
            db,
            "SharedCourse",
            AuditAction.Update,
            courseId,
            $"Reset planned audience for Draft v{version.VersionNo} of shared course '{version.ResolveTitle(version.Course)}' to inherit live rules",
            new { action = "reset_draft_audience_plan", courseId, versionId, versionNo = version.VersionNo }
        );

        await db.SaveChangesAsync(ct);
        return SharedCourseOperationResult.Ok(Loc.T("Draft v{0} planned audience reset to inherit live course audience rules.", version.VersionNo), courseId, versionId);
    }

    public async Task<SharedCourseOperationResult> SyncRequiredEnrolmentsAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(user, ct);
        if (access is null || (!access.CanEdit && !access.CanCreate))
        {
            return SharedCourseOperationResult.Fail(Loc.T("You are not authorized to create or edit shared courses."));
        }

        var course = await db.Courses
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == courseId && c.CompanyId == null && c.DeletedAt == null, ct);

        if (course is null)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Course not found."));
        }

        if (!string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase))
        {
            return SharedCourseOperationResult.Fail(Loc.T("Course must be published before syncing eligible learners."));
        }

        if (!string.Equals(course.EnrolmentMode, "REQUIRED", StringComparison.OrdinalIgnoreCase))
        {
            return SharedCourseOperationResult.Fail(Loc.T("Eligible learner sync is only available when enrolment mode is REQUIRED."));
        }

        var count = await courseAccess.AutoEnrollCourseAsync(course.Id, ct);
        return SharedCourseOperationResult.Ok(Loc.T("Synchronized eligible learners: {0} new enrolment(s) created.", count), course.Id);
    }

    private async Task UpdateAudienceAsync(
        long courseId,
        string scope,
        List<long>? selectedCompanyIds,
        List<long>? allDeptsCompanyIds,
        List<CompanyDepartmentSelection>? selectedDepartments,
        CancellationToken ct)
    {
        var existingCompanies = await db.CourseAudienceCompanies.Where(ac => ac.CourseId == courseId).ToListAsync(ct);
        var existingDepts = await db.CourseAudienceDepartments.Where(ad => ad.CourseId == courseId).ToListAsync(ct);

        if (string.Equals(scope, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            // Soft delete existing audience entries
            foreach (var ac in existingCompanies.Where(c => c.DeletedAt == null))
            {
                ac.DeletedAt = DateTimeOffset.UtcNow;
            }
            foreach (var ad in existingDepts.Where(d => d.DeletedAt == null))
            {
                ad.DeletedAt = DateTimeOffset.UtcNow;
            }
            return;
        }

        var companies = selectedCompanyIds?.Distinct().ToList() ?? [];
        var allDepts = (allDeptsCompanyIds ?? []).ToHashSet();
        var depts = selectedDepartments ?? [];

        // 1. Process companies
        foreach (var compId in companies)
        {
            var isAllDepts = allDepts.Contains(compId);
            var existing = existingCompanies.FirstOrDefault(ac => ac.CompanyId == compId);
            if (existing is not null)
            {
                existing.AllDepartments = isAllDepts;
                existing.DeletedAt = null;
            }
            else
            {
                db.CourseAudienceCompanies.Add(new CourseAudienceCompany
                {
                    CourseId = courseId,
                    CompanyId = compId,
                    AllDepartments = isAllDepts,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }
        }

        foreach (var ec in existingCompanies.Where(c => !companies.Contains(c.CompanyId) && c.DeletedAt == null))
        {
            ec.DeletedAt = DateTimeOffset.UtcNow;
        }

        // 2. Process departments
        foreach (var d in depts)
        {
            var existing = existingDepts.FirstOrDefault(ad => ad.CompanyId == d.CompanyId && ad.DepartmentId == d.DepartmentId);
            if (existing is not null)
            {
                existing.DeletedAt = null;
            }
            else
            {
                db.CourseAudienceDepartments.Add(new CourseAudienceDepartment
                {
                    CourseId = courseId,
                    CompanyId = d.CompanyId,
                    DepartmentId = d.DepartmentId,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }
        }

        var currentDeptPairs = depts.Select(d => $"{d.CompanyId}_{d.DepartmentId}").ToHashSet();
        foreach (var ed in existingDepts.Where(d => !currentDeptPairs.Contains($"{d.CompanyId}_{d.DepartmentId}") && d.DeletedAt == null))
        {
            ed.DeletedAt = DateTimeOffset.UtcNow;
        }
    }

    private async Task<SharedCourseOperationResult> ExecuteInTransactionAsync(
        Func<CancellationToken, Task<SharedCourseOperationResult>> work, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction != null) return await work(cancellationToken);
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var result = await work(ct);
            if (result.Succeeded) await tx.CommitAsync(ct);
            else await tx.RollbackAsync(ct);
            return result;
        }, cancellationToken);
    }

    private SharedCourseOperationResult? ValidateVersionForRelease(CourseVersion version)
    {
        var activeModules = version.Modules.Where(m => m.DeletedAt == null).ToList();
        if (activeModules.Count == 0)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Version must contain at least one module before it can be submitted or published."));
        }

        if (version.Quiz != null && version.Quiz.DeletedAt == null)
        {
            var quizErrors = _courseContent.ValidateQuizEntity(version.Quiz);
            if (quizErrors.Count > 0)
            {
                return SharedCourseOperationResult.Fail(Loc.T("Quiz validation failed: {0}", string.Join("; ", quizErrors)));
            }
        }

        var course = version.Course;
        var plannedAudience = TryParseDraftAudiencePlan(version.PlannedAudienceJson);
        var effectiveMode = plannedAudience?.EnrolmentMode ?? course?.EnrolmentMode;
        var effectiveDueDays = plannedAudience is not null ? plannedAudience.DueDays : course?.DueDays;
        if (string.Equals(effectiveMode, "REQUIRED", StringComparison.OrdinalIgnoreCase))
        {
            if (!effectiveDueDays.HasValue || effectiveDueDays.Value <= 0)
            {
                return SharedCourseOperationResult.Fail(Loc.T("Courses with REQUIRED enrolment mode must specify due days greater than 0."));
            }
        }

        return null;
    }

    public async Task<SharedCourseOperationResult> SubmitVersionAsync(long courseId, long versionId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(user, ct);
        if (access is null || (!access.CanEdit && !access.CanCreate))
        {
            return SharedCourseOperationResult.Fail(Loc.T("You do not have permission to submit courses for approval."));
        }

        var version = await db.CourseVersions
            .AsSplitQuery()
            .Include(v => v.Course)
            .Include(v => v.Modules.Where(m => m.DeletedAt == null))
                .ThenInclude(m => m.Blocks.Where(b => b.DeletedAt == null))
            .Include(v => v.Quiz)
                .ThenInclude(q => q!.Questions.Where(qn => qn.DeletedAt == null))
                    .ThenInclude(qn => qn.Options.Where(o => o.DeletedAt == null))
            .FirstOrDefaultAsync(v => v.Id == versionId && v.CourseId == courseId && v.DeletedAt == null, ct);

        if (version is null)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Version not found."));
        }

        if (version.Status != "Draft")
        {
            return SharedCourseOperationResult.Fail(Loc.T("Only Draft versions can be submitted. Current status: {0}", Loc.T(version.Status)));
        }

        var validationError = ValidateVersionForRelease(version);
        if (validationError != null)
        {
            return validationError;
        }

        var userIdStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var userId);

        version.Status = "PendingApproval";
        version.SubmittedBy = userId > 0 ? userId : null;
        version.SubmittedAt = DateTimeOffset.UtcNow;

        if (version.Course != null && version.Course.Status != "Published")
        {
            version.Course.Status = "PendingApproval";
        }

        var submittedTitle = version.ResolveTitle(version.Course);
        audit.Record(
            db,
            "SharedCourse",
            AuditAction.Update,
            courseId,
            $"Submitted shared course '{submittedTitle}' (Version {version.VersionNo}) for approval",
            new { courseId, versionId, versionNo = version.VersionNo, title = submittedTitle, status = "PendingApproval", submittedBy = userId }
        );

        await db.SaveChangesAsync(ct);
        return SharedCourseOperationResult.Ok(Loc.T("Version submitted for approval."), courseId, versionId);
    }

    public async Task<SharedCourseOperationResult> PublishVersionAsync(long courseId, long versionId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        return await ExecuteInTransactionAsync(async ct =>
        {
            var access = await GetAccessAsync(user, ct);
            if (access is null || !access.CanApprove)
            {
                return SharedCourseOperationResult.Fail(Loc.T("You do not have permission to publish or approve courses."));
            }

            var version = await db.CourseVersions
                .AsSplitQuery()
                .Include(v => v.Course)
                .Include(v => v.Modules.Where(m => m.DeletedAt == null))
                    .ThenInclude(m => m.Blocks.Where(b => b.DeletedAt == null))
                .Include(v => v.Quiz)
                    .ThenInclude(q => q!.Questions.Where(qn => qn.DeletedAt == null))
                        .ThenInclude(qn => qn.Options.Where(o => o.DeletedAt == null))
                .FirstOrDefaultAsync(v => v.Id == versionId && v.CourseId == courseId && v.DeletedAt == null, ct);

            if (version is null)
            {
                return SharedCourseOperationResult.Fail(Loc.T("Version not found."));
            }

            if (version.Status == "Published")
            {
                return SharedCourseOperationResult.Fail(Loc.T("Version is already published."));
            }

            var validationError = ValidateVersionForRelease(version);
            if (validationError != null)
            {
                return validationError;
            }

            var userIdStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
            long.TryParse(userIdStr, out var userId);

            // Separate Approver rule:
            // Approver must differ from the last editor (submitted_by or created_by)
            var requireSeparateApprover = await GetRequireSeparateApproverSettingAsync(ct);
            if (requireSeparateApprover)
            {
                var lastEditorId = version.SubmittedBy ?? version.CreatedBy;
                if (lastEditorId.HasValue && userId > 0 && lastEditorId.Value == userId)
                {
                    return SharedCourseOperationResult.Fail(Loc.T("An approver must differ from the last editor. Assign another platform administrator to publish."));
                }
            }

            var now = DateTimeOffset.UtcNow;
            version.Status = "Published";
            version.PublishedBy = userId > 0 ? userId : null;
            version.PublishedAt = now;

            var course = version.Course;
            var appliedPlannedAudience = false;
            if (course != null)
            {
                version.ApplyMetadataTo(course);

                var plannedAudience = TryParseDraftAudiencePlan(version.PlannedAudienceJson);
                if (plannedAudience is not null)
                {
                    var (planErr, planMode, planScope) = await ValidateAudienceRulesAsync(
                        plannedAudience.EnrolmentMode,
                        plannedAudience.DueDays,
                        plannedAudience.AudienceScope,
                        plannedAudience.SelectedCompanyIds,
                        plannedAudience.SelectedDepartments,
                        ct);
                    if (planErr != null)
                    {
                        return planErr;
                    }

                    course.EnrolmentMode = planMode;
                    course.DueDays = plannedAudience.DueDays;
                    course.AudienceScope = planScope;
                    await UpdateAudienceAsync(
                        course.Id,
                        planScope,
                        plannedAudience.SelectedCompanyIds,
                        plannedAudience.AllDepartmentsCompanyIds,
                        plannedAudience.SelectedDepartments,
                        ct);
                    version.PlannedAudienceJson = null;
                    appliedPlannedAudience = true;
                }

                var effectiveIsMandatory = string.Equals(course.EnrolmentMode, "REQUIRED", StringComparison.OrdinalIgnoreCase);
                course.IsMandatory = effectiveIsMandatory;
                version.IsMandatory = effectiveIsMandatory;
                course.Status = "Published";
                var versionDuration = version.Modules.Where(m => m.DeletedAt == null).Sum(m => Math.Max(0, m.DurationMinutes));
                if (versionDuration > 0)
                {
                    version.DurationMinutes = versionDuration;
                    course.DurationMinutes = versionDuration;
                }
                course.UpdatedAt = now;
                course.UpdatedBy = userId > 0 ? userId : null;

                // Retire any older published versions for this course
                var olderVersions = await db.CourseVersions
                    .Where(v => v.CourseId == courseId && v.Id != versionId && v.Status == "Published" && v.DeletedAt == null)
                    .ToListAsync(ct);

                foreach (var old in olderVersions)
                {
                    old.Status = "Retired";
                    old.RetiredAt = now;
                    old.RetiredBy = userId > 0 ? userId : null;
                }
            }

            audit.Record(
                db,
                "SharedCourse",
                AuditAction.Update,
                courseId,
                appliedPlannedAudience
                    ? $"Published shared course '{course?.Title}' (Version {version.VersionNo}) and activated planned audience rules ({course?.EnrolmentMode}, {course?.AudienceScope})"
                    : $"Published shared course '{course?.Title}' (Version {version.VersionNo})",
                new { courseId, versionId, versionNo = version.VersionNo, status = "Published", publishedBy = userId, appliedPlannedAudience, mode = course?.EnrolmentMode, scope = course?.AudienceScope }
            );

            await db.SaveChangesAsync(ct);

            var preAssignedEnrolledCount = 0;
            if (course != null)
            {
                preAssignedEnrolledCount = await MaterializeSharedPreAssignmentsAsync(
                    course,
                    version,
                    userId > 0 ? userId : null,
                    now,
                    ct);
            }

            // If mode is REQUIRED, auto-enrol all currently eligible employees
            if (course != null && string.Equals(course.EnrolmentMode, "REQUIRED", StringComparison.OrdinalIgnoreCase))
            {
                await courseAccess.AutoEnrollCourseAsync(course.Id, db, ct);
            }

            var publishMessage = preAssignedEnrolledCount > 0
                ? Loc.T("Version {0} published successfully. {1} pre-assigned learner(s) enrolled.", version.VersionNo, preAssignedEnrolledCount)
                : Loc.T("Version {0} published successfully.", version.VersionNo);

            return SharedCourseOperationResult.Ok(publishMessage, courseId, versionId, preAssignedEnrolledCount);
        }, ct);
    }

    private async Task<int> MaterializeSharedPreAssignmentsAsync(
        Course course,
        CourseVersion version,
        long? publisherUserId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var preAssignments = await db.CourseVersionPreAssignments
            .Include(p => p.Employee)
            .Where(p => p.CourseVersionId == version.Id
                && p.CourseId == course.Id
                && p.DeletedAt == null)
            .ToListAsync(ct);

        if (preAssignments.Count == 0)
        {
            return 0;
        }

        var preCompanyIds = preAssignments.Select(p => p.CompanyId).Distinct().ToList();
        var activeCompanies = await db.Companies
            .AsNoTracking()
            .Where(c => preCompanyIds.Contains(c.Id) && c.DeletedAt == null && c.IsActive)
            .Select(c => new { c.Id, c.Timezone })
            .ToDictionaryAsync(c => c.Id, c => c.Timezone, ct);

        HashSet<long>? selectedAudienceCompanyIds = null;
        if (!string.Equals(course.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            selectedAudienceCompanyIds = await db.CourseAudienceCompanies
                .AsNoTracking()
                .Where(ac => ac.CourseId == course.Id && ac.DeletedAt == null)
                .Select(ac => ac.CompanyId)
                .ToHashSetAsync(ct);
        }

        var companyTzInfo = new Dictionary<long, (DateOnly Today, TimeZoneInfo Zone)>();
        foreach (var (compId, tzId) in activeCompanies)
        {
            var zone = CompanyTimeService.Resolve(tzId);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
            companyTzInfo[compId] = (today, zone);
        }

        var existingForVersion = await db.CourseEnrollments
            .Where(e => e.CourseId == course.Id && e.CourseVersionId == version.Id && e.DeletedAt == null)
            .ToListAsync(ct);
        var existingActiveEmpIds = existingForVersion
            .Where(e => !e.RemovedByHr)
            .Select(e => e.EmployeeId)
            .ToHashSet();
        var removedForVersionMap = existingForVersion
            .Where(e => e.RemovedByHr)
            .GroupBy(e => e.EmployeeId)
            .ToDictionary(g => g.Key, g => g.First());

        var candidateEmpIds = preAssignments.Select(p => p.EmployeeId).Distinct().ToList();
        var userMap = await db.Users
            .AsNoTracking()
            .Where(u => u.EmployeeId.HasValue && candidateEmpIds.Contains(u.EmployeeId.Value) && u.DeletedAt == null)
            .ToDictionaryAsync(u => u.EmployeeId!.Value, u => u.Id, ct);

        var enrolledCount = 0;
        var hasDirtyPreAssignments = false;
        var newlyNotified = new List<(long UserId, long CompanyId)>();

        foreach (var pre in preAssignments)
        {
            var isCompanyActive = activeCompanies.ContainsKey(pre.CompanyId);
            var isCompanyInAudience = isCompanyActive && (selectedAudienceCompanyIds == null || selectedAudienceCompanyIds.Contains(pre.CompanyId));
            var isEmployeeValid = pre.Employee is not null
                && pre.Employee.DeletedAt == null
                && pre.Employee.IsActive
                && pre.Employee.CompanyId == pre.CompanyId;

            if (!isCompanyInAudience || !isEmployeeValid)
            {
                pre.DeletedAt = now;
                pre.UpdatedAt = now;
                hasDirtyPreAssignments = true;
                continue;
            }

            var (today, companyZone) = companyTzInfo[pre.CompanyId];
            if (version.AvailableUntil.HasValue && today > version.AvailableUntil.Value)
            {
                // Keep pre-assignment untouched when version's availability window is already expired
                continue;
            }

            if (existingActiveEmpIds.Contains(pre.EmployeeId))
            {
                pre.DeletedAt = now;
                pre.UpdatedAt = now;
                hasDirtyPreAssignments = true;
                continue;
            }

            DateTimeOffset? dueDate;
            if (pre.ExplicitDueDate.HasValue)
            {
                dueDate = CourseVersionService.ToEndOfDayUtc(pre.ExplicitDueDate.Value, companyZone);
            }
            else
            {
                var effectiveDueDays = pre.DueDaysOverride ?? course.DueDays;
                if (effectiveDueDays.HasValue && effectiveDueDays.Value > 0)
                {
                    var anchorDate = now;
                    if (version.AvailableFrom.HasValue && version.AvailableFrom.Value > today)
                    {
                        var localStart = DateTime.SpecifyKind(version.AvailableFrom.Value.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
                        var utcStart = TimeZoneInfo.ConvertTimeToUtc(localStart, companyZone);
                        anchorDate = new DateTimeOffset(utcStart, TimeSpan.Zero);
                    }
                    dueDate = anchorDate.AddDays(effectiveDueDays.Value);
                }
                else
                {
                    dueDate = null;
                }
            }
            dueDate = CourseVersionService.ClampDueDate(dueDate, version.AvailableUntil, companyZone);

            userMap.TryGetValue(pre.EmployeeId, out var empUserId);
            var assignedBy = pre.AssignedByUserId ?? publisherUserId;

            if (removedForVersionMap.TryGetValue(pre.EmployeeId, out var previouslyRemoved))
            {
                previouslyRemoved.RemovedByHr = false;
                previouslyRemoved.RemovalReason = null;
                previouslyRemoved.Status = "In Progress";
                previouslyRemoved.EnrolSource = "ASSIGNED";
                previouslyRemoved.AssignedByUserId = assignedBy;
                previouslyRemoved.ProgressPercentage = 0;
                previouslyRemoved.CompletedItemsCsv = string.Empty;
                previouslyRemoved.QuizScore = null;
                previouslyRemoved.CompletionDate = null;
                previouslyRemoved.EnrolledAt = now;
                previouslyRemoved.DueDate = dueDate;
                previouslyRemoved.UpdatedAt = now;
            }
            else
            {
                db.CourseEnrollments.Add(new CourseEnrollment
                {
                    CompanyId = pre.CompanyId,
                    CourseId = course.Id,
                    CourseVersionId = version.Id,
                    EmployeeId = pre.EmployeeId,
                    UserId = empUserId > 0 ? empUserId : null,
                    Status = "In Progress",
                    EnrolSource = "ASSIGNED",
                    AssignedByUserId = assignedBy,
                    ProgressPercentage = 0,
                    CompletedItemsCsv = string.Empty,
                    EnrolledAt = now,
                    DueDate = dueDate,
                    CreatedAt = now
                });
            }

            existingActiveEmpIds.Add(pre.EmployeeId);
            enrolledCount++;

            audit.Record(
                db,
                "CourseEnrollment",
                AuditAction.Create,
                course.Id,
                $"Materialized pre-assignment for {pre.Employee!.FullName} on shared course '{course.Title}' (v{version.VersionNo})",
                new
                {
                    action = "assign_pre_assigned",
                    courseId = course.Id,
                    courseTitle = course.Title,
                    employeeId = pre.EmployeeId,
                    companyId = pre.CompanyId,
                    assignedByUserId = assignedBy,
                    source = "ASSIGNED",
                    versionId = version.Id,
                    versionNo = version.VersionNo
                }
            );

            if (empUserId > 0)
            {
                newlyNotified.Add((empUserId, pre.CompanyId));
            }

            pre.DeletedAt = now;
            pre.UpdatedAt = now;
            hasDirtyPreAssignments = true;
        }

        if (hasDirtyPreAssignments || enrolledCount > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        if (newlyNotified.Count > 0)
        {
            var notifEvent = new NotificationEvent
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

            foreach (var (empUserId, compId) in newlyNotified)
            {
                db.NotificationRecipients.Add(new NotificationRecipient
                {
                    EventId = notifEvent.Id,
                    UserId = empUserId,
                    CompanyId = compId,
                    DeduplicationKey = $"learning-assigned-{course.Id}-{version.Id}-{empUserId}",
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

            await db.SaveChangesAsync(ct);
        }

        return enrolledCount;
    }

    public async Task<SharedCourseOperationResult> RetireVersionAsync(long courseId, long versionId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(user, ct);
        if (access is null || !access.CanApprove)
        {
            return SharedCourseOperationResult.Fail(Loc.T("You do not have permission to retire courses."));
        }

        var version = await db.CourseVersions
            .Include(v => v.Course)
            .FirstOrDefaultAsync(v => v.Id == versionId && v.CourseId == courseId && v.DeletedAt == null, ct);

        if (version is null)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Version not found."));
        }

        var userIdStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var userId);
        var now = DateTimeOffset.UtcNow;

        version.Status = "Retired";
        version.RetiredBy = userId > 0 ? userId : null;
        version.RetiredAt = now;

        // Check if there are other published versions
        var hasOtherPublished = await db.CourseVersions
            .AnyAsync(v => v.CourseId == courseId && v.Id != versionId && v.Status == "Published" && v.DeletedAt == null, ct);

        if (!hasOtherPublished && version.Course != null)
        {
            version.Course.Status = "Retired";
            version.Course.UpdatedAt = now;
            version.Course.UpdatedBy = userId > 0 ? userId : null;
        }

        audit.Record(
            db,
            "SharedCourse",
            AuditAction.Update,
            courseId,
            $"Retired shared course '{version.Course?.Title}' (Version {version.VersionNo})",
            new { courseId, versionId, versionNo = version.VersionNo, status = "Retired", retiredBy = userId }
        );

        await db.SaveChangesAsync(ct);
        return SharedCourseOperationResult.Ok(Loc.T("Version {0} retired.", version.VersionNo), courseId, versionId);
    }

    public Task<SharedCourseOperationResult> CreateDraftFromPublishedAsync(long courseId, ClaimsPrincipal user, string? changeNote, CancellationToken ct = default)
        => CreateDraftFromVersionAsync(courseId, null, user, changeNote, ct);

    public async Task<SharedCourseOperationResult> CreateDraftFromVersionAsync(long courseId, long? sourceVersionId, ClaimsPrincipal user, string? changeNote, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(user, ct);
        if (access is null || (!access.CanEdit && !access.CanCreate))
        {
            return SharedCourseOperationResult.Fail(Loc.T("You do not have permission to create drafts."));
        }

        var course = await db.Courses
            .Include(c => c.Versions)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.CompanyId == null && c.DeletedAt == null, ct);

        if (course is null)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Course not found."));
        }

        // Only one Draft or PendingApproval version per course
        var existingActive = course.Versions
            .FirstOrDefault(v => (v.Status == "Draft" || v.Status == "PendingApproval") && v.DeletedAt == null);

        if (existingActive is not null)
        {
            return SharedCourseOperationResult.Ok(
                Loc.T("Opened existing {0} version {1}.", Loc.T(existingActive.Status), existingActive.VersionNo),
                course.Id,
                existingActive.Id
            );
        }

        var sourceVersion = (sourceVersionId.HasValue
            ? course.Versions.FirstOrDefault(v => v.Id == sourceVersionId.Value && v.DeletedAt == null)
            : null)
            ?? course.Versions
                .Where(v => v.Status == "Published" && v.DeletedAt == null)
                .OrderByDescending(v => v.VersionNo)
                .FirstOrDefault()
            ?? course.Versions
                .Where(v => v.DeletedAt == null)
                .OrderByDescending(v => v.VersionNo)
                .FirstOrDefault();

        var userIdStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var userId);
        var now = DateTimeOffset.UtcNow;

        var nextVersionNo = (course.Versions.Max(v => (int?)v.VersionNo) ?? 0) + 1;

        var newDraft = new CourseVersion
        {
            CourseId = course.Id,
            VersionNo = nextVersionNo,
            Status = "Draft",
            ChangeNote = string.IsNullOrWhiteSpace(changeNote)
                ? $"Revision from Version {sourceVersion?.VersionNo ?? 1}"
                : changeNote.Trim(),
            AvailableFrom = null,
            AvailableUntil = null,
            CreatedAt = now,
            CreatedBy = userId > 0 ? userId : null
        };
        newDraft.CopyMetadataFrom(sourceVersion, course);
        db.CourseVersions.Add(newDraft);
        await db.SaveChangesAsync(ct);

        // Copy modules, blocks, quiz, questions from sourceVersion into newDraft
        if (sourceVersion is not null)
        {
            var includeLegacy = sourceVersion.VersionNo == 1;
            var sourceModules = await db.CourseModules
                .Include(m => m.Blocks)
                .Where(m => (m.CourseVersionId == sourceVersion.Id || (includeLegacy && m.CourseVersionId == null && m.CourseId == course.Id)) && m.DeletedAt == null)
                .OrderBy(m => m.SortOrder)
                .ToListAsync(ct);

            foreach (var sm in sourceModules)
            {
                var newModule = new CourseModule
                {
                    CourseId = course.Id,
                    CourseVersionId = newDraft.Id,
                    Title = sm.Title,
                    DurationMinutes = sm.DurationMinutes,
                    SortOrder = sm.SortOrder,
                    CreatedAt = now
                };
                db.CourseModules.Add(newModule);
                await db.SaveChangesAsync(ct);

                foreach (var sb in sm.Blocks.Where(b => b.DeletedAt == null).OrderBy(b => b.SortOrder))
                {
                    db.CourseContentBlocks.Add(new CourseContentBlock
                    {
                        ModuleId = newModule.Id,
                        BlockType = sb.BlockType,
                        Content = sb.Content,
                        SortOrder = sb.SortOrder,
                        CreatedAt = now
                    });
                }
            }

            var sourceQuiz = await db.CourseQuizzes
                .Include(q => q.Questions)
                    .ThenInclude(x => x.Options)
                .FirstOrDefaultAsync(q => (q.CourseVersionId == sourceVersion.Id || (includeLegacy && q.CourseVersionId == null && q.CourseId == course.Id)) && q.DeletedAt == null, ct);

            if (sourceQuiz is not null)
            {
                var newQuiz = new CourseQuiz
                {
                    CourseId = course.Id,
                    CourseVersionId = newDraft.Id,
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
                db.CourseQuizzes.Add(newQuiz);
                await db.SaveChangesAsync(ct);

                foreach (var sq in sourceQuiz.Questions.Where(x => x.DeletedAt == null).OrderBy(x => x.SortOrder))
                {
                    var newQuestion = new QuizQuestion
                    {
                        QuizId = newQuiz.Id,
                        QuestionText = sq.QuestionText,
                        CorrectOptionIndex = sq.CorrectOptionIndex,
                        SortOrder = sq.SortOrder,
                        CreatedAt = now
                    };
                    db.QuizQuestions.Add(newQuestion);
                    await db.SaveChangesAsync(ct);

                    foreach (var so in sq.Options.Where(o => o.DeletedAt == null).OrderBy(o => o.OptionIndex))
                    {
                        db.QuizOptions.Add(new QuizOption
                        {
                            QuestionId = newQuestion.Id,
                            OptionText = so.OptionText,
                            OptionIndex = so.OptionIndex,
                            CreatedAt = now
                        });
                    }
                }
            }
        }

        audit.Record(
            db,
            "SharedCourse",
            AuditAction.Create,
            course.Id,
            $"Created new Draft Version {newDraft.VersionNo} for shared course '{course.Title}'",
            new { courseId, versionId = newDraft.Id, versionNo = newDraft.VersionNo, sourceVersionNo = sourceVersion?.VersionNo, changeNote = newDraft.ChangeNote }
        );

        await db.SaveChangesAsync(ct);
        return SharedCourseOperationResult.Ok(Loc.T("Created new Draft Version {0}.", newDraft.VersionNo), course.Id, newDraft.Id);
    }

    public async Task<SharedCourseOperationResult> MoveLearnersToLatestVersionAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(user, ct);
        if (access is null || (!access.CanEdit && !access.CanApprove))
        {
            return SharedCourseOperationResult.Fail(Loc.T("You do not have permission to manage course versions."));
        }

        var course = await db.Courses
            .Include(c => c.Versions)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.CompanyId == null && c.DeletedAt == null, ct);

        if (course is null)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Course not found."));
        }

        var latestPublished = course.Versions
            .Where(v => v.Status == "Published" && v.DeletedAt == null)
            .OrderByDescending(v => v.VersionNo)
            .FirstOrDefault();

        if (latestPublished is null)
        {
            return SharedCourseOperationResult.Fail(Loc.T("No published version available to move learners to."));
        }

        // Only learners with incomplete enrolments are moved
        var activeEnrollments = await db.CourseEnrollments
            .Include(e => e.Progress)
            .Where(e => e.CourseId == courseId && e.Status != "Completed" && e.DeletedAt == null && !e.RemovedByHr
                && (e.CourseVersionId == null || e.CourseVersionId != latestPublished.Id))
            .ToListAsync(ct);

        if (activeEnrollments.Count == 0)
        {
            return SharedCourseOperationResult.Ok(Loc.T("No in-progress learners needed to be moved."), courseId, latestPublished.Id);
        }

        var alreadyOnTargetEmpIds = await db.CourseEnrollments
            .AsNoTracking()
            .Where(e => e.CourseId == courseId && e.CourseVersionId == latestPublished.Id && e.DeletedAt == null)
            .Select(e => e.EmployeeId)
            .ToHashSetAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var movedCount = 0;
        foreach (var enr in activeEnrollments)
        {
            if (alreadyOnTargetEmpIds.Contains(enr.EmployeeId))
            {
                continue;
            }

            enr.CourseVersionId = latestPublished.Id;
            enr.ProgressPercentage = 0;
            enr.CompletedItemsCsv = string.Empty;
            enr.QuizScore = null;
            enr.UpdatedAt = now;

            // Remove existing progress records for the previous version
            if (enr.Progress.Count > 0)
            {
                db.CourseEnrollmentProgress.RemoveRange(enr.Progress);
            }

            alreadyOnTargetEmpIds.Add(enr.EmployeeId);
            movedCount++;
        }

        var userIdStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var userId);

        audit.Record(
            db,
            "SharedCourse",
            AuditAction.Update,
            courseId,
            $"Moved {movedCount} in-progress learner(s) to Version {latestPublished.VersionNo}",
            new { courseId, versionId = latestPublished.Id, versionNo = latestPublished.VersionNo, learnerCount = movedCount, movedBy = userId }
        );

        await db.SaveChangesAsync(ct);
        return SharedCourseOperationResult.Ok(Loc.T("Successfully moved {0} learner(s) to Version {1}.", movedCount, latestPublished.VersionNo), courseId, latestPublished.Id);
    }

    public async Task<SharedCourseOperationResult> ArchiveCourseAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(user, ct);
        if (access is null || !access.CanDelete)
        {
            return SharedCourseOperationResult.Fail(Loc.T("You do not have permission to archive courses."));
        }

        var course = await db.Courses
            .FirstOrDefaultAsync(c => c.Id == courseId && c.CompanyId == null && c.DeletedAt == null, ct);

        if (course is null)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Course not found."));
        }

        var userIdStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var userId);
        var now = DateTimeOffset.UtcNow;

        course.DeletedAt = now;
        course.UpdatedAt = now;
        course.UpdatedBy = userId > 0 ? userId : null;

        audit.Record(
            db,
            "SharedCourse",
            AuditAction.Delete,
            courseId,
            $"Archived shared course '{course.Title}'",
            new { action = "archive", courseId, title = course.Title }
        );

        await db.SaveChangesAsync(ct);
        return SharedCourseOperationResult.Ok(Loc.T("Course '{0}' has been archived.", course.Title), courseId);
    }

    public async Task<SharedCourseOperationResult> RestoreCourseAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(user, ct);
        if (access is null || (!access.CanEdit && !access.CanDelete))
        {
            return SharedCourseOperationResult.Fail(Loc.T("You do not have permission to restore courses."));
        }

        var course = await db.Courses
            .FirstOrDefaultAsync(c => c.Id == courseId && c.CompanyId == null && c.DeletedAt != null, ct);

        if (course is null)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Archived course not found."));
        }

        var userIdStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var userId);
        var now = DateTimeOffset.UtcNow;

        course.DeletedAt = null;
        course.UpdatedAt = now;
        course.UpdatedBy = userId > 0 ? userId : null;

        audit.Record(
            db,
            "SharedCourse",
            AuditAction.Update,
            courseId,
            $"Restored archived shared course '{course.Title}'",
            new { action = "restore", courseId, title = course.Title, status = course.Status }
        );

        await db.SaveChangesAsync(ct);
        return SharedCourseOperationResult.Ok(Loc.T("Course '{0}' has been restored.", course.Title), courseId);
    }

    public async Task<SharedCourseOperationResult> DeleteCourseAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(user, ct);
        if (access is null || !access.CanDelete)
        {
            return SharedCourseOperationResult.Fail(Loc.T("You do not have permission to delete courses."));
        }

        var course = await db.Courses
            .AsSplitQuery()
            .Include(c => c.Versions)
            .Include(c => c.Enrollments)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.CompanyId == null && c.DeletedAt == null, ct);

        if (course is null)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Course not found."));
        }

        // Hard/soft delete blocked if enrolments exist
        var hasEnrolments = await db.CourseEnrollments.AnyAsync(e => e.CourseId == courseId && e.DeletedAt == null, ct);
        if (hasEnrolments)
        {
            return SharedCourseOperationResult.Fail(Loc.T("A course with existing enrolments cannot be deleted. Retire the course instead to preserve learner history and certificates."));
        }

        var now = DateTimeOffset.UtcNow;
        course.DeletedAt = now;
        foreach (var v in course.Versions)
        {
            v.DeletedAt = now;
        }

        audit.Record(
            db,
            "SharedCourse",
            AuditAction.Delete,
            courseId,
            $"Deleted shared course '{course.Title}'",
            new { courseId, title = course.Title }
        );

        await db.SaveChangesAsync(ct);
        return SharedCourseOperationResult.Ok(Loc.T("Course deleted successfully."), courseId);
    }

    public async Task<SharedCourseOperationResult> DiscardDraftVersionAsync(long courseId, long versionId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(user, ct);
        if (access is null || (!access.CanEdit && !access.CanDelete))
        {
            return SharedCourseOperationResult.Fail(Loc.T("Cannot discard draft version."));
        }

        var version = await db.CourseVersions
            .AsSplitQuery()
            .Include(v => v.Course)
            .Include(v => v.Modules)
                .ThenInclude(m => m.Blocks)
            .Include(v => v.Quiz)
                .ThenInclude(q => q!.Questions)
                    .ThenInclude(qn => qn.Options)
            .FirstOrDefaultAsync(v => v.Id == versionId && v.CourseId == courseId && v.DeletedAt == null, ct);

        if (version is null || version.Course is null || version.Course.DeletedAt != null || version.Course.CompanyId != null)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Draft version not found."));
        }

        if (!string.Equals(version.Status, "Draft", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(version.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase))
        {
            return SharedCourseOperationResult.Fail(Loc.T("Only Draft or Pending Approval versions can be discarded."));
        }

        var hasOtherVersion = await db.CourseVersions
            .AsNoTracking()
            .AnyAsync(v => v.CourseId == courseId && v.Id != version.Id && v.DeletedAt == null, ct);
        if (!hasOtherVersion)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Cannot discard the only version of a course. Archive the course instead."));
        }

        var hasEnrollments = await db.CourseEnrollments
            .AsNoTracking()
            .AnyAsync(e => e.CourseId == courseId && e.CourseVersionId == version.Id && e.DeletedAt == null, ct);
        if (hasEnrollments)
        {
            return SharedCourseOperationResult.Fail(Loc.T("Cannot discard a version that already has learner enrollments."));
        }

        var now = DateTimeOffset.UtcNow;
        version.DeletedAt = now;
        version.UpdatedAt = now;

        foreach (var mod in version.Modules.Where(m => m.DeletedAt == null))
        {
            mod.DeletedAt = now;
            foreach (var block in mod.Blocks.Where(b => b.DeletedAt == null))
            {
                block.DeletedAt = now;
            }
        }

        if (version.Quiz is not null && version.Quiz.DeletedAt == null)
        {
            version.Quiz.DeletedAt = now;
            foreach (var q in version.Quiz.Questions.Where(qn => qn.DeletedAt == null))
            {
                q.DeletedAt = now;
                foreach (var opt in q.Options.Where(o => o.DeletedAt == null))
                {
                    opt.DeletedAt = now;
                }
            }
        }

        var preAssignments = await db.CourseVersionPreAssignments
            .Where(p => p.CourseVersionId == version.Id
                && p.CourseId == courseId
                && p.DeletedAt == null)
            .ToListAsync(ct);

        foreach (var pre in preAssignments)
        {
            pre.DeletedAt = now;
            pre.UpdatedAt = now;
        }

        var draftTitle = version.ResolveTitle(version.Course);
        audit.Record(
            db,
            "SharedCourse",
            AuditAction.Delete,
            courseId,
            $"Discarded draft v{version.VersionNo} of shared course '{draftTitle}'",
            new
            {
                action = "discard_draft_version",
                courseId,
                versionId,
                versionNo = version.VersionNo,
                discardedPreAssignmentsCount = preAssignments.Count
            }
        );

        await db.SaveChangesAsync(ct);
        return SharedCourseOperationResult.Ok(Loc.T("Draft v{0} discarded.", version.VersionNo), courseId, versionId);
    }

    public async Task<List<SharedCourseAggregateReportItem>> GetAggregateReportAsync(
        long? courseId = null,
        string? versionFilter = null,
        CancellationToken ct = default,
        long? companyId = null,
        string? status = null,
        string? search = null)
    {
        // COUNTS ONLY. NO LEARNER NAMES.
        var coursesQuery = db.Courses
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.Versions)
            .Include(c => c.AudienceCompanies)
            .Include(c => c.AudienceDepartments)
            .Where(c => c.CompanyId == null && c.DeletedAt == null);

        if (courseId.HasValue && courseId.Value > 0)
        {
            coursesQuery = coursesQuery.Where(c => c.Id == courseId.Value);
        }

        var rawCourses = await coursesQuery.ToListAsync(ct);
        if (rawCourses.Count == 0) return [];

        var companiesQuery = db.Companies
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && c.IsActive);

        if (companyId.HasValue && companyId.Value > 0)
        {
            companiesQuery = companiesQuery.Where(c => c.Id == companyId.Value);
        }

        var companies = await companiesQuery
            .OrderBy(c => c.CompanyName)
            .ToListAsync(ct);
        if (companies.Count == 0) return [];

        var companyIds = companies.Select(c => c.Id).ToHashSet();
        var companyZones = companies.ToDictionary(c => c.Id, c => CompanyTimeService.Resolve(c.Timezone));

        var activeEmployees = await db.Employees
            .AsNoTracking()
            .Where(e => e.DeletedAt == null && e.IsActive && companyIds.Contains(e.CompanyId))
            .Select(e => new { e.Id, e.CompanyId, e.DepartmentId })
            .ToListAsync(ct);

        var rawCourseIds = rawCourses.Select(c => c.Id).ToList();
        var rawEnrollments = await db.CourseEnrollments
            .AsNoTracking()
            .AsSplitQuery()
            .Include(e => e.Version)
            .Include(e => e.Certificates)
            .Where(e => rawCourseIds.Contains(e.CourseId)
                && companyIds.Contains(e.CompanyId)
                && e.DeletedAt == null
                && !e.RemovedByHr)
            .ToListAsync(ct);

        var enrolledCourseIds = rawEnrollments.Select(e => e.CourseId).ToHashSet();

        // Exclude unpublished Draft / PendingApproval / Archived courses unless they have historical enrollments
        var courses = rawCourses
            .Where(c =>
                enrolledCourseIds.Contains(c.Id)
                || string.Equals(c.Status, "Published", StringComparison.OrdinalIgnoreCase)
                || c.Versions.Any(v => v.DeletedAt == null && string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (courses.Count == 0) return [];

        var courseById = courses.ToDictionary(c => c.Id);
        var enrollments = rawEnrollments
            .Where(e => courseById.TryGetValue(e.CourseId, out var crs)
                && !CourseVersionService.IsSupersededIncompleteEnrollment(e, crs)
                && CourseVersionService.MatchesVersionFilter(e, versionFilter, crs))
            .ToList();

        var now = DateTimeOffset.UtcNow;
        var report = new List<SharedCourseAggregateReportItem>();

        foreach (var c in courses)
        {
            var isAllAudience = string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase);
            var audienceCompIds = c.AudienceCompanies.Where(ac => ac.DeletedAt == null).Select(ac => ac.CompanyId).ToHashSet();
            var allDeptCompIds = c.AudienceCompanies.Where(ac => ac.AllDepartments && ac.DeletedAt == null).Select(ac => ac.CompanyId).ToHashSet();
            var specificDepts = c.AudienceDepartments.Where(ad => ad.DeletedAt == null).Select(ad => new { ad.CompanyId, ad.DepartmentId }).ToList();
            var activeVer = c.Versions
                .Where(v => v.DeletedAt == null)
                .OrderByDescending(v => string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(v => v.VersionNo)
                .FirstOrDefault();
            var activeVerNo = activeVer?.VersionNo ?? 1;

            foreach (var comp in companies)
            {
                var compEnrolments = enrollments.Where(e => e.CourseId == c.Id && e.CompanyId == comp.Id).ToList();
                var isCompanyInAudience = isAllAudience || audienceCompIds.Contains(comp.Id);
                if (!isCompanyInAudience && compEnrolments.Count == 0) continue;

                // Calculate eligible employees
                int eligibleCount;
                if (!isCompanyInAudience)
                {
                    eligibleCount = 0;
                }
                else if (isAllAudience || allDeptCompIds.Contains(comp.Id))
                {
                    eligibleCount = activeEmployees.Count(e => e.CompanyId == comp.Id);
                }
                else
                {
                    var compDeptIds = specificDepts.Where(sd => sd.CompanyId == comp.Id).Select(sd => sd.DepartmentId).ToHashSet();
                    eligibleCount = activeEmployees.Count(e => e.CompanyId == comp.Id && compDeptIds.Contains(e.DepartmentId));
                }

                // Skip empty zero-staff, zero-enrolment company rows unless explicitly filtered to that company
                if (eligibleCount == 0 && compEnrolments.Count == 0 && (!companyId.HasValue || companyId.Value <= 0))
                {
                    continue;
                }

                var compZone = companyZones[comp.Id];
                var compToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, compZone).DateTime);

                var enrolledCount = compEnrolments.Count;
                var completedCount = 0;
                var expiredCertCount = 0;
                var inProgressCount = 0;
                var overdueCount = 0;

                foreach (var enr in compEnrolments)
                {
                    var isCompletedRaw = string.Equals(enr.Status, "Completed", StringComparison.OrdinalIgnoreCase);
                    var activeCert = enr.Certificates.FirstOrDefault(cert => cert.DeletedAt == null && cert.SupersededAt == null);
                    var isCertExpired = isCompletedRaw && activeCert?.ExpiryDate.HasValue == true && activeCert.ExpiryDate.Value < now;

                    if (isCompletedRaw)
                    {
                        if (isCertExpired)
                        {
                            expiredCertCount++;
                        }
                        else
                        {
                            completedCount++;
                        }
                    }
                    else
                    {
                        var ver = enr.Version
                            ?? (enr.CourseVersionId.HasValue
                                ? c.Versions.FirstOrDefault(v => v.Id == enr.CourseVersionId.Value && v.DeletedAt == null)
                                : c.Versions.FirstOrDefault(v => v.VersionNo == 1 && v.DeletedAt == null));
                        var availState = ver is not null
                            ? CourseVersionService.ResolveAvailabilityState(ver, compToday)
                            : CourseAvailabilityState.Active;
                        if (availState != CourseAvailabilityState.Scheduled && availState != CourseAvailabilityState.Expired)
                        {
                            inProgressCount++;
                            if (enr.DueDate.HasValue && enr.DueDate.Value < now)
                            {
                                overdueCount++;
                            }
                        }
                    }
                }

                report.Add(new SharedCourseAggregateReportItem(
                    c.Id,
                    c.Title,
                    comp.Id,
                    comp.CompanyName,
                    comp.CompanyCode,
                    eligibleCount,
                    enrolledCount,
                    inProgressCount,
                    completedCount,
                    overdueCount,
                    expiredCertCount,
                    activeVerNo,
                    c.Category,
                    c.Status
                ));
            }
        }

        IEnumerable<SharedCourseAggregateReportItem> filtered = report;

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            filtered = filtered.Where(r =>
                r.CourseTitle.Contains(term, StringComparison.OrdinalIgnoreCase)
                || r.CompanyName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || r.CompanyCode.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(r.Category) && r.Category.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var st = status.Trim().ToLowerInvariant();
            filtered = st switch
            {
                "completed" => filtered.Where(r => r.CompletedCount > 0),
                "in progress" or "inprogress" => filtered.Where(r => r.InProgressCount > 0),
                "overdue" => filtered.Where(r => r.OverdueCount > 0),
                "expiredcert" or "expired" or "expired cert" => filtered.Where(r => r.ExpiredCertCount > 0),
                _ => filtered
            };
        }

        return filtered.OrderBy(r => r.CourseTitle).ThenBy(r => r.CompanyName).ToList();
    }

    public async Task<List<SharedCourseAggregateReportItem>> GetPlannedAudienceBreakdownAsync(
        long courseId,
        DraftAudiencePlan plan,
        CancellationToken ct = default)
    {
        var courseTitle = await db.Courses
            .AsNoTracking()
            .Where(c => c.Id == courseId && c.CompanyId == null && c.DeletedAt == null)
            .Select(c => c.Title)
            .FirstOrDefaultAsync(ct) ?? "Shared Course";

        var companies = await db.Companies
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && c.IsActive)
            .OrderBy(c => c.CompanyName)
            .ToListAsync(ct);

        var activeEmployees = await db.Employees
            .AsNoTracking()
            .Where(e => e.DeletedAt == null && e.IsActive)
            .Select(e => new { e.Id, e.CompanyId, e.DepartmentId })
            .ToListAsync(ct);

        var isAllAudience = string.Equals(plan.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase);
        var audienceCompIds = (plan.SelectedCompanyIds ?? []).ToHashSet();
        var allDeptCompIds = (plan.AllDepartmentsCompanyIds ?? []).ToHashSet();
        var specificDepts = plan.SelectedDepartments ?? [];

        var report = new List<SharedCourseAggregateReportItem>();
        foreach (var comp in companies)
        {
            if (!isAllAudience && !audienceCompIds.Contains(comp.Id)) continue;

            int eligibleCount;
            if (isAllAudience || allDeptCompIds.Contains(comp.Id))
            {
                eligibleCount = activeEmployees.Count(e => e.CompanyId == comp.Id);
            }
            else
            {
                var compDeptIds = specificDepts.Where(sd => sd.CompanyId == comp.Id).Select(sd => sd.DepartmentId).ToHashSet();
                eligibleCount = activeEmployees.Count(e => e.CompanyId == comp.Id && compDeptIds.Contains(e.DepartmentId));
            }

            report.Add(new SharedCourseAggregateReportItem(
                courseId,
                courseTitle,
                comp.Id,
                comp.CompanyName,
                comp.CompanyCode,
                eligibleCount,
                EnrolledCount: 0,
                InProgressCount: 0,
                CompletedCount: 0,
                OverdueCount: 0
            ));
        }

        return report.OrderBy(r => r.CompanyName).ToList();
    }

    public async Task<List<SharedCourseLearnerReportItem>> GetLearnerReportAsync(
        long? courseId = null,
        long? companyId = null,
        string? status = null,
        string? search = null,
        string? versionFilter = null,
        CancellationToken ct = default)
    {
        var coursesQuery = db.Courses
            .AsNoTracking()
            .Where(c => c.CompanyId == null && c.DeletedAt == null);

        if (courseId.HasValue && courseId.Value > 0)
        {
            coursesQuery = coursesQuery.Where(c => c.Id == courseId.Value);
        }

        var sharedCourses = await coursesQuery
            .AsSplitQuery()
            .Select(c => new
            {
                c.Id,
                c.Title,
                c.Category,
                LegacyPassingScore = c.Quizzes
                    .Where(q => q.DeletedAt == null)
                    .OrderBy(q => q.Id)
                    .Select(q => (int?)q.PassingScore)
                    .FirstOrDefault(),
                Versions = c.Versions
                    .Where(v => v.DeletedAt == null)
                    .Select(v => new
                    {
                        v.Id,
                        v.VersionNo,
                        v.Status,
                        v.AvailableFrom,
                        v.AvailableUntil,
                        v.Title,
                        v.Category,
                        QuizPassingScore = v.Quiz != null && v.Quiz.DeletedAt == null ? (int?)v.Quiz.PassingScore : null
                    })
                    .ToList()
            })
            .ToListAsync(ct);
        if (sharedCourses.Count == 0) return [];

        var courseById = sharedCourses.ToDictionary(
            c => c.Id,
            c => new
            {
                c.Id,
                c.Title,
                c.Category,
                c.LegacyPassingScore,
                Versions = c.Versions
                    .Select(v => new CourseVersionDescriptor(v.Id, v.VersionNo, v.Status, v.AvailableFrom, v.AvailableUntil))
                    .ToList(),
                VersionTitles = c.Versions
                    .Where(v => !string.IsNullOrWhiteSpace(v.Title))
                    .ToDictionary(v => v.Id, v => v.Title!),
                VersionCategories = c.Versions
                    .Where(v => !string.IsNullOrWhiteSpace(v.Title))
                    .ToDictionary(v => v.Id, v => v.Category),
                VersionPassingScores = c.Versions
                    .Where(v => v.QuizPassingScore.HasValue)
                    .ToDictionary(v => v.Id, v => v.QuizPassingScore!.Value)
            });
        var sharedCourseIds = sharedCourses.Select(c => c.Id).ToList();

        var query = db.CourseEnrollments
            .AsNoTracking()
            .Where(e => sharedCourseIds.Contains(e.CourseId) && e.DeletedAt == null && !e.RemovedByHr);

        if (companyId.HasValue && companyId.Value > 0)
        {
            query = query.Where(e => e.CompanyId == companyId.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(e =>
                (e.Employee != null && (
                    (e.Employee.FullName != null && e.Employee.FullName.Contains(term)) ||
                    (e.Employee.EmployeeNo != null && e.Employee.EmployeeNo.Contains(term)) ||
                    (e.Employee.Department != null && e.Employee.Department.DepartmentName.Contains(term))
                )) ||
                (e.Version != null && e.Version.Title != null && e.Version.Title.Contains(term)) ||
                (e.Course != null && e.Course.Title.Contains(term)) ||
                (e.Employee != null && e.Employee.Company != null && (
                    e.Employee.Company.CompanyName.Contains(term) ||
                    e.Employee.Company.CompanyCode.Contains(term)
                ))
            );
        }

        var projectedEnrollments = await query
            .AsSplitQuery()
            .OrderByDescending(e => e.EnrolledAt)
            .Select(e => new
            {
                e.Id,
                e.EmployeeId,
                EmployeeNo = e.Employee != null ? e.Employee.EmployeeNo : null,
                FullName = e.Employee != null ? e.Employee.FullName : null,
                e.CompanyId,
                CompanyName = e.Employee != null && e.Employee.Company != null ? e.Employee.Company.CompanyName : null,
                CompanyCode = e.Employee != null && e.Employee.Company != null ? e.Employee.Company.CompanyCode : null,
                CompanyTimezone = e.Employee != null && e.Employee.Company != null ? e.Employee.Company.Timezone : null,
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
                    .Select(c => new { c.Id, c.CertificateCode, c.ExpiryDate })
                    .ToList()
            })
            .ToListAsync(ct);

        var enrollments = projectedEnrollments
            .Where(e =>
            {
                if (!courseById.TryGetValue(e.CourseId, out var crs)) return false;
                var verDesc = e.CourseVersionId.HasValue
                    ? crs.Versions.FirstOrDefault(v => v.Id == e.CourseVersionId.Value)
                    : crs.Versions.FirstOrDefault(v => v.VersionNo == 1);
                return !CourseVersionService.IsSupersededIncompleteEnrollment(e.Status, e.CourseVersionId, verDesc, crs.Versions)
                    && CourseVersionService.MatchesVersionFilter(e.CourseVersionId, versionFilter, crs.Versions);
            })
            .ToList();

        var now = DateTimeOffset.UtcNow;

        var items = enrollments.Select(e =>
        {
            var activeCert = e.ActiveCerts.FirstOrDefault();
            courseById.TryGetValue(e.CourseId, out var crs);
            var ver = e.CourseVersionId.HasValue
                ? crs?.Versions.FirstOrDefault(v => v.Id == e.CourseVersionId.Value)
                : crs?.Versions.FirstOrDefault(v => v.VersionNo == 1);

            var compZone = CompanyTimeService.Resolve(e.CompanyTimezone);
            var compToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, compZone).DateTime);
            var availState = ver is not null
                ? CourseVersionService.ResolveAvailabilityState(ver, compToday)
                : CourseAvailabilityState.Active;

            var isCompletedRaw = string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase);
            var isCertExpired = isCompletedRaw && activeCert?.ExpiryDate.HasValue == true && activeCert.ExpiryDate.Value < now;
            var isUpcoming = !isCompletedRaw && availState == CourseAvailabilityState.Scheduled;
            var isWindowExpired = !isCompletedRaw && availState == CourseAvailabilityState.Expired;
            var isOverdue = !isCompletedRaw && !isUpcoming && !isWindowExpired && e.DueDate.HasValue && e.DueDate.Value < now;

            var resolvedCourseTitle = (ver != null && crs != null && crs.VersionTitles.TryGetValue(ver.Id, out var vTitle))
                ? vTitle
                : (crs?.Title ?? "Course");
            var resolvedCategory = (ver != null && crs != null && crs.VersionCategories.TryGetValue(ver.Id, out var vCat))
                ? vCat
                : crs?.Category;

            var passingScore = 80;
            if (crs != null)
            {
                if (ver != null && crs.VersionPassingScores.TryGetValue(ver.Id, out var directPass))
                {
                    passingScore = directPass;
                }
                else if (crs.VersionPassingScores.Count > 0)
                {
                    passingScore = crs.VersionPassingScores.Values.First();
                }
                else if (crs.LegacyPassingScore.HasValue)
                {
                    passingScore = crs.LegacyPassingScore.Value;
                }
            }
            var quizPassed = e.QuizScore.HasValue ? (isCompletedRaw || e.QuizScore.Value >= passingScore) : (bool?)null;

            var enrolledDisplay = TimeZoneInfo.ConvertTime(e.EnrolledAt, compZone).ToString("dd MMM yyyy");
            var dueDisplay = e.DueDate.HasValue
                ? TimeZoneInfo.ConvertTime(e.DueDate.Value, compZone).ToString("dd MMM yyyy")
                : null;
            var completedDisplay = e.CompletionDate.HasValue
                ? TimeZoneInfo.ConvertTime(e.CompletionDate.Value, compZone).ToString("dd MMM yyyy")
                : null;
            var certExpiryDisplay = activeCert?.ExpiryDate.HasValue == true
                ? TimeZoneInfo.ConvertTime(activeCert.ExpiryDate.Value, compZone).ToString("dd MMM yyyy")
                : null;

            return new SharedCourseLearnerReportItem(
                e.Id,
                e.EmployeeId,
                e.EmployeeNo ?? $"EMP-{e.EmployeeId}",
                e.FullName ?? "Unknown Employee",
                e.CompanyId,
                e.CompanyName ?? "Unknown Company",
                e.CompanyCode ?? "UNK",
                e.DepartmentName,
                e.CourseId,
                resolvedCourseTitle,
                e.Status,
                e.ProgressPercentage,
                e.QuizScore,
                e.EnrolledAt,
                e.DueDate,
                e.CompletionDate,
                isOverdue,
                activeCert?.CertificateCode,
                activeCert?.Id,
                VersionNo: ver?.VersionNo ?? 1,
                AvailableFrom: ver?.AvailableFrom,
                AvailableUntil: ver?.AvailableUntil,
                AvailabilityState: availState,
                QuizPassed: quizPassed,
                IsCertificateExpired: isCertExpired,
                CertificateExpiryDateDisplay: certExpiryDisplay,
                EnrolledDateDisplay: enrolledDisplay,
                DueDateDisplay: dueDisplay,
                CompletionDateDisplay: completedDisplay,
                Category: resolvedCategory
            );
        }).ToList();

        if (!string.IsNullOrWhiteSpace(status))
        {
            var st = status.Trim().ToLowerInvariant();
            items = st switch
            {
                "completed" => items.Where(i => i.IsCompletedValid).ToList(),
                "in progress" or "inprogress" => items.Where(i => i.IsActiveInProgress).ToList(),
                "overdue" => items.Where(i => i.IsOverdue).ToList(),
                "expiredcert" or "expired" or "expired cert" => items.Where(i => i.IsCertificateExpired).ToList(),
                "upcoming" => items.Where(i => !string.Equals(i.Status, "Completed", StringComparison.OrdinalIgnoreCase) && i.AvailabilityState == CourseAvailabilityState.Scheduled).ToList(),
                "windowclosed" or "window closed" => items.Where(i => !string.Equals(i.Status, "Completed", StringComparison.OrdinalIgnoreCase) && i.AvailabilityState == CourseAvailabilityState.Expired).ToList(),
                _ => items
            };
        }

        return items;
    }

    public async Task<List<AuditLog>> GetPlatformAuditLogsAsync(CancellationToken ct = default)
    {
        return await db.AuditLogs
            .AsNoTracking()
            .Where(a => a.EntityType == "SharedCourse")
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Take(500)
            .ToListAsync(ct);
    }

    public async Task<bool> GetRequireSeparateApproverSettingAsync(CancellationToken ct = default)
    {
        try
        {
            var setting = await db.SystemSettings
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.SettingKey == "Learning.RequireSeparateApprover" && s.CompanyId == null, ct);

            if (setting != null && !string.IsNullOrWhiteSpace(setting.ValueJson))
            {
                using var doc = JsonDocument.Parse(setting.ValueJson);
                if (doc.RootElement.TryGetProperty("enabled", out var el))
                {
                    return el.GetBoolean();
                }
            }
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Failed to read Learning.RequireSeparateApprover setting, defaulting to false.");
        }
        return false;
    }
}
