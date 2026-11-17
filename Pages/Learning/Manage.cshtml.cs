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
    ICourseAccessService? courseAccess = null) : PageModel
{
    private readonly ICourseAccessService _courseAccess = courseAccess ?? new CourseAccessService(db, navigation, companyContext, audit);

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanDelete { get; private set; }

    public string CurrentTab { get; private set; } = "courses";
    public long? SelectedCourseId { get; private set; }
    public string? StatusFilter { get; private set; }
    public string? SearchQuery { get; private set; }

    public List<AdminCourseView> AdminCourses { get; private set; } = new();
    public List<EmployeeOption> AvailableEmployees { get; private set; } = new();
    public List<CompanyCourseReportItem> CourseReports { get; private set; } = new();
    public List<CompanyLearnerProgressItem> LearnerProgress { get; private set; } = new();

    public int TotalCourses => AdminCourses.Count;
    public int PublishedCourses => AdminCourses.Count(c => c.Status == "Published");
    public int DraftCourses => AdminCourses.Count(c => c.Status == "Draft");
    public int TotalEnrollments => AdminCourses.Sum(c => c.EnrollmentsCount);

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
        bool CanAssignStaff = false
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

        CurrentTab = string.Equals(tab, "report", StringComparison.OrdinalIgnoreCase) ? "report" : "courses";
        SelectedCourseId = courseId;
        StatusFilter = status;
        SearchQuery = q;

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
            .Include(c => c.Versions)
                .ThenInclude(v => v.Modules)
            .Include(c => c.Versions)
                .ThenInclude(v => v.Quiz)
            .Include(c => c.Quizzes)
            .Include(c => c.Modules)
            .Include(c => c.Enrollments)
            .Include(c => c.AudienceCompanies)
            .Include(c => c.AudienceDepartments)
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
                ? (string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase) ? Loc.T("All Group Companies") : Loc.T("Selected Companies"))
                : (audType switch
                {
                    "DEPARTMENT" => FormatDeptSummary(c.TargetDepartments),
                    "INDIVIDUAL" => Loc.T("{0} Staff", c.TargetEmployees.Count(te => te.DeletedAt == null)),
                    _ => Loc.T("All Employees")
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
                (c.Quiz != null && c.Quiz.DeletedAt == null) || c.Quizzes.Any(q => q.DeletedAt == null) || c.Versions.Any(v => v.Quiz != null && v.Quiz.DeletedAt == null),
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

        if (CurrentTab == "report")
        {
            var activeEmployees = await db.Employees
                .AsNoTracking()
                .Where(e => e.CompanyId == companyId.Value && e.DeletedAt == null && e.IsActive)
                .Select(e => new { e.Id, e.CompanyId, e.DepartmentId })
                .ToListAsync(ct);

            var now = DateTimeOffset.UtcNow;

            var courseIds = courses.Select(c => c.Id).ToList();
            var enrollments = await db.CourseEnrollments
                .AsNoTracking()
                .Include(e => e.Employee)
                    .ThenInclude(emp => emp!.Department)
                .Include(e => e.Course)
                .Include(e => e.Certificates)
                .Where(e => courseIds.Contains(e.CourseId) && e.CompanyId == companyId.Value && e.DeletedAt == null && !e.RemovedByHr)
                .ToListAsync(ct);

            var reportList = new List<CompanyCourseReportItem>();
            foreach (var c in courses)
            {
                int eligibleCount;
                var isShared = c.CompanyId == null;

                if (isShared)
                {
                    var isAll = string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase);
                    var audComp = c.AudienceCompanies.FirstOrDefault(ac => ac.CompanyId == companyId.Value && ac.DeletedAt == null);
                    if (isAll || (audComp != null && audComp.AllDepartments))
                    {
                        eligibleCount = activeEmployees.Count;
                    }
                    else if (audComp != null)
                    {
                        var compDeptIds = c.AudienceDepartments
                            .Where(ad => ad.CompanyId == companyId.Value && ad.DeletedAt == null)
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
                    var audType = c.TargetAudienceType ?? "ALL";
                    if (audType == "ALL")
                    {
                        eligibleCount = activeEmployees.Count;
                    }
                    else if (audType == "DEPARTMENT")
                    {
                        var deptIds = c.TargetDepartments.Where(td => td.DeletedAt == null).Select(td => td.DepartmentId).ToHashSet();
                        eligibleCount = activeEmployees.Count(e => deptIds.Contains(e.DepartmentId));
                    }
                    else // INDIVIDUAL
                    {
                        var empIds = c.TargetEmployees.Where(te => te.DeletedAt == null).Select(te => te.EmployeeId).ToHashSet();
                        eligibleCount = activeEmployees.Count(e => empIds.Contains(e.Id));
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
                        "DEPARTMENT" => FormatDeptSummary(c.TargetDepartments),
                        "INDIVIDUAL" => Loc.T("{0} Staff", c.TargetEmployees.Count(te => te.DeletedAt == null)),
                        _ => Loc.T("All Employees")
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
                    (e.Employee != null && (
                        (e.Employee.FullName != null && e.Employee.FullName.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                        (e.Employee.EmployeeNo != null && e.Employee.EmployeeNo.Contains(term, StringComparison.OrdinalIgnoreCase))
                    )) ||
                    (e.Course != null && e.Course.Title.Contains(term, StringComparison.OrdinalIgnoreCase))
                );
            }

            LearnerProgress = filteredEnr
                .OrderByDescending(e => e.EnrolledAt)
                .Select(e =>
                {
                    var isOverdue = e.Status != "Completed" && e.DueDate.HasValue && e.DueDate.Value < now;
                    var activeCert = e.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);

                    return new CompanyLearnerProgressItem(
                        e.Id,
                        e.EmployeeId,
                        e.Employee?.EmployeeNo ?? $"EMP-{e.EmployeeId}",
                        e.Employee?.FullName ?? Loc.T("Unknown Employee"),
                        e.Employee?.Department?.DepartmentName,
                        e.CourseId,
                        e.Course?.Title ?? Loc.T("Course"),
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

    private static string FormatDeptSummary(List<CourseTargetDepartment> targets)
    {
        var active = targets.Where(t => t.DeletedAt == null && t.Department != null).ToList();
        if (active.Count == 0) return Loc.T("No Depts");
        if (active.Count <= 2)
            return string.Join(", ", active.Select(d => d.Department!.DepartmentCode));
        return Loc.T("{0} Depts", active.Count);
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
            ErrorMessage = Loc.T("Course not found.");
            return RedirectToPage();
        }

        // B.4: Shared courses (CompanyId NULL) are read-only for company users.
        if (course.CompanyId != companyId.Value)
        {
            ErrorMessage = Loc.T("Shared courses are read-only and cannot be modified by company users.");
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

        Message = Loc.T("Course '{0}' is now marked as {1}.", course.Title, Loc.T(course.Status));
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

    public async Task<IActionResult> OnPostDuplicateAsync(long courseId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null || !access.CanCreate) return Forbid();

        var source = await db.Courses
            .AsNoTracking()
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
            var sourceQuiz = source.LatestPublishedVersion?.Quiz ?? source.LatestVersion?.Quiz ?? source.Quiz ?? source.Quizzes.FirstOrDefault(q => q.DeletedAt == null);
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
}
