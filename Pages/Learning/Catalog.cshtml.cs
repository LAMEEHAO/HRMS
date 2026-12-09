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
public sealed class CatalogModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    ICourseAccessService courseAccess,
    IHrmsAuditWriter audit,
    ICompanyTimeService? companyTime = null) : PageModel
{
    private readonly ICompanyTimeService _companyTime = companyTime ?? new CompanyTimeService(db, companyContext);
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
    public bool CanAssignUsers { get; private set; }
    public string? SelectedCategory { get; private set; }
    public string? SearchQuery { get; private set; }

    public List<CourseCardView> CatalogCourses { get; private set; } = new();
    public List<string> Categories { get; private set; } = new();

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed record CourseCardView(
        long Id,
        string Title,
        string? Category,
        string? Description,
        int? DurationMinutes,
        bool IsMandatory,
        string TrainingType,
        string? ThumbnailUrl,
        int ModulesCount,
        bool HasQuiz,
        bool IsEnrolled,
        string? EnrollmentStatus,
        int ProgressPercentage,
        string TargetAudienceType = "ALL",
        bool IsShared = false,
        bool CanEnroll = false,
        string? Skills = null,
        long? EnrollmentId = null,
        int VersionNo = 1,
        DateOnly? AvailableFrom = null,
        DateOnly? AvailableUntil = null,
        bool IsUpcoming = false,
        bool IsExpiredWindow = false,
        int? CompletedOlderVersionNo = null
    );

    public async Task<IActionResult> OnGetAsync(
        string? roleDashboard,
        string? category,
        string? q,
        CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "course-catalogue", ct);
        if (access is null)
        {
            access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
            if (access is null) return Forbid();
        }

        var manageAccess = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        CanManage = manageAccess is not null && (manageAccess.CanCreate || manageAccess.CanEdit);
        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        CanAssignUsers = assignAccess is not null;
        SelectedCategory = category;
        SearchQuery = q;

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var employeeId = GetCurrentEmployeeId();

        long? employeeDepartmentId = null;
        if (employeeId.HasValue)
        {
            employeeDepartmentId = await db.Employees
                .Where(e => e.Id == employeeId.Value && e.CompanyId == companyId.Value)
                .Select(e => (long?)e.DepartmentId)
                .FirstOrDefaultAsync(ct);
        }

        var enrollments = new Dictionary<long, (long Id, long? CourseVersionId, string Status, int ProgressPercentage)>();
        var completedOlderVersionNos = new Dictionary<long, int>();
        if (employeeId.HasValue)
        {
            var list = await db.CourseEnrollments
                .AsNoTracking()
                .AsSplitQuery()
                .Where(e => e.EmployeeId == employeeId.Value && e.CompanyId == companyId.Value && e.DeletedAt == null && !e.RemovedByHr)
                .Select(e => new
                {
                    e.Id,
                    e.CourseId,
                    e.CourseVersionId,
                    e.Status,
                    e.ProgressPercentage,
                    e.EnrolledAt,
                    VersionId = e.Version != null ? (long?)e.Version.Id : null,
                    VersionNo = e.Version != null ? (int?)e.Version.VersionNo : null,
                    VersionStatus = e.Version != null ? e.Version.Status : null,
                    VersionAvailableFrom = e.Version != null ? e.Version.AvailableFrom : null,
                    VersionAvailableUntil = e.Version != null ? e.Version.AvailableUntil : null,
                    CourseVersions = e.Course!.Versions
                        .Where(v => v.DeletedAt == null)
                        .Select(v => new CourseVersionDescriptor(v.Id, v.VersionNo, v.Status, v.AvailableFrom, v.AvailableUntil))
                        .ToList()
                })
                .ToListAsync(ct);

            var evaluated = list.Select(e => new
            {
                e.Id,
                e.CourseId,
                e.CourseVersionId,
                e.Status,
                e.ProgressPercentage,
                e.EnrolledAt,
                e.VersionNo,
                IsRetiredOrSuperseded = CourseVersionService.IsRetiredOrSupersededEnrollment(
                    e.CourseVersionId,
                    e.VersionId.HasValue
                        ? new CourseVersionDescriptor(
                            e.VersionId.Value,
                            e.VersionNo ?? 1,
                            e.VersionStatus ?? "Draft",
                            e.VersionAvailableFrom,
                            e.VersionAvailableUntil)
                        : null,
                    e.CourseVersions)
            }).ToList();

            enrollments = evaluated
                .Where(e => !e.IsRetiredOrSuperseded)
                .GroupBy(e => e.CourseId)
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var top = g.OrderByDescending(e => e.Status != "Completed")
                            .ThenByDescending(e => e.VersionNo ?? 1)
                            .ThenByDescending(e => e.EnrolledAt)
                            .First();
                        return (top.Id, top.CourseVersionId, top.Status, top.ProgressPercentage);
                    });

            completedOlderVersionNos = evaluated
                .Where(e => string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase) && e.IsRetiredOrSuperseded)
                .GroupBy(e => e.CourseId)
                .ToDictionary(
                    g => g.Key,
                    g => g.Max(e => e.VersionNo ?? 1));
        }

        var today = await _companyTime.GetTodayForCompanyAsync(companyId.Value, ct);
        var curEmpId = employeeId ?? 0;
        var curDeptId = employeeDepartmentId ?? 0;

        var query = db.Courses
            .AsNoTracking()
            .AsSplitQuery()
            .Where(c => c.DeletedAt == null && c.Status == "Published" && (c.CompanyId == null || c.CompanyId == companyId.Value));

        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(c => c.Category == category);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(c => c.Title.Contains(term) || (c.Description != null && c.Description.Contains(term)));
        }

        var courses = await query
            .OrderByDescending(c => c.IsMandatory)
            .ThenBy(c => c.Title)
            .Select(c => new
            {
                c.Id,
                c.CompanyId,
                c.Title,
                c.Category,
                c.Description,
                c.DurationMinutes,
                c.IsMandatory,
                c.TrainingType,
                c.ThumbnailUrl,
                c.TargetAudienceType,
                c.EnrolmentMode,
                c.AudienceScope,
                c.Skills,
                Versions = c.Versions
                    .Where(v => v.DeletedAt == null)
                    .OrderByDescending(v => v.VersionNo)
                    .Select(v => new
                    {
                        v.Id,
                        v.VersionNo,
                        v.Status,
                        v.AvailableFrom,
                        v.AvailableUntil,
                        v.Title,
                        v.Category,
                        v.Description,
                        v.DurationMinutes,
                        v.IsMandatory,
                        v.TrainingType,
                        v.ThumbnailUrl,
                        v.Skills,
                        ModulesCount = v.Modules.Count(m => m.DeletedAt == null),
                        HasQuiz = v.Quiz != null && v.Quiz.DeletedAt == null
                    })
                    .ToList(),
                LegacyModulesCount = c.Modules.Count(m => m.DeletedAt == null),
                HasLegacyQuiz = c.Quizzes.Any(qz => qz.DeletedAt == null),
                HasCompanyAudience = c.AudienceCompanies.Any(ac => ac.CompanyId == companyId.Value && ac.DeletedAt == null),
                HasAllDeptsAudience = c.AudienceCompanies.Any(ac => ac.CompanyId == companyId.Value && ac.AllDepartments && ac.DeletedAt == null),
                MatchesAudienceDept = curDeptId > 0 && c.AudienceDepartments.Any(ad => ad.CompanyId == companyId.Value && ad.DepartmentId == curDeptId && ad.DeletedAt == null),
                MatchesTargetDept = c.TargetDepartments.Any(td => td.DepartmentId == curDeptId && td.DeletedAt == null),
                MatchesTargetEmp = c.TargetEmployees.Any(te => te.EmployeeId == curEmpId && te.DeletedAt == null)
            })
            .ToListAsync(ct);

        // Apply eligibility, ASSIGNED_ONLY, and Start/End date availability filtering
        var visibleCourses = courses.Where(c =>
        {
            var isEnrolled = enrollments.ContainsKey(c.Id);
            if (isEnrolled) return true; // Existing enrolments remain visible with status lock if upcoming/expired

            var pubVer = c.Versions.FirstOrDefault(v => string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase));
            if (pubVer != null)
            {
                var availState = CourseVersionService.ResolveAvailabilityState(pubVer.Status, pubVer.AvailableFrom, pubVer.AvailableUntil, today);
                if (availState is CourseAvailabilityState.Scheduled or CourseAvailabilityState.Expired)
                {
                    return false;
                }
            }

            var isShared = c.CompanyId == null;
            if (isShared)
            {
                // Mode ASSIGNED_ONLY is hidden unless already enrolled
                if (string.Equals(c.EnrolmentMode, "ASSIGNED_ONLY", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                // Check shared audience eligibility
                var audienceScope = c.AudienceScope ?? "ALL";
                if (string.Equals(audienceScope, "ALL", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (!c.HasCompanyAudience) return false;
                if (c.HasAllDeptsAudience) return true;

                if (curDeptId <= 0) return false;
                return c.MatchesAudienceDept;
            }

            // Company course: Assigned Only stays hidden from Catalogue until assigned!
            var targetAudience = c.TargetAudienceType ?? "ALL";
            if (string.Equals(targetAudience, "ASSIGNED_ONLY", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return targetAudience switch
            {
                "ALL" => true,
                "DEPARTMENT" => c.MatchesTargetDept,
                "INDIVIDUAL" => c.MatchesTargetEmp,
                _ => false
            };
        }).ToList();

        CatalogCourses = visibleCourses.Select(c =>
        {
            var isEnrolled = enrollments.TryGetValue(c.Id, out var enrollment);
            var safeThumb = LearningUrlValidator.SanitizeRenderUrl(c.ThumbnailUrl);
            var isShared = c.CompanyId == null;

            var latestPublished = c.Versions.FirstOrDefault(v => string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase));
            var displayVersion = (isEnrolled && enrollment.CourseVersionId.HasValue)
                ? c.Versions.FirstOrDefault(v => v.Id == enrollment.CourseVersionId.Value)
                : null;
            displayVersion ??= latestPublished ?? c.Versions.FirstOrDefault(v => v.VersionNo == 1);

            var verAvailState = displayVersion != null
                ? CourseVersionService.ResolveAvailabilityState(displayVersion.Status, displayVersion.AvailableFrom, displayVersion.AvailableUntil, today)
                : CourseAvailabilityState.Active;
            var isUpcoming = (!isEnrolled || enrollment.Status != "Completed") && verAvailState == CourseAvailabilityState.Scheduled;
            var isExpiredWindow = isEnrolled && enrollment.Status != "Completed" && verAvailState == CourseAvailabilityState.Expired;

            bool canEnroll = false;
            if (!isEnrolled && !isUpcoming && verAvailState != CourseAvailabilityState.Expired)
            {
                if (isShared)
                {
                    canEnroll = string.Equals(c.EnrolmentMode ?? "SELF", "SELF", StringComparison.OrdinalIgnoreCase);
                }
                else
                {
                    var target = c.TargetAudienceType ?? "ALL";
                    canEnroll = string.Equals(target, "ALL", StringComparison.OrdinalIgnoreCase);
                }
            }

            var moduleCount = displayVersion != null
                ? displayVersion.ModulesCount
                : c.LegacyModulesCount;

            var hasQuiz = displayVersion != null
                ? displayVersion.HasQuiz
                : (c.Versions.Any(v => v.HasQuiz) || c.HasLegacyQuiz);

            var hasDisplayMeta = displayVersion != null && !string.IsNullOrWhiteSpace(displayVersion.Title);
            var resolvedThumb = hasDisplayMeta ? LearningUrlValidator.SanitizeRenderUrl(displayVersion!.ThumbnailUrl) : safeThumb;
            return new CourseCardView(
                c.Id,
                hasDisplayMeta ? displayVersion!.Title! : c.Title,
                hasDisplayMeta ? displayVersion!.Category : c.Category,
                hasDisplayMeta ? displayVersion!.Description : c.Description,
                hasDisplayMeta ? (displayVersion!.DurationMinutes ?? c.DurationMinutes) : c.DurationMinutes,
                hasDisplayMeta ? (displayVersion!.IsMandatory ?? c.IsMandatory) : c.IsMandatory,
                hasDisplayMeta ? (displayVersion!.TrainingType ?? c.TrainingType) : c.TrainingType,
                resolvedThumb,
                moduleCount,
                hasQuiz,
                isEnrolled,
                isEnrolled ? enrollment.Status : null,
                isEnrolled ? enrollment.ProgressPercentage : 0,
                c.TargetAudienceType ?? "ALL",
                isShared,
                canEnroll,
                hasDisplayMeta ? displayVersion!.Skills : c.Skills,
                isEnrolled ? enrollment.Id : null,
                displayVersion?.VersionNo ?? 1,
                displayVersion?.AvailableFrom,
                displayVersion?.AvailableUntil,
                isUpcoming,
                isExpiredWindow,
                completedOlderVersionNos.TryGetValue(c.Id, out var prevVerNo) ? prevVerNo : null
            );
        }).ToList();

        Categories = await db.Courses
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && c.Status == "Published" && (c.CompanyId == null || c.CompanyId == companyId.Value) && c.Category != null)
            .Select(c => c.Category!)
            .Distinct()
            .OrderBy(c => c)
            .ToListAsync(ct);

        return Page();
    }

    public async Task<IActionResult> OnPostEnrollAsync(long courseId, CancellationToken ct)
    {
        if (await navigation.GetModuleAccessAsync(User, "course-catalogue", ct) is null &&
            await navigation.GetModuleAccessAsync(User, "courses-training", ct) is null) return Forbid();
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        var employeeId = GetCurrentEmployeeId();
        if (!companyId.HasValue || !employeeId.HasValue)
        {
            ErrorMessage = Loc.T("You must be linked to an employee record in the current company to enroll.");
            return RedirectToPage(new { category = SelectedCategory, q = SearchQuery });
        }

        var access = await courseAccess.ValidateCourseAccessAsync(courseId, User, ct);
        if (access.IsNotFound)
        {
            ErrorMessage = Loc.T("Course is not available for enrollment.");
            return RedirectToPage(new { category = SelectedCategory, q = SearchQuery });
        }
        if (access.IsForbidden || !access.IsAllowed)
        {
            ErrorMessage = access.FailureReason ?? Loc.T("Access denied.");
            return RedirectToPage(new { category = SelectedCategory, q = SearchQuery });
        }

        var course = access.Course!;

        var canSelfEnroll = await courseAccess.CanSelfEnrollAsync(course, User, ct);
        if (!canSelfEnroll)
        {
            if (course.CompanyId != null && !string.Equals(course.TargetAudienceType ?? "ALL", "ALL", StringComparison.OrdinalIgnoreCase))
            {
                ErrorMessage = Loc.T("Targeted courses are entered only through assignment.");
            }
            else
            {
                ErrorMessage = Loc.T("This course is not open for self-enrolment.");
            }
            return RedirectToPage(new { category = SelectedCategory, q = SearchQuery });
        }

        var enrollment = await courseAccess.EnrollAsync(courseId, User, ct);
        if (enrollment is null)
        {
            ErrorMessage = Loc.T("Unable to enroll in course.");
            return RedirectToPage(new { category = SelectedCategory, q = SearchQuery });
        }

        Message = Loc.T("Successfully enrolled in '{0}'! You can begin learning now.", course.Title);
        return RedirectToPage("/Learning/Player", new { courseId });
    }

    private long? GetCurrentEmployeeId()
    {
        var claim = User.FindFirstValue("employee_id");
        return long.TryParse(claim, out var empId) ? empId : null;
    }
}
