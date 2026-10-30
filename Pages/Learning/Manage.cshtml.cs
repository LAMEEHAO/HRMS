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
public sealed class ManageModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    IHrmsAuditWriter audit,
    ICourseAccessService? courseAccess = null) : PageModel
{
    private readonly ICourseAccessService _courseAccess = courseAccess ?? new CourseAccessService(db, navigation, companyContext, audit);

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanDelete { get; private set; }

    public List<AdminCourseView> AdminCourses { get; private set; } = new();
    public List<EmployeeOption> AvailableEmployees { get; private set; } = new();

    public int TotalCourses => AdminCourses.Count;
    public int PublishedCourses => AdminCourses.Count(c => c.Status == "Published");
    public int DraftCourses => AdminCourses.Count(c => c.Status == "Draft");
    public int TotalEnrollments => AdminCourses.Sum(c => c.EnrollmentsCount);

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed record EmployeeOption(long Id, string FullName, string? EmployeeNo, string? DepartmentCode);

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
        bool CanAssignStaff = false
    );

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null) return Forbid();

        CanCreate = access.CanCreate;
        CanEdit = access.CanEdit;
        CanDelete = access.CanDelete;
        CanManage = access.CanCreate || access.CanEdit;

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        AvailableEmployees = await db.Employees
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId.Value && e.DeletedAt == null && e.IsActive)
            .OrderBy(e => e.FullName)
            .Select(e => new EmployeeOption(e.Id, e.FullName, e.EmployeeNo, e.Department != null ? e.Department.DepartmentCode : null))
            .ToListAsync(ct);

        // B.4: CourseEdit and Manage must load courses filtered by company.
        // Shared courses (CompanyId NULL) are visible as read-only if Published and available to active company.
        var courses = await db.Courses
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && (
                c.CompanyId == companyId.Value ||
                (c.CompanyId == null && c.Status == "Published" && (
                    c.AudienceScope == "ALL" ||
                    c.AudienceCompanies.Any(ac => ac.CompanyId == companyId.Value && ac.DeletedAt == null)
                ))
            ))
            .Include(c => c.Modules)
            .Include(c => c.Quiz)
            .Include(c => c.Enrollments)
            .Include(c => c.AudienceCompanies)
            .Include(c => c.TargetDepartments)
                .ThenInclude(td => td.Department)
            .Include(c => c.TargetEmployees)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

        AdminCourses = courses.Select(c =>
        {
            var isShared = c.CompanyId == null;
            var mode = c.EnrolmentMode ?? "SELF";
            var audType = isShared ? (c.AudienceScope ?? "ALL") : (c.TargetAudienceType ?? "ALL");
            var audSummary = isShared
                ? (string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase) ? "All Group Companies" : "Selected Companies")
                : (audType switch
                {
                    "DEPARTMENT" => FormatDeptSummary(c.TargetDepartments),
                    "INDIVIDUAL" => $"{c.TargetEmployees.Count(te => te.DeletedAt == null)} Staff",
                    _ => "All Employees"
                });

            var canAssignStaff = isShared
                ? string.Equals(mode, "ASSIGNED_ONLY", StringComparison.OrdinalIgnoreCase)
                : true;

            var enrolledCount = c.Enrollments.Count(e =>
                (c.CompanyId == null ? e.CompanyId == companyId.Value : true) &&
                e.DeletedAt == null && !e.RemovedByHr);

            return new AdminCourseView(
                c.Id,
                c.Title,
                c.Category,
                c.Status,
                c.IsMandatory,
                c.TrainingType,
                c.Modules.Count(m => m.DeletedAt == null),
                c.Quiz is not null && c.Quiz.DeletedAt == null,
                enrolledCount,
                c.CreatedAt,
                audType,
                audSummary,
                c.AutoEnroll,
                isShared,
                c.CompanyId,
                mode,
                canAssignStaff
            );
        }).ToList();

        return Page();
    }

    private static string FormatDeptSummary(List<CourseTargetDepartment> targets)
    {
        var active = targets.Where(t => t.DeletedAt == null && t.Department != null).ToList();
        if (active.Count == 0) return "No Depts";
        if (active.Count <= 2)
            return string.Join(", ", active.Select(d => d.Department!.DepartmentCode));
        return $"{active.Count} Depts";
    }

    public async Task<IActionResult> OnPostTogglePublishAsync(long courseId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null || !access.CanEdit) return Forbid();

        var course = await db.Courses
            .Include(c => c.TargetDepartments)
            .Include(c => c.TargetEmployees)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null)
        {
            ErrorMessage = "Course not found.";
            return RedirectToPage();
        }

        // B.4: Shared courses (CompanyId NULL) are read-only for company users.
        if (course.CompanyId != companyId.Value)
        {
            ErrorMessage = "Shared courses are read-only. Duplicate the course to your company to make changes.";
            return RedirectToPage();
        }

        course.Status = course.Status == "Published" ? "Draft" : "Published";
        course.UpdatedAt = DateTimeOffset.UtcNow;
        var actionOp = course.Status == "Published" ? "publish" : "unpublish";

        audit.Record(
            "Course",
            AuditAction.Update,
            course.Id,
            course.Status == "Published"
                ? $"Published course '{course.Title}'"
                : $"Unpublished course '{course.Title}' to draft",
            new
            {
                action = actionOp,
                courseTitle = course.Title,
                isPublished = course.Status == "Published",
                status = course.Status,
                targetAudience = course.TargetAudienceType,
                companyId = companyId.Value
            }
        );

        if (course.Status == "Published" && course.AutoEnroll)
        {
            await RunAutoEnrollAsync(course, companyId.Value, ct);
        }

        await db.SaveChangesAsync(ct);

        Message = $"Course '{course.Title}' is now marked as {course.Status}.";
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
            ErrorMessage = "Course not found.";
            return RedirectToPage();
        }

        if (course.CompanyId != companyId.Value)
        {
            ErrorMessage = "Shared courses cannot be archived by company users.";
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

        Message = $"Course '{course.Title}' has been archived.";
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
            .Include(c => c.Modules)
                .ThenInclude(m => m.Blocks)
            .Include(c => c.Quiz)
                .ThenInclude(q => q!.Questions)
                    .ThenInclude(q => q.Options)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (source is null)
        {
            ErrorMessage = "Source course not found.";
            return RedirectToPage();
        }

        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var currentUserId);
        var now = DateTimeOffset.UtcNow;

        var copy = new Course
        {
            CompanyId = companyId.Value,
            Title = $"{source.Title} (Copy)",
            Category = source.Category,
            Description = source.Description,
            DurationMinutes = source.DurationMinutes,
            IsMandatory = source.IsMandatory,
            TrainingType = source.TrainingType,
            Status = "Draft",
            ThumbnailUrl = source.ThumbnailUrl,
            CertificateValidityMonths = source.CertificateValidityMonths,
            TargetAudienceType = "ALL",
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
                ChangeNote = $"Duplicated from course '{source.Title}'",
                CreatedAt = now,
                CreatedBy = currentUserId > 0 ? currentUserId : null
            };
            db.CourseVersions.Add(v1);
            await db.SaveChangesAsync(ct);

            // Copy modules and blocks
            foreach (var sm in source.Modules.Where(m => m.DeletedAt == null).OrderBy(m => m.SortOrder))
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
            if (source.Quiz is not null && source.Quiz.DeletedAt == null)
            {
                var quizCopy = new CourseQuiz
                {
                    CourseId = copy.Id,
                    CourseVersionId = v1.Id,
                    Title = source.Quiz.Title,
                    PassingScore = source.Quiz.PassingScore,
                    DurationMinutes = source.Quiz.DurationMinutes,
                    MaxAttempts = source.Quiz.MaxAttempts,
                    RetakeCooldownMinutes = source.Quiz.RetakeCooldownMinutes,
                    CreatedAt = now
                };
                db.CourseQuizzes.Add(quizCopy);
                await db.SaveChangesAsync(ct);

                foreach (var sq in source.Quiz.Questions.Where(q => q.DeletedAt == null).OrderBy(q => q.SortOrder))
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

        Message = $"Course '{source.Title}' duplicated into your company as Draft '{copy.Title}'.";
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
            ErrorMessage = "Please select at least one employee to assign.";
            return RedirectToPage();
        }

        var result = await _courseAccess.AssignEmployeesAsync(courseId, selectedEmployeeIds, User, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
            return RedirectToPage();
        }

        Message = $"Successfully assigned {result.AssignedCount} employee(s).";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSyncEnrollmentsAsync(long courseId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var course = await db.Courses
            .Include(c => c.TargetDepartments)
            .Include(c => c.TargetEmployees)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null || (course.CompanyId != null && course.CompanyId != companyId.Value))
        {
            ErrorMessage = "Course not found in active company.";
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
            ? $"Successfully assigned and enrolled {addedCount} target employee(s) in '{course.Title}'."
            : $"All targeted employees are already enrolled in '{course.Title}'.";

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

            if (uid > 0)
            {
                db.NotificationRecipients.Add(new NotificationRecipient
                {
                    UserId = uid,
                    CompanyId = companyId,
                    Category = "LEARNING",
                    Kind = "ASSIGNMENT",
                    Title = "New Training Course Assigned",
                    Summary = $"You have been assigned to complete the training course '{course.Title}'.",
                    ModuleSlug = "my-training",
                    RequiresAction = true,
                    InAppVisible = true,
                    CreatedAt = now
                });
            }
        }

        return newTargetIds.Count;
    }
}
