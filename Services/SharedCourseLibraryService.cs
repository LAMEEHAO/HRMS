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
    Task<Course?> GetCourseAsync(long id, CancellationToken ct = default);
    Task<SharedCourseOperationResult> SaveCourseAsync(SharedCourseInput input, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> SubmitVersionAsync(long courseId, long versionId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> PublishVersionAsync(long courseId, long versionId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> RetireVersionAsync(long courseId, long versionId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> CreateDraftFromPublishedAsync(long courseId, ClaimsPrincipal user, string? changeNote, CancellationToken ct = default);
    Task<SharedCourseOperationResult> MoveLearnersToLatestVersionAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<SharedCourseOperationResult> DeleteCourseAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<List<SharedCourseAggregateReportItem>> GetAggregateReportAsync(long? courseId = null, CancellationToken ct = default);
    Task<List<SharedCourseLearnerReportItem>> GetLearnerReportAsync(
        long? courseId = null,
        long? companyId = null,
        string? status = null,
        string? search = null,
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
    DateTimeOffset CreatedAt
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
    string? Skills = null
);

public sealed record CompanyDepartmentSelection(
    long CompanyId,
    long DepartmentId
);

public sealed record SharedCourseOperationResult(
    bool Succeeded,
    string Message,
    long? CourseId = null,
    long? VersionId = null
)
{
    public static SharedCourseOperationResult Ok(string message, long? courseId = null, long? versionId = null)
        => new(true, message, courseId, versionId);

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
    int OverdueCount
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
    long? CertificateId = null
);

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

    public async Task<List<SharedCourseListItem>> ListCoursesAsync(string? search, string? status, CancellationToken ct = default)
    {
        var query = db.Courses
            .AsNoTracking()
            .Include(c => c.Versions)
            .Include(c => c.AudienceCompanies)
            .Include(c => c.Enrollments)
            .Where(c => c.CompanyId == null && c.DeletedAt == null);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(c => c.Title.Contains(term) || (c.Category != null && c.Category.Contains(term)));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(c => c.Status == status);
        }

        var list = await query
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

        return list.Select(c =>
        {
            var latestVersion = c.Versions.Where(v => v.DeletedAt == null).OrderByDescending(v => v.VersionNo).FirstOrDefault();
            var totalEnr = c.Enrollments.Count(e => e.DeletedAt == null && !e.RemovedByHr);
            var completed = c.Enrollments.Count(e => e.DeletedAt == null && !e.RemovedByHr && e.Status == "Completed");

            return new SharedCourseListItem(
                c.Id,
                c.Title,
                c.Category,
                c.DurationMinutes,
                c.EnrolmentMode ?? "SELF",
                c.AudienceScope ?? "ALL",
                c.AudienceCompanies.Count(ac => ac.DeletedAt == null),
                latestVersion?.VersionNo ?? 1,
                latestVersion?.Status ?? c.Status,
                c.Status,
                totalEnr,
                completed,
                c.CreatedAt
            );
        }).ToList();
    }

    public async Task<Course?> GetCourseAsync(long id, CancellationToken ct = default)
    {
        return await db.Courses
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

            // 1. Validate enrolment_mode
            var validModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "SELF", "REQUIRED", "ASSIGNED_ONLY" };
            if (string.IsNullOrWhiteSpace(input.EnrolmentMode) || !validModes.Contains(input.EnrolmentMode.Trim()))
            {
                return SharedCourseOperationResult.Fail(Loc.T("Enrolment mode must be one of: SELF, REQUIRED, ASSIGNED_ONLY."));
            }
            var mode = input.EnrolmentMode.Trim().ToUpperInvariant();
            var isMandatory = string.Equals(mode, "REQUIRED", StringComparison.OrdinalIgnoreCase);

            // 2. Validate audience_scope
            var validScopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ALL", "SELECTED" };
            if (string.IsNullOrWhiteSpace(input.AudienceScope) || !validScopes.Contains(input.AudienceScope.Trim()))
            {
                return SharedCourseOperationResult.Fail(Loc.T("Audience scope must be one of: ALL, SELECTED."));
            }
            var scope = input.AudienceScope.Trim().ToUpperInvariant();

            // 3. For mode REQUIRED, require due_days > 0
            if (mode == "REQUIRED" && (!input.DueDays.HasValue || input.DueDays.Value <= 0))
            {
                return SharedCourseOperationResult.Fail(Loc.T("Courses with REQUIRED enrolment mode must specify due days greater than 0."));
            }

            // 4. Server-side validation of audience company and department IDs
            if (scope == "SELECTED")
            {
                var companyIds = input.SelectedCompanyIds?.Distinct().ToList() ?? [];
                if (companyIds.Count == 0)
                {
                    return SharedCourseOperationResult.Fail(Loc.T("At least one company must be selected when audience scope is SELECTED."));
                }

                var activeCompanyCount = await db.Companies.CountAsync(c => companyIds.Contains(c.Id) && c.DeletedAt == null && c.IsActive, ct);
                if (activeCompanyCount != companyIds.Count)
                {
                    return SharedCourseOperationResult.Fail(Loc.T("One or more selected companies are invalid or inactive."));
                }

                var deptSelections = input.SelectedDepartments ?? [];
                if (deptSelections.Count > 0)
                {
                    var deptIds = deptSelections.Select(d => d.DepartmentId).Distinct().ToList();
                    var validDepts = await db.Departments
                        .Where(d => deptIds.Contains(d.Id) && d.DeletedAt == null && d.IsActive)
                        .Select(d => new { d.Id, d.CompanyId })
                        .ToListAsync(ct);

                    if (validDepts.Count != deptIds.Count)
                    {
                        return SharedCourseOperationResult.Fail(Loc.T("One or more selected departments are invalid."));
                    }

                    // Verify department belongs to the specified company
                    foreach (var sel in deptSelections)
                    {
                        var match = validDepts.FirstOrDefault(d => d.Id == sel.DepartmentId);
                        if (match == null || match.CompanyId != sel.CompanyId)
                        {
                            return SharedCourseOperationResult.Fail(Loc.T("Selected department does not belong to the chosen company."));
                        }
                    }
                }
            }

            // 5. Pre-validate content if provided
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

            if (!input.CourseId.HasValue || input.CourseId.Value == 0)
            {
                if (!access.CanCreate)
                {
                    return SharedCourseOperationResult.Fail(Loc.T("You do not have permission to create courses."));
                }

                // Create new shared course
                course = new Course
                {
                    CompanyId = null,
                    Title = input.Title.Trim(),
                    Category = input.Category?.Trim(),
                    Description = input.Description?.Trim(),
                    Skills = input.Skills?.Trim(),
                    DurationMinutes = input.DurationMinutes,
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
                    CreatedAt = now,
                    CreatedBy = userId > 0 ? userId : null
                };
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

                // Update course properties
                course.Title = input.Title.Trim();
                course.Category = input.Category?.Trim();
                course.Description = input.Description?.Trim();
                course.Skills = input.Skills?.Trim();
                course.DurationMinutes = input.DurationMinutes;
                course.CertificateValidityMonths = input.CertificateValidityMonths;
                course.DueDays = input.DueDays;
                course.EnrolmentMode = mode;
                course.IsMandatory = isMandatory;
                course.AudienceScope = scope;
                course.UpdatedAt = now;
                course.UpdatedBy = userId > 0 ? userId : null;

                if (!string.IsNullOrWhiteSpace(input.ChangeNote))
                {
                    currentVersion.ChangeNote = input.ChangeNote.Trim();
                }

                version = currentVersion;

                audit.Record(
                    db,
                    "SharedCourse",
                    AuditAction.Update,
                    course.Id,
                    $"Updated shared course '{course.Title}' (Version {version.VersionNo})",
                    new { courseId = course.Id, title = course.Title, mode, scope, versionNo = version.VersionNo }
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

            // Update Audience Companies and Departments
            await UpdateAudienceAsync(course.Id, scope, input.SelectedCompanyIds, input.AllDepartmentsCompanyIds, input.SelectedDepartments, ct);

            await db.SaveChangesAsync(ct);

            // If course is Published and mode is REQUIRED, enrol any newly eligible employees
            if (string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase)
                && string.Equals(mode, "REQUIRED", StringComparison.OrdinalIgnoreCase))
            {
                await courseAccess.AutoEnrollCourseAsync(course.Id, db, ct);
            }

            return SharedCourseOperationResult.Ok(Loc.T("Course saved successfully."), course.Id, version.Id);
        }, ct);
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
        if (course != null && string.Equals(course.EnrolmentMode, "REQUIRED", StringComparison.OrdinalIgnoreCase))
        {
            if (!course.DueDays.HasValue || course.DueDays.Value <= 0)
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

        audit.Record(
            db,
            "SharedCourse",
            AuditAction.Update,
            courseId,
            $"Submitted shared course '{version.Course?.Title}' (Version {version.VersionNo}) for approval",
            new { courseId, versionId, versionNo = version.VersionNo, status = "PendingApproval", submittedBy = userId }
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
            if (course != null)
            {
                course.Status = "Published";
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
                $"Published shared course '{course?.Title}' (Version {version.VersionNo})",
                new { courseId, versionId, versionNo = version.VersionNo, status = "Published", publishedBy = userId }
            );

            await db.SaveChangesAsync(ct);

            // If mode is REQUIRED, auto-enrol all currently eligible employees
            if (course != null && string.Equals(course.EnrolmentMode, "REQUIRED", StringComparison.OrdinalIgnoreCase))
            {
                await courseAccess.AutoEnrollCourseAsync(course.Id, db, ct);
            }

            return SharedCourseOperationResult.Ok(Loc.T("Version {0} published successfully.", version.VersionNo), courseId, versionId);
        }, ct);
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

    public async Task<SharedCourseOperationResult> CreateDraftFromPublishedAsync(long courseId, ClaimsPrincipal user, string? changeNote, CancellationToken ct = default)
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

        var sourceVersion = course.Versions
            .Where(v => v.Status == "Published" && v.DeletedAt == null)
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
            ChangeNote = changeNote ?? $"Revision from Version {sourceVersion?.VersionNo ?? 1}",
            CreatedAt = now,
            CreatedBy = userId > 0 ? userId : null
        };
        db.CourseVersions.Add(newDraft);
        await db.SaveChangesAsync(ct);

        // Copy modules, blocks, quiz, questions from sourceVersion into newDraft
        if (sourceVersion is not null)
        {
            var sourceModules = await db.CourseModules
                .Include(m => m.Blocks)
                .Where(m => (m.CourseVersionId == sourceVersion.Id || (m.CourseVersionId == null && m.CourseId == course.Id)) && m.DeletedAt == null)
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
                .FirstOrDefaultAsync(q => (q.CourseVersionId == sourceVersion.Id || (q.CourseVersionId == null && q.CourseId == course.Id)) && q.DeletedAt == null, ct);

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
            new { courseId, versionId = newDraft.Id, versionNo = newDraft.VersionNo, changeNote = newDraft.ChangeNote }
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

        var now = DateTimeOffset.UtcNow;
        foreach (var enr in activeEnrollments)
        {
            enr.CourseVersionId = latestPublished.Id;
            enr.ProgressPercentage = 0;
            enr.CompletedItemsCsv = string.Empty;
            enr.UpdatedAt = now;

            // Remove existing progress records for the previous version
            if (enr.Progress.Count > 0)
            {
                db.CourseEnrollmentProgress.RemoveRange(enr.Progress);
            }
        }

        var userIdStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var userId);

        audit.Record(
            db,
            "SharedCourse",
            AuditAction.Update,
            courseId,
            $"Moved {activeEnrollments.Count} in-progress learner(s) to Version {latestPublished.VersionNo}",
            new { courseId, versionId = latestPublished.Id, versionNo = latestPublished.VersionNo, learnerCount = activeEnrollments.Count, movedBy = userId }
        );

        await db.SaveChangesAsync(ct);
        return SharedCourseOperationResult.Ok(Loc.T("Successfully moved {0} learner(s) to Version {1}.", activeEnrollments.Count, latestPublished.VersionNo), courseId, latestPublished.Id);
    }

    public async Task<SharedCourseOperationResult> DeleteCourseAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var access = await GetAccessAsync(user, ct);
        if (access is null || !access.CanDelete)
        {
            return SharedCourseOperationResult.Fail(Loc.T("You do not have permission to delete courses."));
        }

        var course = await db.Courses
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

    public async Task<List<SharedCourseAggregateReportItem>> GetAggregateReportAsync(long? courseId = null, CancellationToken ct = default)
    {
        // COUNTS ONLY. NO LEARNER NAMES.
        var coursesQuery = db.Courses
            .AsNoTracking()
            .Include(c => c.AudienceCompanies)
            .Include(c => c.AudienceDepartments)
            .Where(c => c.CompanyId == null && c.DeletedAt == null);

        if (courseId.HasValue && courseId.Value > 0)
        {
            coursesQuery = coursesQuery.Where(c => c.Id == courseId.Value);
        }

        var courses = await coursesQuery.ToListAsync(ct);
        if (courses.Count == 0) return [];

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

        var courseIds = courses.Select(c => c.Id).ToList();
        var enrollments = await db.CourseEnrollments
            .AsNoTracking()
            .Where(e => courseIds.Contains(e.CourseId) && e.DeletedAt == null && !e.RemovedByHr)
            .Select(e => new { e.CourseId, e.CompanyId, e.Status, e.DueDate })
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var report = new List<SharedCourseAggregateReportItem>();

        foreach (var c in courses)
        {
            var isAllAudience = string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase);
            var audienceCompIds = c.AudienceCompanies.Where(ac => ac.DeletedAt == null).Select(ac => ac.CompanyId).ToHashSet();
            var allDeptCompIds = c.AudienceCompanies.Where(ac => ac.AllDepartments && ac.DeletedAt == null).Select(ac => ac.CompanyId).ToHashSet();
            var specificDepts = c.AudienceDepartments.Where(ad => ad.DeletedAt == null).Select(ad => new { ad.CompanyId, ad.DepartmentId }).ToList();

            foreach (var comp in companies)
            {
                var isCompanyInAudience = isAllAudience || audienceCompIds.Contains(comp.Id);
                if (!isCompanyInAudience) continue;

                // Calculate eligible employees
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

                var compEnrolments = enrollments.Where(e => e.CourseId == c.Id && e.CompanyId == comp.Id).ToList();
                var enrolledCount = compEnrolments.Count;
                var completedCount = compEnrolments.Count(e => e.Status == "Completed");
                var inProgressCount = compEnrolments.Count(e => e.Status != "Completed");
                var overdueCount = compEnrolments.Count(e => e.Status != "Completed" && e.DueDate.HasValue && e.DueDate.Value < now);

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
                    overdueCount
                ));
            }
        }

        return report.OrderBy(r => r.CourseTitle).ThenBy(r => r.CompanyName).ToList();
    }

    public async Task<List<SharedCourseLearnerReportItem>> GetLearnerReportAsync(
        long? courseId = null,
        long? companyId = null,
        string? status = null,
        string? search = null,
        CancellationToken ct = default)
    {
        var coursesQuery = db.Courses
            .AsNoTracking()
            .Where(c => c.CompanyId == null && c.DeletedAt == null);

        if (courseId.HasValue && courseId.Value > 0)
        {
            coursesQuery = coursesQuery.Where(c => c.Id == courseId.Value);
        }

        var sharedCourseIds = await coursesQuery.Select(c => c.Id).ToListAsync(ct);
        if (sharedCourseIds.Count == 0) return [];

        var query = db.CourseEnrollments
            .AsNoTracking()
            .Include(e => e.Employee)
                .ThenInclude(emp => emp!.Department)
            .Include(e => e.Employee)
                .ThenInclude(emp => emp!.Company)
            .Include(e => e.Course)
            .Include(e => e.Certificates)
            .Where(e => sharedCourseIds.Contains(e.CourseId) && e.DeletedAt == null && !e.RemovedByHr);

        if (companyId.HasValue && companyId.Value > 0)
        {
            query = query.Where(e => e.CompanyId == companyId.Value);
        }

        var now = DateTimeOffset.UtcNow;

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(e => e.Status == "Completed");
            }
            else if (string.Equals(status, "In Progress", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(e => e.Status != "Completed");
            }
            else if (string.Equals(status, "Overdue", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(e => e.Status != "Completed" && e.DueDate.HasValue && e.DueDate.Value < now);
            }
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(e =>
                (e.Employee != null && (
                    (e.Employee.FullName != null && e.Employee.FullName.Contains(term)) ||
                    (e.Employee.EmployeeNo != null && e.Employee.EmployeeNo.Contains(term))
                )) ||
                (e.Course != null && e.Course.Title.Contains(term)) ||
                (e.Employee != null && e.Employee.Company != null && e.Employee.Company.CompanyName.Contains(term))
            );
        }

        var enrollments = await query
            .OrderByDescending(e => e.EnrolledAt)
            .ToListAsync(ct);

        return enrollments.Select(e =>
        {
            var isOverdue = e.Status != "Completed" && e.DueDate.HasValue && e.DueDate.Value < now;
            var activeCert = e.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);

            return new SharedCourseLearnerReportItem(
                e.Id,
                e.EmployeeId,
                e.Employee?.EmployeeNo ?? $"EMP-{e.EmployeeId}",
                e.Employee?.FullName ?? "Unknown Employee",
                e.CompanyId,
                e.Employee?.Company?.CompanyName ?? "Unknown Company",
                e.Employee?.Company?.CompanyCode ?? "UNK",
                e.Employee?.Department?.DepartmentName,
                e.CourseId,
                e.Course?.Title ?? "Course",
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
        }).ToList();
    }

    public async Task<List<AuditLog>> GetPlatformAuditLogsAsync(CancellationToken ct = default)
    {
        return await db.AuditLogs
            .AsNoTracking()
            .Where(a => a.EntityType == "SharedCourse" && a.CompanyId == null)
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Take(100)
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
