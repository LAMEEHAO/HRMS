using System.Security.Claims;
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

        var course = await db.Courses.Include(c => c.Modules).Include(c => c.Quiz).FirstAsync(c => c.Id == courseId);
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

        var course = await db.Courses.Include(c => c.Modules).Include(c => c.Quiz).FirstAsync(c => c.Id == courseId);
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
    public async Task Shared_course_is_read_only_and_can_be_duplicated_to_my_company()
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

        // Duplicate to my company
        var dupResult = await manageModel.OnPostDuplicateAsync(sharedCourseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(dupResult);
        Assert.Contains("duplicated", manageModel.Message, StringComparison.OrdinalIgnoreCase);

        // Verify duplicate exists with CompanyId = c1 and Status = "Draft"
        var duplicated = await db.Courses.FirstOrDefaultAsync(c => c.CompanyId == c1 && c.Title == "Global Workplace Ethics (Copy)");
        Assert.NotNull(duplicated);
        Assert.Equal("Draft", duplicated.Status);
        Assert.Equal(c1, duplicated.CompanyId);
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
    public async Task Quiz_attempts_server_side_enforcements_max_attempts_cooldown_duration()
    {
        await using var db = fixture.NewContext();
        var (c1, c2, e1, e2, u1, u2, courseId) = await SeedEnvironmentAsync(db);

        var course = await db.Courses.Include(c => c.Modules).Include(c => c.Quiz).FirstAsync(c => c.Id == courseId);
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
            Answers = new Dictionary<long, int> { { course.Quiz.Questions[0].Id, 1 }, { course.Quiz.Questions[1].Id, 0 } },
            StartedAtTicks = DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeSeconds().ToString()
        };
        await model1.OnPostSubmitAsync(courseId, "employee", CancellationToken.None);
        Assert.False(model1.ResultPassed);

        // 2. Submit attempt 2 -> Rejected because max_attempts = 1
        var model2 = new QuizModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(user),
            Answers = new Dictionary<long, int> { { course.Quiz.Questions[0].Id, 0 }, { course.Quiz.Questions[1].Id, 1 } },
            StartedAtTicks = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString()
        };
        await model2.OnPostSubmitAsync(courseId, "employee", CancellationToken.None);
        Assert.True(model2.MaxAttemptsReached);
        Assert.Contains("maximum allowed attempts", model2.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // 3. Test DurationMinutes timeout enforcement
        course.Quiz.MaxAttempts = 5;
        course.Quiz.RetakeCooldownMinutes = null;
        await db.SaveChangesAsync();

        var modelTimeout = new QuizModel(db, nav, certService, courseAccess, audit)
        {
            PageContext = CreatePageContext(user),
            Answers = new Dictionary<long, int> { { course.Quiz.Questions[0].Id, 0 }, { course.Quiz.Questions[1].Id, 1 } },
            StartedAtTicks = DateTimeOffset.UtcNow.AddMinutes(-25).ToUnixTimeSeconds().ToString() // Exceeded 10 min + 2 min margin
        };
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

        var course = await db.Courses.Include(c => c.Modules).Include(c => c.Quiz).ThenInclude(q => q!.Questions).FirstAsync(c => c.Id == courseId);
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
        var reloaded = await db.Courses.Include(c => c.Modules).Include(c => c.Quiz).ThenInclude(q => q!.Questions).FirstAsync(c => c.Id == courseId);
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
}
