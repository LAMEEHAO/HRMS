using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class IndexModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public string ActiveTab { get; private set; } = "catalog";
    public bool CanManage { get; private set; }
    public string? SelectedCategory { get; private set; }
    public string? SearchQuery { get; private set; }

    // Catalog Tab
    public List<CourseCardView> CatalogCourses { get; private set; } = new();
    public List<string> Categories { get; private set; } = new();

    // My Learning Tab
    public List<ActionRequiredView> ActionRequired { get; private set; } = new();
    public List<InProgressView> InProgress { get; private set; } = new();
    public List<CompletedView> Completed { get; private set; } = new();

    // Manage Tab
    public List<AdminCourseView> AdminCourses { get; private set; } = new();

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
        int ProgressPercentage
    );

    public sealed record ActionRequiredView(
        long CourseId,
        string Title,
        string? Description,
        int? DurationMinutes,
        string? ThumbnailUrl,
        bool IsEnrolled,
        int ProgressPercentage
    );

    public sealed record InProgressView(
        long CourseId,
        long EnrollmentId,
        string Title,
        string? Category,
        string? ThumbnailUrl,
        int ProgressPercentage,
        DateTimeOffset EnrolledAt
    );

    public sealed record CompletedView(
        long CourseId,
        long EnrollmentId,
        string Title,
        string? Category,
        string? ThumbnailUrl,
        DateTimeOffset? CompletedDate,
        long? CertificateId,
        string? CertificateCode,
        DateTimeOffset? ExpiryDate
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
        DateTimeOffset CreatedAt
    );

    private async Task<bool> InitializeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        CanManage = roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER";
        return true;
    }

    public async Task<IActionResult> OnGetAsync(
        string? roleDashboard,
        string? tab,
        string? category,
        string? q,
        CancellationToken ct)
    {
        if (!await InitializeAsync(ct)) return Forbid();

        ActiveTab = (tab ?? "catalog").ToLowerInvariant();
        if (ActiveTab == "manage" && !CanManage)
        {
            ActiveTab = "catalog";
        }

        SelectedCategory = category;
        SearchQuery = q;

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        var employeeIdStr = User.FindFirstValue("employee_id");
        long.TryParse(employeeIdStr, out var currentEmployeeId);

        // Load Categories
        Categories = await db.Courses
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && c.Category != null && (c.CompanyId == null || c.CompanyId == companyId))
            .Select(c => c.Category!)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync(ct);

        // Load Current Employee's Enrollments
        var myEnrollments = currentEmployeeId > 0
            ? await db.CourseEnrollments
                .AsNoTracking()
                .Include(e => e.Certificate)
                .Where(e => e.EmployeeId == currentEmployeeId && e.DeletedAt == null)
                .ToListAsync(ct)
            : new List<CourseEnrollment>();

        var myEnrollmentDict = myEnrollments.ToDictionary(e => e.CourseId);

        if (ActiveTab == "catalog")
        {
            var query = db.Courses
                .AsNoTracking()
                .Include(c => c.Modules)
                .Include(c => c.Quiz)
                .Where(c => c.DeletedAt == null && c.Status == "Published" && (c.CompanyId == null || c.CompanyId == companyId));

            if (!string.IsNullOrWhiteSpace(SelectedCategory))
                query = query.Where(c => c.Category == SelectedCategory);

            if (!string.IsNullOrWhiteSpace(SearchQuery))
                query = query.Where(c => c.Title.Contains(SearchQuery) || (c.Description != null && c.Description.Contains(SearchQuery)));

            var courses = await query.OrderByDescending(c => c.IsMandatory).ThenBy(c => c.Title).ToListAsync(ct);

            CatalogCourses = courses.Select(c =>
            {
                myEnrollmentDict.TryGetValue(c.Id, out var enr);
                return new CourseCardView(
                    c.Id,
                    c.Title,
                    c.Category,
                    c.Description,
                    c.DurationMinutes,
                    c.IsMandatory,
                    c.TrainingType,
                    c.ThumbnailUrl,
                    c.Modules.Count,
                    c.Quiz != null,
                    enr != null,
                    enr?.Status,
                    enr?.ProgressPercentage ?? 0
                );
            }).ToList();
        }
        else if (ActiveTab == "my-learning")
        {
            // 1. Action Required: Mandatory courses not yet completed
            var mandatoryCourses = await db.Courses
                .AsNoTracking()
                .Where(c => c.DeletedAt == null && c.Status == "Published" && c.IsMandatory && (c.CompanyId == null || c.CompanyId == companyId))
                .ToListAsync(ct);

            var completedCourseIds = myEnrollments
                .Where(e => e.Status == "Completed")
                .Select(e => e.CourseId)
                .ToHashSet();

            ActionRequired = mandatoryCourses
                .Where(c => !completedCourseIds.Contains(c.Id))
                .Select(c =>
                {
                    myEnrollmentDict.TryGetValue(c.Id, out var enr);
                    return new ActionRequiredView(
                        c.Id,
                        c.Title,
                        c.Description,
                        c.DurationMinutes,
                        c.ThumbnailUrl,
                        enr != null,
                        enr?.ProgressPercentage ?? 0
                    );
                })
                .ToList();

            var actionRequiredIds = ActionRequired.Select(a => a.CourseId).ToHashSet();

            // 2. In Progress: Enrolled but not completed, not already in Action Required
            var inProgressEnrollments = myEnrollments
                .Where(e => e.Status != "Completed" && !actionRequiredIds.Contains(e.CourseId))
                .ToList();

            var inProgressCourseIds = inProgressEnrollments.Select(e => e.CourseId).ToList();
            var inProgressCourses = await db.Courses
                .AsNoTracking()
                .Where(c => inProgressCourseIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, ct);

            InProgress = inProgressEnrollments
                .Where(e => inProgressCourses.ContainsKey(e.CourseId))
                .Select(e =>
                {
                    var c = inProgressCourses[e.CourseId];
                    return new InProgressView(
                        c.Id,
                        e.Id,
                        c.Title,
                        c.Category,
                        c.ThumbnailUrl,
                        e.ProgressPercentage,
                        e.EnrolledAt
                    );
                })
                .ToList();

            // 3. Completed
            var completedEnrollments = myEnrollments.Where(e => e.Status == "Completed").ToList();
            var completedCourseIdsList = completedEnrollments.Select(e => e.CourseId).ToList();
            var completedCourses = await db.Courses
                .AsNoTracking()
                .Where(c => completedCourseIdsList.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, ct);

            Completed = completedEnrollments
                .Where(e => completedCourses.ContainsKey(e.CourseId))
                .Select(e =>
                {
                    var c = completedCourses[e.CourseId];
                    return new CompletedView(
                        c.Id,
                        e.Id,
                        c.Title,
                        c.Category,
                        c.ThumbnailUrl,
                        e.CompletionDate,
                        e.Certificate?.Id,
                        e.Certificate?.CertificateCode,
                        e.Certificate?.ExpiryDate
                    );
                })
                .ToList();
        }
        else if (ActiveTab == "manage" && CanManage)
        {
            var adminList = await db.Courses
                .AsNoTracking()
                .Include(c => c.Modules)
                .Include(c => c.Quiz)
                .Include(c => c.Enrollments)
                .Where(c => c.DeletedAt == null && (c.CompanyId == null || c.CompanyId == companyId))
                .OrderByDescending(c => c.CreatedAt)
                .ToListAsync(ct);

            AdminCourses = adminList.Select(c => new AdminCourseView(
                c.Id,
                c.Title,
                c.Category,
                c.Status,
                c.IsMandatory,
                c.TrainingType,
                c.Modules.Count,
                c.Quiz != null,
                c.Enrollments.Count(e => e.DeletedAt == null),
                c.CreatedAt
            )).ToList();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostEnrollAsync(long courseId, string? roleDashboard, CancellationToken ct)
    {
        if (!await InitializeAsync(ct)) return Forbid();

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (companyId is null)
        {
            ErrorMessage = "Active company context required.";
            return RedirectToPage(new { roleDashboard, tab = "catalog" });
        }

        var employeeIdStr = User.FindFirstValue("employee_id");
        if (!long.TryParse(employeeIdStr, out var employeeId) || employeeId <= 0)
        {
            ErrorMessage = "You must be linked to an active employee record to enroll in training.";
            return RedirectToPage(new { roleDashboard, tab = "catalog" });
        }

        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);
        if (course is null)
        {
            ErrorMessage = "Course not found.";
            return RedirectToPage(new { roleDashboard, tab = "catalog" });
        }

        var existing = await db.CourseEnrollments
            .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId && e.DeletedAt == null, ct);

        if (existing is null)
        {
            var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
            long.TryParse(userIdStr, out var userId);

            var enrollment = new CourseEnrollment
            {
                CompanyId = companyId.Value,
                CourseId = courseId,
                EmployeeId = employeeId,
                UserId = userId > 0 ? userId : null,
                Status = "In Progress",
                ProgressPercentage = 0,
                CompletedItemsCsv = string.Empty,
                EnrolledAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow
            };

            db.CourseEnrollments.Add(enrollment);
            await db.SaveChangesAsync(ct);
            Message = $"Enrolled in {course.Title} successfully!";
        }

        return RedirectToPage("/Learning/Player", new { roleDashboard, courseId });
    }

    public async Task<IActionResult> OnPostToggleStatusAsync(long courseId, string? roleDashboard, CancellationToken ct)
    {
        if (!await InitializeAsync(ct) || !CanManage) return Forbid();

        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);
        if (course is null) return NotFound();

        course.Status = course.Status == "Published" ? "Draft" : "Published";
        course.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        Message = $"Course '{course.Title}' status changed to {course.Status}.";
        return RedirectToPage(new { roleDashboard, tab = "manage" });
    }

    public async Task<IActionResult> OnPostDeleteCourseAsync(long courseId, string? roleDashboard, CancellationToken ct)
    {
        if (!await InitializeAsync(ct) || !CanManage) return Forbid();

        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);
        if (course is null) return NotFound();

        course.DeletedAt = DateTimeOffset.UtcNow;
        course.Status = "Archived";
        await db.SaveChangesAsync(ct);

        Message = $"Course '{course.Title}' archived successfully.";
        return RedirectToPage(new { roleDashboard, tab = "manage" });
    }
}
