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
    IHrmsAuditWriter audit) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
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
        string? Skills = null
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

        var enrollments = new Dictionary<long, CourseEnrollment>();
        if (employeeId.HasValue)
        {
            var list = await db.CourseEnrollments
                .AsNoTracking()
                .Where(e => e.EmployeeId == employeeId.Value && e.CompanyId == companyId.Value && e.DeletedAt == null && !e.RemovedByHr)
                .ToListAsync(ct);
            enrollments = list.ToDictionary(e => e.CourseId, e => e);
        }

        var query = db.Courses
            .AsNoTracking()
            .Include(c => c.Versions)
                .ThenInclude(v => v.Modules)
            .Include(c => c.Versions)
                .ThenInclude(v => v.Quiz)
            .Include(c => c.Quizzes)
            .Include(c => c.Modules)
            .Include(c => c.AudienceCompanies)
            .Include(c => c.AudienceDepartments)
            .Include(c => c.TargetDepartments)
            .Include(c => c.TargetEmployees)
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
            .ToListAsync(ct);

        var curEmpId = employeeId ?? 0;
        var curDeptId = employeeDepartmentId ?? 0;

        // Apply eligibility and ASSIGNED_ONLY filtering
        var visibleCourses = courses.Where(c =>
        {
            var isEnrolled = enrollments.ContainsKey(c.Id);
            if (isEnrolled) return true; // Existing enrolments always retain access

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

                var audCompany = c.AudienceCompanies.FirstOrDefault(ac => ac.CompanyId == companyId.Value && ac.DeletedAt == null);
                if (audCompany == null) return false;
                if (audCompany.AllDepartments) return true;

                if (curDeptId <= 0) return false;
                return c.AudienceDepartments.Any(ad => ad.CompanyId == companyId.Value && ad.DepartmentId == curDeptId && ad.DeletedAt == null);
            }

            // Company course
            if (CanManage) return true;

            var targetAudience = c.TargetAudienceType ?? "ALL";
            return targetAudience switch
            {
                "DEPARTMENT" => c.TargetDepartments.Any(td => td.DepartmentId == curDeptId && td.DeletedAt == null),
                "INDIVIDUAL" => c.TargetEmployees.Any(te => te.EmployeeId == curEmpId && te.DeletedAt == null),
                _ => true
            };
        }).ToList();

        CatalogCourses = visibleCourses.Select(c =>
        {
            var isEnrolled = enrollments.TryGetValue(c.Id, out var enrollment);
            var safeThumb = LearningUrlValidator.SanitizeRenderUrl(c.ThumbnailUrl);
            var isShared = c.CompanyId == null;

            bool canEnroll = false;
            if (!isEnrolled)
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

            CourseVersion? displayVersion = null;
            if (isEnrolled && enrollment?.CourseVersionId != null)
            {
                displayVersion = c.Versions.FirstOrDefault(v => v.Id == enrollment.CourseVersionId && v.DeletedAt == null);
            }
            displayVersion ??= c.LatestPublishedVersion ?? c.Versions.FirstOrDefault(v => v.VersionNo == 1 && v.DeletedAt == null);

            var moduleCount = displayVersion != null
                ? displayVersion.Modules.Count(m => m.DeletedAt == null)
                : c.Modules.Count(m => m.DeletedAt == null);

            var hasQuiz = displayVersion != null
                ? displayVersion.Quiz != null && displayVersion.Quiz.DeletedAt == null
                : ((c.Quiz != null && c.Quiz.DeletedAt == null) || c.Quizzes.Any(q => q.DeletedAt == null));

            return new CourseCardView(
                c.Id,
                c.Title,
                c.Category,
                c.Description,
                c.DurationMinutes,
                c.IsMandatory,
                c.TrainingType,
                safeThumb,
                moduleCount,
                hasQuiz,
                isEnrolled,
                enrollment?.Status,
                enrollment?.ProgressPercentage ?? 0,
                c.TargetAudienceType ?? "ALL",
                isShared,
                canEnroll,
                c.Skills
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
