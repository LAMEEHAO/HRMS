using HrmsLogin.Options;
using System.Security.Claims;
using System.Text;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Learning;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace HRMS.Tests;

public sealed class LearningEnhancementTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long seed = 970000;

    private sealed class TestNavigation(params (string Slug, ModuleAccess Access)[] modules) : INavigationPermissionService
    {
        private readonly Dictionary<string, ModuleAccess> _map = new(modules.ToDictionary(m => m.Slug, m => m.Access), StringComparer.OrdinalIgnoreCase);

        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => ["SYSTEM_DEVELOPER", "SUPER_ADMIN"];
        public bool IsSystemRoleCode(string? roleCode) => roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN";

        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default)
        {
            var role = user.FindFirstValue(ClaimTypes.Role) ?? "EMPLOYEE";
            return Task.FromResult<RoleDashboardDefinition?>(new RoleDashboardDefinition(
                RoleCode: role,
                RoleName: role,
                Slug: role.ToLowerInvariant(),
                ScopeLabel: "Scope",
                Eyebrow: "HRMS",
                WelcomeTitle: "Welcome",
                Description: "Learning",
                Groups: []
            ));
        }

        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? moduleSlug, CancellationToken ct = default)
        {
            if (moduleSlug is not null && _map.TryGetValue(moduleSlug, out var access))
            {
                return Task.FromResult<ModuleAccess?>(access);
            }
            return Task.FromResult<ModuleAccess?>(null);
        }

        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default)
        {
            var role = user.FindFirstValue(ClaimTypes.Role);
            return Task.FromResult(IsSystemRoleCode(role));
        }

        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed class TestCompanyContext(long? companyId) : ICurrentCompanyContext
    {
        public long? CompanyId => companyId;
        public long RequireCompanyId() => companyId ?? throw new InvalidOperationException("No active company");
    }

    private sealed class RecordingAuditWriter : IHrmsAuditWriter
    {
        public List<(string EntityType, AuditAction Action, long EntityId, string Description)> Records { get; } = new();

        public void Record(string entityType, AuditAction action, long entityId, string description, object metadata)
        {
            Records.Add((entityType, action, entityId, description));
        }

        public void RecordChanges(string entityType, AuditAction action, long entityId, string description, string? section, IReadOnlyList<AuditChange> changes)
        {
            Records.Add((entityType, action, entityId, description));
        }
    }

    private static ClaimsPrincipal CreatePrincipal(long companyId, long employeeId, long userId, string role = "EMPLOYEE")
    {
        var identity = new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim("employee_id", employeeId.ToString()),
            new Claim("company_id", companyId.ToString()),
            new Claim(ClaimTypes.Role, role)
        ], "TestAuth");

        return new ClaimsPrincipal(identity);
    }

    private static PageContext CreatePageContext(ClaimsPrincipal user)
    {
        var httpContext = new DefaultHttpContext { User = user };
        var modelState = new ModelStateDictionary();
        var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), modelState);
        return new PageContext(actionContext);
    }

    private async Task<(long Company1, long Company2, long Emp1, long Emp2, long User1, long User2, long CourseId)> SeedEnvironmentAsync(HrmsDbContext db)
    {
        var id = Interlocked.Add(ref seed, 50);
        var now = DateTimeOffset.UtcNow;

        var c1 = new Company { Id = id, CompanyCode = "C1_" + id, CompanyName = "Company One", IsActive = true };
        var c2 = new Company { Id = id + 1, CompanyCode = "C2_" + id, CompanyName = "Company Two", IsActive = true };
        db.Companies.AddRange(c1, c2);

        var d1 = new Department { Id = id, CompanyId = c1.Id, DepartmentCode = "HR", DepartmentName = "HR One" };
        var d2 = new Department { Id = id + 1, CompanyId = c2.Id, DepartmentCode = "IT", DepartmentName = "IT Two" };
        db.Departments.AddRange(d1, d2);

        var e1 = new Employee { Id = id, CompanyId = c1.Id, DepartmentId = d1.Id, FullName = "Learner One", EmployeeNo = "E1_" + id, IsActive = true, CreatedAt = now };
        var e2 = new Employee { Id = id + 1, CompanyId = c2.Id, DepartmentId = d2.Id, FullName = "Learner Two", EmployeeNo = "E2_" + id, IsActive = true, CreatedAt = now };
        db.Employees.AddRange(e1, e2);

        var u1 = new UserAccount { Id = id, EmployeeId = e1.Id, Email = $"user1_{id}@hrms.test", PasswordHash = "hash", IsActive = true, CreatedAt = now };
        var u2 = new UserAccount { Id = id + 1, EmployeeId = e2.Id, Email = $"user2_{id}@hrms.test", PasswordHash = "hash", IsActive = true, CreatedAt = now };
        db.Users.AddRange(u1, u2);

        var course = new Course
        {
            Id = id,
            CompanyId = c1.Id,
            Title = "Company One Compliance",
            Category = "Compliance",
            Status = "Published",
            TargetAudienceType = "ALL",
            DurationMinutes = 20,
            CertificateValidityMonths = 12,
            CreatedAt = now
        };
        db.Courses.Add(course);

        var m1 = new CourseModule { Id = id, CourseId = course.Id, Title = "Module 1", DurationMinutes = 10, SortOrder = 1, CreatedAt = now };
        var m2 = new CourseModule { Id = id + 1, CourseId = course.Id, Title = "Module 2", DurationMinutes = 10, SortOrder = 2, CreatedAt = now };
        db.CourseModules.AddRange(m1, m2);

        var b1 = new CourseContentBlock { Id = id, ModuleId = m1.Id, BlockType = "Markdown", Content = "# Mod 1\r\nContent", SortOrder = 1, CreatedAt = now };
        var b2 = new CourseContentBlock { Id = id + 1, ModuleId = m2.Id, BlockType = "Markdown", Content = "# Mod 2\r\nContent", SortOrder = 1, CreatedAt = now };
        db.CourseContentBlocks.AddRange(b1, b2);

        var quiz = new CourseQuiz { Id = id, CourseId = course.Id, Title = "Assessment", PassingScore = 80, DurationMinutes = 15, CreatedAt = now };
        db.CourseQuizzes.Add(quiz);

        var q1 = new QuizQuestion { Id = id, QuizId = quiz.Id, QuestionText = "Is PDPA mandatory?", CorrectOptionIndex = 0, SortOrder = 1, CreatedAt = now };
        var q2 = new QuizQuestion { Id = id + 1, QuizId = quiz.Id, QuestionText = "Should passwords be shared?", CorrectOptionIndex = 1, SortOrder = 2, CreatedAt = now };
        db.QuizQuestions.AddRange(q1, q2);

        db.QuizOptions.AddRange(
            new QuizOption { Id = id, QuestionId = q1.Id, OptionIndex = 0, OptionText = "Yes", CreatedAt = now },
            new QuizOption { Id = id + 1, QuestionId = q1.Id, OptionIndex = 1, OptionText = "No", CreatedAt = now },
            new QuizOption { Id = id + 2, QuestionId = q2.Id, OptionIndex = 0, OptionText = "Yes", CreatedAt = now },
            new QuizOption { Id = id + 3, QuestionId = q2.Id, OptionIndex = 1, OptionText = "No", CreatedAt = now }
        );

        await db.SaveChangesAsync();
        return (c1.Id, c2.Id, e1.Id, e2.Id, u1.Id, u2.Id, course.Id);
    }

    // ==========================================
    // SECTION A & B: BROKEN LEARNER FLOW & ACCESS
    // ==========================================

    [Fact]
    public async Task Quiz_OnPostSubmit_pass_flow_grades_and_issues_certificate()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);

        // Enroll employee and mark both modules completed in course_enrollment_progress
        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e1,
            UserId = u1,
            Status = "In Progress",
            ProgressPercentage = 67,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseEnrollments.Add(enrollment);

        var course = await db.Courses.Include(c => c.Modules).Include(c => c.Quizzes).FirstAsync(c => c.Id == courseId);
        foreach (var m in course.Modules)
        {
            db.CourseEnrollmentProgress.Add(new CourseEnrollmentProgress
            {
                EnrollmentId = enrollment.Id,
                ModuleId = m.Id,
                CompletedAt = DateTimeOffset.UtcNow
            });
        }
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("my-training", new ModuleAccess(1, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)));
        var user = CreatePrincipal(c1, e1, u1);
        var audit = new RecordingAuditWriter();
        var certService = new CourseCertificateService(db);
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        var model = new QuizModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(user),
            Answers = new Dictionary<long, int>
            {
                { course.Quiz!.Questions[0].Id, 0 }, // correct
                { course.Quiz.Questions[1].Id, 1 }  // correct
            },
            StartedAtTicks = DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeSeconds().ToString()
        };

        await model.OnGetAsync(courseId, "employee", CancellationToken.None);
        var result = await model.OnPostSubmitAsync(courseId, "employee", CancellationToken.None);
        Assert.IsType<PageResult>(result);

        Assert.True(model.ShowResult);
        Assert.True(model.ResultPassed);
        Assert.Equal(100, model.ResultScore);
        Assert.NotNull(model.GeneratedCertificateId);

        // Reload enrollment from DB
        var reloaded = await db.CourseEnrollments.Include(e => e.Certificates).FirstAsync(e => e.Id == enrollment.Id);
        Assert.Equal("Completed", reloaded.Status);
        Assert.Equal(100, reloaded.ProgressPercentage);
        Assert.NotNull(reloaded.Certificate);

        // Verify quiz attempt recorded
        var attempt = await db.QuizAttempts.FirstOrDefaultAsync(a => a.EnrollmentId == enrollment.Id);
        Assert.NotNull(attempt);
        Assert.Equal(100, attempt.Score);
        Assert.True(attempt.Passed);
    }

    [Fact]
    public async Task Quiz_OnPostSubmit_fail_flow_records_attempt_and_shows_feedback_without_revealing_answers()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e1,
            UserId = u1,
            Status = "In Progress",
            ProgressPercentage = 67,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseEnrollments.Add(enrollment);

        var course = await db.Courses.Include(c => c.Modules).Include(c => c.Quizzes).FirstAsync(c => c.Id == courseId);
        foreach (var m in course.Modules)
        {
            db.CourseEnrollmentProgress.Add(new CourseEnrollmentProgress
            {
                EnrollmentId = enrollment.Id,
                ModuleId = m.Id,
                CompletedAt = DateTimeOffset.UtcNow
            });
        }
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("my-training", new ModuleAccess(1, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)));
        var user = CreatePrincipal(c1, e1, u1);
        var audit = new RecordingAuditWriter();
        var certService = new CourseCertificateService(db);
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        var model = new QuizModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(user),
            Answers = new Dictionary<long, int>
            {
                { course.Quiz!.Questions[0].Id, 1 }, // incorrect
                { course.Quiz.Questions[1].Id, 0 }  // incorrect
            },
            StartedAtTicks = DateTimeOffset.UtcNow.AddMinutes(-3).ToUnixTimeSeconds().ToString()
        };

        await model.OnGetAsync(courseId, "employee", CancellationToken.None);
        var result = await model.OnPostSubmitAsync(courseId, "employee", CancellationToken.None);
        Assert.IsType<PageResult>(result);

        Assert.True(model.ShowResult);
        Assert.False(model.ResultPassed);
        Assert.Equal(0, model.ResultScore);
        Assert.Null(model.GeneratedCertificateId);

        // Feedback must show right/wrong without revealing correct option index
        Assert.Equal(2, model.QuestionFeedbacks.Count);
        Assert.All(model.QuestionFeedbacks, fb => Assert.False(fb.IsCorrect));

        // Attempt was recorded in DB
        var attempt = await db.QuizAttempts.FirstOrDefaultAsync(a => a.EnrollmentId == enrollment.Id);
        Assert.NotNull(attempt);
        Assert.Equal(0, attempt.Score);
        Assert.False(attempt.Passed);
    }

    [Fact]
    public async Task Player_OnPostComplete_records_progress_in_table()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e1,
            UserId = u1,
            Status = "In Progress",
            ProgressPercentage = 0,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseEnrollments.Add(enrollment);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("my-training", new ModuleAccess(1, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)));
        var user = CreatePrincipal(c1, e1, u1);
        var audit = new RecordingAuditWriter();
        var certService = new CourseCertificateService(db);
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        var course = await db.Courses.Include(c => c.Modules).FirstAsync(c => c.Id == courseId);
        var firstModId = course.Modules[0].Id;

        var model = new PlayerModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(user)
        };

        var result = await model.OnPostCompleteAsync(courseId, firstModId, "employee", CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(result);

        // Check progress table has row
        var progress = await db.CourseEnrollmentProgress
            .FirstOrDefaultAsync(p => p.EnrollmentId == enrollment.Id && p.ModuleId == firstModId);
        Assert.NotNull(progress);

        var reloaded = await db.CourseEnrollments.FirstAsync(e => e.Id == enrollment.Id);
        Assert.True(reloaded.ProgressPercentage > 0);
    }

    [Fact]
    public async Task CourseAccessService_rejects_cross_company_access()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);

        var nav = new TestNavigation();
        var audit = new RecordingAuditWriter();
        // User is from Company 2 trying to access course owned by Company 1
        var userInCompany2 = CreatePrincipal(c2, e2, u2);
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c2), audit);

        var accessResult = await courseAccess.ValidateCourseAccessAsync(courseId, userInCompany2, CancellationToken.None);

        // Must fail closed (IsNotFound or IsForbidden)
        Assert.False(accessResult.IsAllowed);
        Assert.True(accessResult.IsNotFound || accessResult.IsForbidden);
    }

    [Fact]
    public async Task Player_OnGet_never_creates_enrollment()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);

        var nav = new TestNavigation(("my-training", new ModuleAccess(1, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)));
        var user = CreatePrincipal(c1, e1, u1);
        var audit = new RecordingAuditWriter();
        var certService = new CourseCertificateService(db);
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        var model = new PlayerModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(user)
        };

        var result = await model.OnGetAsync(courseId, null, "employee", CancellationToken.None);
        Assert.IsType<PageResult>(result);

        // Assert NO enrollment was created
        var enr = await db.CourseEnrollments.FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == e1);
        Assert.Null(enr);
        Assert.True(model.CanSelfEnroll);
    }

    [Fact]
    public async Task Self_enrollment_rejected_for_targeted_course()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);

        var emp = await db.Employees.FirstAsync(e => e.Id == e1);
        var course = await db.Courses.FirstAsync(c => c.Id == courseId);
        course.TargetAudienceType = "DEPARTMENT";
        db.CourseTargetDepartments.Add(new CourseTargetDepartment { CourseId = courseId, DepartmentId = emp.DepartmentId });
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("course-catalogue", new ModuleAccess(1, "COURSE_CATALOGUE", "Course Catalogue", "course-catalogue", "Learning", true, false, false, false, false, false)));
        var user = CreatePrincipal(c1, e1, u1);
        var audit = new RecordingAuditWriter();
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        var canSelfEnroll = await courseAccess.CanSelfEnrollAsync(course, user, CancellationToken.None);
        Assert.False(canSelfEnroll);

        var catalogModel = new CatalogModel(db, nav, new TestCompanyContext(c1), courseAccess, audit)
        {
            PageContext = CreatePageContext(user)
        };

        var postResult = await catalogModel.OnPostEnrollAsync(courseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(postResult);
        Assert.Equal("Targeted courses are entered only through assignment.", catalogModel.ErrorMessage);

        // Confirm not enrolled
        var enr = await db.CourseEnrollments.FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == e1);
        Assert.Null(enr);
    }

    [Fact]
    public async Task Shared_course_is_read_only_and_cannot_be_duplicated_by_company()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, _) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        // Create a shared course (CompanyId == null)
        var sharedCourseId = Interlocked.Add(ref seed, 100);
        var sharedModuleId = Interlocked.Add(ref seed, 1);
        var sharedCourse = new Course
        {
            Id = sharedCourseId,
            CompanyId = null,
            Title = "Global Workplace Ethics",
            Category = "Ethics",
            Status = "Published",
            TargetAudienceType = "ALL",
            CreatedAt = now
        };
        db.Courses.Add(sharedCourse);
        db.CourseModules.Add(new CourseModule { Id = sharedModuleId, CourseId = sharedCourseId, Title = "Ethics Mod 1", DurationMinutes = 10, CreatedAt = now });
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, false, false, false)));
        var adminUser = CreatePrincipal(c1, e1, u1, "HR_MANAGER");
        var audit = new RecordingAuditWriter();

        var manageModel = new ManageModel(db, nav, new TestCompanyContext(c1), audit)
        {
            PageContext = CreatePageContext(adminUser)
        };

        // Shared course cannot be published/unpublished by company user
        var toggleResult = await manageModel.OnPostTogglePublishAsync(sharedCourseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(toggleResult);
        Assert.Contains("read-only", manageModel.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // Attempting to duplicate global shared course must be rejected
        var dupResult = await manageModel.OnPostDuplicateAsync(sharedCourseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(dupResult);
        Assert.Contains("Global courses cannot be duplicated into company workspaces", manageModel.ErrorMessage);

        // Verify no duplicate exists with CompanyId = c1
        var duplicated = await db.Courses.FirstOrDefaultAsync(c => c.CompanyId == c1 && c.Title.StartsWith("Global Workplace Ethics"));
        Assert.Null(duplicated);

        // Create a company course and verify company CAN duplicate its own course
        var companyCourseId = Interlocked.Add(ref seed, 1);
        var companyCourse = new Course
        {
            Id = companyCourseId,
            CompanyId = c1,
            Title = "Company Induction",
            Category = "HR",
            Status = "Published",
            CreatedAt = now
        };
        db.Courses.Add(companyCourse);
        db.CourseModules.Add(new CourseModule { Id = Interlocked.Add(ref seed, 1), CourseId = companyCourseId, Title = "Mod 1", DurationMinutes = 5, CreatedAt = now });
        await db.SaveChangesAsync();

        var dupOwnResult = await manageModel.OnPostDuplicateAsync(companyCourseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(dupOwnResult);
        Assert.Contains("duplicated into your company as Draft", manageModel.Message);

        var ownDuplicate = await db.Courses.FirstOrDefaultAsync(c => c.CompanyId == c1 && c.Title == "Company Induction (Copy)");
        Assert.NotNull(ownDuplicate);
        Assert.Equal("Draft", ownDuplicate.Status);
    }

    [Fact]
    public async Task TeamTraining_send_reminder_enforces_active_incomplete_assignment_and_rate_limit()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        // e2 is in c1 for this test, supervised by e1
        var subordinate = await db.Employees.FirstAsync(e => e.Id == e2);
        subordinate.CompanyId = c1;
        subordinate.SuperiorId = e1;

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e2,
            UserId = u2,
            Status = "In Progress",
            ProgressPercentage = 0,
            CreatedAt = now
        };
        db.CourseEnrollments.Add(enrollment);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("team-training", new ModuleAccess(1, "TEAM_TRAINING", "Team Training", "team-training", "Learning", true, false, false, false, false, false)));
        var supervisor = CreatePrincipal(c1, e1, u1, "MANAGER");
        var audit = new RecordingAuditWriter();

        var model = new TeamTrainingModel(db, nav, new TestCompanyContext(c1), audit)
        {
            PageContext = CreatePageContext(supervisor)
        };

        // 1. Send first reminder -> Success
        var res1 = await model.OnPostSendReminderAsync(e2, courseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(res1);
        Assert.Contains("delivered", model.Message, StringComparison.OrdinalIgnoreCase);

        // 2. Send second reminder within 24h -> Rejected by rate limit
        var res2 = await model.OnPostSendReminderAsync(e2, courseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(res2);
        Assert.Contains("within the last 24 hours", model.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // 3. Complete course -> Send reminder rejected because already completed
        enrollment.Status = "Completed";
        await db.SaveChangesAsync();

        // Clear notification to test completion guard
        var notifications = await db.NotificationRecipients.Where(n => n.UserId == u2).ToListAsync();
        db.NotificationRecipients.RemoveRange(notifications);
        await db.SaveChangesAsync();

        var res3 = await model.OnPostSendReminderAsync(e2, courseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(res3);
        Assert.Contains("already completed", model.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TeamTraining_send_reminder_dispatches_email_and_in_app_notification()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var subordinate = await db.Employees.FirstAsync(e => e.Id == e2);
        subordinate.CompanyId = c1;
        subordinate.SuperiorId = e1;

        var subordinateUser = await db.Users.FirstAsync(u => u.Id == u2);
        subordinateUser.Email = "subordinate@example.com";

        var course = await db.Courses.FirstAsync(c => c.Id == courseId);
        course.Title = "Workplace Security 101";

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e2,
            UserId = u2,
            Status = "In Progress",
            ProgressPercentage = 35,
            DueDate = now.AddDays(7),
            CreatedAt = now
        };
        db.CourseEnrollments.Add(enrollment);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("team-training", new ModuleAccess(1, "TEAM_TRAINING", "Team Training", "team-training", "Learning", true, false, false, false, false, false)));
        var supervisor = CreatePrincipal(c1, e1, u1, "MANAGER");
        var audit = new RecordingAuditWriter();
        var emailSender = new RecordingEmailSender();

        var model = new TeamTrainingModel(db, nav, new TestCompanyContext(c1), audit, emailSender, notificationOptions: Microsoft.Extensions.Options.Options.Create(new NotificationOptions { PublicBaseUrl = "https://hrms.example.invalid" }))
        {
            PageContext = CreatePageContext(supervisor)
        };

        model.Request.Host = new HostString("untrusted.example.invalid");
        var result = await model.OnPostSendReminderAsync(e2, courseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(result);
        Assert.Contains("delivered", model.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("subordinate@example.com", model.Message);

        // Verify in-app notification recipient created with valid EventId
        var notif = await db.NotificationRecipients.FirstOrDefaultAsync(n => n.UserId == u2 && n.Category == "LEARNING" && n.Kind == "REMINDER");
        Assert.NotNull(notif);
        Assert.True(notif.EventId > 0);
        var notifEvent = await db.NotificationEvents.FirstOrDefaultAsync(ev => ev.Id == notif.EventId);
        Assert.NotNull(notifEvent);
        Assert.Equal("Course", notifEvent.EntityType);
        Assert.Equal(courseId, notifEvent.EntityId);

        // Verify email dispatched
        Assert.Single(emailSender.Messages);
        var msg = emailSender.Messages[0];
        Assert.Equal("subordinate@example.com", msg.To);
        Assert.Contains("Workplace Security 101", msg.Subject);
        Assert.Contains("35%", msg.Text);
        Assert.NotNull(msg.Html);
        Assert.Contains("https://hrms.example.invalid/Learning/MyTraining", msg.Html);
        Assert.DoesNotContain("untrusted.example.invalid", msg.Html);
    }

    [Fact]
    public async Task TeamTraining_send_reminder_uses_company_customized_email_template()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var subordinate = await db.Employees.FirstAsync(e => e.Id == e2);
        subordinate.CompanyId = c1;
        subordinate.SuperiorId = e1;

        var subordinateUser = await db.Users.FirstAsync(u => u.Id == u2);
        subordinateUser.Email = "subordinate@example.com";

        var course = await db.Courses.FirstAsync(c => c.Id == courseId);
        course.Title = "Workplace Security 101";

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e2,
            UserId = u2,
            Status = "In Progress",
            ProgressPercentage = 50,
            DueDate = now.AddDays(7),
            CreatedAt = now
        };
        db.CourseEnrollments.Add(enrollment);

        // Customize the template for company c1
        var templateHead = new SystemEmailTemplate
        {
            Code = "TRAINING_REMINDER",
            CompanyId = c1,
            UpdatedAt = now,
            UpdatedBy = u1
        };
        db.Set<SystemEmailTemplate>().Add(templateHead);
        await db.SaveChangesAsync();

        var templateVersion = new SystemEmailTemplateVersion
        {
            TemplateId = templateHead.Id,
            VersionNo = 1,
            Subject = "[Action Required] Custom Reminder for {{CourseTitle}}",
            Body = "Hello {{EmployeeName}},\n\nPlease finish {{CourseTitle}} soon.\n{{ActionLink}}\n\nThanks,\n{{SupervisorName}}",
            CreatedBy = u1,
            CreatedAt = now
        };
        db.Set<SystemEmailTemplateVersion>().Add(templateVersion);
        await db.SaveChangesAsync();

        templateHead.PublishedVersionId = templateVersion.Id;
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("team-training", new ModuleAccess(1, "TEAM_TRAINING", "Team Training", "team-training", "Learning", true, false, false, false, false, false)));
        var supervisor = CreatePrincipal(c1, e1, u1, "MANAGER");
        var audit = new RecordingAuditWriter();
        var emailSender = new RecordingEmailSender();
        var renderer = EmailTemplateTestSetup.Renderer(db);

        var model = new TeamTrainingModel(db, nav, new TestCompanyContext(c1), audit, emailSender, renderer, notificationOptions: Microsoft.Extensions.Options.Options.Create(new NotificationOptions { PublicBaseUrl = "https://hrms.example.invalid" }))
        {
            PageContext = CreatePageContext(supervisor)
        };

        var result = await model.OnPostSendReminderAsync(e2, courseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(result);

        Assert.Single(emailSender.Messages);
        var msg = emailSender.Messages[0];
        Assert.Equal("[Action Required] Custom Reminder for Workplace Security 101", msg.Subject);
        Assert.Contains("Please finish Workplace Security 101 soon", msg.Text);
    }

    [Fact]
    public async Task TeamTraining_OnGetAsync_OnlyShowsDirectReports_ExcludesIndirectReportsAndOtherDeptMembers()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        // e1 is supervisor and also department head of d1
        var supervisor = await db.Employees.FirstAsync(e => e.Id == e1);
        var dept1 = await db.Departments.FirstAsync(d => d.Id == supervisor.DepartmentId);
        dept1.DepartmentHeadId = e1;

        // e2 is direct report of e1 in c1
        var directReport = await db.Employees.FirstAsync(e => e.Id == e2);
        directReport.CompanyId = c1;
        directReport.DepartmentId = dept1.Id;
        directReport.SuperiorId = e1;

        // e3 is indirect report: reports to e2, not e1
        var e3Id = Interlocked.Add(ref seed, 100);
        var indirectReport = new Employee
        {
            Id = e3Id,
            CompanyId = c1,
            DepartmentId = dept1.Id,
            FullName = "Indirect Report Employee",
            EmployeeNo = "E3_" + e3Id,
            SuperiorId = e2,
            IsActive = true,
            CreatedAt = now
        };
        db.Employees.Add(indirectReport);

        // e4 is another employee in dept1 who reports to no one (or another manager)
        var e4Id = Interlocked.Add(ref seed, 100);
        var deptPeer = new Employee
        {
            Id = e4Id,
            CompanyId = c1,
            DepartmentId = dept1.Id,
            FullName = "Department Peer Employee",
            EmployeeNo = "E4_" + e4Id,
            SuperiorId = null,
            IsActive = true,
            CreatedAt = now
        };
        db.Employees.Add(deptPeer);

        // Enroll e2 and e3 in the course
        db.CourseEnrollments.AddRange(
            new CourseEnrollment
            {
                Id = Interlocked.Add(ref seed, 100),
                CompanyId = c1,
                CourseId = courseId,
                EmployeeId = e2,
                UserId = u2,
                Status = "In Progress",
                ProgressPercentage = 50,
                CreatedAt = now
            },
            new CourseEnrollment
            {
                Id = Interlocked.Add(ref seed, 100),
                CompanyId = c1,
                CourseId = courseId,
                EmployeeId = e3Id,
                UserId = null,
                Status = "In Progress",
                ProgressPercentage = 25,
                CreatedAt = now
            }
        );
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("team-training", new ModuleAccess(1, "TEAM_TRAINING", "Team Training", "team-training", "Learning", true, false, false, false, false, false)));
        var supervisorPrincipal = CreatePrincipal(c1, e1, u1, "MANAGER");
        var audit = new RecordingAuditWriter();

        var model = new TeamTrainingModel(db, nav, new TestCompanyContext(c1), audit)
        {
            PageContext = CreatePageContext(supervisorPrincipal)
        };

        var result = await model.OnGetAsync(null, CancellationToken.None);
        Assert.IsType<PageResult>(result);

        // Only direct report (e2) must be present; indirect report (e3) and dept peer (e4) must NOT be present
        Assert.Single(model.TeamMembers);
        Assert.Equal(e2, model.TeamMembers[0].EmployeeId);
        Assert.Equal(directReport.FullName, model.TeamMembers[0].FullName);
        Assert.Single(model.TeamMembers[0].Courses);
    }

    [Fact]
    public async Task TeamTraining_OnGetAsync_HrOrAdmin_StillOnlyShowsTheirDirectReports()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);

        // e2 does not report to e1 (SuperiorId is null)
        var emp2 = await db.Employees.FirstAsync(e => e.Id == e2);
        emp2.CompanyId = c1;
        emp2.SuperiorId = null;
        await db.SaveChangesAsync();

        // Caller e1 is HR / Admin with courses-training full access
        var navHr = new TestNavigation(("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", CanCreate: true, CanEdit: true, CanDelete: true, CanApprove: true, CanExport: true, CanViewSensitive: true)));
        var hrPrincipal = CreatePrincipal(c1, e1, u1, "HR_ADMIN");
        var audit = new RecordingAuditWriter();

        var model = new TeamTrainingModel(db, navHr, new TestCompanyContext(c1), audit)
        {
            PageContext = CreatePageContext(hrPrincipal)
        };

        var result = await model.OnGetAsync(null, CancellationToken.None);
        Assert.IsType<PageResult>(result);

        // e1 has 0 direct reports, so TeamMembers must be empty even though e1 is HR/Admin
        Assert.Empty(model.TeamMembers);
        Assert.Equal(0, model.TotalTeamMembers);
    }

    [Fact]
    public async Task Quiz_attempts_server_side_enforcements_max_attempts_cooldown_duration()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);

        var course = await db.Courses.Include(c => c.Modules).Include(c => c.Quizzes).FirstAsync(c => c.Id == courseId);
        course.Quiz!.MaxAttempts = 1;
        course.Quiz.RetakeCooldownMinutes = 30;
        course.Quiz.DurationMinutes = 10;

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e1,
            UserId = u1,
            Status = "In Progress",
            ProgressPercentage = 67,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseEnrollments.Add(enrollment);
        foreach (var m in course.Modules)
        {
            db.CourseEnrollmentProgress.Add(new CourseEnrollmentProgress { EnrollmentId = enrollment.Id, ModuleId = m.Id, CompletedAt = DateTimeOffset.UtcNow });
        }
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("my-training", new ModuleAccess(1, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)));
        var user = CreatePrincipal(c1, e1, u1);
        var audit = new RecordingAuditWriter();
        var certService = new CourseCertificateService(db);
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        // 1. Submit attempt 1 (failed)
        var model1 = new QuizModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(user),
            Answers = new Dictionary<long, int> { { course.Quiz.Questions[0].Id, 1 }, { course.Quiz.Questions[1].Id, 0 } }
        };
        await model1.OnGetAsync(courseId, "employee", CancellationToken.None);
        await model1.OnPostSubmitAsync(courseId, "employee", CancellationToken.None);
        Assert.False(model1.ResultPassed);

        // 2. Submit attempt 2 -> Rejected because max_attempts = 1
        var model2 = new QuizModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(user),
            Answers = new Dictionary<long, int> { { course.Quiz.Questions[0].Id, 0 }, { course.Quiz.Questions[1].Id, 1 } }
        };
        await model2.OnGetAsync(courseId, "employee", CancellationToken.None);
        Assert.True(model2.MaxAttemptsReached);
        Assert.Contains("maximum allowed attempts", model2.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // 3. Test DurationMinutes timeout enforcement (server-tracked, client tampering rejected)
        course.Quiz.MaxAttempts = 5;
        course.Quiz.RetakeCooldownMinutes = null;
        await db.SaveChangesAsync();

        var modelTimeout = new QuizModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(user),
            Answers = new Dictionary<long, int> { { course.Quiz.Questions[0].Id, 0 }, { course.Quiz.Questions[1].Id, 1 } }
        };
        await modelTimeout.OnGetAsync(courseId, "employee", CancellationToken.None);

        // Backdate server-recorded attempt
        var inProgress = await db.QuizAttempts.FirstAsync(a => a.EnrollmentId == enrollment.Id && a.SubmittedAt == null);
        inProgress.StartedAt = DateTimeOffset.UtcNow.AddMinutes(-25);
        await db.SaveChangesAsync();

        // Even if client sets a fresh StartedAtTicks to tamper with timer, server computes from DB
        modelTimeout.StartedAtTicks = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        await modelTimeout.OnPostSubmitAsync(courseId, "employee", CancellationToken.None);
        Assert.False(modelTimeout.ResultPassed);
        Assert.Equal(0, modelTimeout.ResultScore);
        Assert.Contains("expired", modelTimeout.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CourseEdit_updates_modules_and_quiz_in_place_preserving_ids()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);

        var course = await db.Courses.Include(c => c.Modules).Include(c => c.Quizzes).ThenInclude(q => q.Questions).FirstAsync(c => c.Id == courseId);
        // Versioning model: published versions lock modules/quiz; Draft versions allow in-place syllabus edits
        course.Status = "Draft";
        await db.SaveChangesAsync();
        var originalMod1Id = course.Modules[0].Id;
        var originalMod2Id = course.Modules[1].Id;
        var originalQ1Id = course.Quiz!.Questions[0].Id;

        var nav = new TestNavigation(("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, false, false, false)));
        var admin = CreatePrincipal(c1, e1, u1, "HR_MANAGER");
        var audit = new RecordingAuditWriter();

        var editModel = new CourseEditModel(db, nav, new TestCompanyContext(c1), audit)
        {
            PageContext = CreatePageContext(admin),
            CourseId = courseId,
            Input = new CourseEditModel.CourseInputForm
            {
                Title = "Updated Course Title",
                Category = "Compliance",
                DurationMinutes = 25,
                TargetAudienceType = "ALL",
                EnableQuiz = true,
                QuizTitle = "Updated Assessment",
                QuizPassingScore = 80,
                QuizDurationMinutes = 20,
                Modules = new List<CourseEditModel.ModuleInput>
                {
                    new() { Id = originalMod1Id, Title = "Module 1 Updated", DurationMinutes = 15, BlockType = "Markdown", Content = "New Content 1" }
                    // Mod 2 removed -> should be soft deleted
                },
                QuizQuestions = new List<CourseEditModel.QuestionInput>
                {
                    new()
                    {
                        Id = originalQ1Id,
                        QuestionText = "Question 1 Updated?",
                        CorrectOptionIndex = 0,
                        Option0 = "Opt 1",
                        Option1 = "Opt 2"
                    }
                }
            }
        };

        var postRes = await editModel.OnPostAsync("hr_manager", CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(postRes);

        // Reload course
        var reloaded = await db.Courses.Include(c => c.Modules).Include(c => c.Quizzes).ThenInclude(q => q.Questions).FirstAsync(c => c.Id == courseId);
        Assert.Equal("Updated Course Title", reloaded.Title);

        // Mod 1 id preserved!
        var mod1 = reloaded.Modules.First(m => m.Id == originalMod1Id);
        Assert.Equal("Module 1 Updated", mod1.Title);
        Assert.Null(mod1.DeletedAt);

        // Mod 2 was soft-deleted, NOT hard deleted
        var mod2 = reloaded.Modules.First(m => m.Id == originalMod2Id);
        Assert.NotNull(mod2.DeletedAt);

        // Quiz Question 1 id preserved!
        var q1 = reloaded.Quiz!.Questions.First(q => q.Id == originalQ1Id);
        Assert.Equal("Question 1 Updated?", q1.QuestionText);
        Assert.Null(q1.DeletedAt);
    }

    [Fact]
    public async Task CourseEdit_resets_existing_enrollments_progress_to_0_and_status_to_InProgress()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        // Add second learner in Company 1 who is still In Progress on v1
        var d1Id = await db.Departments.Where(d => d.CompanyId == c1).Select(d => d.Id).FirstAsync();
        var eInProgId = Interlocked.Add(ref seed, 50);
        var eInProg = new Employee { Id = eInProgId, CompanyId = c1, DepartmentId = d1Id, FullName = "InProg Learner", EmployeeNo = "EIP_" + eInProgId, IsActive = true, CreatedAt = now };
        db.Employees.Add(eInProg);
        await db.SaveChangesAsync();
        var uInProgId = Interlocked.Add(ref seed, 50);
        var uInProg = new UserAccount { Id = uInProgId, EmployeeId = eInProg.Id, Email = $"inprog_{uInProgId}@hrms.test", PasswordHash = "hash", IsActive = true, CreatedAt = now };
        db.Users.Add(uInProg);
        await db.SaveChangesAsync();

        var course = await db.Courses.Include(c => c.Modules).Include(c => c.Quizzes).ThenInclude(q => q.Questions).FirstAsync(c => c.Id == courseId);
        var nav = new TestNavigation(
            ("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, false, false, false)),
            ("my-training", new ModuleAccess(2, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false))
        );
        var admin = CreatePrincipal(c1, e1, u1, "HR_MANAGER");
        var audit = new RecordingAuditWriter();
        var contentSvc = new CourseContentService(db);
        var companyCtx = new TestCompanyContext(c1);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc);

        var v1 = await versionSvc.EnsureDefaultVersionAsync(courseId);
        var originalMod1Id = course.Modules[0].Id;

        // Employee 1 completed v1; InProg Learner is 50% In Progress on v1
        var completedEnrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            CourseVersionId = v1.Id,
            EmployeeId = e1,
            UserId = u1,
            Status = "Completed",
            ProgressPercentage = 100,
            CompletionDate = now.AddDays(-10),
            QuizScore = 100,
            CompletedItemsCsv = originalMod1Id.ToString(),
            CreatedAt = now.AddDays(-10)
        };
        var activeEnrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            CourseVersionId = v1.Id,
            EmployeeId = eInProg.Id,
            UserId = uInProg.Id,
            Status = "In Progress",
            ProgressPercentage = 50,
            CompletedItemsCsv = originalMod1Id.ToString(),
            CreatedAt = now.AddDays(-5)
        };
        db.CourseEnrollments.AddRange(completedEnrollment, activeEnrollment);
        db.CourseEnrollmentProgress.AddRange(
            new CourseEnrollmentProgress { EnrollmentId = completedEnrollment.Id, ModuleId = originalMod1Id, CompletedAt = now.AddDays(-10), CreatedAt = now.AddDays(-10) },
            new CourseEnrollmentProgress { EnrollmentId = activeEnrollment.Id, ModuleId = originalMod1Id, CompletedAt = now.AddDays(-5), CreatedAt = now.AddDays(-5) }
        );
        await db.SaveChangesAsync();

        // Create Draft v2 copied from v1, edit Draft v2 to add a module, publish v2, then migrate In-Progress learners
        var createRes = await versionSvc.CreateNewVersionFromAsync(courseId, v1.Id, admin, "v2 update");
        Assert.True(createRes.Succeeded);
        var v2Id = createRes.VersionId!.Value;

        var editModel = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc)
        {
            PageContext = CreatePageContext(admin),
            CourseId = courseId,
            VersionId = v2Id,
            Input = new CourseEditModel.CourseInputForm
            {
                Title = "Course With New Content",
                Category = "Compliance",
                DurationMinutes = 30,
                TargetAudienceType = "ALL",
                EnableQuiz = true,
                QuizTitle = "Updated Assessment",
                QuizPassingScore = 80,
                QuizDurationMinutes = 20,
                Modules = new List<CourseEditModel.ModuleInput>
                {
                    new() { Title = "Module 1 v2", DurationMinutes = 10, BlockType = "Markdown", Content = "Content 1" },
                    new() { Title = "Module 2 (New Module)", DurationMinutes = 15, BlockType = "Markdown", Content = "Content 2" }
                },
                QuizQuestions = new List<CourseEditModel.QuestionInput>
                {
                    new() { QuestionText = "Question 1?", CorrectOptionIndex = 0, Option0 = "Opt 1", Option1 = "Opt 2" }
                }
            }
        };

        var postRes = await editModel.OnPostAsync("hr_manager", CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(postRes);

        var pubRes = await versionSvc.PublishVersionAsync(courseId, v2Id, admin);
        Assert.True(pubRes.Succeeded);

        var moveRes = await versionSvc.MoveInProgressLearnersToLatestVersionAsync(courseId, admin);
        Assert.True(moveRes.Succeeded);
        Assert.Equal(1, moveRes.MovedCount);

        // Completed v1 enrollment MUST remain untouched
        var reloadedCompleted = await db.CourseEnrollments.Include(e => e.Progress).FirstAsync(e => e.Id == completedEnrollment.Id);
        Assert.Equal(100, reloadedCompleted.ProgressPercentage);
        Assert.Equal("Completed", reloadedCompleted.Status);
        Assert.Equal(v1.Id, reloadedCompleted.CourseVersionId);
        Assert.Single(reloadedCompleted.Progress);

        // In-progress enrollment WAS moved to v2 and reset to 0%
        var reloadedActive = await db.CourseEnrollments.Include(e => e.Progress).FirstAsync(e => e.Id == activeEnrollment.Id);
        Assert.Equal(v2Id, reloadedActive.CourseVersionId);
        Assert.Equal(0, reloadedActive.ProgressPercentage);
        Assert.Equal("In Progress", reloadedActive.Status);
        Assert.Empty(reloadedActive.CompletedItemsCsv);
        Assert.Empty(reloadedActive.Progress);

        // In-progress learner opens Player on v2: progress must be 0%
        var learnerPrincipal = CreatePrincipal(c1, eInProg.Id, uInProg.Id, "EMPLOYEE");
        var certService = new CourseCertificateService(db);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);
        var playerModel = new PlayerModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(learnerPrincipal)
        };

        await playerModel.OnGetAsync(courseId, null, "employee", CancellationToken.None);
        Assert.NotNull(playerModel.Enrollment);
        Assert.Equal(0, playerModel.Enrollment.ProgressPercentage);
        Assert.Equal("In Progress", playerModel.Enrollment.Status);
        Assert.Empty(playerModel.CompletedModuleIds);
        Assert.False(playerModel.AllModulesCompleted);
    }

    [Fact]
    public async Task CourseEdit_metadata_only_update_does_not_reset_learner_progress()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var course = await db.Courses.Include(c => c.Modules).Include(c => c.Quizzes).ThenInclude(q => q.Questions).FirstAsync(c => c.Id == courseId);
        var originalMod1Id = course.Modules[0].Id;
        var originalMod2Id = course.Modules[1].Id;
        var originalQ1Id = course.Quiz!.Questions[0].Id;
        var originalQ2Id = course.Quiz.Questions[1].Id;

        // Employee 1 previously completed the course
        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e1,
            UserId = u1,
            Status = "Completed",
            ProgressPercentage = 100,
            CompletionDate = now.AddDays(-5),
            QuizScore = 100,
            CompletedItemsCsv = $"{originalMod1Id},{originalMod2Id}",
            CreatedAt = now.AddDays(-10)
        };
        db.CourseEnrollments.Add(enrollment);

        db.CourseEnrollmentProgress.AddRange(
            new CourseEnrollmentProgress { EnrollmentId = enrollment.Id, ModuleId = originalMod1Id, CompletedAt = now.AddDays(-5), CreatedAt = now.AddDays(-5) },
            new CourseEnrollmentProgress { EnrollmentId = enrollment.Id, ModuleId = originalMod2Id, CompletedAt = now.AddDays(-5), CreatedAt = now.AddDays(-5) }
        );
        await db.SaveChangesAsync();

        var nav = new TestNavigation(
            ("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, false, false, false))
        );
        var admin = CreatePrincipal(c1, e1, u1, "HR_MANAGER");
        var audit = new RecordingAuditWriter();

        var editModel = new CourseEditModel(db, nav, new TestCompanyContext(c1), audit)
        {
            PageContext = CreatePageContext(admin),
            CourseId = courseId,
            Input = new CourseEditModel.CourseInputForm
            {
                Title = "Typo Fixed Course Title",
                Description = "Updated Description",
                Category = "Compliance",
                DurationMinutes = 20,
                TargetAudienceType = "ALL",
                EnableQuiz = true,
                QuizTitle = "Assessment",
                QuizPassingScore = 80,
                QuizDurationMinutes = 15,
                Modules = new List<CourseEditModel.ModuleInput>
                {
                    new() { Id = originalMod1Id, Title = "Module 1", DurationMinutes = 10, BlockType = "Markdown", Content = "# Mod 1\r\nContent" },
                    new() { Id = originalMod2Id, Title = "Module 2", DurationMinutes = 10, BlockType = "Markdown", Content = "# Mod 2\r\nContent" }
                },
                QuizQuestions = new List<CourseEditModel.QuestionInput>
                {
                    new()
                    {
                        Id = originalQ1Id,
                        QuestionText = "Is PDPA mandatory?",
                        CorrectOptionIndex = 0,
                        Option0 = "Yes",
                        Option1 = "No"
                    },
                    new()
                    {
                        Id = originalQ2Id,
                        QuestionText = "Should passwords be shared?",
                        CorrectOptionIndex = 1,
                        Option0 = "Yes",
                        Option1 = "No"
                    }
                }
            }
        };

        var postRes = await editModel.OnPostAsync("hr_manager", CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(postRes);

        // Verify enrollment was NOT reset
        var reloadedEnrollment = await db.CourseEnrollments
            .Include(e => e.Progress)
            .FirstAsync(e => e.Id == enrollment.Id);

        Assert.Equal(100, reloadedEnrollment.ProgressPercentage);
        Assert.Equal("Completed", reloadedEnrollment.Status);
        Assert.NotNull(reloadedEnrollment.CompletionDate);
        Assert.Equal(100, reloadedEnrollment.QuizScore);
        Assert.Equal(2, reloadedEnrollment.Progress.Count);
    }

    [Fact]
    public async Task CourseEdit_explicit_reset_checkbox_resets_learner_progress_even_without_syllabus_changes()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var nav = new TestNavigation(
            ("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, false, false, false))
        );
        var admin = CreatePrincipal(c1, e1, u1, "HR_MANAGER");
        var audit = new RecordingAuditWriter();
        var companyCtx = new TestCompanyContext(c1);
        var contentSvc = new CourseContentService(db);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);

        var v1 = await versionSvc.EnsureDefaultVersionAsync(courseId);
        var course = await db.Courses.Include(c => c.Modules).FirstAsync(c => c.Id == courseId);
        var originalMod1Id = course.Modules[0].Id;
        var originalMod2Id = course.Modules[1].Id;

        // Employee 1 previously completed v1
        var v1Enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            CourseVersionId = v1.Id,
            EmployeeId = e1,
            UserId = u1,
            Status = "Completed",
            ProgressPercentage = 100,
            CompletionDate = now.AddDays(-5),
            QuizScore = 100,
            CompletedItemsCsv = $"{originalMod1Id},{originalMod2Id}",
            CreatedAt = now.AddDays(-10)
        };
        db.CourseEnrollments.Add(v1Enrollment);
        db.CourseEnrollmentProgress.AddRange(
            new CourseEnrollmentProgress { EnrollmentId = v1Enrollment.Id, ModuleId = originalMod1Id, CompletedAt = now.AddDays(-5), CreatedAt = now.AddDays(-5) },
            new CourseEnrollmentProgress { EnrollmentId = v1Enrollment.Id, ModuleId = originalMod2Id, CompletedAt = now.AddDays(-5), CreatedAt = now.AddDays(-5) }
        );
        await db.SaveChangesAsync();

        // Create and publish v2 copied from v1, then assign Employee 1 to v2 -> separate v2 enrollment row
        var v2Res = await versionSvc.CreateNewVersionFromAsync(courseId, v1.Id, admin, "Annual v2 refresh");
        Assert.True(v2Res.Succeeded);
        var v2Id = v2Res.VersionId!.Value;

        var pubRes = await versionSvc.PublishVersionAsync(courseId, v2Id, admin);
        Assert.True(pubRes.Succeeded);

        var assignRes = await courseAccess.AssignEmployeesAsync(courseId, new List<long> { e1 }, admin, v2Id);
        Assert.True(assignRes.Succeeded);
        Assert.Equal(1, assignRes.AssignedCount);

        // v1 enrollment remains Completed; new v2 enrollment starts fresh at 0% In Progress
        var allEnrollments = await db.CourseEnrollments
            .Include(e => e.Progress)
            .Where(e => e.CourseId == courseId && e.EmployeeId == e1 && e.DeletedAt == null)
            .OrderBy(e => e.CourseVersionId)
            .ToListAsync();

        Assert.Equal(2, allEnrollments.Count);
        var reloadedV1 = allEnrollments.Single(e => e.CourseVersionId == v1.Id);
        var newV2 = allEnrollments.Single(e => e.CourseVersionId == v2Id);

        Assert.Equal("Completed", reloadedV1.Status);
        Assert.Equal(100, reloadedV1.ProgressPercentage);
        Assert.Equal(2, reloadedV1.Progress.Count);

        Assert.Equal("In Progress", newV2.Status);
        Assert.Equal(0, newV2.ProgressPercentage);
        Assert.Empty(newV2.Progress);
    }

    [Fact]
    public async Task Recertification_flow_preserves_compliance_and_supersedes_old_cert()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e1,
            UserId = u1,
            Status = "Completed",
            ProgressPercentage = 100,
            CreatedAt = now.AddYears(-1)
        };
        db.CourseEnrollments.Add(enrollment);

        // Certificate expires in 20 days (within 60-day window)
        var cert = new CourseCertificate
        {
            Id = Interlocked.Add(ref seed, 1),
            EnrollmentId = enrollment.Id,
            EmployeeId = e1,
            CourseId = courseId,
            CertificateCode = "CERT-ORIGINAL",
            IssueDate = now.AddYears(-1),
            ExpiryDate = now.AddDays(20),
            CreatedAt = now.AddYears(-1)
        };
        db.CourseCertificates.Add(cert);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("my-training", new ModuleAccess(1, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)));
        var user = CreatePrincipal(c1, e1, u1);
        var audit = new RecordingAuditWriter();
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        var myTraining = new MyTrainingModel(db, nav, new TestCompanyContext(c1), courseAccess, audit)
        {
            PageContext = CreatePageContext(user)
        };

        var postRes = await myTraining.OnPostRecertifyAsync(courseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(postRes);

        // Learner remains Compliant because old certificate has not expired yet!
        var reloaded = await db.CourseEnrollments.FirstAsync(e => e.Id == enrollment.Id);
        Assert.Equal("Completed", reloaded.Status);
        Assert.Equal(0, reloaded.ProgressPercentage); // reset for new modules

        // Issue renewed certificate via CourseCertificateService
        var certService = new CourseCertificateService(db);
        var course = await db.Courses.FirstAsync(c => c.Id == courseId);
        var newCert = await certService.IssueOrRenewCertificateAsync(reloaded, course, CancellationToken.None);

        Assert.NotNull(newCert);
        Assert.NotEqual(cert.Id, newCert.Id);
        Assert.NotEqual(cert.CertificateCode, newCert.CertificateCode);

        // Old certificate marked superseded
        var reloadedOld = await db.CourseCertificates.FirstAsync(c => c.Id == cert.Id);
        Assert.NotNull(reloadedOld.SupersededAt);
    }

    [Fact]
    public void LearningMarkdownRenderer_safely_escapes_html_injection()
    {
        var malicious = "# Safe Heading\r\n<script>alert('xss');</script>\r\n<img src='x' onerror='alert(1)'>";
        var html = LearningMarkdownRenderer.RenderToHtml(malicious);

        Assert.Contains("Safe Heading", html);
        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LearningMarkdownRenderer_RenderRichTextToHtml_supports_bold_italic_underline_strike_size_and_bullets()
    {
        var input = "**Bold** *Italic* ***Both*** __Under__ ~~Strike~~\n"
                  + "[size:22]**__Important Title__**[/size]\n"
                  + "\n"
                  + "- First item with [size:12]small note[/size]\n"
                  + "- Second **bold *nested*** item";

        var html = LearningMarkdownRenderer.RenderRichTextToHtml(input);

        Assert.Contains("<strong>Bold</strong>", html);
        Assert.Contains("<em>Italic</em>", html);
        Assert.Contains("<strong><em>Both</em></strong>", html);
        Assert.Contains("<u>Under</u>", html);
        Assert.Contains("<s>Strike</s>", html);
        Assert.Contains("<span class=\"lms-text-size\" style=\"font-size:22px\"><strong><u>Important Title</u></strong></span>", html);
        Assert.Contains("<div class=\"lms-rt-line\"><br /></div>", html);
        Assert.Contains("<ul class=\"lms-rt-list\"><li>First item with <span class=\"lms-text-size\" style=\"font-size:12px\">small note</span></li><li>Second <strong>bold <em>nested</em></strong> item</li></ul>", html);
    }

    [Fact]
    public void LearningMarkdownRenderer_RenderRichTextToHtml_rejects_out_of_range_sizes_and_blocks_xss()
    {
        var input = "[size:99]TooBig[/size] [size:6]TooSmall[/size] snake_case_var\n"
                  + "<script>alert('xss')</script> **[size:18]<img src=x onerror=alert(1)>[/size]**";

        var html = LearningMarkdownRenderer.RenderRichTextToHtml(input);

        Assert.Contains("TooBig", html);
        Assert.Contains("TooSmall", html);
        Assert.Contains("snake_case_var", html);
        Assert.DoesNotContain("font-size:99px", html);
        Assert.DoesNotContain("font-size:6px", html);
        Assert.DoesNotContain("<u>", html);
        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("<span class=\"lms-text-size\" style=\"font-size:18px\">&lt;img src=x onerror=alert(1)&gt;</span>", html);
    }

    [Fact]
    public void LearningMarkdownRenderer_RenderToHtml_supports_underline_strike_and_size_safely()
    {
        var input = "# Lesson\n\n__Underlined__ and ~~Removed~~ and [size:20]Scaled[/size] [link](https://example.test/a__b__c)\n<script>alert(1)</script>";
        var html = LearningMarkdownRenderer.RenderToHtml(input);

        Assert.Contains("<h1>Lesson</h1>", html);
        Assert.Contains("<u>Underlined</u>", html);
        Assert.Contains("<s>Removed</s>", html);
        Assert.Contains("<span class=\"lms-text-size\" style=\"font-size:20px\">Scaled</span>", html);
        Assert.Contains("href=\"https://example.test/a__b__c\"", html);
        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LearningUrlValidator_correctly_validates_and_sanitizes_urls()
    {
        Assert.True(LearningUrlValidator.IsValidVideoUrl("https://www.youtube.com/watch?v=dQw4w9WgXcQ", out var ytEmbed));
        Assert.Equal("https://www.youtube.com/embed/dQw4w9WgXcQ", ytEmbed);

        Assert.True(LearningUrlValidator.IsValidVideoUrl("https://vimeo.com/123456789", out var vimeoEmbed));
        Assert.Equal("https://player.vimeo.com/video/123456789", vimeoEmbed);

        Assert.True(LearningUrlValidator.IsValidVideoUrl("https://cdn.example.com/video.mp4", out var directEmbed));
        Assert.Equal("https://cdn.example.com/video.mp4", directEmbed);

        // Reject unsafe / non-https schemes
        Assert.False(LearningUrlValidator.IsValidVideoUrl("javascript:alert(1)", out _));
        Assert.False(LearningUrlValidator.IsValidVideoUrl("http://youtube.com/watch?v=123456", out _));

        Assert.True(LearningUrlValidator.IsValidResourceUrl("https://images.unsplash.com/photo-1"));
        Assert.True(LearningUrlValidator.IsValidResourceUrl("/uploads/docs/doc1.pdf"));

        Assert.False(LearningUrlValidator.IsValidResourceUrl("javascript:alert(1)"));
        Assert.False(LearningUrlValidator.IsValidResourceUrl("data:text/html,<script>alert(1)</script>"));
        Assert.False(LearningUrlValidator.IsValidResourceUrl("/uploads/../secret.txt"));
    }

    [Fact]
    public async Task No_quiz_course_does_not_renew_certificate_without_recertification_cycle()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, _) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        // Create a no-quiz course
        var noQuizCourseId = Interlocked.Add(ref seed, 100);
        var mod1Id = Interlocked.Add(ref seed, 1);
        var course = new Course
        {
            Id = noQuizCourseId,
            CompanyId = c1,
            Title = "No Quiz Safety Course",
            Category = "Safety",
            Status = "Published",
            TargetAudienceType = "ALL",
            CertificateValidityMonths = 12,
            CreatedAt = now.AddYears(-1)
        };
        db.Courses.Add(course);
        db.CourseModules.Add(new CourseModule { Id = mod1Id, CourseId = noQuizCourseId, Title = "Safety Module", DurationMinutes = 10, CreatedAt = now.AddYears(-1) });

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = noQuizCourseId,
            EmployeeId = e1,
            UserId = u1,
            Status = "Completed",
            ProgressPercentage = 100,
            RecertCycle = 1,
            RecertStartedAt = null,
            CreatedAt = now.AddYears(-1)
        };
        db.CourseEnrollments.Add(enrollment);

        // Expired certificate
        var cert = new CourseCertificate
        {
            Id = Interlocked.Add(ref seed, 1),
            EnrollmentId = enrollment.Id,
            EmployeeId = e1,
            CourseId = noQuizCourseId,
            CertificateCode = "CERT-NOQUIZ-OLD",
            IssueDate = now.AddYears(-1),
            ExpiryDate = now.AddDays(-5), // expired
            CreatedAt = now.AddYears(-1)
        };
        db.CourseCertificates.Add(cert);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("my-training", new ModuleAccess(1, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)));
        var user = CreatePrincipal(c1, e1, u1);
        var audit = new RecordingAuditWriter();
        var certService = new CourseCertificateService(db);
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        var player = new PlayerModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(user)
        };

        // 1. Learner clicks complete module without starting recertification -> MUST NOT renew expired cert!
        await player.OnPostCompleteAsync(noQuizCourseId, mod1Id, "employee", CancellationToken.None);

        var reloadedOldCert = await db.CourseCertificates.FirstAsync(c => c.Id == cert.Id);
        Assert.Null(reloadedOldCert.SupersededAt); // not superseded
        Assert.Equal(1, await db.CourseCertificates.CountAsync(c => c.EnrollmentId == enrollment.Id)); // still only 1 cert

        // 2. Now start recertification cycle on MyTraining
        var myTraining = new MyTrainingModel(db, nav, new TestCompanyContext(c1), courseAccess, audit)
        {
            PageContext = CreatePageContext(user)
        };
        await myTraining.OnPostRecertifyAsync(noQuizCourseId, CancellationToken.None);

        var recertEnr = await db.CourseEnrollments.FirstAsync(e => e.Id == enrollment.Id);
        Assert.Equal(2, recertEnr.RecertCycle);
        Assert.NotNull(recertEnr.RecertStartedAt);
        db.ChangeTracker.Clear();

        // 3. Now complete module in the recertification cycle -> NOW it should renew!
        var playerRecert = new PlayerModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(user)
        };
        await playerRecert.OnPostCompleteAsync(noQuizCourseId, mod1Id, "employee", CancellationToken.None);

        // Certificate renewed!
        var certificates = await db.CourseCertificates.Where(c => c.EnrollmentId == enrollment.Id).ToListAsync();
        Assert.Equal(2, certificates.Count);

        var oldCert = certificates.First(c => c.Id == cert.Id);
        var renewedCert = certificates.First(c => c.Id != cert.Id);
        Assert.NotNull(oldCert.SupersededAt);
        Assert.Null(renewedCert.SupersededAt);
    }

    [Fact]
    public async Task Early_recertification_allows_quiz_retake_keeps_learner_compliant_and_scopes_attempts_to_cycle()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var course = await db.Courses.Include(c => c.Modules).Include(c => c.Quizzes).ThenInclude(q => q.Questions).FirstAsync(c => c.Id == courseId);
        course.Quiz!.MaxAttempts = 1; // 1 attempt allowed per cycle

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e1,
            UserId = u1,
            Status = "Completed",
            ProgressPercentage = 100,
            RecertCycle = 1,
            RecertStartedAt = null,
            CreatedAt = now.AddMonths(-11)
        };
        db.CourseEnrollments.Add(enrollment);

        // Valid certificate (expires in 20 days)
        var cert = new CourseCertificate
        {
            Id = Interlocked.Add(ref seed, 1),
            EnrollmentId = enrollment.Id,
            EmployeeId = e1,
            CourseId = courseId,
            CertificateCode = "CERT-EARLY-CYCLE1",
            IssueDate = now.AddMonths(-11),
            ExpiryDate = now.AddDays(20),
            CreatedAt = now.AddMonths(-11)
        };
        db.CourseCertificates.Add(cert);

        // Attempt from cycle 1
        db.QuizAttempts.Add(new QuizAttempt
        {
            EnrollmentId = enrollment.Id,
            QuizId = course.Quiz.Id,
            Cycle = 1,
            StartedAt = now.AddMonths(-11),
            SubmittedAt = now.AddMonths(-11),
            Score = 100,
            Passed = true,
            AnswersJson = "{}"
        });
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("my-training", new ModuleAccess(1, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)));
        var user = CreatePrincipal(c1, e1, u1);
        var audit = new RecordingAuditWriter();
        var certService = new CourseCertificateService(db);
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        // 1. Initiate early recertification
        var myTraining = new MyTrainingModel(db, nav, new TestCompanyContext(c1), courseAccess, audit)
        {
            PageContext = CreatePageContext(user)
        };
        await myTraining.OnPostRecertifyAsync(courseId, CancellationToken.None);

        var enr = await db.CourseEnrollments.FirstAsync(e => e.Id == enrollment.Id);
        Assert.Equal("Completed", enr.Status); // Learner remains compliant!
        Assert.Equal(2, enr.RecertCycle);
        Assert.NotNull(enr.RecertStartedAt);

        // Complete modules for cycle 2
        foreach (var m in course.Modules)
        {
            db.CourseEnrollmentProgress.Add(new CourseEnrollmentProgress
            {
                EnrollmentId = enr.Id,
                ModuleId = m.Id,
                CompletedAt = enr.RecertStartedAt!.Value.AddSeconds(1)
            });
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // 2. Open quiz for cycle 2 -> Cycle 1 attempt does NOT lock out learner!
        var quizModel = new QuizModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(user)
        };
        await quizModel.OnGetAsync(courseId, "employee", CancellationToken.None);
        Assert.False(quizModel.MaxAttemptsReached);
        Assert.False(quizModel.CooldownActive);

        // 3. Submit quiz for cycle 2 -> passes and issues cycle 2 certificate
        quizModel.Answers = new Dictionary<long, int>
        {
            { course.Quiz.Questions[0].Id, 0 },
            { course.Quiz.Questions[1].Id, 1 }
        };
        await quizModel.OnPostSubmitAsync(courseId, "employee", CancellationToken.None);
        Assert.True(quizModel.ResultPassed);

        // Verify cycle 2 attempt recorded with cycle 2
        var attempts = await db.QuizAttempts.Where(a => a.EnrollmentId == enr.Id).ToListAsync();
        Assert.Equal(2, attempts.Count);
        Assert.Contains(attempts, a => a.Cycle == 2 && a.Passed == true);

        // Old certificate superseded, new one active
        var reloadedOld = await db.CourseCertificates.FirstAsync(c => c.Id == cert.Id);
        Assert.NotNull(reloadedOld.SupersededAt);

        var activeCert = await db.CourseCertificates.FirstAsync(c => c.EnrollmentId == enr.Id && c.SupersededAt == null);
        Assert.NotEqual(cert.Id, activeCert.Id);
    }

    [Fact]
    public async Task TeamTraining_send_reminder_requires_can_create_or_edit_and_rate_limits_by_course_id()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var subordinate = await db.Employees.FirstAsync(e => e.Id == e2);
        subordinate.CompanyId = c1;

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e2,
            UserId = u2,
            Status = "In Progress",
            ProgressPercentage = 0,
            CreatedAt = now
        };
        db.CourseEnrollments.Add(enrollment);
        await db.SaveChangesAsync();

        var audit = new RecordingAuditWriter();

        // 1. HR user with only View on courses-training (CanCreate=false, CanEdit=false) and NO team-training access -> Forbid()
        var navViewOnly = new TestNavigation(("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", CanCreate: false, CanEdit: false, CanDelete: false, CanApprove: false, CanExport: false, CanViewSensitive: false)));
        var hrViewOnlyUser = CreatePrincipal(c1, e1, u1, "HR_VIEWER");
        var modelViewOnly = new TeamTrainingModel(db, navViewOnly, new TestCompanyContext(c1), audit)
        {
            PageContext = CreatePageContext(hrViewOnlyUser)
        };
        var forbidRes = await modelViewOnly.OnPostSendReminderAsync(e2, courseId, CancellationToken.None);
        Assert.IsType<ForbidResult>(forbidRes);

        // 2. HR user with CanEdit=true on courses-training -> Allowed to send reminder
        var navEdit = new TestNavigation(("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", CanCreate: false, CanEdit: true, CanDelete: false, CanApprove: false, CanExport: false, CanViewSensitive: false)));
        var hrEditUser = CreatePrincipal(c1, e1, u1, "HR_MANAGER");
        var modelEdit = new TeamTrainingModel(db, navEdit, new TestCompanyContext(c1), audit)
        {
            PageContext = CreatePageContext(hrEditUser)
        };
        var successRes = await modelEdit.OnPostSendReminderAsync(e2, courseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(successRes);
        Assert.Contains("delivered", modelEdit.Message, StringComparison.OrdinalIgnoreCase);

        // Verify reminder recorded with EntityType = "Course" and EntityId = courseId
        var notif = await db.NotificationRecipients.FirstAsync(n => n.UserId == u2);
        Assert.Equal("Course", notif.EntityType);
        Assert.Equal(courseId, notif.EntityId);

        // 3. Rate limiting within 24 hours
        var rateLimitRes = await modelEdit.OnPostSendReminderAsync(e2, courseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(rateLimitRes);
        Assert.Contains("within the last 24 hours", modelEdit.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Auto_enrollment_on_employee_activation_and_department_change_and_daily_reconcile()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, _) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var d1 = await db.Departments.FirstAsync(d => d.CompanyId == c1);
        var d2 = new Department { Id = Interlocked.Add(ref seed, 100), CompanyId = c1, DepartmentCode = "ENG", DepartmentName = "Engineering" };
        db.Departments.Add(d2);

        // Course targeted to DEPARTMENT d2 with auto-enrol
        var autoCourseId = Interlocked.Add(ref seed, 100);
        var course = new Course
        {
            Id = autoCourseId,
            CompanyId = c1,
            Title = "Engineering Security Standard",
            Category = "Security",
            Status = "Published",
            AutoEnroll = true,
            TargetAudienceType = "DEPARTMENT",
            CreatedAt = now
        };
        db.Courses.Add(course);
        db.CourseTargetDepartments.Add(new CourseTargetDepartment { Id = Interlocked.Add(ref seed, 100), CourseId = autoCourseId, DepartmentId = d2.Id });
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, false, false, false)));
        var audit = new RecordingAuditWriter();
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        // Employee 1 is currently in d1 -> not enrolled
        var enrBefore = await db.CourseEnrollments.FirstOrDefaultAsync(e => e.CourseId == autoCourseId && e.EmployeeId == e1);
        Assert.Null(enrBefore);

        // Transfer employee 1 to d2
        var emp = await db.Employees.FirstAsync(e => e.Id == e1);
        emp.DepartmentId = d2.Id;
        await db.SaveChangesAsync();

        // Trigger AutoEnrollEmployeeAsync (as occurs on department change / activation)
        var count = await courseAccess.AutoEnrollEmployeeAsync(e1, c1, CancellationToken.None);
        Assert.Equal(1, count);

        var enrAfter = await db.CourseEnrollments.FirstOrDefaultAsync(e => e.CourseId == autoCourseId && e.EmployeeId == e1);
        Assert.NotNull(enrAfter);

        // Test Daily Reconcile Job: CourseAutoEnrollReconcileService
        var reconciler = new CourseAutoEnrollReconcileService(db, courseAccess, Microsoft.Extensions.Logging.Abstractions.NullLogger<CourseAutoEnrollReconcileService>.Instance);
        var reconciledCount = await reconciler.ReconcileAsync(CancellationToken.None);
        // Idempotent: already enrolled employee is not re-enrolled
        Assert.Equal(0, reconciledCount);
    }

    [Fact]
    public async Task Concurrent_enrollment_collision_handled_gracefully()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);

        var nav = new TestNavigation(("course-catalogue", new ModuleAccess(1, "COURSE_CATALOGUE", "Course Catalogue", "course-catalogue", "Learning", true, false, false, false, false, false)));
        var user = CreatePrincipal(c1, e1, u1);
        var audit = new RecordingAuditWriter();
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        // First enroll
        var firstEnr = await courseAccess.EnrollAsync(courseId, user, CancellationToken.None);
        Assert.NotNull(firstEnr);

        // Concurrent/second enroll returns existing without throwing duplicate key exception
        var secondEnr = await courseAccess.EnrollAsync(courseId, user, CancellationToken.None);
        Assert.NotNull(secondEnr);
        Assert.Equal(firstEnr.Id, secondEnr.Id);
    }

    [Fact]
    public async Task Audit_trail_view_only_access_does_not_redirect_to_my_training()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);

        var timeService = new TestCompanyTimeService();

        // 1. User with View-only access on learning-audit-trail (CanCreate=false, CanEdit=false, CanExport=false, CanViewSensitive=false)
        var navViewOnly = new TestNavigation(
            ("learning-audit-trail", new ModuleAccess(6, "LEARNING_AUDIT_TRAIL", "Audit Trail", "learning-audit-trail", "Learning", CanCreate: false, CanEdit: false, CanDelete: false, CanApprove: false, CanExport: false, CanViewSensitive: false))
        );
        var auditUser = CreatePrincipal(c1, e1, u1);
        var model = new HrmsLogin.Pages.Learning.AuditModel(db, navViewOnly, new TestCompanyContext(c1), timeService)
        {
            PageContext = CreatePageContext(auditUser)
        };

        var result = await model.OnGetAsync(null, CancellationToken.None);
        Assert.IsType<PageResult>(result);
        Assert.False(model.CanManage);
        Assert.False(model.CanExport);

        // Export should be forbidden for view-only user
        var exportResult = await model.OnGetExportCsvAsync(null, CancellationToken.None);
        Assert.IsType<ForbidResult>(exportResult);

        // 2. User with no audit trail or course management access (e.g. ordinary learner with only course-catalogue) -> Forbid()
        var navCatalogueOnly = new TestNavigation(
            ("course-catalogue", new ModuleAccess(1, "COURSE_CATALOGUE", "Course Catalogue", "course-catalogue", "Learning", CanCreate: false, CanEdit: false, CanDelete: false, CanApprove: false, CanExport: false, CanViewSensitive: false))
        );
        var modelForbidden = new HrmsLogin.Pages.Learning.AuditModel(db, navCatalogueOnly, new TestCompanyContext(c1), timeService)
        {
            PageContext = CreatePageContext(auditUser)
        };
        var forbiddenResult = await modelForbidden.OnGetAsync(null, CancellationToken.None);
        Assert.IsType<ForbidResult>(forbiddenResult);

        // 3. User with courses-training access and CanExport=true -> CanManage=true, CanExport=true, export succeeds
        var navAdmin = new TestNavigation(
            ("learning-audit-trail", new ModuleAccess(6, "LEARNING_AUDIT_TRAIL", "Audit Trail", "learning-audit-trail", "Learning", CanCreate: false, CanEdit: false, CanDelete: false, CanApprove: false, CanExport: true, CanViewSensitive: true)),
            ("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", CanCreate: true, CanEdit: true, CanDelete: false, CanApprove: false, CanExport: true, CanViewSensitive: true))
        );
        var modelAdmin = new HrmsLogin.Pages.Learning.AuditModel(db, navAdmin, new TestCompanyContext(c1), timeService)
        {
            PageContext = CreatePageContext(auditUser)
        };
        var adminResult = await modelAdmin.OnGetAsync(null, CancellationToken.None);
        Assert.IsType<PageResult>(adminResult);
        Assert.True(modelAdmin.CanManage);
        Assert.True(modelAdmin.CanExport);

        var adminExport = await modelAdmin.OnGetExportCsvAsync(null, CancellationToken.None);
        Assert.IsType<FileContentResult>(adminExport);
    }

    [Fact]
    public async Task MyTraining_recertify_twice_refuses_second_and_preserves_cycle_and_attempts()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var nav = new TestNavigation(
            ("my-training", new ModuleAccess(1, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)),
            ("course-catalogue", new ModuleAccess(2, "COURSE_CATALOGUE", "Course Catalogue", "course-catalogue", "Learning", true, false, false, false, false, false))
        );
        var learnerUser = CreatePrincipal(c1, e1, u1);
        var audit = new RecordingAuditWriter();
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        var course = await db.Courses.FirstAsync(c => c.Id == courseId);
        course.CertificateValidityMonths = 12;

        var enrollment = new CourseEnrollment
        {
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e1,
            UserId = u1,
            Status = "Completed",
            ProgressPercentage = 100,
            EnrolledAt = now.AddMonths(-14),
            RecertCycle = 1,
            RecertStartedAt = null
        };
        db.CourseEnrollments.Add(enrollment);
        await db.SaveChangesAsync();

        var cert = new CourseCertificate
        {
            EnrollmentId = enrollment.Id,
            CourseId = courseId,
            EmployeeId = e1,
            CertificateCode = "CERT-OLD-001",
            IssueDate = now.AddMonths(-14),
            ExpiryDate = now.AddMonths(-2), // Expired 2 months ago
            CreatedAt = now.AddMonths(-14)
        };
        db.CourseCertificates.Add(cert);
        await db.SaveChangesAsync();

        var myTraining = new MyTrainingModel(db, nav, new TestCompanyContext(c1), courseAccess, audit)
        {
            PageContext = CreatePageContext(learnerUser)
        };

        // 1. First Recertify -> Starts recertification cycle 2
        var res1 = await myTraining.OnPostRecertifyAsync(courseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(res1);

        db.ChangeTracker.Clear();
        var enrAfterFirst = await db.CourseEnrollments.FirstAsync(e => e.Id == enrollment.Id);
        Assert.Equal(2, enrAfterFirst.RecertCycle);
        Assert.NotNull(enrAfterFirst.RecertStartedAt);

        // Record a quiz attempt in cycle 2
        var quiz = await db.CourseQuizzes.FirstAsync(q => q.CourseId == courseId);
        var attempt = new QuizAttempt
        {
            EnrollmentId = enrollment.Id,
            QuizId = quiz.Id,
            Cycle = 2,
            StartedAt = now.AddMinutes(5),
            SubmittedAt = now.AddMinutes(10),
            Score = 50,
            Passed = false,
            AnswersJson = "{}"
        };
        db.QuizAttempts.Add(attempt);
        await db.SaveChangesAsync();

        // 2. Second Recertify pressed while cycle is still active -> Refused!
        var myTraining2 = new MyTrainingModel(db, nav, new TestCompanyContext(c1), courseAccess, audit)
        {
            PageContext = CreatePageContext(learnerUser)
        };
        var res2 = await myTraining2.OnPostRecertifyAsync(courseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(res2);
        Assert.Contains("already in progress", myTraining2.ErrorMessage ?? myTraining2.Message, StringComparison.OrdinalIgnoreCase);

        db.ChangeTracker.Clear();
        var enrAfterSecond = await db.CourseEnrollments.FirstAsync(e => e.Id == enrollment.Id);
        // Cycle must remain 2 (not bumped to 3)
        Assert.Equal(2, enrAfterSecond.RecertCycle);
        Assert.NotNull(enrAfterSecond.RecertStartedAt);

        // Attempts in cycle 2 must NOT be reset or deleted
        var attemptsInCycle2 = await db.QuizAttempts.Where(a => a.EnrollmentId == enrollment.Id && a.Cycle == 2).CountAsync();
        Assert.Equal(1, attemptsInCycle2);
    }

    [Fact]
    public async Task EmployeeLifecycleService_department_transfer_and_reactivation_auto_enrolls_properly()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, _) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var d1 = await db.Departments.FirstAsync(d => d.CompanyId == c1);
        var d2 = new Department { Id = Interlocked.Add(ref seed, 100), CompanyId = c1, DepartmentCode = "RND", DepartmentName = "R&D" };
        db.Departments.Add(d2);

        var refType = await db.ReferenceTypes.FirstOrDefaultAsync(t => t.TypeCode == "EMPLOYEE_CHANGE_REASON")
            ?? new ReferenceType { Id = Interlocked.Add(ref seed, 100), TypeCode = "EMPLOYEE_CHANGE_REASON", Name = "Change Reason", IsActive = true, CreatedAt = now };
        if (refType.Id > 0 && !await db.ReferenceTypes.AnyAsync(t => t.Id == refType.Id)) db.ReferenceTypes.Add(refType);

        var reason = await db.ReferenceValues.FirstOrDefaultAsync(r => r.ReferenceTypeId == refType.Id && r.IsActive && r.DeletedAt == null && (r.CompanyId == null || r.CompanyId == c1))
            ?? new ReferenceValue { Id = Interlocked.Add(ref seed, 100), ReferenceTypeId = refType.Id, ValueCode = "PROMOTION", ValueName = "Promotion", IsActive = true, CompanyId = c1, CreatedAt = now };
        if (!await db.ReferenceValues.AnyAsync(r => r.Id == reason.Id)) db.ReferenceValues.Add(reason);

        var statusType = await db.ReferenceTypes.FirstOrDefaultAsync(t => t.TypeCode == "EMPLOYMENT_STATUS")
            ?? new ReferenceType { Id = Interlocked.Add(ref seed, 100), TypeCode = "EMPLOYMENT_STATUS", Name = "Employment Status", IsActive = true, CreatedAt = now };
        if (statusType.Id > 0 && !await db.ReferenceTypes.AnyAsync(t => t.Id == statusType.Id)) db.ReferenceTypes.Add(statusType);

        var statusConfirmed = await db.ReferenceValues.FirstOrDefaultAsync(r => r.ReferenceTypeId == statusType.Id && r.ValueCode == "CONFIRMED")
            ?? new ReferenceValue { Id = Interlocked.Add(ref seed, 100), ReferenceTypeId = statusType.Id, ValueCode = "CONFIRMED", ValueName = "Confirmed", IsActive = true, CreatedAt = now };
        if (statusConfirmed.Id > 0 && !await db.ReferenceValues.AnyAsync(r => r.Id == statusConfirmed.Id)) db.ReferenceValues.Add(statusConfirmed);

        var statusProbation = await db.ReferenceValues.FirstOrDefaultAsync(r => r.ReferenceTypeId == statusType.Id && r.ValueCode == "PROBATION")
            ?? new ReferenceValue { Id = Interlocked.Add(ref seed, 100), ReferenceTypeId = statusType.Id, ValueCode = "PROBATION", ValueName = "Probation", IsActive = true, CreatedAt = now };
        if (statusProbation.Id > 0 && !await db.ReferenceValues.AnyAsync(r => r.Id == statusProbation.Id)) db.ReferenceValues.Add(statusProbation);

        // New department course with AutoEnroll = true
        var rndCourseId = Interlocked.Add(ref seed, 100);
        var rndCourse = new Course
        {
            Id = rndCourseId,
            CompanyId = c1,
            Title = "R&D Safety Standards",
            Category = "Compliance",
            Status = "Published",
            AutoEnroll = true,
            TargetAudienceType = "DEPARTMENT",
            CreatedAt = now
        };
        db.Courses.Add(rndCourse);
        db.CourseTargetDepartments.Add(new CourseTargetDepartment { Id = Interlocked.Add(ref seed, 100), CourseId = rndCourseId, DepartmentId = d2.Id });

        // General company course for all active employees
        var allCourseId = Interlocked.Add(ref seed, 100);
        var allCourse = new Course
        {
            Id = allCourseId,
            CompanyId = c1,
            Title = "General Company Orientation",
            Category = "Orientation",
            Status = "Published",
            AutoEnroll = true,
            TargetAudienceType = "ALL",
            CreatedAt = now
        };
        db.Courses.Add(allCourse);

        var branch = new BranchSite { Id = Interlocked.Add(ref seed, 100), CompanyId = c1, SiteCode = "HQ_" + c1, SiteName = "HQ Branch", IsActive = true, CreatedAt = now };
        var grade = new JobGrade { Id = Interlocked.Add(ref seed, 100), GradeCode = "JG_" + c1, GradeName = "Grade " + c1, IsActive = true, CreatedAt = now };
        var position = new Position { Id = Interlocked.Add(ref seed, 100), CompanyId = c1, DepartmentId = d2.Id, JobGradeId = grade.Id, PositionCode = "P_" + c1, PositionTitle = "Specialist", IsActive = true, CreatedAt = now };
        db.BranchSites.Add(branch);
        db.JobGrades.Add(grade);
        db.CompanyJobGrades.Add(new CompanyJobGrade { Id = Interlocked.Add(ref seed, 100), CompanyId = c1, JobGradeId = grade.Id, IsActive = true, CreatedAt = now });
        db.Positions.Add(position);

        var emp1 = await db.Employees.FirstAsync(e => e.Id == e1);
        emp1.BranchId = branch.Id;
        emp1.JobGradeId = grade.Id;
        emp1.PositionId = position.Id;
        emp1.DateOfJoining = today.AddDays(-100);
        emp1.ConfirmationDate = today.AddDays(-50);
        emp1.StatusId = statusConfirmed.Id;

        var eReactivate = Interlocked.Add(ref seed, 100);
        var empReactivate = new Employee
        {
            Id = eReactivate,
            CompanyId = c1,
            DepartmentId = d1.Id,
            FullName = "Inactive Learner",
            EmployeeNo = "E_INACT_" + eReactivate,
            IsActive = false,
            LastWorkingDate = today.AddDays(-10),
            DateOfJoining = today.AddDays(-100),
            ConfirmationDate = today.AddDays(-50),
            StatusId = statusConfirmed.Id,
            BranchId = branch.Id,
            JobGradeId = grade.Id,
            PositionId = position.Id,
            CreatedAt = now
        };
        db.Employees.Add(empReactivate);

        await db.SaveChangesAsync();

        var nav = new TestNavigation(("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, false, false, false)));
        var audit = new RecordingAuditWriter();
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);
        var timeService = new TestCompanyTimeService();
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };

        var lifecycle = new EmployeeLifecycleService(db, audit, http, new TestCompanyContext(c1), null!, timeService, courseAccess);

        // 1. Transfer Employee 1 from d1 to d2

        var changeInput = new LifecycleInput
        {
            EmployeeId = e1,
            RowVersion = Convert.ToBase64String(emp1.RowVersion),
            EffectiveDate = today,
            ReasonId = reason.Id,
            BranchId = branch.Id,
            PositionId = position.Id,
            SuperiorId = null,
            Remarks = "Transfer to R&D",
            AcknowledgeWarning = true
        };

        await lifecycle.ChangeAsync(changeInput, CancellationToken.None);

        // Verify that after transfer commits, employee 1 was enrolled in the NEW department's course
        var enrTransfer = await db.CourseEnrollments.FirstOrDefaultAsync(e => e.CourseId == rndCourseId && e.EmployeeId == e1);
        Assert.NotNull(enrTransfer);

        // 2. Reactivate Employee (inactive)
        var reactivateInput = new LifecycleInput
        {
            EmployeeId = eReactivate,
            RowVersion = Convert.ToBase64String(empReactivate.RowVersion),
            EffectiveDate = today,
            ReasonId = reason.Id,
            BranchId = branch.Id,
            PositionId = position.Id,
            SuperiorId = e1,
            Remarks = "Reactivating employee",
            AcknowledgeWarning = true
        };

        await lifecycle.ReactivateAsync(reactivateInput, CancellationToken.None);

        // Verify that after reactivation commits, employee was auto-enrolled in active courses
        var enrReactivated = await db.CourseEnrollments.FirstOrDefaultAsync(e => e.CourseId == allCourseId && e.EmployeeId == eReactivate);
        Assert.NotNull(enrReactivated);
    }

    [Fact]
    public async Task AutoEnrollEmployeeAsync_duplicate_does_not_discard_pending_changes_and_returns_correct_count()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, _) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        // Create two auto-enrol courses
        var cId1 = Interlocked.Add(ref seed, 100);
        var cId2 = Interlocked.Add(ref seed, 100);

        db.Courses.AddRange(
            new Course { Id = cId1, CompanyId = c1, Title = "Course 1", Status = "Published", AutoEnroll = true, TargetAudienceType = "ALL", CreatedAt = now },
            new Course { Id = cId2, CompanyId = c1, Title = "Course 2", Status = "Published", AutoEnroll = true, TargetAudienceType = "ALL", CreatedAt = now }
        );
        await db.SaveChangesAsync();

        // Pre-enroll employee 1 in Course 1
        db.CourseEnrollments.Add(new CourseEnrollment
        {
            CompanyId = c1,
            CourseId = cId1,
            EmployeeId = e1,
            Status = "In Progress",
            ProgressPercentage = 0,
            EnrolledAt = now,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, false, false, false)));
        var audit = new RecordingAuditWriter();
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        // Add a pending uncommitted entity to db's change tracker
        var pendingDept = new Department
        {
            Id = Interlocked.Add(ref seed, 100),
            CompanyId = c1,
            DepartmentCode = "PENDING",
            DepartmentName = "Pending Department"
        };
        db.Departments.Add(pendingDept);

        // Verify pendingDept is in Added state
        Assert.Equal(EntityState.Added, db.Entry(pendingDept).State);

        // AutoEnrollEmployeeAsync for e1:
        // Course 1 is already enrolled (existing)
        // Course 2 is newly enrolled -> count should be exactly 1
        var enrolledCount = await courseAccess.AutoEnrollEmployeeAsync(e1, c1, CancellationToken.None);
        Assert.Equal(1, enrolledCount);

        // Crucial requirement: pending changes on db must NOT be discarded or cleared
        Assert.Equal(EntityState.Added, db.Entry(pendingDept).State);

        // The caller can now commit their own pending changes successfully
        await db.SaveChangesAsync();
        var savedDept = await db.Departments.FirstOrDefaultAsync(d => d.DepartmentCode == "PENDING");
        Assert.NotNull(savedDept);

        // Calling AutoEnrollEmployeeAsync again when all courses are enrolled returns 0
        var secondCount = await courseAccess.AutoEnrollEmployeeAsync(e1, c1, CancellationToken.None);
        Assert.Equal(0, secondCount);
    }

    [Fact]
    public async Task AutoEnroll_creates_exactly_one_audit_row_direct_lifecycle_and_reconciler()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, _) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var http = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = CreatePrincipal(c1, e1, u1)
            }
        };
        var audit = new HrmsAuditWriter(db, http);
        var nav = new TestNavigation(("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, false, false, false)));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        // 1. Direct call to AutoEnrollEmployeeAsync: exactly 1 audit row in database
        var directCourseId = Interlocked.Add(ref seed, 100);
        db.Courses.Add(new Course
        {
            Id = directCourseId,
            CompanyId = c1,
            Title = "Direct Compliance " + directCourseId,
            Status = "Published",
            AutoEnroll = true,
            TargetAudienceType = "ALL",
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        var directCount = await courseAccess.AutoEnrollEmployeeAsync(e1, c1, CancellationToken.None);
        Assert.Equal(1, directCount);

        var directAuditCount = await db.AuditLogs.CountAsync(a => a.EntityType == "CourseEnrollment" && a.EntityId == directCourseId);
        Assert.Equal(1, directAuditCount);

        // 2. Lifecycle department change: exactly 1 audit row in database
        var d1 = await db.Departments.FirstAsync(d => d.CompanyId == c1);
        var d2 = new Department { Id = Interlocked.Add(ref seed, 100), CompanyId = c1, DepartmentCode = "MKT_" + c1, DepartmentName = "Marketing" };
        db.Departments.Add(d2);

        var branch = new BranchSite { Id = Interlocked.Add(ref seed, 100), CompanyId = c1, SiteCode = "BR_" + c1, SiteName = "Branch", IsActive = true, CreatedAt = now };
        var grade = new JobGrade { Id = Interlocked.Add(ref seed, 100), GradeCode = "JG_M_" + c1, GradeName = "Grade", IsActive = true, CreatedAt = now };
        var position = new Position { Id = Interlocked.Add(ref seed, 100), CompanyId = c1, DepartmentId = d2.Id, JobGradeId = grade.Id, PositionCode = "POS_M_" + c1, PositionTitle = "Officer", IsActive = true, CreatedAt = now };
        db.BranchSites.Add(branch);
        db.JobGrades.Add(grade);
        db.CompanyJobGrades.Add(new CompanyJobGrade { Id = Interlocked.Add(ref seed, 100), CompanyId = c1, JobGradeId = grade.Id, IsActive = true, CreatedAt = now });
        db.Positions.Add(position);

        var refType = await db.ReferenceTypes.FirstOrDefaultAsync(t => t.TypeCode == "EMPLOYEE_CHANGE_REASON")
            ?? new ReferenceType { Id = Interlocked.Add(ref seed, 100), TypeCode = "EMPLOYEE_CHANGE_REASON", Name = "Reason", IsActive = true, CreatedAt = now };
        if (refType.Id > 0 && !await db.ReferenceTypes.AnyAsync(t => t.Id == refType.Id)) db.ReferenceTypes.Add(refType);
        var reason = await db.ReferenceValues.FirstOrDefaultAsync(r => r.ReferenceTypeId == refType.Id && r.IsActive && r.DeletedAt == null && (r.CompanyId == null || r.CompanyId == c1))
            ?? new ReferenceValue { Id = Interlocked.Add(ref seed, 100), ReferenceTypeId = refType.Id, ValueCode = "TRANSFER", ValueName = "Transfer", IsActive = true, CompanyId = c1, CreatedAt = now };
        if (!await db.ReferenceValues.AnyAsync(r => r.Id == reason.Id)) db.ReferenceValues.Add(reason);

        var lifecycleCourseId = Interlocked.Add(ref seed, 100);
        db.Courses.Add(new Course
        {
            Id = lifecycleCourseId,
            CompanyId = c1,
            Title = "Marketing Induction " + lifecycleCourseId,
            Status = "Published",
            AutoEnroll = true,
            TargetAudienceType = "DEPARTMENT",
            CreatedAt = now
        });
        db.CourseTargetDepartments.Add(new CourseTargetDepartment { Id = Interlocked.Add(ref seed, 100), CourseId = lifecycleCourseId, DepartmentId = d2.Id });

        var emp1 = await db.Employees.FirstAsync(e => e.Id == e1);
        emp1.BranchId = branch.Id;
        emp1.JobGradeId = grade.Id;
        emp1.PositionId = position.Id;
        emp1.DateOfJoining = today.AddDays(-100);
        emp1.ConfirmationDate = today.AddDays(-50);
        await db.SaveChangesAsync();

        var timeService = new TestCompanyTimeService();
        var lifecycle = new EmployeeLifecycleService(db, audit, http, new TestCompanyContext(c1), null!, timeService, courseAccess);

        var changeInput = new LifecycleInput
        {
            EmployeeId = e1,
            RowVersion = Convert.ToBase64String(emp1.RowVersion),
            EffectiveDate = today,
            ReasonId = reason.Id,
            BranchId = branch.Id,
            PositionId = position.Id,
            SuperiorId = null,
            Remarks = "Department transfer to Marketing",
            AcknowledgeWarning = true
        };
        await lifecycle.ChangeAsync(changeInput, CancellationToken.None);

        var lifecycleAuditCount = await db.AuditLogs.CountAsync(a => a.EntityType == "CourseEnrollment" && a.EntityId == lifecycleCourseId);
        Assert.Equal(1, lifecycleAuditCount);

        // 3. Reconciler: exactly 1 audit row in database
        var reconcileCourseId = Interlocked.Add(ref seed, 100);
        db.Courses.Add(new Course
        {
            Id = reconcileCourseId,
            CompanyId = c1,
            Title = "All Company Safety " + reconcileCourseId,
            Status = "Published",
            AutoEnroll = true,
            TargetAudienceType = "ALL",
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        var reconciler = new CourseAutoEnrollReconcileService(db, courseAccess, Microsoft.Extensions.Logging.Abstractions.NullLogger<CourseAutoEnrollReconcileService>.Instance);
        var reconciledCount = await reconciler.ReconcileAsync(CancellationToken.None);
        Assert.True(reconciledCount >= 1);

        var reconcileAuditCount = await db.AuditLogs.CountAsync(a => a.EntityType == "CourseEnrollment" && a.EntityId == reconcileCourseId);
        Assert.Equal(1, reconcileAuditCount);
    }

    private sealed class FailingCourseAccessService : ICourseAccessService
    {
        public Task<CourseAccessResult> ValidateCourseAccessAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<CourseAccessResult> ValidateCourseAccessAsync(long courseId, ClaimsPrincipal user, long? enrollmentId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<CourseAccessResult> ValidateCourseAccessAsync(Course course, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<CourseAccessResult> ValidateCourseAccessAsync(Course course, ClaimsPrincipal user, long? enrollmentId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> CanSelfEnrollAsync(Course course, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<CourseEnrollment?> EnrollAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<int> AutoEnrollEmployeeAsync(long employeeId, CancellationToken ct = default) => throw new InvalidOperationException("Simulated auto-enrol network failure");
        public Task<int> AutoEnrollEmployeeAsync(long employeeId, long? overrideCompanyId, CancellationToken ct = default) => throw new InvalidOperationException("Simulated auto-enrol network failure");
        public Task<int> AutoEnrollEmployeeAsync(long employeeId, long? overrideCompanyId, long? overrideDepartmentId, bool? overrideIsActive = null, CancellationToken ct = default) => throw new InvalidOperationException("Simulated auto-enrol network failure");
        public Task<int> AutoEnrollCourseAsync(long courseId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<int> AutoEnrollCourseAsync(long courseId, HrmsDbContext? targetDb, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AssignResult> AssignEmployeesAsync(long courseId, List<long> employeeIds, ClaimsPrincipal actor, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AssignResult> AssignEmployeesAsync(long courseId, List<long> employeeIds, ClaimsPrincipal actor, long? targetVersionId, int? dueDaysOverride = null, DateTimeOffset? explicitDueDate = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> IsEligibleLearnerAsync(Course course, long companyId, long departmentId, long employeeId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> IsCourseAvailableToCompanyAsync(Course course, long companyId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<bool> IsAuthorizedPlatformManagerAsync(ClaimsPrincipal user, CancellationToken ct = default) => throw new NotImplementedException();
    }

    [Fact]
    public async Task EmployeeLifecycleService_assignment_change_and_reactivation_succeeds_even_if_auto_enroll_fails()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, _) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var d1 = await db.Departments.FirstAsync(d => d.CompanyId == c1);
        var d2 = new Department { Id = Interlocked.Add(ref seed, 100), CompanyId = c1, DepartmentCode = "FIN_" + c1, DepartmentName = "Finance" };
        db.Departments.Add(d2);

        var branch = new BranchSite { Id = Interlocked.Add(ref seed, 100), CompanyId = c1, SiteCode = "BR_FIN_" + c1, SiteName = "Finance Branch", IsActive = true, CreatedAt = now };
        var grade = new JobGrade { Id = Interlocked.Add(ref seed, 100), GradeCode = "JG_FIN_" + c1, GradeName = "Finance Grade", IsActive = true, CreatedAt = now };
        var position = new Position { Id = Interlocked.Add(ref seed, 100), CompanyId = c1, DepartmentId = d2.Id, JobGradeId = grade.Id, PositionCode = "POS_FIN_" + c1, PositionTitle = "Finance Officer", IsActive = true, CreatedAt = now };
        db.BranchSites.Add(branch);
        db.JobGrades.Add(grade);
        db.CompanyJobGrades.Add(new CompanyJobGrade { Id = Interlocked.Add(ref seed, 100), CompanyId = c1, JobGradeId = grade.Id, IsActive = true, CreatedAt = now });
        db.Positions.Add(position);

        var refType = await db.ReferenceTypes.FirstOrDefaultAsync(t => t.TypeCode == "EMPLOYEE_CHANGE_REASON")
            ?? new ReferenceType { Id = Interlocked.Add(ref seed, 100), TypeCode = "EMPLOYEE_CHANGE_REASON", Name = "Reason", IsActive = true, CreatedAt = now };
        if (refType.Id > 0 && !await db.ReferenceTypes.AnyAsync(t => t.Id == refType.Id)) db.ReferenceTypes.Add(refType);
        var reason = await db.ReferenceValues.FirstOrDefaultAsync(r => r.ReferenceTypeId == refType.Id && r.ValueCode == "REASON_FIN")
            ?? new ReferenceValue { Id = Interlocked.Add(ref seed, 100), ReferenceTypeId = refType.Id, ValueCode = "REASON_FIN", ValueName = "Finance Reason", IsActive = true, CreatedAt = now };
        if (reason.Id > 0 && !await db.ReferenceValues.AnyAsync(r => r.Id == reason.Id)) db.ReferenceValues.Add(reason);

        var statusType = await db.ReferenceTypes.FirstOrDefaultAsync(t => t.TypeCode == "EMPLOYMENT_STATUS")
            ?? new ReferenceType { Id = Interlocked.Add(ref seed, 100), TypeCode = "EMPLOYMENT_STATUS", Name = "Employment Status", IsActive = true, CreatedAt = now };
        if (statusType.Id > 0 && !await db.ReferenceTypes.AnyAsync(t => t.Id == statusType.Id)) db.ReferenceTypes.Add(statusType);
        var statusConfirmed = await db.ReferenceValues.FirstOrDefaultAsync(r => r.ReferenceTypeId == statusType.Id && r.ValueCode == "CONFIRMED")
            ?? new ReferenceValue { Id = Interlocked.Add(ref seed, 100), ReferenceTypeId = statusType.Id, ValueCode = "CONFIRMED", ValueName = "Confirmed", IsActive = true, CreatedAt = now };
        if (statusConfirmed.Id > 0 && !await db.ReferenceValues.AnyAsync(r => r.Id == statusConfirmed.Id)) db.ReferenceValues.Add(statusConfirmed);

        var emp1 = await db.Employees.FirstAsync(e => e.Id == e1);
        emp1.BranchId = branch.Id;
        emp1.JobGradeId = grade.Id;
        emp1.PositionId = position.Id;
        emp1.DateOfJoining = today.AddDays(-100);
        emp1.ConfirmationDate = today.AddDays(-50);
        emp1.StatusId = statusConfirmed.Id;

        var eInact = Interlocked.Add(ref seed, 100);
        var empInact = new Employee
        {
            Id = eInact,
            CompanyId = c1,
            DepartmentId = d1.Id,
            FullName = "Temporarily Inactive",
            EmployeeNo = "EMP_INACT_" + eInact,
            IsActive = false,
            LastWorkingDate = today.AddDays(-10),
            DateOfJoining = today.AddDays(-100),
            ConfirmationDate = today.AddDays(-50),
            StatusId = statusConfirmed.Id,
            BranchId = branch.Id,
            JobGradeId = grade.Id,
            PositionId = position.Id,
            CreatedAt = now
        };
        db.Employees.Add(empInact);
        await db.SaveChangesAsync();

        var audit = new RecordingAuditWriter();
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var timeService = new TestCompanyTimeService();
        var failingCourseAccess = new FailingCourseAccessService();

        var lifecycle = new EmployeeLifecycleService(db, audit, http, new TestCompanyContext(c1), null!, timeService, failingCourseAccess);

        // 1. ChangeAsync must succeed even though auto-enroll throws an exception
        var changeInput = new LifecycleInput
        {
            EmployeeId = e1,
            RowVersion = Convert.ToBase64String(emp1.RowVersion),
            EffectiveDate = today,
            ReasonId = reason.Id,
            BranchId = branch.Id,
            PositionId = position.Id,
            SuperiorId = null,
            Remarks = "Transfer to Finance",
            AcknowledgeWarning = true
        };
        await lifecycle.ChangeAsync(changeInput, CancellationToken.None);

        var emp1Reloaded = await db.Employees.FirstAsync(e => e.Id == e1);
        Assert.Equal(d2.Id, emp1Reloaded.DepartmentId);

        // 2. ReactivateAsync must succeed even though auto-enroll throws an exception
        var reactivateInput = new LifecycleInput
        {
            EmployeeId = eInact,
            RowVersion = Convert.ToBase64String(empInact.RowVersion),
            EffectiveDate = today,
            ReasonId = reason.Id,
            BranchId = branch.Id,
            PositionId = position.Id,
            SuperiorId = e1,
            Remarks = "Reactivation test",
            AcknowledgeWarning = true
        };
        await lifecycle.ReactivateAsync(reactivateInput, CancellationToken.None);

        var empInactReloaded = await db.Employees.FirstAsync(e => e.Id == eInact);
        Assert.True(empInactReloaded.IsActive);
    }

    [Fact]
    public void CourseAutoEnrollReconciliationWorker_schedule_and_startup_configuration()
    {
        // 1. Default fallback: 18:00 UTC and RunOnStartup = false
        var (defaultTime, defaultStartup) = CourseAutoEnrollReconciliationWorker.ResolveScheduleOptions(null, null);
        Assert.Equal(new TimeOnly(18, 0), defaultTime);
        Assert.False(defaultStartup);

        // 2. Configuration override
        var inMemoryConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Learning:AutoEnrollReconcile:TimeUtc"] = "03:30",
                ["Learning:AutoEnrollReconcile:RunOnStartup"] = "true"
            })
            .Build();

        var (configTime, configStartup) = CourseAutoEnrollReconciliationWorker.ResolveScheduleOptions(inMemoryConfig, null);
        Assert.Equal(new TimeOnly(3, 30), configTime);
        Assert.True(configStartup);

        // 3. Delay calculation: before scheduled time
        var fixedUtc = new DateTimeOffset(2026, 10, 30, 10, 0, 0, TimeSpan.Zero);
        var delaySameDay = CourseAutoEnrollReconciliationWorker.CalculateDelayUntilNextRun(fixedUtc, new TimeOnly(18, 0));
        Assert.Equal(TimeSpan.FromHours(8), delaySameDay);

        // 4. Delay calculation: after scheduled time rolls to next day
        var fixedUtcAfter = new DateTimeOffset(2026, 10, 30, 19, 0, 0, TimeSpan.Zero);
        var delayNextDay = CourseAutoEnrollReconciliationWorker.CalculateDelayUntilNextRun(fixedUtcAfter, new TimeOnly(18, 0));
        Assert.Equal(TimeSpan.FromHours(23), delayNextDay);
    }

    [Fact]
    public async Task Reconciler_does_not_re_enroll_learner_whose_enrollment_was_removed_by_hr()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, _) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var autoCourseId = Interlocked.Add(ref seed, 100);
        var course = new Course
        {
            Id = autoCourseId,
            CompanyId = c1,
            Title = "Mandatory Policy 2026",
            Category = "Compliance",
            Status = "Published",
            AutoEnroll = true,
            TargetAudienceType = "ALL",
            CreatedAt = now
        };
        db.Courses.Add(course);

        // Employee 1 had an enrollment that was removed on purpose by HR
        var removedEnrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 100),
            CompanyId = c1,
            CourseId = autoCourseId,
            EmployeeId = e1,
            UserId = u1,
            Status = "Archived",
            ProgressPercentage = 20,
            CompletedItemsCsv = string.Empty,
            EnrolledAt = now.AddDays(-30),
            CreatedAt = now.AddDays(-30),
            DeletedAt = now.AddDays(-1),
            RemovedByHr = true,
            RemovalReason = "Exempted by HR: completed equivalent external course"
        };
        db.CourseEnrollments.Add(removedEnrollment);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, false, false, false)));
        var audit = new RecordingAuditWriter();
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        // 1. Direct AutoEnrollEmployeeAsync must skip this course and return 0
        var enrolledDirect = await courseAccess.AutoEnrollEmployeeAsync(e1, c1, CancellationToken.None);
        Assert.Equal(0, enrolledDirect);

        // 2. Daily reconciler must also skip this employee and course pair
        var reconciler = new CourseAutoEnrollReconcileService(db, courseAccess, Microsoft.Extensions.Logging.Abstractions.NullLogger<CourseAutoEnrollReconcileService>.Instance);
        var reconciledCount = await reconciler.ReconcileAsync(CancellationToken.None);

        // Verify only 1 total enrollment exists in db for (course, employee 1), which is the soft-deleted one with RemovedByHr = true
        var allEnrollmentsForEmp1 = await db.CourseEnrollments
            .Where(e => e.CourseId == autoCourseId && e.EmployeeId == e1)
            .ToListAsync();
        Assert.Single(allEnrollmentsForEmp1);
        Assert.True(allEnrollmentsForEmp1[0].RemovedByHr);
        Assert.NotNull(allEnrollmentsForEmp1[0].DeletedAt);
        Assert.Equal("Exempted by HR: completed equivalent external course", allEnrollmentsForEmp1[0].RemovalReason);
    }

    [Fact]
    public async Task CourseEdit_OnGet_NewCourse_SeedsQuizDisabledAndZeroQuestions()
    {
        await using var db = fixture.NewContext();
        var (c1, _, e1, _, u1, _, _) = await SeedEnvironmentAsync(db);

        var nav = new TestNavigation(("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, false, false, false)));
        var admin = CreatePrincipal(c1, e1, u1, "HR_MANAGER");
        var audit = new RecordingAuditWriter();

        var editModel = new CourseEditModel(db, nav, new TestCompanyContext(c1), audit)
        {
            PageContext = CreatePageContext(admin)
        };

        var result = await editModel.OnGetAsync(null, "hr_manager", CancellationToken.None);

        Assert.IsType<Microsoft.AspNetCore.Mvc.RazorPages.PageResult>(result);
        Assert.False(editModel.Input.EnableQuiz);
        Assert.Empty(editModel.Input.QuizQuestions);
        Assert.Equal("Final Assessment", editModel.Input.QuizTitle);
        Assert.Equal(80, editModel.Input.QuizPassingScore);
        Assert.Equal(10, editModel.Input.QuizDurationMinutes);
    }

    [Fact]
    public async Task RecordsModel_OnGetAsync_populates_course_reports_and_learner_records_with_kpis()
    {
        await using var db = fixture.NewContext();
        var (c1, _, e1, e2, u1, _, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e1,
            UserId = u1,
            Status = "Completed",
            ProgressPercentage = 100,
            QuizScore = 95,
            EnrolledAt = now.AddDays(-10),
            CompletionDate = now.AddDays(-2),
            CreatedAt = now.AddDays(-10)
        };
        db.CourseEnrollments.Add(enrollment);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(
            ("training-records", new ModuleAccess(1, "TRAINING_RECORDS", "Training Records", "training-records", "Learning", true, true, false, false, true, false))
        );
        var admin = CreatePrincipal(c1, e1, u1, "HR_MANAGER");

        var recordsModel = new RecordsModel(db, nav, new TestCompanyContext(c1))
        {
            PageContext = CreatePageContext(admin)
        };

        var result = await recordsModel.OnGetAsync("hr_manager", CancellationToken.None);
        Assert.IsType<PageResult>(result);

        // Course reports & KPIs populated
        Assert.NotEmpty(recordsModel.CourseReports);
        Assert.True(recordsModel.ReportTotalEligible > 0);
        Assert.True(recordsModel.ReportTotalEnrolled >= 1);
        Assert.True(recordsModel.ReportCompleted >= 1);
        Assert.True(recordsModel.ReportCompletionRate > 0);

        // Learner records populated with pass status
        Assert.NotEmpty(recordsModel.Records);
        var rec = recordsModel.Records.FirstOrDefault(r => r.EnrollmentId == enrollment.Id);
        Assert.NotNull(rec);
        Assert.Equal("Completed", rec.Status);
        Assert.Equal(95, rec.QuizScore);
        Assert.True(rec.QuizPassed);
    }

    [Fact]
    public async Task RecordsModel_OnGetExportCsvAsync_supports_both_overview_and_learner_views()
    {
        await using var db = fixture.NewContext();
        var (c1, _, e1, _, u1, _, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e1,
            UserId = u1,
            Status = "In Progress",
            ProgressPercentage = 50,
            QuizScore = 60,
            EnrolledAt = now.AddDays(-5),
            CreatedAt = now.AddDays(-5)
        };
        db.CourseEnrollments.Add(enrollment);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(
            ("training-records", new ModuleAccess(1, "TRAINING_RECORDS", "Training Records", "training-records", "Learning", true, true, false, false, true, false))
        );
        var admin = CreatePrincipal(c1, e1, u1, "HR_MANAGER");

        // 1. Export Overview CSV
        var overviewModel = new RecordsModel(db, nav, new TestCompanyContext(c1))
        {
            PageContext = CreatePageContext(admin),
            View = "overview"
        };

        var csvOverviewResult = await overviewModel.OnGetExportCsvAsync(CancellationToken.None);
        var fileOverview = Assert.IsType<FileContentResult>(csvOverviewResult);
        var csvOverviewText = Encoding.UTF8.GetString(fileOverview.FileContents);
        Assert.Contains("Course Title", csvOverviewText);
        Assert.Contains("Eligible Staff", csvOverviewText);

        // 2. Export Learner CSV
        var learnerModel = new RecordsModel(db, nav, new TestCompanyContext(c1))
        {
            PageContext = CreatePageContext(admin),
            View = "learners"
        };

        var csvLearnerResult = await learnerModel.OnGetExportCsvAsync(CancellationToken.None);
        var fileLearner = Assert.IsType<FileContentResult>(csvLearnerResult);
        var csvLearnerText = Encoding.UTF8.GetString(fileLearner.FileContents);
        Assert.Contains("Employee No", csvLearnerText);
        Assert.Contains("Quiz Score %", csvLearnerText);
    }

    [Fact]
    public async Task Course_completion_awards_skills_and_populates_employee_profile()
    {
        await using var db = fixture.NewContext();
        var (c1, _, emp1, _, u1, _, _) = await SeedEnvironmentAsync(db);
        var audit = new RecordingAuditWriter();
        var skillService = new SkillEarningService(db, audit);

        // 1. Create a course with skills defined
        var course = new Course
        {
            CompanyId = c1,
            Title = "Workplace Safety & First Aid",
            Category = "Safety",
            DurationMinutes = 45,
            Status = "Published",
            Skills = "First Aid, Hazard Identification, Emergency Response",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Courses.Add(course);
        await db.SaveChangesAsync();

        var version = new CourseVersion
        {
            CourseId = course.Id,
            VersionNo = 1,
            Status = "Published",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseVersions.Add(version);

        var module = new CourseModule
        {
            CourseId = course.Id,
            CourseVersionId = version.Id,
            Title = "Basic CPR & First Aid",
            DurationMinutes = 45,
            SortOrder = 1,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseModules.Add(module);
        await db.SaveChangesAsync();

        // 2. Enroll learner
        var enr = new CourseEnrollment
        {
            CompanyId = c1,
            CourseId = course.Id,
            CourseVersionId = version.Id,
            EmployeeId = emp1,
            UserId = u1,
            Status = "In Progress",
            ProgressPercentage = 0,
            EnrolledAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseEnrollments.Add(enr);
        await db.SaveChangesAsync();

        // Initially no skills earned
        var initialSkills = await skillService.GetEmployeeEarnedSkillsAsync(emp1);
        Assert.Empty(initialSkills);

        // 3. Complete module and trigger completion
        var prog = new CourseEnrollmentProgress
        {
            EnrollmentId = enr.Id,
            ModuleId = module.Id,
            CompletedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseEnrollmentProgress.Add(prog);
        enr.Status = "Completed";
        enr.ProgressPercentage = 100;
        enr.CompletionDate = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        // Award skills
        var awarded = await skillService.AwardSkillsForCourseCompletionAsync(enr.Id);
        Assert.Equal(3, awarded.Count);
        Assert.Contains(awarded, s => s.SkillName == "First Aid");
        Assert.Contains(awarded, s => s.SkillName == "Hazard Identification");
        Assert.Contains(awarded, s => s.SkillName == "Emergency Response");

        // 4. Verify GetEmployeeEarnedSkillsAsync returns all 3 skills
        var earnedSkills = await skillService.GetEmployeeEarnedSkillsAsync(emp1);
        Assert.Equal(3, earnedSkills.Count);
        Assert.All(earnedSkills, s => Assert.Equal(course.Title, s.CourseTitle));

        // 5. Subsequent calls do not duplicate skills
        var reAwarded = await skillService.AwardSkillsForCourseCompletionAsync(enr.Id);
        Assert.Empty(reAwarded);
        var earnedAfterReaward = await skillService.GetEmployeeEarnedSkillsAsync(emp1);
        Assert.Equal(3, earnedAfterReaward.Count);

        // 6. Test seamless backfill: Another completed enrollment with skills defined
        var course2 = new Course
        {
            CompanyId = c1,
            Title = "Cybersecurity Awareness",
            Category = "IT",
            DurationMinutes = 30,
            Status = "Published",
            Skills = "Data Privacy, Phishing Defense",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Courses.Add(course2);
        await db.SaveChangesAsync();

        var enr2 = new CourseEnrollment
        {
            CompanyId = c1,
            CourseId = course2.Id,
            EmployeeId = emp1,
            UserId = u1,
            Status = "Completed",
            ProgressPercentage = 100,
            CompletionDate = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseEnrollments.Add(enr2);
        await db.SaveChangesAsync();

        // GetEmployeeEarnedSkillsAsync automatically backfills missing EmployeeSkill records
        var totalEarned = await skillService.GetEmployeeEarnedSkillsAsync(emp1);
        Assert.Equal(5, totalEarned.Count);
        Assert.Contains(totalEarned, s => s.SkillName == "Data Privacy");
        Assert.Contains(totalEarned, s => s.SkillName == "Phishing Defense");
    }

    [Fact]
    public async Task Quiz_reopen_disables_caching_and_finalizes_expired_attempt_at_deadline()
    {
        var cacheAttr = (Microsoft.AspNetCore.Mvc.ResponseCacheAttribute?)Attribute.GetCustomAttribute(
            typeof(QuizModel),
            typeof(Microsoft.AspNetCore.Mvc.ResponseCacheAttribute));
        Assert.NotNull(cacheAttr);
        Assert.True(cacheAttr!.NoStore);
        Assert.Equal(Microsoft.AspNetCore.Mvc.ResponseCacheLocation.None, cacheAttr.Location);
        Assert.Equal(0, cacheAttr.Duration);

        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);

        var course = await db.Courses
            .Include(c => c.Modules)
            .Include(c => c.Quizzes).ThenInclude(q => q.Questions)
            .FirstAsync(c => c.Id == courseId);
        course.Quiz!.DurationMinutes = 10;
        course.Quiz.MaxAttempts = 5;
        course.Quiz.RetakeCooldownMinutes = null;

        var enrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            EmployeeId = e1,
            UserId = u1,
            Status = "In Progress",
            ProgressPercentage = 67,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseEnrollments.Add(enrollment);
        foreach (var m in course.Modules)
        {
            db.CourseEnrollmentProgress.Add(new CourseEnrollmentProgress { EnrollmentId = enrollment.Id, ModuleId = m.Id, CompletedAt = DateTimeOffset.UtcNow });
        }
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("my-training", new ModuleAccess(1, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)));
        var user = CreatePrincipal(c1, e1, u1);
        var audit = new RecordingAuditWriter();
        var certService = new CourseCertificateService(db);
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(c1), audit);

        // 1. Start attempt, navigate away for 4 minutes, then reopen -> resumes same attempt with ~360s left
        var modelStart = new QuizModel(db, nav, certService, courseAccess, audit) { PageContext = CreatePageContext(user) };
        await modelStart.OnGetAsync(courseId, "employee", CancellationToken.None);

        var attempt1 = await db.QuizAttempts.SingleAsync(a => a.EnrollmentId == enrollment.Id && a.SubmittedAt == null);
        attempt1.StartedAt = DateTimeOffset.UtcNow.AddMinutes(-4);
        await db.SaveChangesAsync();

        var modelMidReopen = new QuizModel(db, nav, certService, courseAccess, audit) { PageContext = CreatePageContext(user) };
        await modelMidReopen.OnGetAsync(courseId, "employee", CancellationToken.None);
        Assert.InRange(modelMidReopen.RemainingSeconds, 350, 365);
        Assert.Equal(1, await db.QuizAttempts.CountAsync(a => a.EnrollmentId == enrollment.Id));

        // 2. Reopen after full DurationMinutes (10.5 mins on 10-min quiz) -> abandoned attempt finalized as 0%, fresh attempt started
        attempt1.StartedAt = DateTimeOffset.UtcNow.AddMinutes(-10.5);
        await db.SaveChangesAsync();

        var modelExpiredReopen = new QuizModel(db, nav, certService, courseAccess, audit) { PageContext = CreatePageContext(user) };
        await modelExpiredReopen.OnGetAsync(courseId, "employee", CancellationToken.None);

        var finalizedAttempt1 = await db.QuizAttempts.FirstAsync(a => a.Id == attempt1.Id);
        Assert.NotNull(finalizedAttempt1.SubmittedAt);
        Assert.Equal(0, finalizedAttempt1.Score);
        Assert.False(finalizedAttempt1.Passed);
        Assert.InRange(modelExpiredReopen.RemainingSeconds, 590, 600);

        // 3. Auto-submit at 10.5 mins (within 2-minute POST latency margin) still grades answers normally
        var attempt2 = await db.QuizAttempts.SingleAsync(a => a.EnrollmentId == enrollment.Id && a.SubmittedAt == null);
        attempt2.StartedAt = DateTimeOffset.UtcNow.AddMinutes(-10.5);
        await db.SaveChangesAsync();

        var modelGraceSubmit = new QuizModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(user),
            Answers = new Dictionary<long, int>
            {
                { course.Quiz.Questions[0].Id, 0 },
                { course.Quiz.Questions[1].Id, 1 }
            }
        };
        await modelGraceSubmit.OnPostSubmitAsync(courseId, "employee", CancellationToken.None);
        Assert.True(modelGraceSubmit.ResultPassed);
        Assert.Equal(100, modelGraceSubmit.ResultScore);
    }

    [Fact]
    public async Task TeamTraining_expired_certificate_allows_recertification_reminder_email_and_excludes_from_compliance()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var subordinate = await db.Employees.FirstAsync(e => e.Id == e2);
        subordinate.CompanyId = c1;
        subordinate.SuperiorId = e1;

        var subordinateUser = await db.Users.FirstAsync(u => u.Id == u2);
        subordinateUser.Email = "recert.learner@example.com";

        var course = await db.Courses.FirstAsync(c => c.Id == courseId);
        course.Title = "Annual PDPA Refresher";

        var v1 = new CourseVersion
        {
            Id = Interlocked.Add(ref seed, 1),
            CourseId = courseId,
            VersionNo = 1,
            Title = "Annual PDPA Refresher",
            Category = "Compliance",
            Status = "Published",
            PublishedAt = now.AddMonths(-14),
            CreatedAt = now.AddMonths(-14)
        };
        db.CourseVersions.Add(v1);

        var enr = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = courseId,
            CourseVersionId = v1.Id,
            EmployeeId = e2,
            UserId = u2,
            Status = "Completed",
            ProgressPercentage = 100,
            CompletionDate = now.AddMonths(-13),
            CreatedAt = now.AddMonths(-14)
        };
        db.CourseEnrollments.Add(enr);

        var cert = new CourseCertificate
        {
            Id = Interlocked.Add(ref seed, 1),
            CourseId = courseId,
            EnrollmentId = enr.Id,
            EmployeeId = e2,
            CertificateCode = "CERT-EXP-" + Interlocked.Add(ref seed, 1),
            IssueDate = now.AddMonths(-13),
            ExpiryDate = now.AddDays(-5),
            CreatedAt = now.AddMonths(-13)
        };
        db.CourseCertificates.Add(cert);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("team-training", new ModuleAccess(1, "TEAM_TRAINING", "Team Training", "team-training", "Learning", true, false, false, false, false, false)));
        var supervisor = CreatePrincipal(c1, e1, u1, "MANAGER");
        var audit = new RecordingAuditWriter();
        var emailSender = new RecordingEmailSender();
        var renderer = EmailTemplateTestSetup.Renderer(db);

        var model = new TeamTrainingModel(db, nav, new TestCompanyContext(c1), audit, emailSender, renderer, companyTime: new TestCompanyTimeService(), notificationOptions: Microsoft.Extensions.Options.Options.Create(new NotificationOptions { PublicBaseUrl = "https://hrms.example.invalid" }))
        {
            PageContext = CreatePageContext(supervisor)
        };

        // 1. Expired certificate must NOT count as compliant
        var getRes = await model.OnGetAsync("manager", CancellationToken.None);
        Assert.IsType<PageResult>(getRes);
        Assert.Equal(1, model.TotalAssignedCourses);
        Assert.Equal(0, model.TotalCompletedCourses);
        Assert.Equal(1, model.TotalExpiredCerts);
        Assert.Equal(1, model.TotalNeedsAttention);
        Assert.Equal(0, model.TeamComplianceRate);
        var courseRow = Assert.Single(Assert.Single(model.TeamMembers).Courses);
        Assert.True(courseRow.IsCertificateExpired);
        Assert.False(courseRow.IsCompletedValid);
        Assert.Equal(cert.Id, courseRow.CertificateId);
        Assert.False(courseRow.RemindedRecently);

        // 2. Remind Renewal succeeds and dispatches TRAINING_RECERTIFICATION_REMINDER email + notification
        var postRes = await model.OnPostSendReminderAsync(e2, courseId, CancellationToken.None, enr.Id, "manager");
        Assert.IsType<RedirectToPageResult>(postRes);
        Assert.Null(model.ErrorMessage);
        Assert.Contains("recert.learner@example.com", model.Message);

        var notif = await db.NotificationRecipients.FirstOrDefaultAsync(n => n.UserId == u2 && n.EntityId == courseId);
        Assert.NotNull(notif);
        Assert.Equal("RECERTIFICATION_REMINDER", notif.State);
        Assert.Equal("Certificate Renewal Reminder", notif.Title);

        var sentEmail = Assert.Single(emailSender.Messages);
        Assert.Equal("recert.learner@example.com", sentEmail.To);
        Assert.Contains("Certificate Renewal Reminder", sentEmail.Subject);
        Assert.Contains("Annual PDPA Refresher", sentEmail.Subject);
        Assert.Contains("Recertify Now", sentEmail.Text);
        Assert.Contains("/Learning/MyTraining", sentEmail.Text);

        // 3. Reload shows 24h Reminded cooldown flag
        await model.OnGetAsync("manager", CancellationToken.None);
        Assert.True(Assert.Single(Assert.Single(model.TeamMembers).Courses).RemindedRecently);
    }

    [Fact]
    public async Task TeamTraining_deduplicates_multi_version_enrollments_and_blocks_unavailable_or_inactive_reminders()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseAId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var sup = await db.Employees.FirstAsync(e => e.Id == e1);
        var subActive = await db.Employees.FirstAsync(e => e.Id == e2);
        subActive.CompanyId = c1;
        subActive.DepartmentId = sup.DepartmentId;
        subActive.SuperiorId = e1;

        var subInactiveId = Interlocked.Add(ref seed, 10);
        var subInactive = new Employee
        {
            Id = subInactiveId,
            CompanyId = c1,
            DepartmentId = sup.DepartmentId,
            FullName = "Inactive Login Subordinate",
            EmployeeNo = "EMP-INACT-" + subInactiveId,
            SuperiorId = e1,
            IsActive = true,
            CreatedAt = now
        };
        db.Employees.Add(subInactive);

        var inactiveUserId = Interlocked.Add(ref seed, 10);
        db.Users.Add(new UserAccount
        {
            Id = inactiveUserId,
            EmployeeId = subInactiveId,
            Email = $"inactive_{inactiveUserId}@hrms.test",
            PasswordHash = "hash",
            IsActive = false,
            CreatedAt = now
        });

        // Course A: Retired v1 + Published v2
        var courseA = await db.Courses.FirstAsync(c => c.Id == courseAId);
        courseA.Title = "Safety Policy v2";
        courseA.Status = "Published";
        var v1 = new CourseVersion { Id = Interlocked.Add(ref seed, 1), CourseId = courseAId, VersionNo = 1, Title = "Safety Policy v1", Category = "Safety", Status = "Retired", CreatedAt = now.AddDays(-30) };
        var v2 = new CourseVersion { Id = Interlocked.Add(ref seed, 1), CourseId = courseAId, VersionNo = 2, Title = "Safety Policy v2", Category = "Safety", Status = "Published", PublishedAt = now.AddDays(-2), CreatedAt = now.AddDays(-2) };
        db.CourseVersions.AddRange(v1, v2);

        // subActive completed v1 (with cert) and is In Progress on v2
        var enrV1Done = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = c1, CourseId = courseAId, CourseVersionId = v1.Id, EmployeeId = e2, UserId = u2, Status = "Completed", ProgressPercentage = 100, CompletionDate = now.AddDays(-20), CreatedAt = now.AddDays(-25) };
        var certV1 = new CourseCertificate { Id = Interlocked.Add(ref seed, 1), CourseId = courseAId, EnrollmentId = enrV1Done.Id, EmployeeId = e2, CertificateCode = "CERT-V1-" + Interlocked.Add(ref seed, 1), IssueDate = now.AddDays(-20), CreatedAt = now.AddDays(-20) };
        var enrV2Active = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = c1, CourseId = courseAId, CourseVersionId = v2.Id, EmployeeId = e2, UserId = u2, Status = "In Progress", ProgressPercentage = 20, CreatedAt = now.AddDays(-1) };

        // subInactive has superseded incomplete v1 (should be hidden) AND active v2
        var enrInactiveV1Superseded = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = c1, CourseId = courseAId, CourseVersionId = v1.Id, EmployeeId = subInactiveId, UserId = inactiveUserId, Status = "In Progress", ProgressPercentage = 10, CreatedAt = now.AddDays(-25) };
        var enrInactiveV2 = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = c1, CourseId = courseAId, CourseVersionId = v2.Id, EmployeeId = subInactiveId, UserId = inactiveUserId, Status = "In Progress", ProgressPercentage = 0, CreatedAt = now.AddDays(-1) };

        // Course B: Upcoming (AvailableFrom = today + 10 days)
        var courseBId = Interlocked.Add(ref seed, 10);
        db.Courses.Add(new Course { Id = courseBId, CompanyId = c1, Title = "Future Course", Category = "General", Status = "Published", TargetAudienceType = "ASSIGNED_ONLY", DurationMinutes = 15, CreatedAt = now });
        var vB = new CourseVersion { Id = Interlocked.Add(ref seed, 1), CourseId = courseBId, VersionNo = 1, Title = "Future Course", Status = "Published", AvailableFrom = today.AddDays(10), CreatedAt = now };
        db.CourseVersions.Add(vB);
        var enrUpcoming = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = c1, CourseId = courseBId, CourseVersionId = vB.Id, EmployeeId = e2, UserId = u2, Status = "In Progress", ProgressPercentage = 0, DueDate = now.AddDays(-1), CreatedAt = now };

        // Course C: Window Closed (AvailableUntil = today - 2 days)
        var courseCId = Interlocked.Add(ref seed, 10);
        db.Courses.Add(new Course { Id = courseCId, CompanyId = c1, Title = "Closed Window Course", Category = "General", Status = "Published", TargetAudienceType = "ASSIGNED_ONLY", DurationMinutes = 15, CreatedAt = now });
        var vC = new CourseVersion { Id = Interlocked.Add(ref seed, 1), CourseId = courseCId, VersionNo = 1, Title = "Closed Window Course", Status = "Published", AvailableUntil = today.AddDays(-2), CreatedAt = now };
        db.CourseVersions.Add(vC);
        var enrClosed = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = c1, CourseId = courseCId, CourseVersionId = vC.Id, EmployeeId = e2, UserId = u2, Status = "In Progress", ProgressPercentage = 40, DueDate = now.AddDays(-3), CreatedAt = now };

        db.CourseEnrollments.AddRange(enrV1Done, enrV2Active, enrInactiveV1Superseded, enrInactiveV2, enrUpcoming, enrClosed);
        db.CourseCertificates.Add(certV1);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("team-training", new ModuleAccess(1, "TEAM_TRAINING", "Team Training", "team-training", "Learning", true, false, false, false, false, false)));
        var supervisor = CreatePrincipal(c1, e1, u1, "MANAGER");
        var audit = new RecordingAuditWriter();

        var model = new TeamTrainingModel(db, nav, new TestCompanyContext(c1), audit, companyTime: new TestCompanyTimeService())
        {
            PageContext = CreatePageContext(supervisor)
        };

        await model.OnGetAsync("manager", CancellationToken.None);

        var activeMember = model.TeamMembers.Single(m => m.EmployeeId == e2);
        // Course A deduplicated (1 row, not 2) + Course B + Course C = 3 total courses
        Assert.Equal(3, activeMember.Courses.Count);
        var rowA = activeMember.Courses.Single(c => c.CourseId == courseAId);
        Assert.Equal(2, rowA.VersionNo);
        Assert.Equal("Safety Policy v2", rowA.Title);
        Assert.Equal(1, rowA.PreviousCompletedVersionNo);
        Assert.Equal(certV1.Id, rowA.PreviousCompletedCertificateId);
        Assert.Equal(0, activeMember.CompletedCount);

        var rowB = activeMember.Courses.Single(c => c.CourseId == courseBId);
        Assert.True(rowB.IsUpcoming);
        Assert.False(rowB.IsActiveInProgress);
        Assert.False(rowB.IsOverdue);

        var rowC = activeMember.Courses.Single(c => c.CourseId == courseCId);
        Assert.True(rowC.IsWindowExpired);
        Assert.False(rowC.IsActiveInProgress);
        Assert.False(rowC.IsOverdue);

        var inactiveMember = model.TeamMembers.Single(m => m.EmployeeId == subInactiveId);
        Assert.False(inactiveMember.HasActiveLoginAccount);
        Assert.Equal("Account Inactive", inactiveMember.AccountIssueLabel);
        var inactiveCourse = Assert.Single(inactiveMember.Courses);
        Assert.Equal(2, inactiveCourse.VersionNo);

        // Reminders blocked for Upcoming, Window Closed, and Inactive Login Account
        await model.OnPostSendReminderAsync(e2, courseBId, CancellationToken.None, enrUpcoming.Id, "manager");
        Assert.Contains("does not open until", model.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        await model.OnPostSendReminderAsync(e2, courseCId, CancellationToken.None, enrClosed.Id, "manager");
        Assert.Contains("closed on", model.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        await model.OnPostSendReminderAsync(subInactiveId, courseAId, CancellationToken.None, enrInactiveV2.Id, "manager");
        Assert.Contains("inactive or locked", model.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await db.NotificationRecipients.Where(n => n.UserId == inactiveUserId).ToListAsync());
    }

    [Fact]
    public async Task TeamTraining_supports_pagination_status_filters_course_filter_and_preserves_state_on_reminder_redirect()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, course1Id) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var sup = await db.Employees.FirstAsync(e => e.Id == e1);
        var course2Id = Interlocked.Add(ref seed, 10);
        db.Courses.Add(new Course { Id = course2Id, CompanyId = c1, Title = "Special Leadership Module", Category = "Leadership", Status = "Published", TargetAudienceType = "ASSIGNED_ONLY", DurationMinutes = 30, CreatedAt = now });

        // Create 12 direct reports: 3 overdue, 4 in progress, 5 completed
        var overdueEmpId = 0L;
        for (var i = 1; i <= 12; i++)
        {
            var empId = Interlocked.Add(ref seed, 10);
            var userId = Interlocked.Add(ref seed, 10);
            db.Employees.Add(new Employee
            {
                Id = empId,
                CompanyId = c1,
                DepartmentId = sup.DepartmentId,
                FullName = $"Direct Report {i:D2}",
                EmployeeNo = $"DR-{i:D2}-{empId}",
                SuperiorId = e1,
                IsActive = true,
                CreatedAt = now
            });
            db.Users.Add(new UserAccount
            {
                Id = userId,
                EmployeeId = empId,
                Email = $"dr{i}_{userId}@hrms.test",
                PasswordHash = "hash",
                IsActive = true,
                CreatedAt = now
            });

            var isOverdue = i <= 3;
            var isCompleted = i >= 8;
            if (i == 1) overdueEmpId = empId;

            db.CourseEnrollments.Add(new CourseEnrollment
            {
                Id = Interlocked.Add(ref seed, 1),
                CompanyId = c1,
                CourseId = course1Id,
                EmployeeId = empId,
                UserId = userId,
                Status = isCompleted ? "Completed" : "In Progress",
                ProgressPercentage = isCompleted ? 100 : 25,
                DueDate = isOverdue ? now.AddDays(-2) : now.AddDays(10),
                CreatedAt = now
            });

            if (i is 1 or 2)
            {
                db.CourseEnrollments.Add(new CourseEnrollment
                {
                    Id = Interlocked.Add(ref seed, 1),
                    CompanyId = c1,
                    CourseId = course2Id,
                    EmployeeId = empId,
                    UserId = userId,
                    Status = "In Progress",
                    ProgressPercentage = 10,
                    CreatedAt = now
                });
            }
        }
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("team-training", new ModuleAccess(1, "TEAM_TRAINING", "Team Training", "team-training", "Learning", true, false, false, false, false, false)));
        var supervisor = CreatePrincipal(c1, e1, u1, "MANAGER");
        var audit = new RecordingAuditWriter();

        // 1. Page 1 of 2 -> 10 cards, first 3 needing attention auto-expanded, remaining 7 collapsed
        var model = new TeamTrainingModel(db, nav, new TestCompanyContext(c1), audit, companyTime: new TestCompanyTimeService())
        {
            PageContext = CreatePageContext(supervisor),
            PageNumber = 1
        };
        await model.OnGetAsync("manager", CancellationToken.None);
        Assert.Equal(12, model.TotalTeamMembers);
        Assert.Equal(12, model.TotalFilteredMembers);
        Assert.Equal(2, model.TotalPages);
        Assert.Equal(10, model.TeamMembers.Count);
        Assert.Equal(3, model.TeamMembers.Count(m => m.DefaultExpanded));
        Assert.Equal(3, model.FilterOverdueCount);
        Assert.Equal(5, model.FilterCompletedCount);

        // 2. Page 2 -> 2 cards, full-team KPI stays 12
        model.PageNumber = 2;
        await model.OnGetAsync("manager", CancellationToken.None);
        Assert.Equal(12, model.TotalTeamMembers);
        Assert.Equal(2, model.TeamMembers.Count);

        // 3. StatusFilter = "overdue" -> 3 cards, all 3 auto-expanded (<= 3 rule)
        model.PageNumber = 1;
        model.StatusFilter = "overdue";
        await model.OnGetAsync("manager", CancellationToken.None);
        Assert.Equal(3, model.TotalFilteredMembers);
        Assert.Equal(3, model.TeamMembers.Count);
        Assert.All(model.TeamMembers, m => Assert.True(m.DefaultExpanded));

        // 4. CourseFilter = course2Id -> 2 cards scoped to Course 2 only
        model.StatusFilter = null;
        model.CourseFilter = course2Id;
        await model.OnGetAsync("manager", CancellationToken.None);
        Assert.Equal(2, model.TotalFilteredMembers);
        Assert.All(model.TeamMembers, m => Assert.Single(m.Courses, c => c.CourseId == course2Id));

        // 5. Reminder POST preserves Search, StatusFilter, PageNumber, and roleDashboard in RedirectToPageResult
        var postModel = new TeamTrainingModel(db, nav, new TestCompanyContext(c1), audit, companyTime: new TestCompanyTimeService())
        {
            PageContext = CreatePageContext(supervisor),
            Search = "Direct Report",
            StatusFilter = "overdue",
            PageNumber = 2
        };
        var postRes = await postModel.OnPostSendReminderAsync(overdueEmpId, course1Id, CancellationToken.None, roleDashboard: "manager");
        var redirect = Assert.IsType<RedirectToPageResult>(postRes);
        Assert.NotNull(redirect.RouteValues);
        Assert.Equal("manager", redirect.RouteValues!["roleDashboard"]);
        Assert.Equal("Direct Report", redirect.RouteValues["Search"]);
        Assert.Equal("overdue", redirect.RouteValues["StatusFilter"]);
        Assert.Equal(2, redirect.RouteValues["PageNumber"]);
    }

    [Fact]
    public async Task TeamTraining_permissions_align_with_MyTraining_and_direct_supervisor_can_view_subordinate_certificate()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var sup = await db.Employees.FirstAsync(e => e.Id == e1);
        var sub = await db.Employees.FirstAsync(e => e.Id == e2);
        sub.CompanyId = c1;
        sub.DepartmentId = sup.DepartmentId;
        sub.SuperiorId = e1;

        var peerId = Interlocked.Add(ref seed, 10);
        var peerUserId = Interlocked.Add(ref seed, 10);
        db.Employees.Add(new Employee { Id = peerId, CompanyId = c1, DepartmentId = sup.DepartmentId, FullName = "Other Manager", EmployeeNo = "MGR-" + peerId, IsActive = true, CreatedAt = now });
        db.Users.Add(new UserAccount { Id = peerUserId, EmployeeId = peerId, Email = $"peer_{peerUserId}@hrms.test", PasswordHash = "hash", IsActive = true, CreatedAt = now });

        var enr = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = c1, CourseId = courseId, EmployeeId = e2, UserId = u2, Status = "Completed", ProgressPercentage = 100, CompletionDate = now, CreatedAt = now };
        var cert = new CourseCertificate { Id = Interlocked.Add(ref seed, 1), CourseId = courseId, EnrollmentId = enr.Id, EmployeeId = e2, CertificateCode = "CERT-SUP-" + Interlocked.Add(ref seed, 1), IssueDate = now, CreatedAt = now };
        db.CourseEnrollments.Add(enr);
        db.CourseCertificates.Add(cert);
        await db.SaveChangesAsync();

        var audit = new RecordingAuditWriter();
        var supPrincipal = CreatePrincipal(c1, e1, u1, "MANAGER");
        var peerPrincipal = CreatePrincipal(c1, peerId, peerUserId, "MANAGER");

        // 1. MyTrainingModel.IsManager is false if supervisor lacks team-training / team-training-progress / courses-training access
        var navMyOnly = new TestNavigation(("my-training", new ModuleAccess(1, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)));
        var myNoTeam = new MyTrainingModel(db, navMyOnly, new TestCompanyContext(c1), new CourseAccessService(db, navMyOnly, new TestCompanyContext(c1), audit), audit, new TestCompanyTimeService())
        {
            PageContext = CreatePageContext(supPrincipal)
        };
        await myNoTeam.OnGetAsync("employee", CancellationToken.None);
        Assert.False(myNoTeam.IsManager);

        // 2. MyTrainingModel.IsManager is true when team-training-progress is granted
        var navProgressSlug = new TestNavigation(
            ("my-training", new ModuleAccess(1, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)),
            ("team-training-progress", new ModuleAccess(2, "TEAM_TRAINING_PROGRESS", "Team Training Progress", "team-training-progress", "Learning", false, false, false, false, false, false))
        );
        var myWithProgress = new MyTrainingModel(db, navProgressSlug, new TestCompanyContext(c1), new CourseAccessService(db, navProgressSlug, new TestCompanyContext(c1), audit), audit, new TestCompanyTimeService())
        {
            PageContext = CreatePageContext(supPrincipal)
        };
        await myWithProgress.OnGetAsync("manager", CancellationToken.None);
        Assert.True(myWithProgress.IsManager);

        // 3. CertificateModel allows direct supervisor with team-training access, forbids non-supervisor peer
        var navTeam = new TestNavigation(("team-training", new ModuleAccess(1, "TEAM_TRAINING", "Team Training", "team-training", "Learning", false, false, false, false, false, false)));
        var certForSup = new CertificateModel(db, navTeam, new TestCompanyContext(c1)) { PageContext = CreatePageContext(supPrincipal) };
        var supCertRes = await certForSup.OnGetAsync(cert.Id, "manager", CancellationToken.None);
        Assert.IsType<PageResult>(supCertRes);

        var certForPeer = new CertificateModel(db, navTeam, new TestCompanyContext(c1)) { PageContext = CreatePageContext(peerPrincipal) };
        var peerCertRes = await certForPeer.OnGetAsync(cert.Id, "manager", CancellationToken.None);
        Assert.IsType<ForbidResult>(peerCertRes);

        // 4. TeamTrainingModel.CanSendReminders matches OnPostSendReminderAsync 1-for-1 (false for view-only HR, true for team-training-progress)
        var navHrViewOnly = new TestNavigation(("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", false, false, false, false, false, false)));
        var ttHrViewOnly = new TeamTrainingModel(db, navHrViewOnly, new TestCompanyContext(c1), audit, companyTime: new TestCompanyTimeService()) { PageContext = CreatePageContext(supPrincipal) };
        await ttHrViewOnly.OnGetAsync("hr", CancellationToken.None);
        Assert.False(ttHrViewOnly.CanSendReminders);

        var ttProgress = new TeamTrainingModel(db, navProgressSlug, new TestCompanyContext(c1), audit, companyTime: new TestCompanyTimeService()) { PageContext = CreatePageContext(supPrincipal) };
        await ttProgress.OnGetAsync("manager", CancellationToken.None);
        Assert.True(ttProgress.CanSendReminders);
    }

    [Fact]
    public async Task RecordsModel_export_csv_enforces_module_access_excludes_deleted_courses_and_neutralizes_formulas()
    {
        await using var db = fixture.NewContext();
        var (c1, _, e1, _, u1, _, courseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var emp = await db.Employees.FirstAsync(e => e.Id == e1);
        emp.FullName = "=CMD|' /C calc'!A0";

        // Soft-deleted course with a stale enrollment that MUST NOT leak into CSV
        var deletedCourseId = Interlocked.Add(ref seed, 10);
        db.Courses.Add(new Course
        {
            Id = deletedCourseId,
            CompanyId = c1,
            Title = "Soft Deleted Secret Course",
            Category = "Compliance",
            Status = "Published",
            DeletedAt = now.AddDays(-1),
            CreatedAt = now.AddDays(-10)
        });
        db.CourseEnrollments.AddRange(
            new CourseEnrollment
            {
                Id = Interlocked.Add(ref seed, 1),
                CompanyId = c1,
                CourseId = courseId,
                EmployeeId = e1,
                UserId = u1,
                Status = "In Progress",
                ProgressPercentage = 40,
                CreatedAt = now
            },
            new CourseEnrollment
            {
                Id = Interlocked.Add(ref seed, 1),
                CompanyId = c1,
                CourseId = deletedCourseId,
                EmployeeId = e1,
                UserId = u1,
                Status = "In Progress",
                ProgressPercentage = 10,
                CreatedAt = now
            });
        await db.SaveChangesAsync();

        var principal = CreatePrincipal(c1, e1, u1, "EMPLOYEE");

        // 1. Unauthorized employee (only my-training) gets ForbidResult on ExportCsv
        var navNoRecords = new TestNavigation(("my-training", new ModuleAccess(1, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)));
        var unauthorizedModel = new RecordsModel(db, navNoRecords, new TestCompanyContext(c1), new TestCompanyTimeService())
        {
            PageContext = CreatePageContext(principal),
            View = "learners"
        };
        Assert.IsType<ForbidResult>(await unauthorizedModel.OnGetExportCsvAsync(CancellationToken.None));

        // 2. View-only training-records user (CanExport=false) can view page (CanManage=false, CanExport=false) but gets ForbidResult on ExportCsv
        var navViewOnly = new TestNavigation(("training-records", new ModuleAccess(1, "TRAINING_RECORDS", "Training Records", "training-records", "Learning", false, false, false, false, false, false)));
        var viewOnlyModel = new RecordsModel(db, navViewOnly, new TestCompanyContext(c1), new TestCompanyTimeService())
        {
            PageContext = CreatePageContext(principal),
            View = "learners"
        };
        Assert.IsType<PageResult>(await viewOnlyModel.OnGetAsync("hr_viewer", CancellationToken.None));
        Assert.False(viewOnlyModel.CanManage);
        Assert.False(viewOnlyModel.CanExport);
        Assert.Single(viewOnlyModel.Records);
        Assert.IsType<ForbidResult>(await viewOnlyModel.OnGetExportCsvAsync(CancellationToken.None));

        // 3. Training-records user with CanExport=true can export CSV (soft-deleted courses excluded & formulas neutralized)
        var navCanExport = new TestNavigation(("training-records", new ModuleAccess(1, "TRAINING_RECORDS", "Training Records", "training-records", "Learning", false, false, false, false, true, false)));
        var exportModel = new RecordsModel(db, navCanExport, new TestCompanyContext(c1), new TestCompanyTimeService())
        {
            PageContext = CreatePageContext(principal),
            View = "learners"
        };
        Assert.IsType<PageResult>(await exportModel.OnGetAsync("hr_viewer", CancellationToken.None));
        Assert.True(exportModel.CanExport);

        var learnerCsvRes = Assert.IsType<FileContentResult>(await exportModel.OnGetExportCsvAsync(CancellationToken.None));
        var learnerCsv = Encoding.UTF8.GetString(learnerCsvRes.FileContents).Trim('\uFEFF', '\r', '\n');
        var learnerLines = learnerCsv.Split('\n');
        Assert.Equal(2, learnerLines.Length); // 1 header + 1 active enrollment (deleted course excluded!)
        Assert.DoesNotContain("Soft Deleted Secret Course", learnerCsv);
        Assert.Contains("'=CMD|", learnerCsv); // CSV formula injection neutralized

        // 4. Invalid View normalizes consistently to overview for both UI and CSV export
        exportModel.View = "invalid_view";
        var fallbackCsvRes = Assert.IsType<FileContentResult>(await exportModel.OnGetExportCsvAsync(CancellationToken.None));
        var fallbackCsv = Encoding.UTF8.GetString(fallbackCsvRes.FileContents);
        Assert.Contains("Course Title,Active Version", fallbackCsv);
    }

    [Fact]
    public async Task RecordsModel_handles_expired_certs_availability_windows_unique_staff_kpi_and_shared_visibility()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, _, u1, _, courseAId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var emp1 = await db.Employees.FirstAsync(e => e.Id == e1);
        var emp2Id = Interlocked.Add(ref seed, 10);
        db.Employees.Add(new Employee
        {
            Id = emp2Id,
            CompanyId = c1,
            DepartmentId = emp1.DepartmentId,
            FullName = "Second Active Staff",
            EmployeeNo = "EMP-ACT-" + emp2Id,
            IsActive = true,
            CreatedAt = now
        });

        // Course A: Completed with EXPIRED certificate
        var vA = new CourseVersion { Id = Interlocked.Add(ref seed, 1), CourseId = courseAId, VersionNo = 1, Title = "Course A Compliance", Status = "Published", CreatedAt = now.AddMonths(-14) };
        db.CourseVersions.Add(vA);
        var enrExp = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = c1, CourseId = courseAId, CourseVersionId = vA.Id, EmployeeId = e1, UserId = u1, Status = "Completed", ProgressPercentage = 100, CompletionDate = now.AddMonths(-13), CreatedAt = now.AddMonths(-14) };
        var certExp = new CourseCertificate { Id = Interlocked.Add(ref seed, 1), CourseId = courseAId, EnrollmentId = enrExp.Id, EmployeeId = e1, CertificateCode = "CERT-REC-EXP-" + Interlocked.Add(ref seed, 1), IssueDate = now.AddMonths(-13), ExpiryDate = now.AddDays(-3), CreatedAt = now.AddMonths(-13) };

        // Course B: Upcoming (AvailableFrom = today + 5 days)
        var courseBId = Interlocked.Add(ref seed, 10);
        db.Courses.Add(new Course { Id = courseBId, CompanyId = c1, Title = "Upcoming Course B", Status = "Published", TargetAudienceType = "ALL", CreatedAt = now });
        var vB = new CourseVersion { Id = Interlocked.Add(ref seed, 1), CourseId = courseBId, VersionNo = 1, Title = "Upcoming Course B", Status = "Published", AvailableFrom = today.AddDays(5), CreatedAt = now };
        db.CourseVersions.Add(vB);
        var enrUpcoming = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = c1, CourseId = courseBId, CourseVersionId = vB.Id, EmployeeId = e1, UserId = u1, Status = "In Progress", ProgressPercentage = 0, DueDate = now.AddDays(-1), CreatedAt = now };

        // Course C: Closed Window (AvailableUntil = today - 2 days)
        var courseCId = Interlocked.Add(ref seed, 10);
        db.Courses.Add(new Course { Id = courseCId, CompanyId = c1, Title = "Closed Window Course C", Status = "Published", TargetAudienceType = "ALL", CreatedAt = now });
        var vC = new CourseVersion { Id = Interlocked.Add(ref seed, 1), CourseId = courseCId, VersionNo = 1, Title = "Closed Window Course C", Status = "Published", AvailableUntil = today.AddDays(-2), CreatedAt = now };
        db.CourseVersions.Add(vC);
        var enrClosed = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = c1, CourseId = courseCId, CourseVersionId = vC.Id, EmployeeId = e1, UserId = u1, Status = "In Progress", ProgressPercentage = 50, DueDate = now.AddDays(-3), CreatedAt = now };

        // Shared Draft course (should NOT appear in Company 1 records) + Shared SELECTED course targeting ONLY c2 (should NOT appear in c1)
        var sharedDraftId = Interlocked.Add(ref seed, 10);
        var sharedOtherCompId = Interlocked.Add(ref seed, 10);
        db.Courses.AddRange(
            new Course { Id = sharedDraftId, CompanyId = null, Title = "Unpublished Shared Draft", Status = "Draft", AudienceScope = "ALL", CreatedAt = now },
            new Course { Id = sharedOtherCompId, CompanyId = null, Title = "Company Two Only Shared", Status = "Published", AudienceScope = "SELECTED", CreatedAt = now });
        db.CourseAudienceCompanies.Add(new CourseAudienceCompany { Id = Interlocked.Add(ref seed, 1), CourseId = sharedOtherCompId, CompanyId = c2, AllDepartments = true, CreatedAt = now });

        db.CourseEnrollments.AddRange(enrExp, enrUpcoming, enrClosed);
        db.CourseCertificates.Add(certExp);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("training-records", new ModuleAccess(1, "TRAINING_RECORDS", "Training Records", "training-records", "Learning", false, false, false, false, false, false)));
        var admin = CreatePrincipal(c1, e1, u1, "HR_MANAGER");

        var model = new RecordsModel(db, nav, new TestCompanyContext(c1), new TestCompanyTimeService())
        {
            PageContext = CreatePageContext(admin),
            View = "learners"
        };
        await model.OnGetAsync("hr_manager", CancellationToken.None);

        // Unique active staff KPI = 2 (NOT summed 2*3 = 6)
        Assert.Equal(2, model.ReportTotalEligible);
        Assert.DoesNotContain(model.CourseReports, r => r.CourseId == sharedDraftId);
        Assert.DoesNotContain(model.CourseReports, r => r.CourseId == sharedOtherCompId);

        var repA = model.CourseReports.Single(r => r.CourseId == courseAId);
        Assert.Equal(1, repA.ExpiredCertCount);
        Assert.Equal(0, repA.CompletedCount);

        var repB = model.CourseReports.Single(r => r.CourseId == courseBId);
        Assert.Equal(0, repB.InProgressCount);
        Assert.Equal(0, repB.OverdueCount);

        var repC = model.CourseReports.Single(r => r.CourseId == courseCId);
        Assert.Equal(0, repC.InProgressCount);
        Assert.Equal(0, repC.OverdueCount);

        var recA = model.Records.Single(r => r.CourseId == courseAId);
        Assert.True(recA.IsCertificateExpired);
        Assert.False(recA.IsCompletedValid);
        Assert.True(model.Records.Single(r => r.CourseId == courseBId).IsUpcoming);
        Assert.True(model.Records.Single(r => r.CourseId == courseCId).IsWindowExpired);

        // Status filter = ExpiredCert isolates Course A
        model.Status = "ExpiredCert";
        await model.OnGetAsync("hr_manager", CancellationToken.None);
        Assert.Single(model.Records, r => r.CourseId == courseAId);
        Assert.Single(model.CourseReports, r => r.CourseId == courseAId);
    }

    [Fact]
    public async Task RecordsModel_overview_filters_search_status_department_sort_and_pagination()
    {
        await using var db = fixture.NewContext();
        var (c1, _, e1, _, u1, _, baseCourseId) = await SeedEnvironmentAsync(db);
        var now = DateTimeOffset.UtcNow;

        var dept2Id = Interlocked.Add(ref seed, 10);
        db.Departments.Add(new Department { Id = dept2Id, CompanyId = c1, DepartmentCode = "FIN", DepartmentName = "Finance Ops" });

        var empFinId = Interlocked.Add(ref seed, 10);
        var userFinId = Interlocked.Add(ref seed, 10);
        db.Employees.Add(new Employee { Id = empFinId, CompanyId = c1, DepartmentId = dept2Id, FullName = "Finance Learner", EmployeeNo = "FIN-" + empFinId, IsActive = true, CreatedAt = now });
        db.Users.Add(new UserAccount { Id = userFinId, EmployeeId = empFinId, Email = $"fin_{userFinId}@hrms.test", PasswordHash = "hash", IsActive = true, CreatedAt = now });

        // Add 16 more courses (17 total -> 2 overview pages with OverviewPageSize = 15)
        long specialCourseId = 0;
        for (var i = 1; i <= 16; i++)
        {
            var cid = Interlocked.Add(ref seed, 10);
            if (i == 1) specialCourseId = cid;
            db.Courses.Add(new Course
            {
                Id = cid,
                CompanyId = c1,
                Title = i == 1 ? "SpecialAlpha Overdue Course" : $"Company Catalog Course {i:D2}",
                Category = i == 1 ? "Finance" : "General",
                Status = "Published",
                TargetAudienceType = "ALL",
                CreatedAt = now
            });
        }

        db.CourseEnrollments.Add(new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = c1,
            CourseId = specialCourseId,
            EmployeeId = empFinId,
            UserId = userFinId,
            Status = "In Progress",
            ProgressPercentage = 20,
            DueDate = now.AddDays(-4),
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("training-records", new ModuleAccess(1, "TRAINING_RECORDS", "Training Records", "training-records", "Learning", false, false, false, false, true, false)));
        var admin = CreatePrincipal(c1, e1, u1, "HR_MANAGER");

        // 1. Overview pagination: 17 courses -> page 1 has 15, page 2 has 2
        var model = new RecordsModel(db, nav, new TestCompanyContext(c1), new TestCompanyTimeService())
        {
            PageContext = CreatePageContext(admin),
            View = "overview",
            OverviewPageNumber = 1
        };
        await model.OnGetAsync("hr_manager", CancellationToken.None);
        Assert.Equal(17, model.TotalFilteredCourses);
        Assert.Equal(2, model.TotalOverviewPages);
        Assert.Equal(15, model.PagedCourseReports.Count);

        model.OverviewPageNumber = 2;
        await model.OnGetAsync("hr_manager", CancellationToken.None);
        Assert.Equal(2, model.PagedCourseReports.Count);

        // 2. Search + Status filter now apply to Course Overview AND Overview CSV!
        model.OverviewPageNumber = 1;
        model.Search = "SpecialAlpha";
        model.Status = "Overdue";
        model.DepartmentId = dept2Id;
        await model.OnGetAsync("hr_manager", CancellationToken.None);
        var matched = Assert.Single(model.PagedCourseReports);
        Assert.Equal(specialCourseId, matched.CourseId);
        Assert.Equal(1, matched.OverdueCount);
        Assert.Equal(1, model.ActiveCompanyStaffCount); // Scoped to Finance Ops dept (1 active staff)

        var csvRes = Assert.IsType<FileContentResult>(await model.OnGetExportCsvAsync(CancellationToken.None));
        var csvLines = Encoding.UTF8.GetString(csvRes.FileContents).Trim('\uFEFF', '\r', '\n').Split('\n');
        Assert.Equal(2, csvLines.Length);
        Assert.Contains("SpecialAlpha Overdue Course", csvLines[1]);
    }
    private sealed class TestCompanyTimeService : ICompanyTimeService
    {
        public Task<TimeZoneInfo> GetTimeZoneAsync(CancellationToken cancellationToken = default) => Task.FromResult(TimeZoneInfo.Utc);
        public Task<DateTimeOffset> GetNowAsync(CancellationToken cancellationToken = default) => Task.FromResult(DateTimeOffset.UtcNow);
        public Task<DateOnly> GetTodayAsync(CancellationToken cancellationToken = default) => Task.FromResult(DateOnly.FromDateTime(DateTime.UtcNow));
        public Task<DateOnly> GetTodayForCompanyAsync(long? companyId, CancellationToken cancellationToken = default) => Task.FromResult(DateOnly.FromDateTime(DateTime.UtcNow));
    }
}
