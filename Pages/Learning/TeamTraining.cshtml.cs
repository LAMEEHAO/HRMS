using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class TeamTrainingModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    IHrmsAuditWriter audit,
    IHrmsEmailSender? emailSender = null,
    EmailTemplateRenderer? templates = null,
    ILogger<TeamTrainingModel>? logger = null) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
    public bool IsManager { get; private set; }

    public List<TeamMemberView> TeamMembers { get; private set; } = new();

    public int TotalTeamMembers => TeamMembers.Count;
    public int TotalAssignedCourses => TeamMembers.Sum(m => m.TotalCourses);
    public int TotalCompletedCourses => TeamMembers.Sum(m => m.CompletedCount);
    public int TotalIncompleteCourses => TeamMembers.Sum(m => m.InProgressCount);
    public int TotalOverdueCourses => TeamMembers.Sum(m => m.OverdueCount);
    public int TeamComplianceRate => TotalAssignedCourses > 0
        ? (int)Math.Round((double)TotalCompletedCourses / TotalAssignedCourses * 100)
        : 100;

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed class TeamMemberView
    {
        public long EmployeeId { get; set; }
        public string EmployeeNo { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string DepartmentName { get; set; } = string.Empty;
        public List<TeamMemberCourseView> Courses { get; set; } = new();

        public int TotalCourses => Courses.Count;
        public int CompletedCount => Courses.Count(c => c.Status == "Completed");
        public int InProgressCount => Courses.Count(c => c.Status == "In Progress");
        public int OverdueCount => Courses.Count(c => c.IsOverdue);
        public int CompletionRate => TotalCourses > 0 ? (int)Math.Round((double)CompletedCount / TotalCourses * 100) : 100;
    }

    public sealed class TeamMemberCourseView
    {
        public long CourseId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string? Category { get; set; }
        public string Status { get; set; } = "In Progress";
        public int ProgressPercentage { get; set; }
        public int? QuizScore { get; set; }
        public bool? QuizPassed { get; set; }
        public DateTimeOffset EnrolledAt { get; set; }
        public DateTimeOffset? DueDate { get; set; }
        public DateTimeOffset? CompletionDate { get; set; }
        public bool IsOverdue => Status != "Completed" && DueDate.HasValue && DueDate.Value < DateTimeOffset.UtcNow;
        public bool IsCertificateExpired { get; set; }
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var teamAccess = await navigation.GetModuleAccessAsync(User, "team-training", ct);
        var coursesAccess = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (teamAccess is null && coursesAccess is null)
        {
            return Forbid();
        }

        CanManage = coursesAccess is not null && (coursesAccess.CanCreate || coursesAccess.CanEdit);

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var employeeId = GetCurrentEmployeeId();

        if (!employeeId.HasValue)
        {
            IsManager = false;
            TeamMembers = new();
            return Page();
        }

        IsManager = await db.Employees.AnyAsync(e =>
            e.SuperiorId == employeeId.Value &&
            e.Id != employeeId.Value &&
            e.CompanyId == companyId.Value &&
            e.DeletedAt == null &&
            e.IsActive, ct);

        // Subordinates-only view: Only employees whose Reports to (SuperiorId) points directly to the current user are shown.
        var teamQuery = db.Employees
            .AsNoTracking()
            .Include(e => e.Department)
            .Where(e =>
                e.CompanyId == companyId.Value &&
                e.DeletedAt == null &&
                e.IsActive &&
                e.SuperiorId == employeeId.Value &&
                e.Id != employeeId.Value);

        if (!string.IsNullOrWhiteSpace(Search))
        {
            var term = Search.Trim().ToLowerInvariant();
            teamQuery = teamQuery.Where(e =>
                (e.FullName != null && e.FullName.ToLower().Contains(term)) ||
                (e.EmployeeNo != null && e.EmployeeNo.ToLower().Contains(term)) ||
                (e.Department != null && e.Department.DepartmentName.ToLower().Contains(term))
            );
        }

        var employees = await teamQuery
            .OrderBy(e => e.FullName)
            .ToListAsync(ct);

        var teamMemberIds = employees.Select(e => e.Id).ToList();

        var enrollments = await db.CourseEnrollments
            .AsNoTracking()
            .Include(e => e.Course)
                .ThenInclude(c => c!.Quizzes)
            .Include(e => e.Certificates)
            .Where(e => teamMemberIds.Contains(e.EmployeeId) && e.CompanyId == companyId.Value && e.DeletedAt == null && e.Course != null && e.Course.DeletedAt == null)
            .OrderByDescending(e => e.EnrolledAt)
            .ToListAsync(ct);

        var enrollmentsByEmp = enrollments
            .GroupBy(e => e.EmployeeId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var now = DateTimeOffset.UtcNow;
        TeamMembers = employees.Select(emp =>
        {
            var empEnrollments = enrollmentsByEmp.TryGetValue(emp.Id, out var list) ? list : new List<CourseEnrollment>();

            var courses = empEnrollments.Select(enr =>
            {
                var activeCert = enr.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
                var isExpired = activeCert?.ExpiryDate.HasValue == true && activeCert.ExpiryDate.Value < now;
                var passingScore = enr.Course?.Quiz?.PassingScore ?? 80;
                var quizPassed = enr.QuizScore.HasValue ? (enr.Status == "Completed" || enr.QuizScore.Value >= passingScore) : (bool?)null;

                return new TeamMemberCourseView
                {
                    CourseId = enr.CourseId,
                    Title = enr.Course!.Title,
                    Category = enr.Course.Category,
                    Status = enr.Status,
                    ProgressPercentage = enr.ProgressPercentage,
                    QuizScore = enr.QuizScore,
                    QuizPassed = quizPassed,
                    EnrolledAt = enr.EnrolledAt,
                    DueDate = enr.DueDate,
                    CompletionDate = enr.CompletionDate,
                    IsCertificateExpired = isExpired
                };
            }).ToList();

            return new TeamMemberView
            {
                EmployeeId = emp.Id,
                EmployeeNo = emp.EmployeeNo ?? $"EMP-{emp.Id}",
                FullName = emp.FullName ?? Loc.T("Unnamed Employee"),
                DepartmentName = emp.Department?.DepartmentName ?? Loc.T("General"),
                Courses = courses
            };
        }).ToList();

        return Page();
    }

    public async Task<IActionResult> OnPostSendReminderAsync(long employeeId, long courseId, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var teamAccess = await navigation.GetModuleAccessAsync(User, "team-training", ct);
        var coursesAccess = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        var isHrOrAdmin = (coursesAccess is not null && (coursesAccess.CanCreate || coursesAccess.CanEdit))
            || await navigation.IsSystemAccountAsync(User, ct);

        if (!isHrOrAdmin && teamAccess is null)
        {
            return Forbid();
        }

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var callerEmployeeId = GetCurrentEmployeeId();

        // Verify target employee is in caller's scope and active company
        var targetEmp = await db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId && e.CompanyId == companyId.Value && e.DeletedAt == null, ct);
        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null && (c.CompanyId == null || c.CompanyId == companyId.Value), ct);

        if (targetEmp == null || course == null)
        {
            ErrorMessage = Loc.T("Target employee or course not found in current company.");
            return RedirectToPage(new { Search });
        }

        if (!isHrOrAdmin)
        {
            if (!callerEmployeeId.HasValue) return Forbid();

            var isDirectReport = targetEmp.SuperiorId == callerEmployeeId.Value && targetEmp.Id != callerEmployeeId.Value;

            if (!isDirectReport)
            {
                ErrorMessage = Loc.T("Target employee is outside your direct reporting scope.");
                return RedirectToPage(new { Search });
            }
        }

        // Require the course to be assigned to that employee and not completed
        var enrollment = await db.CourseEnrollments
            .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId && e.DeletedAt == null, ct);

        if (enrollment is null)
        {
            ErrorMessage = Loc.T("Course '{0}' is not assigned to {1}.", course.Title, targetEmp.FullName);
            return RedirectToPage(new { Search });
        }

        if (enrollment.Status == "Completed")
        {
            ErrorMessage = Loc.T("{0} has already completed '{1}'.", targetEmp.FullName, course.Title);
            return RedirectToPage(new { Search });
        }

        var targetUser = await db.Users.FirstOrDefaultAsync(u => u.EmployeeId == targetEmp.Id && u.DeletedAt == null, ct);
        if (targetUser == null)
        {
            ErrorMessage = Loc.T("Cannot send reminder: No active login account is associated with {0}.", targetEmp.FullName);
            return RedirectToPage(new { Search });
        }

        // Rate limit: One reminder per employee and course per 24 hours (by course id and user id)
        var cutoff24h = DateTimeOffset.UtcNow.AddHours(-24);
        var recentReminderExists = await db.NotificationRecipients
            .AnyAsync(n => n.UserId == targetUser.Id
                && n.Category == "LEARNING"
                && n.Kind == "REMINDER"
                && n.EntityType == "Course"
                && n.EntityId == course.Id
                && n.CreatedAt >= cutoff24h, ct);

        if (recentReminderExists)
        {
            ErrorMessage = Loc.T("A reminder for '{0}' was already sent to {1} within the last 24 hours.", course.Title, targetEmp.FullName);
            return RedirectToPage(new { Search });
        }

        var now = DateTimeOffset.UtcNow;
        var notifEvent = new NotificationEvent
        {
            OperationId = Guid.NewGuid(),
            EntityType = "Course",
            EntityId = course.Id,
            State = "REMINDER",
            CreatedAt = now,
            Status = "PROCESSED",
            Attempts = 1,
            NextAttemptAt = now
        };
        db.NotificationEvents.Add(notifEvent);
        await db.SaveChangesAsync(ct);

        db.NotificationRecipients.Add(new NotificationRecipient
        {
            EventId = notifEvent.Id,
            UserId = targetUser.Id,
            CompanyId = companyId.Value,
            Category = "LEARNING",
            Kind = "REMINDER",
            EntityType = "Course",
            EntityId = course.Id,
            State = "REMINDER",
            DeduplicationKey = $"learning-reminder-{course.Id}-{targetUser.Id}-{now:yyyyMMdd}",
            Title = "Training Reminder",
            Summary = $"Supervisor Reminder: Please complete your assigned training course '{course.Title}'.",
            ModuleSlug = "my-training",
            RequiresAction = true,
            InAppVisible = true,
            CreatedAt = now
        });

        audit.Record(
            "LearningNudge",
            AuditAction.Create,
            course.Id,
            $"Sent training reminder to {targetEmp.FullName} for '{course.Title}'",
            new
            {
                action = "nudge",
                courseId = course.Id,
                courseTitle = course.Title,
                recipientEmployeeId = targetEmp.Id,
                recipientName = targetEmp.FullName,
                companyId = companyId.Value
            }
        );
        await db.SaveChangesAsync(ct);

        var emailSent = false;
        string? emailError = null;

        if (emailSender is not null && !string.IsNullOrWhiteSpace(targetUser.Email))
        {
            try
            {
                var myTrainingUrl = (Request != null && !string.IsNullOrWhiteSpace(Request.Scheme) && !string.IsNullOrWhiteSpace(Request.Host.Value))
                    ? $"{Request.Scheme}://{Request.Host}/Learning/MyTraining"
                    : "https://hrms.local/Learning/MyTraining";

                var recipientCulture = await HrmsLogin.Services.EmailLanguage.ForUserAsync(db, targetUser.Id, ct);
                var supervisorName = User.Identity?.Name ?? HrmsLogin.Services.Localization.Loc.For(recipientCulture, "Your Supervisor");
                if (callerEmployeeId.HasValue)
                {
                    var callerFullName = await db.Employees
                        .Where(e => e.Id == callerEmployeeId.Value)
                        .Select(e => e.FullName)
                        .FirstOrDefaultAsync(ct);
                    if (!string.IsNullOrWhiteSpace(callerFullName))
                    {
                        supervisorName = callerFullName;
                    }
                }

                var dueDateStr = enrollment.DueDate.HasValue
                    ? enrollment.DueDate.Value.ToString("dd MMM yyyy")
                    : HrmsLogin.Services.Localization.Loc.For(recipientCulture, "No specific deadline");

                var templateValues = new Dictionary<string, string>
                {
                    ["EmployeeName"] = targetEmp.FullName ?? "Employee",
                    ["SupervisorName"] = supervisorName,
                    ["CourseTitle"] = course.Title,
                    ["Category"] = course.Category ?? "General",
                    ["Progress"] = enrollment.ProgressPercentage.ToString(),
                    ["DueDate"] = dueDateStr,
                    ["ActionLink"] = myTrainingUrl
                };

                string subject;
                string textBody;
                string? htmlBody;
                IReadOnlyList<EmailInlineImage>? inlineImages;

                if (templates != null)
                {
                    var rendered = await templates.RenderAsync("TRAINING_REMINDER", templateValues, ct, companyId.Value, recipientCulture);
                    subject = rendered.Subject;
                    textBody = rendered.Text;
                    htmlBody = rendered.Html;
                    inlineImages = rendered.Images;
                }
                else
                {
                    var definition = EmailTemplateCatalog.Find("TRAINING_REMINDER");
                    var rendered = EmailTemplateRenderer.Render(definition, definition.Subject, definition.Body, templateValues);
                    subject = rendered.Subject;
                    textBody = rendered.Text;
                    htmlBody = rendered.Html;
                    inlineImages = rendered.Images;
                }

                var emailMessage = new EmailMessage(
                    targetUser.Email,
                    subject,
                    textBody,
                    htmlBody,
                    InlineImages: inlineImages
                );
                await emailSender.SendAsync(emailMessage, ct);
                emailSent = true;
            }
            catch (Exception ex)
            {
                emailError = ex.Message;
                logger?.LogWarning(ex, "Failed to send training reminder email to {Email} for course {CourseId}", targetUser.Email, course.Id);
            }
        }

        if (emailSent)
        {
            Message = Loc.T("Reminder notification and email delivered to {0} ({1}) for '{2}'.", targetEmp.FullName, targetUser.Email, course.Title);
        }
        else if (emailError != null)
        {
            Message = Loc.T("In-system reminder notification delivered to {0}. (Email note: {1})", targetEmp.FullName, emailError);
        }
        else
        {
            Message = Loc.T("Reminder notification delivered to {0} for '{1}'.", targetEmp.FullName, course.Title);
        }

        return RedirectToPage(new { Search });
    }

    private long? GetCurrentEmployeeId()
    {
        var claim = User.FindFirstValue("employee_id");
        return long.TryParse(claim, out var empId) ? empId : null;
    }
}
