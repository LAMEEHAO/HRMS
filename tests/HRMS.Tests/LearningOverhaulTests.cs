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

public sealed class LearningOverhaulTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long seed = 990000;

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
            => Task.FromResult(moduleSlug is not null && _map.TryGetValue(moduleSlug, out var access) ? access : null);

        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default)
            => Task.FromResult(IsSystemRoleCode(user.FindFirstValue(ClaimTypes.Role)));

        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed class TestCompanyContext(long? companyId) : ICurrentCompanyContext
    {
        public long? CompanyId => companyId;
        public long RequireCompanyId() => companyId ?? throw new InvalidOperationException("No active company");
    }

    private sealed class FixedCompanyTimeService(DateOnly today, string tzId = "Asia/Kuala_Lumpur") : ICompanyTimeService
    {
        private readonly TimeZoneInfo _zone = CompanyTimeService.Resolve(tzId);
        public Task<TimeZoneInfo> GetTimeZoneAsync(CancellationToken ct = default) => Task.FromResult(_zone);
        public Task<DateTimeOffset> GetNowAsync(CancellationToken ct = default)
            => Task.FromResult(new DateTimeOffset(today.ToDateTime(new TimeOnly(12, 0)), _zone.BaseUtcOffset));
        public Task<DateOnly> GetTodayAsync(CancellationToken ct = default) => Task.FromResult(today);
        public Task<DateOnly> GetTodayForCompanyAsync(long? companyId, CancellationToken ct = default) => Task.FromResult(today);
    }

    private sealed class RecordingAuditWriter : IHrmsAuditWriter
    {
        public List<(string EntityType, AuditAction Action, long EntityId, string Description)> Records { get; } = new();
        public void Record(string entityType, AuditAction action, long entityId, string description, object metadata)
            => Records.Add((entityType, action, entityId, description));
        public void RecordChanges(string entityType, AuditAction action, long entityId, string description, string? section, IReadOnlyList<AuditChange> changes)
            => Records.Add((entityType, action, entityId, description));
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
        var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), new ModelStateDictionary());
        return new PageContext(actionContext);
    }

    private static TestNavigation FullNav() => new(
        ("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, true, true, false)),
        ("learning-assign-users", new ModuleAccess(8, "LEARNING_ASSIGN_USERS", "Assign Users", "learning-assign-users", "Learning", true, true, true, true, false, false)),
        ("my-training", new ModuleAccess(2, "MY_TRAINING", "My Training", "my-training", "Learning", true, false, false, false, false, false)),
        ("course-catalogue", new ModuleAccess(3, "COURSE_CATALOGUE", "Catalogue", "course-catalogue", "Learning", true, false, false, false, false, false))
    );

    private async Task<(long CompanyId, long DeptId, long AdminEmpId, long AdminUserId, long Emp1Id, long User1Id, long Emp2Id, long User2Id)> SeedCompanyAndStaffAsync(HrmsDbContext db)
    {
        var baseId = Interlocked.Add(ref seed, 20);
        var now = DateTimeOffset.UtcNow;

        var comp = new Company { Id = baseId, CompanyCode = "OVH_" + baseId, CompanyName = "Overhaul Co " + baseId, Timezone = "Asia/Kuala_Lumpur", IsActive = true };
        var dept = new Department { Id = baseId, CompanyId = comp.Id, DepartmentCode = "OPS", DepartmentName = "Operations" };
        db.Companies.Add(comp);
        db.Departments.Add(dept);

        var adminEmp = new Employee { Id = baseId, CompanyId = comp.Id, DepartmentId = dept.Id, FullName = "HR Admin", EmployeeNo = "ADM_" + baseId, IsActive = true, CreatedAt = now };
        var emp1 = new Employee { Id = baseId + 1, CompanyId = comp.Id, DepartmentId = dept.Id, FullName = "Alice Learner", EmployeeNo = "AL_" + baseId, IsActive = true, CreatedAt = now };
        var emp2 = new Employee { Id = baseId + 2, CompanyId = comp.Id, DepartmentId = dept.Id, FullName = "Bob Learner", EmployeeNo = "BO_" + baseId, IsActive = true, CreatedAt = now };
        db.Employees.AddRange(adminEmp, emp1, emp2);

        var adminUser = new UserAccount { Id = baseId, EmployeeId = adminEmp.Id, Email = $"admin_{baseId}@test.local", PasswordHash = "x", IsActive = true, CreatedAt = now };
        var user1 = new UserAccount { Id = baseId + 1, EmployeeId = emp1.Id, Email = $"alice_{baseId}@test.local", PasswordHash = "x", IsActive = true, CreatedAt = now };
        var user2 = new UserAccount { Id = baseId + 2, EmployeeId = emp2.Id, Email = $"bob_{baseId}@test.local", PasswordHash = "x", IsActive = true, CreatedAt = now };
        db.Users.AddRange(adminUser, user1, user2);

        await db.SaveChangesAsync();
        return (comp.Id, dept.Id, adminEmp.Id, adminUser.Id, emp1.Id, user1.Id, emp2.Id, user2.Id);
    }

    [Fact]
    public async Task SplitAuthoring_NewCourseDefaultsToAssignedOnly_AndAssignUsersManagesLifecycle()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, emp1Id, user1Id, emp2Id, _) = await SeedCompanyAndStaffAsync(db);
        var nav = FullNav();
        var companyCtx = new TestCompanyContext(compId);
        var audit = new RecordingAuditWriter();
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");
        var learner1 = CreatePrincipal(compId, emp1Id, user1Id, "EMPLOYEE");
        var contentSvc = new CourseContentService(db);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);

        // Step 1: CourseEdit creates & publishes course without any user assignment fields
        var editModel = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc)
        {
            PageContext = CreatePageContext(admin),
            SubmitAction = "publish",
            Input = new CourseEditModel.CourseInputForm
            {
                Title = "Split Course " + compId,
                Category = "Compliance",
                DurationMinutes = 20,
                Modules = [new() { Title = "Mod 1", DurationMinutes = 10, BlockType = "Markdown", Content = "Hello" }]
            }
        };

        var createRes = await editModel.OnPostAsync("hr_manager", CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(createRes);

        var course = await db.Courses.Include(c => c.Versions).FirstAsync(c => c.Title == "Split Course " + compId);
        Assert.Equal("ASSIGNED_ONLY", course.TargetAudienceType);
        Assert.False(course.AutoEnroll);
        Assert.Equal("Published", course.Status);
        var v1 = Assert.Single(course.Versions);
        Assert.Equal(1, v1.VersionNo);
        Assert.Equal("Published", v1.Status);

        // Unassigned learner does NOT see ASSIGNED_ONLY course in Catalogue
        var catalog = new CatalogModel(db, nav, companyCtx, courseAccess, audit) { PageContext = CreatePageContext(learner1) };
        await catalog.OnGetAsync("employee", null, null, CancellationToken.None);
        Assert.DoesNotContain(catalog.CatalogCourses, c => c.Id == course.Id);

        // Step 2: Dedicated AssignUsers page assigns Emp 1
        var assignModel = new AssignUsersModel(db, nav, companyCtx, courseAccess, audit, versionSvc) { PageContext = CreatePageContext(admin) };
        await assignModel.OnPostAssignAsync(course.Id, [emp1Id], 14, null, "hr_manager", CancellationToken.None);

        var enr = await db.CourseEnrollments.SingleAsync(e => e.CourseId == course.Id && e.EmployeeId == emp1Id);
        Assert.Equal(v1.Id, enr.CourseVersionId);
        Assert.False(enr.RemovedByHr);

        // Learner sees course in My Training
        var myTr = new MyTrainingModel(db, nav, companyCtx, courseAccess, audit) { PageContext = CreatePageContext(learner1) };
        await myTr.OnGetAsync("employee", CancellationToken.None);
        Assert.Contains(myTr.InProgress, x => x.CourseId == course.Id);

        // Unassign incomplete learner
        await assignModel.OnPostUnassignAsync(course.Id, enr.Id, "hr_manager", CancellationToken.None);
        var unassigned = await db.CourseEnrollments.AsNoTracking().SingleAsync(e => e.Id == enr.Id);
        Assert.True(unassigned.RemovedByHr);

        myTr = new MyTrainingModel(db, nav, companyCtx, courseAccess, audit) { PageContext = CreatePageContext(learner1) };
        await myTr.OnGetAsync("employee", CancellationToken.None);
        Assert.DoesNotContain(myTr.InProgress, x => x.CourseId == course.Id);

        // Re-assign reactivates removed enrollment
        await assignModel.OnPostAssignAsync(course.Id, [emp1Id], null, null, "hr_manager", CancellationToken.None);
        var reactivated = await db.CourseEnrollments.AsNoTracking().SingleAsync(e => e.Id == enr.Id);
        Assert.False(reactivated.RemovedByHr);

        // Complete Emp1 enrollment and verify Completed cannot be unassigned
        reactivated = await db.CourseEnrollments.SingleAsync(e => e.Id == enr.Id);
        reactivated.Status = "Completed";
        reactivated.ProgressPercentage = 100;
        await db.SaveChangesAsync();

        await assignModel.OnPostUnassignAsync(course.Id, enr.Id, "hr_manager", CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(assignModel.ErrorMessage));
        var stillCompleted = await db.CourseEnrollments.AsNoTracking().SingleAsync(e => e.Id == enr.Id);
        Assert.False(stillCompleted.RemovedByHr);

        // Update visibility to ALL opens Catalogue to Emp2 (who is unassigned)
        var learner2 = CreatePrincipal(compId, emp2Id, 0, "EMPLOYEE");
        await assignModel.OnPostUpdateAudienceRulesAsync(course.Id, "ALL", [], false, null, "hr_manager", CancellationToken.None);
        var catalog2 = new CatalogModel(db, nav, companyCtx, courseAccess, audit) { PageContext = CreatePageContext(learner2) };
        await catalog2.OnGetAsync("employee", null, null, CancellationToken.None);
        Assert.Contains(catalog2.CatalogCourses, c => c.Id == course.Id);
    }

    [Fact]
    public async Task QuizShuffleAndSubsetDraw_DrawsSubset_PersistsPerAttempt_AndGradesByCanonicalOptionIndex()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, emp1Id, user1Id, emp2Id, user2Id) = await SeedCompanyAndStaffAsync(db);
        var nav = FullNav();
        var companyCtx = new TestCompanyContext(compId);
        var audit = new RecordingAuditWriter();
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");
        var learner1 = CreatePrincipal(compId, emp1Id, user1Id, "EMPLOYEE");
        var learner2 = CreatePrincipal(compId, emp2Id, user2Id, "EMPLOYEE");
        var contentSvc = new CourseContentService(db);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);
        var certSvc = new CourseCertificateService(db);

        // Build 20-question bank drawing 5 randomized questions with shuffled options
        var questions = Enumerable.Range(1, 20).Select(i => new CourseEditModel.QuestionInput
        {
            QuestionText = $"Bank Question {i}?",
            CorrectOptionIndex = i % 4,
            Option0 = $"Q{i}-Opt0",
            Option1 = $"Q{i}-Opt1",
            Option2 = $"Q{i}-Opt2",
            Option3 = $"Q{i}-Opt3"
        }).ToList();

        // Validate CourseContentService rejects draw > bank size
        var tooManyErrs = contentSvc.ValidateContent(
            [new(null, "M1", 10, "Markdown", "Body")],
            new QuizContentInput
            {
                EnableQuiz = true,
                QuizTitle = "Q",
                QuizPassingScore = 80,
                QuizDurationMinutes = 15,
                QuestionsToDraw = 25,
                Questions = questions.Select(q => new QuestionContentInput(null, q.QuestionText, q.CorrectOptionIndex, q.Option0, q.Option1, q.Option2, q.Option3)).ToList()
            });
        Assert.NotEmpty(tooManyErrs);

        var zeroErrs = contentSvc.ValidateContent(
            [new(null, "M1", 10, "Markdown", "Body")],
            new QuizContentInput { EnableQuiz = true, QuizTitle = "Q", QuestionsToDraw = 0, Questions = [new(null, "Q1", 0, "A", "B")] });
        Assert.NotEmpty(zeroErrs);

        var editModel = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc)
        {
            PageContext = CreatePageContext(admin),
            SubmitAction = "publish",
            Input = new CourseEditModel.CourseInputForm
            {
                Title = "Banked Quiz Course " + compId,
                DurationMinutes = 30,
                Modules = [new() { Title = "M1", DurationMinutes = 10, BlockType = "Markdown", Content = "Read me" }],
                EnableQuiz = true,
                QuizTitle = "Randomized Quiz",
                QuizPassingScore = 80,
                QuizDurationMinutes = 20,
                QuizQuestionsToDraw = 5,
                QuizShuffleQuestions = true,
                QuizShuffleOptions = true,
                QuizQuestions = questions
            }
        };
        await editModel.OnPostAsync("hr_manager", CancellationToken.None);

        var course = await db.Courses.Include(c => c.Versions).FirstAsync(c => c.Title == "Banked Quiz Course " + compId);
        var v1 = course.Versions.Single();
        var mod = await db.CourseModules.FirstAsync(m => m.CourseVersionId == v1.Id && m.DeletedAt == null);
        var quiz = await db.CourseQuizzes.Include(q => q.Questions).FirstAsync(q => q.CourseVersionId == v1.Id && q.DeletedAt == null);
        Assert.Equal(5, quiz.QuestionsToDraw);
        Assert.True(quiz.ShuffleQuestions);
        Assert.True(quiz.ShuffleOptions);

        // Assign both Emp1 & Emp2 and complete Module 1 so Quiz unlocks
        await courseAccess.AssignEmployeesAsync(course.Id, [emp1Id, emp2Id], admin, v1.Id);
        foreach (var eid in new[] { emp1Id, emp2Id })
        {
            var enr = await db.CourseEnrollments.SingleAsync(e => e.CourseId == course.Id && e.EmployeeId == eid);
            db.CourseEnrollmentProgress.Add(new CourseEnrollmentProgress { EnrollmentId = enr.Id, ModuleId = mod.Id, CompletedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow });
        }
        await db.SaveChangesAsync();

        // Learner 1 & Learner 2 open Quiz simultaneously
        var quizPage1 = new QuizModel(db, nav, certSvc, courseAccess, audit) { PageContext = CreatePageContext(learner1) };
        await quizPage1.OnGetAsync(course.Id, "employee", CancellationToken.None);

        var quizPage2 = new QuizModel(db, nav, certSvc, courseAccess, audit) { PageContext = CreatePageContext(learner2) };
        await quizPage2.OnGetAsync(course.Id, "employee", CancellationToken.None);

        Assert.Equal(5, quizPage1.RenderedQuestions.Count);
        Assert.Equal(5, quizPage2.RenderedQuestions.Count);
        Assert.All(quizPage1.RenderedQuestions, rq => Assert.Equal(4, rq.Options.Count));

        // Verify persisted JSON survives page refresh identically for Learner 1
        var quizPage1Refresh = new QuizModel(db, nav, certSvc, courseAccess, audit) { PageContext = CreatePageContext(learner1) };
        await quizPage1Refresh.OnGetAsync(course.Id, "employee", CancellationToken.None);
        Assert.Equal(quizPage1.RenderedQuestions.Select(q => q.QuestionId), quizPage1Refresh.RenderedQuestions.Select(q => q.QuestionId));
        Assert.Equal(
            quizPage1.RenderedQuestions.SelectMany(q => q.Options.Select(o => o.OptionIndex)),
            quizPage1Refresh.RenderedQuestions.SelectMany(q => q.Options.Select(o => o.OptionIndex)));

        // Submit Learner 1: answer 4 right (80%), 1 wrong -> passes out of 5 drawn (not 20!)
        var qCorrectMap = quiz.Questions.ToDictionary(q => q.Id, q => q.CorrectOptionIndex);
        var answers = new Dictionary<long, int>();
        for (var i = 0; i < quizPage1.RenderedQuestions.Count; i++)
        {
            var rq = quizPage1.RenderedQuestions[i];
            var trueCorrect = qCorrectMap[rq.QuestionId];
            answers[rq.QuestionId] = i < 4 ? trueCorrect : (trueCorrect + 1) % 4;
        }

        var submitPage = new QuizModel(db, nav, certSvc, courseAccess, audit)
        {
            PageContext = CreatePageContext(learner1),
            Answers = answers,
            EnrollmentId = quizPage1.EnrollmentId
        };
        await submitPage.OnPostSubmitAsync(course.Id, "employee", CancellationToken.None);

        Assert.True(submitPage.ShowResult);
        Assert.True(submitPage.ResultPassed);
        Assert.Equal(80, submitPage.ResultScore);
        Assert.Equal(4, submitPage.ResultCorrectCount);
        Assert.Equal(5, submitPage.ResultTotalQuestions);
    }

    [Fact]
    public async Task CourseVersioning_LocksPublishedContent_CopiesDraft_RetiresOld_AndCreatesSeparateV2Enrollment()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, emp1Id, user1Id, emp2Id, user2Id) = await SeedCompanyAndStaffAsync(db);
        var nav = FullNav();
        var companyCtx = new TestCompanyContext(compId);
        var audit = new RecordingAuditWriter();
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");
        var learner1 = CreatePrincipal(compId, emp1Id, user1Id, "EMPLOYEE");
        var contentSvc = new CourseContentService(db);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);

        // Publish v1
        var editV1 = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc)
        {
            PageContext = CreatePageContext(admin),
            SubmitAction = "publish",
            Input = new CourseEditModel.CourseInputForm
            {
                Title = "Versioned Policy " + compId,
                DurationMinutes = 15,
                Modules = [new() { Title = "V1 Module", DurationMinutes = 15, BlockType = "Markdown", Content = "V1 Content" }],
                EnableQuiz = true,
                QuizTitle = "V1 Quiz",
                QuizPassingScore = 70,
                QuizDurationMinutes = 10,
                QuizQuestionsToDraw = 1,
                QuizQuestions =
                [
                    new() { QuestionText = "V1 Q1", CorrectOptionIndex = 0, Option0 = "Yes", Option1 = "No" },
                    new() { QuestionText = "V1 Q2", CorrectOptionIndex = 1, Option0 = "No", Option1 = "Yes" }
                ]
            }
        };
        await editV1.OnPostAsync("hr_manager", CancellationToken.None);

        var course = await db.Courses.Include(c => c.Versions).FirstAsync(c => c.Title == "Versioned Policy " + compId);
        var v1 = course.Versions.Single();

        // Enroll Emp1 (Completed v1) & Emp2 (In Progress v1)
        await courseAccess.AssignEmployeesAsync(course.Id, [emp1Id, emp2Id], admin, v1.Id);
        var enr1 = await db.CourseEnrollments.SingleAsync(e => e.CourseId == course.Id && e.EmployeeId == emp1Id);
        enr1.Status = "Completed";
        enr1.ProgressPercentage = 100;
        enr1.CompletionDate = DateTimeOffset.UtcNow.AddDays(-2);
        await db.SaveChangesAsync();

        // Editing Published v1 via CourseEditModel allows Title + Availability dates update while leaving modules/quiz locked
        var editPublishedDates = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc)
        {
            PageContext = CreatePageContext(admin),
            CourseId = course.Id,
            VersionId = v1.Id,
            Input = new CourseEditModel.CourseInputForm
            {
                Title = "Versioned Policy Updated Title " + compId,
                DurationMinutes = 15,
                AvailableUntil = new DateOnly(2029, 12, 31)
            }
        };
        await editPublishedDates.OnPostAsync("hr_manager", CancellationToken.None);
        var v1Reloaded = await db.CourseVersions.AsNoTracking().Include(v => v.Modules).FirstAsync(v => v.Id == v1.Id);
        Assert.Equal(new DateOnly(2029, 12, 31), v1Reloaded.AvailableUntil);
        Assert.Single(v1Reloaded.Modules, m => m.DeletedAt == null);

        // Create Draft v2 copied from v1
        var createV2 = await versionSvc.CreateNewVersionFromAsync(course.Id, v1.Id, admin, "2027 refresh");
        Assert.True(createV2.Succeeded);
        var v2Id = createV2.VersionId!.Value;

        // Second concurrent Draft blocked by 1-draft guard
        var secondDraft = await versionSvc.CreateNewVersionFromAsync(course.Id, v1.Id, admin, "Duplicate");
        Assert.False(secondDraft.Succeeded);
        Assert.Equal(v2Id, secondDraft.ExistingDraftVersionId);

        // Verify Quiz settings & modules copied onto Draft v2
        var (_, v2LoadedQuiz) = await contentSvc.LoadVersionContentAsync(course.Id, v2Id);
        Assert.True(v2LoadedQuiz.EnableQuiz);
        Assert.Equal(1, v2LoadedQuiz.QuestionsToDraw);
        Assert.Equal(2, v2LoadedQuiz.Questions.Count);

        // Publish v2 -> v1 becomes Retired, v2 becomes Published
        var pubV2 = await versionSvc.PublishVersionAsync(course.Id, v2Id, admin);
        Assert.True(pubV2.Succeeded);
        Assert.Equal("Retired", (await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == v1.Id)).Status);
        Assert.Equal("Published", (await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == v2Id)).Status);

        // Assign Emp1 (who completed v1) to v2 -> separate enrollment row, both coexisting cleanly
        var assignV2Res = await courseAccess.AssignEmployeesAsync(course.Id, [emp1Id], admin, v2Id);
        Assert.True(assignV2Res.Succeeded);
        Assert.Equal(1, assignV2Res.AssignedCount);

        var emp1Enrollments = await db.CourseEnrollments.AsNoTracking()
            .Where(e => e.CourseId == course.Id && e.EmployeeId == emp1Id && e.DeletedAt == null)
            .ToListAsync();
        Assert.Equal(2, emp1Enrollments.Count);

        // MyTraining & Catalog MUST NOT crash on 2 enrollment rows for the same (Employee, Course)
        var myTr = new MyTrainingModel(db, nav, companyCtx, courseAccess, audit) { PageContext = CreatePageContext(learner1) };
        await myTr.OnGetAsync("employee", CancellationToken.None);
        Assert.Contains(myTr.Completed, x => x.CourseId == course.Id && x.VersionNo == 1);
        Assert.Contains(myTr.InProgress, x => x.CourseId == course.Id && x.VersionNo == 2);

        var catalog = new CatalogModel(db, nav, companyCtx, courseAccess, audit) { PageContext = CreatePageContext(learner1) };
        await catalog.OnGetAsync("employee", null, null, CancellationToken.None);

        // Migrate In-Progress Emp2 from v1 -> v2 while Emp1 Completed v1 remains untouched
        var moveRes = await versionSvc.MoveInProgressLearnersToLatestVersionAsync(course.Id, admin);
        Assert.True(moveRes.Succeeded);
        Assert.Equal(1, moveRes.MovedCount);

        var enr1After = await db.CourseEnrollments.AsNoTracking().FirstAsync(e => e.Id == enr1.Id);
        Assert.Equal("Completed", enr1After.Status);
        Assert.Equal(v1.Id, enr1After.CourseVersionId);

        var enr2After = await db.CourseEnrollments.AsNoTracking().FirstAsync(e => e.CourseId == course.Id && e.EmployeeId == emp2Id);
        Assert.Equal(v2Id, enr2After.CourseVersionId);
        Assert.Equal(0, enr2After.ProgressPercentage);
    }

    [Fact]
    public async Task AvailabilityDates_UpcomingPreAssignLocked_ExpiredHardLockedExceptCompleted_AndDueDateClamped()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, emp1Id, user1Id, emp2Id, user2Id) = await SeedCompanyAndStaffAsync(db);
        var nav = FullNav();
        var companyCtx = new TestCompanyContext(compId);
        var audit = new RecordingAuditWriter();
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");
        var learner1 = CreatePrincipal(compId, emp1Id, user1Id, "EMPLOYEE");
        var learner2 = CreatePrincipal(compId, emp2Id, user2Id, "EMPLOYEE");

        var today = new DateOnly(2027, 6, 15);
        var fixedTime = new FixedCompanyTimeService(today);
        var contentSvc = new CourseContentService(db);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit, companyTime: fixedTime);
        var certSvc = new CourseCertificateService(db);

        // 1. Scheduled course: AvailableFrom = 2027-07-01 (future)
        var createSched = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc, fixedTime)
        {
            PageContext = CreatePageContext(admin),
            SubmitAction = "publish",
            Input = new CourseEditModel.CourseInputForm
            {
                Title = "Scheduled Course " + compId,
                DurationMinutes = 10,
                AvailableFrom = new DateOnly(2027, 7, 1),
                AvailableUntil = new DateOnly(2027, 7, 15),
                Modules = [new() { Title = "M1", DurationMinutes = 10, BlockType = "Markdown", Content = "Early preview" }]
            }
        };
        await createSched.OnPostAsync("hr_manager", CancellationToken.None);

        var schedCourse = await db.Courses.Include(c => c.Versions).FirstAsync(c => c.Title == "Scheduled Course " + compId);
        schedCourse.TargetAudienceType = "ALL"; // Even if open catalogue, Scheduled course stays hidden before Start Date
        await db.SaveChangesAsync();
        var schedV1 = schedCourse.Versions.Single();
        var schedMod = await db.CourseModules.FirstAsync(m => m.CourseVersionId == schedV1.Id && m.DeletedAt == null);

        var catalogUnassigned = new CatalogModel(db, nav, companyCtx, courseAccess, audit, fixedTime) { PageContext = CreatePageContext(learner2) };
        await catalogUnassigned.OnGetAsync("employee", null, null, CancellationToken.None);
        Assert.DoesNotContain(catalogUnassigned.CatalogCourses, c => c.Id == schedCourse.Id);

        // Early HR pre-assignment succeeds & caps DueDate to 2027-07-15 if DueDays=60
        var preAssign = await courseAccess.AssignEmployeesAsync(schedCourse.Id, [emp1Id], admin, schedV1.Id, dueDaysOverride: 60);
        Assert.True(preAssign.Succeeded);
        var schedEnr = await db.CourseEnrollments.SingleAsync(e => e.CourseId == schedCourse.Id && e.EmployeeId == emp1Id);
        var zone = CompanyTimeService.Resolve("Asia/Kuala_Lumpur");
        Assert.Equal(CourseVersionService.ToEndOfDayUtc(new DateOnly(2027, 7, 15), zone), schedEnr.DueDate);

        // MyTraining shows Upcoming lock; Player locks & blocks completion
        var myTr = new MyTrainingModel(db, nav, companyCtx, courseAccess, audit, fixedTime) { PageContext = CreatePageContext(learner1) };
        await myTr.OnGetAsync("employee", CancellationToken.None);
        var schedCard = myTr.InProgress.Single(x => x.CourseId == schedCourse.Id);
        Assert.True(schedCard.IsUpcoming);

        var player = new PlayerModel(db, nav, certSvc, courseAccess, audit) { PageContext = CreatePageContext(learner1), EnrollmentId = schedEnr.Id };
        await player.OnGetAsync(schedCourse.Id, schedMod.Id, "employee", CancellationToken.None);
        Assert.True(player.IsLockedByAvailability);
        Assert.True(player.IsUpcomingLock);

        await player.OnPostCompleteAsync(schedCourse.Id, schedMod.Id, "employee", CancellationToken.None);
        Assert.Empty(await db.CourseEnrollmentProgress.Where(p => p.EnrollmentId == schedEnr.Id).ToListAsync());

        // 2. Expired course: AvailableUntil = 2027-06-10 (past)
        var createExp = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc, fixedTime)
        {
            PageContext = CreatePageContext(admin),
            SubmitAction = "publish",
            Input = new CourseEditModel.CourseInputForm
            {
                Title = "Expired Course " + compId,
                DurationMinutes = 10,
                AvailableUntil = new DateOnly(2027, 6, 20), // Publish while briefly open so we can enroll both
                Modules = [new() { Title = "M1", DurationMinutes = 10, BlockType = "Markdown", Content = "Content" }],
                EnableQuiz = true,
                QuizTitle = "Quiz",
                QuizPassingScore = 80,
                QuizDurationMinutes = 10,
                QuizQuestions = [new() { QuestionText = "Q1?", CorrectOptionIndex = 0, Option0 = "Yes", Option1 = "No" }]
            }
        };
        await createExp.OnPostAsync("hr_manager", CancellationToken.None);
        var expCourse = await db.Courses.Include(c => c.Versions).FirstAsync(c => c.Title == "Expired Course " + compId);
        var expV1 = expCourse.Versions.Single();
        var expMod = await db.CourseModules.FirstAsync(m => m.CourseVersionId == expV1.Id && m.DeletedAt == null);

        await courseAccess.AssignEmployeesAsync(expCourse.Id, [emp1Id], admin, expV1.Id);
        var enrExpIncomplete = await db.CourseEnrollments.SingleAsync(e => e.CourseId == expCourse.Id && e.EmployeeId == emp1Id);
        db.CourseEnrollmentProgress.Add(new CourseEnrollmentProgress { EnrollmentId = enrExpIncomplete.Id, ModuleId = expMod.Id, CompletedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        // Emp2 completed before expiry
        var completedBeforeExpiry = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = compId,
            CourseId = expCourse.Id,
            CourseVersionId = expV1.Id,
            EmployeeId = emp2Id,
            UserId = user2Id,
            Status = "Completed",
            ProgressPercentage = 100,
            CompletionDate = DateTimeOffset.UtcNow.AddDays(-10),
            QuizScore = 100,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-10)
        };
        db.CourseEnrollments.Add(completedBeforeExpiry);
        await db.SaveChangesAsync();

        // Move AvailableUntil into the past (2027-06-10)
        await versionSvc.UpdateAvailabilityDatesAsync(expCourse.Id, expV1.Id, null, new DateOnly(2027, 6, 10), admin);

        // Assigning new employee to Expired version is blocked
        var emp3Id = Interlocked.Add(ref seed, 50);
        var emp3 = new Employee { Id = emp3Id, CompanyId = compId, DepartmentId = (await db.Departments.FirstAsync(d => d.CompanyId == compId)).Id, FullName = "Late Emp", EmployeeNo = "L_" + emp3Id, IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Employees.Add(emp3);
        await db.SaveChangesAsync();
        var assignExpired = await courseAccess.AssignEmployeesAsync(expCourse.Id, [emp3.Id], admin, expV1.Id);
        Assert.False(assignExpired.Succeeded);

        // Incomplete learner hard-locked in Player and Quiz
        var playerExp = new PlayerModel(db, nav, certSvc, courseAccess, audit) { PageContext = CreatePageContext(learner1), EnrollmentId = enrExpIncomplete.Id };
        await playerExp.OnGetAsync(expCourse.Id, expMod.Id, "employee", CancellationToken.None);
        Assert.True(playerExp.IsLockedByAvailability);
        Assert.True(playerExp.IsExpiredLock);

        var quizExp = new QuizModel(db, nav, certSvc, courseAccess, audit) { PageContext = CreatePageContext(learner1), EnrollmentId = enrExpIncomplete.Id };
        await quizExp.OnGetAsync(expCourse.Id, "employee", CancellationToken.None);
        Assert.True(quizExp.IsLockedByAvailability);
        Assert.True(quizExp.IsExpiredLock);

        // Completed learner retains access (not locked)
        var playerCompleted = new PlayerModel(db, nav, certSvc, courseAccess, audit) { PageContext = CreatePageContext(learner2), EnrollmentId = completedBeforeExpiry.Id };
        await playerCompleted.OnGetAsync(expCourse.Id, expMod.Id, "employee", CancellationToken.None);
        Assert.False(playerCompleted.IsLockedByAvailability);
    }

    [Fact]
    public async Task EstimatedDuration_AutoCalculatesFromModules_OnSaveAndVersionPublish()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, _, _, _, _) = await SeedCompanyAndStaffAsync(db);
        var nav = FullNav();
        var companyCtx = new TestCompanyContext(compId);
        var audit = new RecordingAuditWriter();
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");
        var contentSvc = new CourseContentService(db);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc);

        // Even if Input.DurationMinutes is passed as 60, server calculates 15 + 25 = 40 from modules
        var editCreate = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc)
        {
            PageContext = CreatePageContext(admin),
            SubmitAction = "publish",
            Input = new CourseEditModel.CourseInputForm
            {
                Title = "Auto Duration Course " + compId,
                DurationMinutes = 60,
                Modules =
                [
                    new() { Title = "Module A", DurationMinutes = 15, BlockType = "Markdown", Content = "A" },
                    new() { Title = "Module B", DurationMinutes = 25, BlockType = "Markdown", Content = "B" }
                ]
            }
        };
        await editCreate.OnPostAsync("hr_manager", CancellationToken.None);

        var course = await db.Courses.Include(c => c.Versions).FirstAsync(c => c.Title == "Auto Duration Course " + compId);
        Assert.Equal(40, course.DurationMinutes);
        var v1 = course.Versions.Single();

        // Create Draft v2 with different module durations (12 + 18 + 20 = 50)
        var v2Res = await versionSvc.CreateNewVersionFromAsync(course.Id, v1.Id, admin, "v2 durations");
        Assert.True(v2Res.Succeeded);
        var v2Id = v2Res.VersionId!.Value;

        var editV2 = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc)
        {
            PageContext = CreatePageContext(admin),
            CourseId = course.Id,
            VersionId = v2Id,
            SubmitAction = "publish",
            Input = new CourseEditModel.CourseInputForm
            {
                Title = course.Title,
                DurationMinutes = 999,
                Modules =
                [
                    new() { Title = "M1", DurationMinutes = 12, BlockType = "Markdown", Content = "1" },
                    new() { Title = "M2", DurationMinutes = 18, BlockType = "Markdown", Content = "2" },
                    new() { Title = "M3", DurationMinutes = 20, BlockType = "Markdown", Content = "3" }
                ]
            }
        };
        await editV2.OnPostAsync("hr_manager", CancellationToken.None);

        var updated = await db.Courses.AsNoTracking().FirstAsync(c => c.Id == course.Id);
        Assert.Equal(50, updated.DurationMinutes);

        // OnGetAsync loads summed module duration into Input.DurationMinutes
        var reloadGet = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc) { PageContext = CreatePageContext(admin), VersionId = v2Id };
        await reloadGet.OnGetAsync(course.Id, "hr_manager", CancellationToken.None);
        Assert.Equal(50, reloadGet.Input.DurationMinutes);
    }

    [Fact]
    public async Task Manage_SearchAndStatusFilter_FiltersCoursesWhilePreservingKpiTotals()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, _, _, _, _) = await SeedCompanyAndStaffAsync(db);
        var nav = FullNav();
        var companyCtx = new TestCompanyContext(compId);
        var audit = new RecordingAuditWriter();
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");
        var today = new DateOnly(2027, 6, 15);
        var fixedTime = new FixedCompanyTimeService(today);
        var contentSvc = new CourseContentService(db);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit, companyTime: fixedTime);

        var now = DateTimeOffset.UtcNow;
        var cPub = new Course { Id = Interlocked.Add(ref seed, 10), CompanyId = compId, Title = "Workplace Safety Essentials", Category = "Safety", Status = "Published", CreatedAt = now };
        var cSched = new Course { Id = Interlocked.Add(ref seed, 10), CompanyId = compId, Title = "Future AI Policy", Category = "Tech", Status = "Published", CreatedAt = now };
        var cExp = new Course { Id = Interlocked.Add(ref seed, 10), CompanyId = compId, Title = "Archive Legacy Handbook", Category = "Compliance", Status = "Published", CreatedAt = now };
        var cDraft = new Course { Id = Interlocked.Add(ref seed, 10), CompanyId = compId, Title = "Draft Onboarding 2028", Category = "HR", Status = "Draft", CreatedAt = now };
        db.Courses.AddRange(cPub, cSched, cExp, cDraft);
        db.CourseVersions.AddRange(
            new CourseVersion { Id = Interlocked.Add(ref seed, 10), CourseId = cPub.Id, VersionNo = 1, Status = "Published", CreatedAt = now },
            new CourseVersion { Id = Interlocked.Add(ref seed, 10), CourseId = cSched.Id, VersionNo = 1, Status = "Published", AvailableFrom = new DateOnly(2027, 7, 1), CreatedAt = now },
            new CourseVersion { Id = Interlocked.Add(ref seed, 10), CourseId = cExp.Id, VersionNo = 1, Status = "Published", AvailableUntil = new DateOnly(2027, 6, 1), CreatedAt = now },
            new CourseVersion { Id = Interlocked.Add(ref seed, 10), CourseId = cDraft.Id, VersionNo = 1, Status = "Draft", CreatedAt = now }
        );
        await db.SaveChangesAsync();

        // 1. Text search by title preserves full company KPI totals
        var manageSearch = new ManageModel(db, nav, companyCtx, audit, courseAccess, versionSvc, fixedTime) { PageContext = CreatePageContext(admin) };
        await manageSearch.OnGetAsync("hr_manager", "courses", null, null, "Safety", CancellationToken.None);
        Assert.Equal(4, manageSearch.TotalCourses);
        Assert.Equal(3, manageSearch.PublishedCourses);
        Assert.Equal(1, manageSearch.DraftCourses);
        Assert.Single(manageSearch.AdminCourses);
        Assert.Equal(cPub.Id, manageSearch.AdminCourses[0].Id);

        // 2. Status filters work for Draft, Scheduled, Expired, and Published
        var manageDraft = new ManageModel(db, nav, companyCtx, audit, courseAccess, versionSvc, fixedTime) { PageContext = CreatePageContext(admin) };
        await manageDraft.OnGetAsync("hr_manager", "courses", null, "Draft", null, CancellationToken.None);
        Assert.Single(manageDraft.AdminCourses);
        Assert.Equal(cDraft.Id, manageDraft.AdminCourses[0].Id);
        Assert.Equal(4, manageDraft.TotalCourses);

        var manageSched = new ManageModel(db, nav, companyCtx, audit, courseAccess, versionSvc, fixedTime) { PageContext = CreatePageContext(admin) };
        await manageSched.OnGetAsync("hr_manager", "courses", null, "Scheduled", null, CancellationToken.None);
        Assert.Single(manageSched.AdminCourses);
        Assert.Equal(cSched.Id, manageSched.AdminCourses[0].Id);

        var manageExp = new ManageModel(db, nav, companyCtx, audit, courseAccess, versionSvc, fixedTime) { PageContext = CreatePageContext(admin) };
        await manageExp.OnGetAsync("hr_manager", "courses", null, "Expired", null, CancellationToken.None);
        Assert.Single(manageExp.AdminCourses);
        Assert.Equal(cExp.Id, manageExp.AdminCourses[0].Id);
    }

    [Fact]
    public async Task AssignUsers_EnforcesDedicatedModuleAccessRights_IndependentlyFromCourseManagement()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, emp1Id, user1Id, _, _) = await SeedCompanyAndStaffAsync(db);
        var companyCtx = new TestCompanyContext(compId);
        var audit = new RecordingAuditWriter();
        var principal = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_OFFICER");

        var now = DateTimeOffset.UtcNow;
        var course = new Course { Id = Interlocked.Add(ref seed, 10), CompanyId = compId, Title = "Access Rights Course", Status = "Published", CreatedAt = now };
        db.Courses.Add(course);
        var v1 = new CourseVersion { Id = Interlocked.Add(ref seed, 10), CourseId = course.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        // 1. User group with ONLY courses-training (no learning-assign-users) is forbidden on AssignUsers
        var coursesOnlyNav = new TestNavigation(
            ("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, true, false, false))
        );
        var coursesOnlyAccess = new CourseAccessService(db, coursesOnlyNav, companyCtx, audit);
        var noAssignModel = new AssignUsersModel(db, coursesOnlyNav, companyCtx, coursesOnlyAccess, audit) { PageContext = CreatePageContext(principal) };
        Assert.IsType<ForbidResult>(await noAssignModel.OnGetAsync(course.Id, null, null, "hr_officer", CancellationToken.None));

        // 2. User group with learning-assign-users View-only can load GET, but cannot Assign/Edit/Unassign
        var viewOnlyNav = new TestNavigation(
            ("learning-assign-users", new ModuleAccess(8, "LEARNING_ASSIGN_USERS", "Assign Users", "learning-assign-users", "Learning", false, false, false, false, false, false))
        );
        var viewOnlyAccess = new CourseAccessService(db, viewOnlyNav, companyCtx, audit);
        var viewModel = new AssignUsersModel(db, viewOnlyNav, companyCtx, viewOnlyAccess, audit) { PageContext = CreatePageContext(principal) };
        Assert.IsType<PageResult>(await viewModel.OnGetAsync(course.Id, null, null, "hr_officer", CancellationToken.None));
        Assert.False(viewModel.CanManage);
        Assert.False(viewModel.CanAssign);
        Assert.False(viewModel.CanEdit);
        Assert.False(viewModel.CanDelete);
        Assert.IsType<ForbidResult>(await viewModel.OnPostAssignAsync(course.Id, [emp1Id], null, null, "hr_officer", CancellationToken.None));
        Assert.IsType<ForbidResult>(await viewModel.OnPostUpdateAudienceRulesAsync(course.Id, "ALL", [], false, null, "hr_officer", CancellationToken.None));

        // 3. User group with learning-assign-users Create-only can Assign, still blocked from Edit (Visibility Rules) & Delete (Unassign)
        var createOnlyNav = new TestNavigation(
            ("learning-assign-users", new ModuleAccess(8, "LEARNING_ASSIGN_USERS", "Assign Users", "learning-assign-users", "Learning", true, false, false, false, false, false))
        );
        var createOnlyAccess = new CourseAccessService(db, createOnlyNav, companyCtx, audit);
        var createModel = new AssignUsersModel(db, createOnlyNav, companyCtx, createOnlyAccess, audit) { PageContext = CreatePageContext(principal) };
        Assert.IsType<RedirectToPageResult>(await createModel.OnPostAssignAsync(course.Id, [emp1Id], null, null, "hr_officer", CancellationToken.None));
        var enrolled = await db.CourseEnrollments.SingleAsync(e => e.CourseId == course.Id && e.EmployeeId == emp1Id);
        Assert.False(enrolled.RemovedByHr);
        Assert.IsType<ForbidResult>(await createModel.OnPostUpdateAudienceRulesAsync(course.Id, "ALL", [], false, null, "hr_officer", CancellationToken.None));
        Assert.IsType<ForbidResult>(await createModel.OnPostUnassignAsync(course.Id, enrolled.Id, "hr_officer", CancellationToken.None));

        // 4. User group with learning-assign-users Delete right can Unassign
        var deleteNav = new TestNavigation(
            ("learning-assign-users", new ModuleAccess(8, "LEARNING_ASSIGN_USERS", "Assign Users", "learning-assign-users", "Learning", false, false, true, false, false, false))
        );
        var deleteAccess = new CourseAccessService(db, deleteNav, companyCtx, audit);
        var deleteModel = new AssignUsersModel(db, deleteNav, companyCtx, deleteAccess, audit) { PageContext = CreatePageContext(principal) };
        Assert.IsType<RedirectToPageResult>(await deleteModel.OnPostUnassignAsync(course.Id, enrolled.Id, "hr_officer", CancellationToken.None));
        Assert.True((await db.CourseEnrollments.AsNoTracking().SingleAsync(e => e.Id == enrolled.Id)).RemovedByHr);
    }

    [Fact]
    public async Task MultiBlockModule_SaveLoadReorderAndLegacySingleBlock_WorksCleanly()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, _, _, _, _) = await SeedCompanyAndStaffAsync(db);
        var now = DateTimeOffset.UtcNow;

        var course = new Course { Id = Interlocked.Add(ref seed, 10), CompanyId = compId, Title = "Multi-Block Course", Status = "Draft", CreatedAt = now };
        db.Courses.Add(course);
        var v1 = new CourseVersion { Id = Interlocked.Add(ref seed, 10), CourseId = course.Id, VersionNo = 1, Status = "Draft", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        var svc = new CourseContentService(db);
        var initialModules = new List<ModuleContentInput>
        {
            new()
            {
                Title = "Module 1: Safety",
                DurationMinutes = 20,
                Blocks =
                [
                    new(null, "Text", "Read the updated safety guidelines carefully."),
                    new(null, "Video", "https://www.youtube.com/watch?v=dQw4w9WgXcQ"),
                    new(null, "Pdf", "/uploads/learning/pdf/abc123_handbook.pdf"),
                    new(null, "Ppt", "/uploads/learning/slides/abc123_deck.pptx"),
                    new(null, "Image", "/uploads/learning/images/abc123_diagram.png")
                ]
            }
        };

        var saveRes = await svc.SaveVersionContentAsync(course.Id, v1.Id, initialModules, null, adminUserId);
        Assert.True(saveRes.Succeeded, string.Join("; ", saveRes.Errors));

        var (loadedMods, _) = await svc.LoadVersionContentAsync(course.Id, v1.Id);
        Assert.Single(loadedMods);
        Assert.Equal(5, loadedMods[0].Blocks.Count);
        Assert.Equal(["Text", "Video", "Pdf", "Ppt", "Image"], loadedMods[0].Blocks.Select(b => b.BlockType).ToArray());

        var modId = loadedMods[0].Id!.Value;
        var textId = loadedMods[0].Blocks[0].Id!.Value;
        var videoId = loadedMods[0].Blocks[1].Id!.Value;
        var pdfId = loadedMods[0].Blocks[2].Id!.Value;
        var pptId = loadedMods[0].Blocks[3].Id!.Value;
        var imageId = loadedMods[0].Blocks[4].Id!.Value;

        // Reorder Image first, remove Video, add a second Text block
        var reordered = new List<ModuleContentInput>
        {
            new()
            {
                Id = modId,
                Title = "Module 1: Safety",
                DurationMinutes = 25,
                Blocks =
                [
                    new(imageId, "Image", "/uploads/learning/images/abc123_diagram.png"),
                    new(pdfId, "Pdf", "/uploads/learning/pdf/abc123_handbook.pdf"),
                    new(pptId, "Ppt", "/uploads/learning/slides/abc123_deck.pptx"),
                    new(textId, "Text", "Updated safety instructions."),
                    new(null, "Text", "Additional closing note.")
                ]
            }
        };

        var updateRes = await svc.SaveVersionContentAsync(course.Id, v1.Id, reordered, null, adminUserId);
        Assert.True(updateRes.Succeeded, string.Join("; ", updateRes.Errors));

        var (reloadedMods, _) = await svc.LoadVersionContentAsync(course.Id, v1.Id);
        Assert.Single(reloadedMods);
        Assert.Equal(["Image", "Pdf", "Ppt", "Text", "Text"], reloadedMods[0].Blocks.Select(b => b.BlockType).ToArray());
        Assert.Equal("Updated safety instructions.", reloadedMods[0].Blocks[3].Content);
        Assert.Equal("Additional closing note.", reloadedMods[0].Blocks[4].Content);

        var deletedVideoBlock = await db.CourseContentBlocks.AsNoTracking().SingleAsync(b => b.Id == videoId);
        Assert.NotNull(deletedVideoBlock.DeletedAt);

        // Legacy single-block save compatibility (Blocks empty, BlockType + Content populated)
        var legacyRes = await svc.SaveVersionContentAsync(
            course.Id,
            v1.Id,
            [new ModuleContentInput(modId, "Legacy Module Title", 15, "Markdown", "Legacy markdown summary")],
            null,
            adminUserId);
        Assert.True(legacyRes.Succeeded);

        var (legacyLoaded, _) = await svc.LoadVersionContentAsync(course.Id, v1.Id);
        Assert.Single(legacyLoaded[0].Blocks);
        Assert.Equal("Markdown", legacyLoaded[0].Blocks[0].BlockType);
        Assert.Equal("Legacy markdown summary", legacyLoaded[0].Blocks[0].Content);
    }

    [Fact]
    public async Task LearningFileStore_ValidatesMagicBytesSizeAndExtensions_AndCleansFilename()
    {
        var tempWebRoot = Path.Combine(Path.GetTempPath(), "hrms-lfs-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempWebRoot);

        try
        {
            var store = new LearningFileStore(tempWebRoot);

            static FormFile MakeFormFile(string name, byte[] bytes)
            {
                var ms = new MemoryStream(bytes);
                return new FormFile(ms, 0, bytes.Length, "file", name);
            }

            // 1. Valid PDF
            var pdfBytes = "%PDF-1.7\n1 0 obj\n<<>>\nendobj\n"u8.ToArray();
            var pdfRes = await store.SaveBlockFileAsync(MakeFormFile("Safety Handbook 2027.pdf", pdfBytes), "Pdf");
            Assert.True(pdfRes.Succeeded, pdfRes.ErrorMessage);
            Assert.StartsWith("/uploads/learning/pdf/", pdfRes.Url);
            Assert.EndsWith("_Safety-Handbook-2027.pdf", pdfRes.Url);
            Assert.Equal("Safety-Handbook-2027.pdf", LearningFileStore.GetDisplayFileName(pdfRes.Url));
            Assert.True(File.Exists(Path.Combine(tempWebRoot, pdfRes.Url!.TrimStart('/').Replace('/', Path.DirectorySeparatorChar))));

            // 2. Valid PPTX (ZIP PK header)
            var pptxBytes = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00 };
            var pptRes = await store.SaveBlockFileAsync(MakeFormFile("Orientation_Deck.pptx", pptxBytes), "Ppt");
            Assert.True(pptRes.Succeeded, pptRes.ErrorMessage);
            Assert.StartsWith("/uploads/learning/slides/", pptRes.Url);

            // 3. Valid PNG
            var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 };
            var imgRes = await store.SaveBlockFileAsync(MakeFormFile("diagram.png", pngBytes), "Image");
            Assert.True(imgRes.Succeeded, imgRes.ErrorMessage);
            Assert.StartsWith("/uploads/learning/images/", imgRes.Url);

            // 3b. Valid Thumbnail PNG & invalid Thumbnail extension
            var thumbRes = await store.SaveBlockFileAsync(MakeFormFile("course cover.png", pngBytes), "Thumbnail");
            Assert.True(thumbRes.Succeeded, thumbRes.ErrorMessage);
            Assert.StartsWith("/uploads/learning/thumbnails/", thumbRes.Url);
            Assert.True(File.Exists(Path.Combine(tempWebRoot, thumbRes.Url!.TrimStart('/').Replace('/', Path.DirectorySeparatorChar))));

            var badThumbExtRes = await store.SaveBlockFileAsync(MakeFormFile("cover.pdf", pdfBytes), "Thumbnail");
            Assert.False(badThumbExtRes.Succeeded);

            // 4. Reject spoofed .pdf with plain text bytes
            var spoofRes = await store.SaveBlockFileAsync(MakeFormFile("fake.pdf", "not actually a pdf"u8.ToArray()), "Pdf");
            Assert.False(spoofRes.Succeeded);

            // 5. Reject wrong extension & unsupported block type
            var badExtRes = await store.SaveBlockFileAsync(MakeFormFile("malware.exe", pdfBytes), "Pdf");
            Assert.False(badExtRes.Succeeded);

            var badTypeRes = await store.SaveBlockFileAsync(MakeFormFile("notes.txt", "hello"u8.ToArray()), "Text");
            Assert.False(badTypeRes.Succeeded);
        }
        finally
        {
            if (Directory.Exists(tempWebRoot))
            {
                Directory.Delete(tempWebRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task VersionClone_CreateNewVersionFromAsync_CopiesAllMultipleBlocksInOrder()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, _, _, _, _) = await SeedCompanyAndStaffAsync(db);
        var companyCtx = new TestCompanyContext(compId);
        var nav = FullNav();
        var audit = new RecordingAuditWriter();
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");
        var now = DateTimeOffset.UtcNow;

        var course = new Course { Id = Interlocked.Add(ref seed, 10), CompanyId = compId, Title = "Clone Multi-Block Course", Status = "Published", CreatedAt = now };
        db.Courses.Add(course);
        var v1 = new CourseVersion { Id = Interlocked.Add(ref seed, 10), CourseId = course.Id, VersionNo = 1, Status = "Draft", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        var contentSvc = new CourseContentService(db);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc);

        await contentSvc.SaveVersionContentAsync(course.Id, v1.Id,
        [
            new ModuleContentInput
            {
                Title = "Full Mix Module",
                DurationMinutes = 30,
                Blocks =
                [
                    new(null, "Text", "Intro paragraph"),
                    new(null, "Video", "https://www.youtube.com/watch?v=dQw4w9WgXcQ"),
                    new(null, "Pdf", "/uploads/learning/pdf/0123456789abcdef0123456789abcdef_guide.pdf")
                ]
            }
        ], null, adminUserId);

        var pubRes = await versionSvc.PublishVersionAsync(course.Id, v1.Id, admin);
        Assert.True(pubRes.Succeeded, pubRes.Message);

        var v2Res = await versionSvc.CreateNewVersionFromAsync(course.Id, v1.Id, admin, "v2 revision");
        Assert.True(v2Res.Succeeded, v2Res.Message);
        Assert.True(v2Res.VersionId.HasValue);

        var (v1Mods, _) = await contentSvc.LoadVersionContentAsync(course.Id, v1.Id);
        var (v2Mods, _) = await contentSvc.LoadVersionContentAsync(course.Id, v2Res.VersionId!.Value);

        Assert.Single(v2Mods);
        Assert.NotEqual(v1Mods[0].Id, v2Mods[0].Id);
        Assert.Equal(3, v2Mods[0].Blocks.Count);
        Assert.Equal(["Text", "Video", "Pdf"], v2Mods[0].Blocks.Select(b => b.BlockType).ToArray());
        Assert.Equal(v1Mods[0].Blocks.Select(b => b.Content), v2Mods[0].Blocks.Select(b => b.Content));
        Assert.NotEqual(v1Mods[0].Blocks[0].Id, v2Mods[0].Blocks[0].Id);
    }

    [Fact]
    public async Task ManageTogglePublish_AllowsUnpublishWithZeroEnrollments_BlocksOnceEnrolledOrDraftExists_AndValidatesOnPublish()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, emp1Id, _, _, _) = await SeedCompanyAndStaffAsync(db);
        var companyCtx = new TestCompanyContext(compId);
        var nav = FullNav();
        var audit = new RecordingAuditWriter();
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, courseAccess: courseAccess);
        var now = DateTimeOffset.UtcNow;

        var course = new Course { Id = Interlocked.Add(ref seed, 10), CompanyId = compId, Title = "Policy Lifecycle", Status = "Draft", CreatedAt = now };
        db.Courses.Add(course);
        var v1 = new CourseVersion { Id = Interlocked.Add(ref seed, 10), CourseId = course.Id, VersionNo = 1, Status = "Draft", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        var manage = new ManageModel(db, nav, companyCtx, audit, courseAccess, versionSvc) { PageContext = CreatePageContext(admin) };

        // 1. Publishing a draft with 0 modules via ManageModel must fail validation
        await manage.OnPostTogglePublishAsync(course.Id, CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(manage.ErrorMessage));
        Assert.Equal("Draft", (await db.Courses.AsNoTracking().SingleAsync(c => c.Id == course.Id)).Status);

        // 2. Add a module and publish cleanly through CourseVersionService
        db.CourseModules.Add(new CourseModule
        {
            Id = Interlocked.Add(ref seed, 10),
            CourseId = course.Id,
            CourseVersionId = v1.Id,
            Title = "Core Rules",
            DurationMinutes = 15,
            SortOrder = 1,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        manage.ErrorMessage = null;
        manage.Message = null;
        await manage.OnPostTogglePublishAsync(course.Id, CancellationToken.None);
        Assert.Null(manage.ErrorMessage);
        Assert.Equal("Published", (await db.Courses.AsNoTracking().SingleAsync(c => c.Id == course.Id)).Status);
        Assert.Equal("Published", (await db.CourseVersions.AsNoTracking().SingleAsync(v => v.Id == v1.Id)).Status);

        // 3. With 0 enrollments and no draft version, Unpublish back to Draft is allowed
        await manage.OnGetAsync("hr_manager", "courses", null, null, null, CancellationToken.None);
        Assert.True(Assert.Single(manage.AdminCourses, c => c.Id == course.Id).CanUnpublish);

        manage.ErrorMessage = null;
        manage.Message = null;
        await manage.OnPostTogglePublishAsync(course.Id, CancellationToken.None);
        Assert.Null(manage.ErrorMessage);
        Assert.Equal("Draft", (await db.Courses.AsNoTracking().SingleAsync(c => c.Id == course.Id)).Status);
        Assert.Equal("Draft", (await db.CourseVersions.AsNoTracking().SingleAsync(v => v.Id == v1.Id)).Status);

        // 4. Re-publish and add a v2 Draft -> Unpublish must be blocked while a draft exists
        await manage.OnPostTogglePublishAsync(course.Id, CancellationToken.None);
        Assert.Equal("Published", (await db.CourseVersions.AsNoTracking().SingleAsync(v => v.Id == v1.Id)).Status);

        var v2Draft = new CourseVersion { Id = Interlocked.Add(ref seed, 10), CourseId = course.Id, VersionNo = 2, Status = "Draft", CreatedAt = now };
        db.CourseVersions.Add(v2Draft);
        await db.SaveChangesAsync();

        await manage.OnGetAsync("hr_manager", "courses", null, null, null, CancellationToken.None);
        Assert.False(Assert.Single(manage.AdminCourses, c => c.Id == course.Id).CanUnpublish);

        manage.ErrorMessage = null;
        manage.Message = null;
        await manage.OnPostTogglePublishAsync(course.Id, CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(manage.ErrorMessage));
        Assert.Equal("Published", (await db.Courses.AsNoTracking().SingleAsync(c => c.Id == course.Id)).Status);
        Assert.Equal("Published", (await db.CourseVersions.AsNoTracking().SingleAsync(v => v.Id == v1.Id)).Status);

        // 5. Remove draft and enroll one learner -> Unpublish must be blocked once learners are enrolled
        var trackedV2 = await db.CourseVersions.SingleAsync(v => v.Id == v2Draft.Id);
        trackedV2.DeletedAt = DateTimeOffset.UtcNow;
        db.CourseEnrollments.Add(new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 10),
            CompanyId = compId,
            CourseId = course.Id,
            CourseVersionId = v1.Id,
            EmployeeId = emp1Id,
            Status = "Not Started",
            ProgressPercentage = 0,
            EnrolledAt = now,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        await manage.OnGetAsync("hr_manager", "courses", null, null, null, CancellationToken.None);
        Assert.False(Assert.Single(manage.AdminCourses, c => c.Id == course.Id).CanUnpublish);

        manage.ErrorMessage = null;
        manage.Message = null;
        await manage.OnPostTogglePublishAsync(course.Id, CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(manage.ErrorMessage));
        Assert.Equal("Published", (await db.Courses.AsNoTracking().SingleAsync(c => c.Id == course.Id)).Status);
        Assert.Equal("Published", (await db.CourseVersions.AsNoTracking().SingleAsync(v => v.Id == v1.Id)).Status);
    }

    [Fact]
    public async Task Catalog_DepartmentVisibility_IsEnforcedEvenForAdminManagers()
    {
        await using var db = fixture.NewContext();
        var (compId, adminDeptId, adminEmpId, adminUserId, emp1Id, user1Id, _, _) = await SeedCompanyAndStaffAsync(db);
        var companyCtx = new TestCompanyContext(compId);
        var nav = FullNav();
        var audit = new RecordingAuditWriter();
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);
        var now = DateTimeOffset.UtcNow;

        var financeDept = new Department
        {
            Id = Interlocked.Add(ref seed, 10),
            CompanyId = compId,
            DepartmentCode = "FIN",
            DepartmentName = "Finance"
        };
        db.Departments.Add(financeDept);

        var empFinance = await db.Employees.SingleAsync(e => e.Id == emp1Id);
        empFinance.DepartmentId = financeDept.Id;

        var finCourse = new Course
        {
            Id = Interlocked.Add(ref seed, 10),
            CompanyId = compId,
            Title = "Finance Compliance Only",
            Status = "Published",
            TargetAudienceType = "DEPARTMENT",
            CreatedAt = now
        };
        db.Courses.Add(finCourse);
        db.CourseVersions.Add(new CourseVersion
        {
            Id = Interlocked.Add(ref seed, 10),
            CourseId = finCourse.Id,
            VersionNo = 1,
            Status = "Published",
            CreatedAt = now
        });
        db.CourseTargetDepartments.Add(new CourseTargetDepartment
        {
            Id = Interlocked.Add(ref seed, 10),
            CourseId = finCourse.Id,
            DepartmentId = financeDept.Id,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        var adminPrincipal = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");
        var financePrincipal = CreatePrincipal(compId, emp1Id, user1Id, "EMPLOYEE");

        var adminCatalog = new CatalogModel(db, nav, companyCtx, courseAccess, audit)
        {
            PageContext = CreatePageContext(adminPrincipal)
        };
        await adminCatalog.OnGetAsync("hr_manager", null, null, CancellationToken.None);
        Assert.True(adminCatalog.CanManage);
        Assert.DoesNotContain(adminCatalog.CatalogCourses, c => c.Id == finCourse.Id);

        var financeCatalog = new CatalogModel(db, nav, companyCtx, courseAccess, audit)
        {
            PageContext = CreatePageContext(financePrincipal)
        };
        await financeCatalog.OnGetAsync("employee", null, null, CancellationToken.None);
        Assert.Contains(financeCatalog.CatalogCourses, c => c.Id == finCourse.Id);

        Assert.NotEqual(adminDeptId, financeDept.Id);
    }

    [Fact]
    public async Task ManageArchiveAndRestore_HidesFromActiveView_ListsUnderArchivedFilter_AndRestoresCleanly()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, _, _, _, _) = await SeedCompanyAndStaffAsync(db);
        var companyCtx = new TestCompanyContext(compId);
        var nav = FullNav();
        var audit = new RecordingAuditWriter();
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");
        var now = DateTimeOffset.UtcNow;

        var course = new Course
        {
            Id = Interlocked.Add(ref seed, 10),
            CompanyId = compId,
            Title = "Legacy Compliance Course",
            Category = "Compliance",
            Status = "Published",
            CreatedAt = now
        };
        db.Courses.Add(course);
        db.CourseVersions.Add(new CourseVersion
        {
            Id = Interlocked.Add(ref seed, 10),
            CourseId = course.Id,
            VersionNo = 1,
            Status = "Published",
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        var manage = new ManageModel(db, nav, companyCtx, audit) { PageContext = CreatePageContext(admin) };

        // 1. Archive hides the course from default active view and updates ArchivedCoursesCount
        await manage.OnPostArchiveAsync(course.Id, CancellationToken.None);
        Assert.NotNull((await db.Courses.AsNoTracking().SingleAsync(c => c.Id == course.Id)).DeletedAt);

        await manage.OnGetAsync("hr_manager", "courses", null, null, null, CancellationToken.None);
        Assert.Equal(0, manage.TotalCourses);
        Assert.Equal(1, manage.ArchivedCoursesCount);
        Assert.DoesNotContain(manage.AdminCourses, c => c.Id == course.Id);

        // 2. Selecting Archived filter displays the archived course
        await manage.OnGetAsync("hr_manager", "courses", null, "Archived", null, CancellationToken.None);
        var archivedRow = Assert.Single(manage.AdminCourses);
        Assert.Equal(course.Id, archivedRow.Id);
        Assert.True(archivedRow.IsArchived);
        Assert.NotNull(archivedRow.ArchivedAt);

        // 3. Restoring clears DeletedAt and returns the course to the active list
        await manage.OnPostRestoreAsync(course.Id, CancellationToken.None);
        Assert.Null((await db.Courses.AsNoTracking().SingleAsync(c => c.Id == course.Id)).DeletedAt);

        await manage.OnGetAsync("hr_manager", "courses", null, null, null, CancellationToken.None);
        Assert.Equal(1, manage.TotalCourses);
        Assert.Equal(0, manage.ArchivedCoursesCount);
        var activeRow = Assert.Single(manage.AdminCourses);
        Assert.Equal(course.Id, activeRow.Id);
        Assert.False(activeRow.IsArchived);
    }

    [Fact]
    public async Task VersionRollover_BlocksRetiredV1_PreservesSkillsAndCert_UpdatesCatalog_AutoEnrollsIncomplete_AndCopiesAssignments()
    {
        await using var db = fixture.NewContext();
        var (compId, deptId, adminEmpId, adminUserId, emp1Id, user1Id, emp2Id, user2Id) = await SeedCompanyAndStaffAsync(db);
        var now = DateTimeOffset.UtcNow;

        var emp3Id = Interlocked.Add(ref seed, 10);
        var user3Id = Interlocked.Add(ref seed, 10);
        db.Employees.Add(new Employee
        {
            Id = emp3Id,
            CompanyId = compId,
            DepartmentId = deptId,
            FullName = "Charlie Fresh",
            EmployeeNo = "CH_" + emp3Id,
            IsActive = true,
            CreatedAt = now
        });
        db.Users.Add(new UserAccount
        {
            Id = user3Id,
            EmployeeId = emp3Id,
            Email = $"charlie_{emp3Id}@test.local",
            PasswordHash = "x",
            IsActive = true,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        var nav = FullNav();
        var companyCtx = new TestCompanyContext(compId);
        var audit = new RecordingAuditWriter();
        var contentSvc = new CourseContentService(db);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc, courseAccess);
        var certSvc = new CourseCertificateService(db);
        var skillSvc = new SkillEarningService(db, audit);

        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");
        var learner1 = CreatePrincipal(compId, emp1Id, user1Id, "EMPLOYEE");
        var learner2 = CreatePrincipal(compId, emp2Id, user2Id, "EMPLOYEE");

        // 1. Targeted course (ASSIGNED_ONLY) with v1 published -> E1 completes v1 (with skill & cert), E2 stays incomplete on v1
        var targeted = new Course
        {
            Id = Interlocked.Add(ref seed, 10),
            CompanyId = compId,
            Title = "Rollover Policy",
            Category = "Compliance",
            Skills = "PolicyCompliance, DataHygiene",
            CertificateValidityMonths = 12,
            TargetAudienceType = "ASSIGNED_ONLY",
            Status = "Published",
            CreatedAt = now
        };
        db.Courses.Add(targeted);
        var v1 = new CourseVersion { CourseId = targeted.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        db.CourseModules.Add(new CourseModule
        {
            CourseId = targeted.Id,
            CourseVersionId = v1.Id,
            Title = "V1 Mod",
            SortOrder = 1,
            DurationMinutes = 10,
            CreatedAt = now,
            Blocks = [new CourseContentBlock { BlockType = "Markdown", Content = "V1", SortOrder = 1, CreatedAt = now }]
        });
        await db.SaveChangesAsync();

        var assignV1 = await courseAccess.AssignEmployeesAsync(targeted.Id, [emp1Id, emp2Id], admin, v1.Id);
        Assert.True(assignV1.Succeeded);

        var enr1V1 = await db.CourseEnrollments.FirstAsync(e => e.CourseId == targeted.Id && e.EmployeeId == emp1Id && e.CourseVersionId == v1.Id);
        enr1V1.Status = "Completed";
        enr1V1.ProgressPercentage = 100;
        enr1V1.CompletionDate = now.AddDays(-10);
        await db.SaveChangesAsync();

        var cert1 = await certSvc.IssueOrRenewCertificateAsync(enr1V1, targeted);
        Assert.NotNull(cert1);
        var earned = await skillSvc.AwardSkillsForCourseCompletionAsync(enr1V1.Id);
        Assert.Equal(2, earned.Count);

        var enr2V1 = await db.CourseEnrollments.FirstAsync(e => e.CourseId == targeted.Id && e.EmployeeId == emp2Id && e.CourseVersionId == v1.Id);
        enr2V1.ProgressPercentage = 50;
        await db.SaveChangesAsync();

        // Create & publish v2 (v1 -> Retired)
        var createV2 = await versionSvc.CreateNewVersionFromAsync(targeted.Id, v1.Id, admin, "v2 update");
        Assert.True(createV2.Succeeded);
        var v2Id = createV2.VersionId!.Value;
        Assert.True((await versionSvc.PublishVersionAsync(targeted.Id, v2Id, admin)).Succeeded);

        // E1 (completed v1) keeps skills + cert on MyTraining.Completed (badged previous version), but cannot open v1 in Player/Access
        var empSkills = await skillSvc.GetEmployeeEarnedSkillsAsync(emp1Id);
        Assert.Equal(2, empSkills.Count);

        var myTr1 = new MyTrainingModel(db, nav, companyCtx, courseAccess, audit) { PageContext = CreatePageContext(learner1) };
        await myTr1.OnGetAsync("employee", CancellationToken.None);
        var completedCard1 = Assert.Single(myTr1.Completed, c => c.CourseId == targeted.Id && c.VersionNo == 1);
        Assert.True(completedCard1.IsRetiredVersion);
        Assert.Equal(cert1.Id, completedCard1.CertificateId);
        Assert.DoesNotContain(myTr1.InProgress, c => c.CourseId == targeted.Id);

        var learnerNav = new TestNavigation(
            ("my-training", new ModuleAccess(2, "MY_TRAINING", "My Training", "my-training", "Learning", true, false, false, false, false, false)),
            ("course-catalogue", new ModuleAccess(3, "COURSE_CATALOGUE", "Catalogue", "course-catalogue", "Learning", true, false, false, false, false, false))
        );
        var learnerAccessSvc = new CourseAccessService(db, learnerNav, companyCtx, audit);

        var accessE1V1 = await learnerAccessSvc.ValidateCourseAccessAsync(targeted.Id, learner1);
        Assert.False(accessE1V1.IsAllowed);

        // E2 (incomplete v1) is automatically hidden from MyTraining.InProgress, Catalog, and active Records KPIs, and blocked from v1
        var myTr2 = new MyTrainingModel(db, learnerNav, companyCtx, learnerAccessSvc, audit) { PageContext = CreatePageContext(learner2) };
        await myTr2.OnGetAsync("employee", CancellationToken.None);
        Assert.DoesNotContain(myTr2.InProgress, c => c.CourseId == targeted.Id);

        var catalog2 = new CatalogModel(db, learnerNav, companyCtx, learnerAccessSvc, audit) { PageContext = CreatePageContext(learner2) };
        await catalog2.OnGetAsync("employee", null, null, CancellationToken.None);
        Assert.DoesNotContain(catalog2.CatalogCourses, c => c.Id == targeted.Id);

        var accessE2V1 = await learnerAccessSvc.ValidateCourseAccessAsync(targeted.Id, learner2);
        Assert.False(accessE2V1.IsAllowed);

        var records = new RecordsModel(db, nav, companyCtx) { PageContext = CreatePageContext(admin), CourseId = targeted.Id };
        await records.OnGetAsync("hr_manager", CancellationToken.None);
        var rep = Assert.Single(records.CourseReports);
        Assert.Equal(1, rep.CompletedCount); // Completed v1 preserved for audit
        Assert.Equal(0, rep.InProgressCount); // Dead incomplete v1 excluded from active InProgress/Overdue

        // Open Catalog self-enrol scenario: E1 completed v1, once course is ALL, Catalog shows v2 Ready to Enroll (Completed v1 badge) and EnrollAsync enrols on v2
        targeted.TargetAudienceType = "ALL";
        await db.SaveChangesAsync();
        var catalog1 = new CatalogModel(db, nav, companyCtx, courseAccess, audit) { PageContext = CreatePageContext(learner1) };
        await catalog1.OnGetAsync("employee", null, null, CancellationToken.None);
        var openCard = Assert.Single(catalog1.CatalogCourses, c => c.Id == targeted.Id);
        Assert.False(openCard.IsEnrolled);
        Assert.True(openCard.CanEnroll);
        Assert.Equal(2, openCard.VersionNo);
        Assert.Equal(1, openCard.CompletedOlderVersionNo);

        // Switch back to ASSIGNED_ONLY to test AssignUsers Copy from v1 -> v2 cleanly
        targeted.TargetAudienceType = "ASSIGNED_ONLY";
        await db.SaveChangesAsync();

        var assignModel = new AssignUsersModel(db, nav, companyCtx, courseAccess, audit, versionSvc)
        {
            PageContext = CreatePageContext(admin)
        };
        await assignModel.OnGetAsync(targeted.Id, null, null, "hr_manager", CancellationToken.None);
        Assert.Equal(v1.Id, assignModel.CopySourceVersionId);
        Assert.Equal(1, assignModel.CopySourceVersionNo);
        Assert.Equal(2, assignModel.CopyableAllCount);
        Assert.Equal(1, assignModel.CopyableIncompleteCount);
        Assert.Equal(1, assignModel.CopyableCompletedCount);
        Assert.Contains(assignModel.Roster, r => r.EmployeeId == emp2Id && !r.IsCurrentVersion && r.IsSupersededIncomplete && r.EffectiveStatus == "Superseded");

        // Copy incomplete v1 learners only -> assigns E2 to v2; E1 remains untouched on v1
        await assignModel.OnPostCopyFromPreviousVersionAsync(targeted.Id, v1.Id, "incomplete", null, null, "hr_manager", CancellationToken.None);
        Assert.True(await db.CourseEnrollments.AnyAsync(e => e.CourseId == targeted.Id && e.EmployeeId == emp2Id && e.CourseVersionId == v2Id && e.DeletedAt == null));
        Assert.False(await db.CourseEnrollments.AnyAsync(e => e.CourseId == targeted.Id && e.EmployeeId == emp1Id && e.CourseVersionId == v2Id && e.DeletedAt == null));

        // Copy completed v1 learners only -> assigns E1 to v2 as a separate row (v1 remains Completed)
        await assignModel.OnPostCopyFromPreviousVersionAsync(targeted.Id, v1.Id, "completed", null, null, "hr_manager", CancellationToken.None);
        Assert.True(await db.CourseEnrollments.AnyAsync(e => e.CourseId == targeted.Id && e.EmployeeId == emp1Id && e.CourseVersionId == v2Id && e.DeletedAt == null));
        Assert.True(await db.CourseEnrollments.AnyAsync(e => e.Id == enr1V1.Id && e.Status == "Completed"));

        // 2. Smart Auto-Enroll on v2 publish: incomplete v1 + brand new E3 roll onto v2 automatically; completed v1 is skipped
        var autoCourse = new Course
        {
            Id = Interlocked.Add(ref seed, 10),
            CompanyId = compId,
            Title = "Auto Mandatory Course",
            Category = "Safety",
            TargetAudienceType = "ALL",
            AutoEnroll = true,
            IsMandatory = true,
            CertificateValidityMonths = 12,
            Status = "Published",
            CreatedAt = now
        };
        db.Courses.Add(autoCourse);
        var autoV1 = new CourseVersion { CourseId = autoCourse.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(autoV1);
        await db.SaveChangesAsync();

        db.CourseModules.Add(new CourseModule
        {
            CourseId = autoCourse.Id,
            CourseVersionId = autoV1.Id,
            Title = "Auto V1 Mod",
            SortOrder = 1,
            DurationMinutes = 10,
            CreatedAt = now,
            Blocks = [new CourseContentBlock { BlockType = "Markdown", Content = "V1", SortOrder = 1, CreatedAt = now }]
        });
        await db.SaveChangesAsync();

        // E1 completed v1, E2 incomplete on v1, E3 unenrolled
        var autoE1V1 = new CourseEnrollment { CompanyId = compId, CourseId = autoCourse.Id, CourseVersionId = autoV1.Id, EmployeeId = emp1Id, UserId = user1Id, Status = "Completed", ProgressPercentage = 100, EnrolledAt = now.AddDays(-20), CompletionDate = now.AddDays(-15), CreatedAt = now.AddDays(-20) };
        var autoE2V1 = new CourseEnrollment { CompanyId = compId, CourseId = autoCourse.Id, CourseVersionId = autoV1.Id, EmployeeId = emp2Id, UserId = user2Id, Status = "In Progress", ProgressPercentage = 40, EnrolledAt = now.AddDays(-10), CreatedAt = now.AddDays(-10) };
        db.CourseEnrollments.AddRange(autoE1V1, autoE2V1);
        await db.SaveChangesAsync();

        var autoCert = await certSvc.IssueOrRenewCertificateAsync(autoE1V1, autoCourse);
        Assert.NotNull(autoCert);

        var createAutoV2 = await versionSvc.CreateNewVersionFromAsync(autoCourse.Id, autoV1.Id, admin, "Auto v2");
        Assert.True(createAutoV2.Succeeded);
        var autoV2Id = createAutoV2.VersionId!.Value;
        Assert.True((await versionSvc.PublishVersionAsync(autoCourse.Id, autoV2Id, admin)).Succeeded);

        // E2 (incomplete v1) & E3 (new) auto-enrolled on v2; E1 (completed v1) NOT forced onto v2
        Assert.False(await db.CourseEnrollments.AnyAsync(e => e.CourseId == autoCourse.Id && e.EmployeeId == emp1Id && e.CourseVersionId == autoV2Id));
        var autoE2V2 = await db.CourseEnrollments.SingleOrDefaultAsync(e => e.CourseId == autoCourse.Id && e.EmployeeId == emp2Id && e.CourseVersionId == autoV2Id);
        var autoE3V2 = await db.CourseEnrollments.SingleOrDefaultAsync(e => e.CourseId == autoCourse.Id && e.EmployeeId == emp3Id && e.CourseVersionId == autoV2Id);
        Assert.NotNull(autoE2V2);
        Assert.Equal(0, autoE2V2.ProgressPercentage);
        Assert.NotNull(autoE3V2);

        // 3. Expired v1 cert recertification when v2 is published opens a new v2 enrolment and preserves v1 row
        autoCert.ExpiryDate = now.AddDays(-2);
        await db.SaveChangesAsync();

        var myTrRecert = new MyTrainingModel(db, nav, companyCtx, courseAccess, audit) { PageContext = CreatePageContext(learner1) };
        var recertRes = await myTrRecert.OnPostRecertifyAsync(autoCourse.Id, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(recertRes);

        var recertV2 = await db.CourseEnrollments.SingleOrDefaultAsync(e => e.CourseId == autoCourse.Id && e.EmployeeId == emp1Id && e.CourseVersionId == autoV2Id);
        Assert.NotNull(recertV2);
        Assert.Equal("RECERT", recertV2.EnrolSource);
        Assert.Equal("Completed", (await db.CourseEnrollments.AsNoTracking().FirstAsync(e => e.Id == autoE1V1.Id)).Status);
    }

    [Fact]
    public async Task Versioned_Manage_And_Records_Separate_Current_And_Previous_Version_Enrollments()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, emp1Id, user1Id, emp2Id, user2Id) = await SeedCompanyAndStaffAsync(db);
        var now = DateTimeOffset.UtcNow;

        var nav = FullNav();
        var companyCtx = new TestCompanyContext(compId);
        var audit = new RecordingAuditWriter();
        var contentSvc = new CourseContentService(db);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc, courseAccess);
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");

        var course = new Course
        {
            Id = Interlocked.Add(ref seed, 10),
            CompanyId = compId,
            Title = "Versioned Count Policy",
            Category = "Compliance",
            Status = "Published",
            TargetAudienceType = "ASSIGNED_ONLY",
            CreatedAt = now
        };
        db.Courses.Add(course);
        var v1 = new CourseVersion { CourseId = course.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        db.CourseModules.Add(new CourseModule
        {
            CourseId = course.Id,
            CourseVersionId = v1.Id,
            Title = "V1 Module",
            SortOrder = 1,
            DurationMinutes = 10,
            CreatedAt = now,
            Blocks = [new CourseContentBlock { BlockType = "Markdown", Content = "V1", SortOrder = 1, CreatedAt = now }]
        });
        await db.SaveChangesAsync();

        // E1 completes v1; E2 stays In Progress on v1
        Assert.True((await courseAccess.AssignEmployeesAsync(course.Id, [emp1Id, emp2Id], admin, v1.Id)).Succeeded);
        var enr1V1 = await db.CourseEnrollments.FirstAsync(e => e.CourseId == course.Id && e.EmployeeId == emp1Id && e.CourseVersionId == v1.Id);
        enr1V1.Status = "Completed";
        enr1V1.ProgressPercentage = 100;
        enr1V1.CompletionDate = now.AddDays(-1);
        await db.SaveChangesAsync();

        // Publish v2 with 0 enrollments on v2 yet
        var createV2 = await versionSvc.CreateNewVersionFromAsync(course.Id, v1.Id, admin, "v2 draft");
        Assert.True(createV2.Succeeded);
        var v2Id = createV2.VersionId!.Value;
        Assert.True((await versionSvc.PublishVersionAsync(course.Id, v2Id, admin)).Succeeded);

        var manage = new ManageModel(db, nav, companyCtx, audit, courseAccess, versionSvc) { PageContext = CreatePageContext(admin) };
        await manage.OnGetAsync("hr_manager", "courses", null, null, null, CancellationToken.None);
        var manageRow = Assert.Single(manage.AdminCourses, c => c.Id == course.Id);
        Assert.Equal(2, manageRow.ActiveVersionNo);
        Assert.Equal(0, manageRow.EnrollmentsCount);
        Assert.Equal(1, manageRow.PreviousCompletedCount);
        Assert.True(manageRow.CanUnpublish);

        // Records default (all) preserves v1 completed record for compliance audit
        var recordsAll = new RecordsModel(db, nav, companyCtx)
        {
            PageContext = CreatePageContext(admin),
            CourseId = course.Id,
            View = "learners"
        };
        await recordsAll.OnGetAsync("hr_manager", CancellationToken.None);
        Assert.Equal("all", recordsAll.NormalizedVersionFilter);
        var repAll = Assert.Single(recordsAll.CourseReports);
        Assert.Equal(2, repAll.ActiveVersionNo);
        Assert.Equal(1, repAll.EnrolledCount);
        Assert.Equal(1, repAll.CompletedCount);
        Assert.Equal(0, repAll.InProgressCount);
        var recAll = Assert.Single(recordsAll.Records);
        Assert.Equal(emp1Id, recAll.EmployeeId);
        Assert.Equal(1, recAll.VersionNo);

        // Records versionFilter=current shows 0 for v2 (table + overview/learners CSV)
        var recordsCurrent = new RecordsModel(db, nav, companyCtx)
        {
            PageContext = CreatePageContext(admin),
            CourseId = course.Id,
            View = "overview",
            VersionFilter = "current"
        };
        await recordsCurrent.OnGetAsync("hr_manager", CancellationToken.None);
        var repCur = Assert.Single(recordsCurrent.CourseReports);
        Assert.Equal(0, repCur.EnrolledCount);
        Assert.Equal(0, repCur.CompletedCount);
        Assert.Empty(recordsCurrent.Records);

        var overviewCsv = Assert.IsType<FileContentResult>(await recordsCurrent.OnGetExportCsvAsync(CancellationToken.None));
        var overviewLines = System.Text.Encoding.UTF8.GetString(overviewCsv.FileContents).Trim('\uFEFF', '\r', '\n').Split('\n');
        Assert.Equal(2, overviewLines.Length);
        Assert.EndsWith(",0,0,0,0,0,0%", overviewLines[1].TrimEnd('\r'));

        recordsCurrent.View = "learners";
        var learnersCsv = Assert.IsType<FileContentResult>(await recordsCurrent.OnGetExportCsvAsync(CancellationToken.None));
        var learnerLines = System.Text.Encoding.UTF8.GetString(learnersCsv.FileContents).Trim('\uFEFF', '\r', '\n').Split('\n');
        Assert.Single(learnerLines); // Header only, 0 v2 learner rows

        // Records versionFilter=previous isolates completed v1 row
        var recordsPrev = new RecordsModel(db, nav, companyCtx)
        {
            PageContext = CreatePageContext(admin),
            CourseId = course.Id,
            View = "learners",
            VersionFilter = "previous"
        };
        await recordsPrev.OnGetAsync("hr_manager", CancellationToken.None);
        var repPrev = Assert.Single(recordsPrev.CourseReports);
        Assert.Equal(1, repPrev.EnrolledCount);
        Assert.Equal(1, repPrev.CompletedCount);
        var recPrev = Assert.Single(recordsPrev.Records);
        Assert.Equal(emp1Id, recPrev.EmployeeId);
        Assert.Equal(1, recPrev.VersionNo);

        // Now assign E1 onto v2 -> Manage shows 1 current + 1 previous without double counting
        Assert.True((await courseAccess.AssignEmployeesAsync(course.Id, [emp1Id], admin, v2Id)).Succeeded);

        await manage.OnGetAsync("hr_manager", "courses", null, null, null, CancellationToken.None);
        var manageAfterV2 = Assert.Single(manage.AdminCourses, c => c.Id == course.Id);
        Assert.Equal(1, manageAfterV2.EnrollmentsCount);
        Assert.Equal(1, manageAfterV2.PreviousCompletedCount);
        Assert.False(manageAfterV2.CanUnpublish);

        await recordsCurrent.OnGetAsync("hr_manager", CancellationToken.None);
        var repCurAfter = Assert.Single(recordsCurrent.CourseReports);
        Assert.Equal(1, repCurAfter.EnrolledCount);
        Assert.Equal(1, repCurAfter.InProgressCount);
        Assert.Equal(0, repCurAfter.CompletedCount);
        var recCurAfter = Assert.Single(recordsCurrent.Records);
        Assert.Equal(2, recCurAfter.VersionNo);
        Assert.Equal("In Progress", recCurAfter.Status);

        await recordsPrev.OnGetAsync("hr_manager", CancellationToken.None);
        var recPrevAfter = Assert.Single(recordsPrev.Records);
        Assert.Equal(1, recPrevAfter.VersionNo);
        Assert.Equal("Completed", recPrevAfter.Status);
    }

    [Fact]
    public async Task Manage_Separate_Draft_Row_Publish_Discard_And_AssignUsers_MultiVersion_Copy()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, emp1Id, user1Id, emp2Id, user2Id) = await SeedCompanyAndStaffAsync(db);
        var now = DateTimeOffset.UtcNow;

        var nav = FullNav();
        var companyCtx = new TestCompanyContext(compId);
        var audit = new RecordingAuditWriter();
        var contentSvc = new CourseContentService(db);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc, courseAccess);
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");

        var course = new Course
        {
            Id = Interlocked.Add(ref seed, 10),
            CompanyId = compId,
            Title = "Multi Version Revision Policy",
            Category = "Compliance",
            Status = "Published",
            TargetAudienceType = "ASSIGNED_ONLY",
            CreatedAt = now
        };
        db.Courses.Add(course);
        var v1 = new CourseVersion { CourseId = course.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        db.CourseModules.Add(new CourseModule
        {
            CourseId = course.Id,
            CourseVersionId = v1.Id,
            Title = "V1 Module",
            SortOrder = 1,
            DurationMinutes = 10,
            CreatedAt = now,
            Blocks = [new CourseContentBlock { BlockType = "Markdown", Content = "V1", SortOrder = 1, CreatedAt = now }]
        });
        await db.SaveChangesAsync();

        // E1 completes v1
        Assert.True((await courseAccess.AssignEmployeesAsync(course.Id, [emp1Id], admin, v1.Id)).Succeeded);
        var enr1V1 = await db.CourseEnrollments.FirstAsync(e => e.CourseId == course.Id && e.EmployeeId == emp1Id && e.CourseVersionId == v1.Id);
        enr1V1.Status = "Completed";
        enr1V1.ProgressPercentage = 100;
        enr1V1.CompletionDate = now.AddDays(-2);
        await db.SaveChangesAsync();

        // Publish v2 with 0 enrollments on v2, then create v3 Draft
        var createV2 = await versionSvc.CreateNewVersionFromAsync(course.Id, v1.Id, admin, "v2");
        Assert.True(createV2.Succeeded);
        var v2Id = createV2.VersionId!.Value;
        Assert.True((await versionSvc.PublishVersionAsync(course.Id, v2Id, admin)).Succeeded);

        var createV3 = await versionSvc.CreateNewVersionFromAsync(course.Id, v2Id, admin, "v3 draft");
        Assert.True(createV3.Succeeded);
        var v3DraftId = createV3.VersionId!.Value;

        var manage = new ManageModel(db, nav, companyCtx, audit, courseAccess, versionSvc) { PageContext = CreatePageContext(admin) };
        await manage.OnGetAsync("hr_manager", "courses", null, null, null, CancellationToken.None);

        // KPI counts stay deduplicated while DisplayRows expands Published v2 + Draft v3 rows
        Assert.Equal(1, manage.TotalCourses);
        Assert.Equal(1, manage.PublishedCourses);
        Assert.Equal(1, manage.DraftCourses);
        Assert.Equal(0, manage.TotalEnrollments);

        var courseRows = manage.DisplayRows.Where(r => r.Id == course.Id).ToList();
        Assert.Equal(2, courseRows.Count);
        var pubRow = Assert.Single(courseRows, r => !r.IsDraftRevisionRow);
        var draftRow = Assert.Single(courseRows, r => r.IsDraftRevisionRow);
        Assert.Equal("Published", pubRow.Status);
        Assert.Equal(2, pubRow.ActiveVersionNo);
        Assert.Equal(v2Id, pubRow.ActiveVersionId);
        Assert.Equal(1, pubRow.PreviousCompletedCount);
        Assert.Equal("Draft", draftRow.Status);
        Assert.Equal(3, draftRow.ActiveVersionNo);
        Assert.Equal(v3DraftId, draftRow.ActiveVersionId);

        // Filtering by Draft shows v3 Draft; Published shows only v2 Published
        await manage.OnGetAsync("hr_manager", "courses", null, "Draft", null, CancellationToken.None);
        var filteredDraft = Assert.Single(manage.DisplayRows, r => r.Id == course.Id);
        Assert.True(filteredDraft.IsDraftRevisionRow);
        Assert.Equal(3, filteredDraft.ActiveVersionNo);

        await manage.OnGetAsync("hr_manager", "courses", null, "Published", null, CancellationToken.None);
        var filteredPub = Assert.Single(manage.DisplayRows, r => r.Id == course.Id);
        Assert.False(filteredPub.IsDraftRevisionRow);
        Assert.Equal(2, filteredPub.ActiveVersionNo);

        // Discarding v3 Draft deletes ONLY v3 while keeping v2 Published alive
        await manage.OnPostDiscardDraftAsync(course.Id, v3DraftId, CancellationToken.None);
        Assert.NotNull((await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == v3DraftId)).DeletedAt);
        Assert.Equal("Published", (await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == v2Id)).Status);

        await manage.OnGetAsync("hr_manager", "courses", null, null, null, CancellationToken.None);
        var afterDiscardRow = Assert.Single(manage.DisplayRows, r => r.Id == course.Id);
        Assert.False(afterDiscardRow.IsDraftRevisionRow);
        Assert.Equal(2, afterDiscardRow.ActiveVersionNo);
        Assert.Equal(0, manage.DraftCourses);

        // Recreate draft (reuses v3 since unpublished v3 was soft-deleted), publish via Manage -> retires v2 leaving 1 live row
        var createV3Next = await versionSvc.CreateNewVersionFromAsync(course.Id, v2Id, admin, "v3 release");
        Assert.True(createV3Next.Succeeded);
        var v3LiveId = createV3Next.VersionId!.Value;

        await manage.OnPostPublishVersionAsync(course.Id, v3LiveId, CancellationToken.None);
        Assert.Equal("Retired", (await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == v2Id)).Status);
        Assert.Equal("Published", (await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == v3LiveId)).Status);

        await manage.OnGetAsync("hr_manager", "courses", null, null, null, CancellationToken.None);
        var afterPubRow = Assert.Single(manage.DisplayRows, r => r.Id == course.Id);
        Assert.False(afterPubRow.IsDraftRevisionRow);
        Assert.Equal(3, afterPubRow.ActiveVersionNo);
        Assert.Equal("Published", afterPubRow.Status);

        // AssignUsers after empty v2 picks v1 automatically in CopySourceOptions
        var assign = new AssignUsersModel(db, nav, companyCtx, courseAccess, audit, versionSvc) { PageContext = CreatePageContext(admin) };
        await assign.OnGetAsync(course.Id, null, null, "hr_manager", CancellationToken.None);
        Assert.Equal(v1.Id, assign.CopySourceVersionId);
        Assert.Equal(1, assign.CopySourceVersionNo);
        Assert.Equal(1, assign.CopyableAllCount);
        Assert.Equal(1, assign.CopyableCompletedCount);
        Assert.Equal(0, assign.CopyableIncompleteCount);
        Assert.Single(assign.CopySourceOptions);

        await assign.OnPostCopyFromPreviousVersionAsync(course.Id, v1.Id, "completed", null, null, "hr_manager", CancellationToken.None);
        Assert.True(await db.CourseEnrollments.AnyAsync(e => e.CourseId == course.Id && e.EmployeeId == emp1Id && e.CourseVersionId == v3LiveId && e.DeletedAt == null));

        // After publishing v4, CopySourceOptions lists both v3 (E1 & E2) and v1 (E1), skipping empty v2
        Assert.True((await courseAccess.AssignEmployeesAsync(course.Id, [emp2Id], admin, v3LiveId)).Succeeded);
        var createV4 = await versionSvc.CreateNewVersionFromAsync(course.Id, v3LiveId, admin, "v4 release");
        Assert.True(createV4.Succeeded);
        Assert.True((await versionSvc.PublishVersionAsync(course.Id, createV4.VersionId!.Value, admin)).Succeeded);

        var assignV4 = new AssignUsersModel(db, nav, companyCtx, courseAccess, audit, versionSvc) { PageContext = CreatePageContext(admin) };
        await assignV4.OnGetAsync(course.Id, null, null, "hr_manager", CancellationToken.None);
        Assert.True(assignV4.HasPreviousVersions);
        Assert.Equal([3, 1], assignV4.CopySourceOptions.Select(o => o.VersionNo).ToArray());
        Assert.Equal(2, assignV4.CopySourceOptions.First(o => o.VersionNo == 3).AllCount);
        Assert.Equal(2, assignV4.CopySourceOptions.First(o => o.VersionNo == 3).TotalCount);
        Assert.Equal(1, assignV4.CopySourceOptions.First(o => o.VersionNo == 1).AllCount);
        Assert.Equal(1, assignV4.CopySourceOptions.First(o => o.VersionNo == 1).TotalCount);

        // Once all learners from v3 (E1 & E2) are copied into v4, Version Rollover stays populated (0 remaining, TotalCount preserved) so the card never vanishes
        await assignV4.OnPostCopyFromPreviousVersionAsync(course.Id, v3LiveId, "all", null, null, "hr_manager", CancellationToken.None);
        var assignV4AfterCopy = new AssignUsersModel(db, nav, companyCtx, courseAccess, audit, versionSvc) { PageContext = CreatePageContext(admin) };
        await assignV4AfterCopy.OnGetAsync(course.Id, null, null, "hr_manager", CancellationToken.None);
        Assert.True(assignV4AfterCopy.HasPreviousVersions);
        Assert.Equal(v3LiveId, assignV4AfterCopy.CopySourceVersionId);
        Assert.Equal(3, assignV4AfterCopy.CopySourceVersionNo);
        Assert.Equal(0, assignV4AfterCopy.CopyableAllCount);
        Assert.Equal(2, assignV4AfterCopy.CopySourceTotalCount);
        Assert.Equal([3, 1], assignV4AfterCopy.CopySourceOptions.Select(o => o.VersionNo).ToArray());
        Assert.Equal(0, assignV4AfterCopy.CopySourceOptions.First(o => o.VersionNo == 3).AllCount);
        Assert.Equal(2, assignV4AfterCopy.CopySourceOptions.First(o => o.VersionNo == 3).TotalCount);
    }

    [Fact]
    public async Task Records_Paginates_By_25_While_Preserving_Totals_And_Full_Csv_Export()
    {
        await using var db = fixture.NewContext();
        var (compId, deptId, adminEmpId, adminUserId, _, _, _, _) = await SeedCompanyAndStaffAsync(db);
        var now = DateTimeOffset.UtcNow;

        var reportNav = new TestNavigation(
            ("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, true, false, false)),
            ("training-records", new ModuleAccess(6, "TRAINING_RECORDS", "Training Records", "training-records", "Learning", true, true, true, true, true, false))
        );
        var companyCtx = new TestCompanyContext(compId);
        var audit = new RecordingAuditWriter();
        var courseAccess = new CourseAccessService(db, reportNav, companyCtx, audit);
        var hrAdmin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");

        Interlocked.Add(ref seed, 100);
        var empIds = new List<long>(28);
        for (var i = 0; i < 28; i++)
        {
            var eId = Interlocked.Increment(ref seed);
            empIds.Add(eId);
            db.Employees.Add(new Employee
            {
                Id = eId,
                CompanyId = compId,
                DepartmentId = deptId,
                FullName = $"Learner {i:00}",
                EmployeeNo = $"PG_{eId}",
                IsActive = true,
                CreatedAt = now
            });
        }
        await db.SaveChangesAsync();

        var companyCourse = new Course
        {
            Id = Interlocked.Increment(ref seed),
            CompanyId = compId,
            Title = "Paginated Company Course",
            Status = "Published",
            TargetAudienceType = "ASSIGNED_ONLY",
            CreatedAt = now
        };
        db.Courses.Add(companyCourse);
        await db.SaveChangesAsync();

        var compV1 = new CourseVersion { CourseId = companyCourse.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(compV1);
        await db.SaveChangesAsync();

        Assert.True((await courseAccess.AssignEmployeesAsync(companyCourse.Id, empIds, hrAdmin, compV1.Id)).Succeeded);

        var compEnrs = await db.CourseEnrollments
            .Where(e => e.CourseId == companyCourse.Id && e.CompanyId == compId && e.DeletedAt == null)
            .OrderBy(e => e.EmployeeId)
            .ToListAsync();
        Assert.Equal(28, compEnrs.Count);
        for (var i = 0; i < 14; i++)
        {
            compEnrs[i].Status = "Completed";
            compEnrs[i].ProgressPercentage = 100;
            compEnrs[i].CompletionDate = now.AddMinutes(-i);
        }
        await db.SaveChangesAsync();

        var recordsP1 = new RecordsModel(db, reportNav, companyCtx)
        {
            PageContext = CreatePageContext(hrAdmin),
            CourseId = companyCourse.Id,
            View = "learners",
            PageNumber = 1
        };
        await recordsP1.OnGetAsync("hr_manager", CancellationToken.None);
        Assert.Equal(25, recordsP1.Records.Count);
        Assert.Equal(28, recordsP1.TotalRecords);
        Assert.Equal(28, recordsP1.TotalFilteredRecords);
        Assert.Equal(2, recordsP1.TotalPages);
        Assert.Equal(1, recordsP1.PageNumber);
        Assert.Equal(14, recordsP1.CompletedRecords);
        Assert.Equal(14, recordsP1.InProgressRecords);

        var recordsP2 = new RecordsModel(db, reportNav, companyCtx)
        {
            PageContext = CreatePageContext(hrAdmin),
            CourseId = companyCourse.Id,
            View = "learners",
            PageNumber = 2
        };
        await recordsP2.OnGetAsync("hr_manager", CancellationToken.None);
        Assert.Equal(3, recordsP2.Records.Count);
        Assert.Equal(28, recordsP2.TotalFilteredRecords);
        Assert.Equal(2, recordsP2.PageNumber);

        var csvResult = Assert.IsType<FileContentResult>(await recordsP2.OnGetExportCsvAsync(CancellationToken.None));
        var csvLines = System.Text.Encoding.UTF8.GetString(csvResult.FileContents).Trim('\uFEFF', '\r', '\n').Split('\n');
        Assert.Equal(29, csvLines.Length); // 1 header + all 28 rows regardless of PageNumber
    }

    [Fact]
    public async Task Audit_SingleQuery_GroupBy_Computes_Exact_Lms_Kpi_Counts()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, _, _, _, _) = await SeedCompanyAndStaffAsync(db);
        var otherCompId = compId + 9999;
        var now = DateTimeOffset.UtcNow;

        var auditNav = new TestNavigation(
            ("learning-audit-trail", new ModuleAccess(9, "LEARNING_AUDIT_TRAIL", "Audit Trail", "learning-audit-trail", "Learning", true, false, false, false, false, false)),
            ("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, true, false, false))
        );
        var companyCtx = new TestCompanyContext(compId);
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");

        db.AuditLogs.AddRange(
            new AuditLog { CompanyId = compId, EntityType = "Course", ActionDescription = "C1", CreatedAt = now },
            new AuditLog { CompanyId = compId, EntityType = "Course", ActionDescription = "C2", CreatedAt = now },
            new AuditLog { CompanyId = compId, EntityType = "CourseModule", ActionDescription = "M1", CreatedAt = now },
            new AuditLog { CompanyId = compId, EntityType = "CourseEnrollment", ActionDescription = "E1", CreatedAt = now },
            new AuditLog { CompanyId = compId, EntityType = "CourseEnrollment", ActionDescription = "E2", CreatedAt = now },
            new AuditLog { CompanyId = compId, EntityType = "CourseEnrollment", ActionDescription = "E3", CreatedAt = now },
            new AuditLog { CompanyId = compId, EntityType = "CourseCertificate", ActionDescription = "Cert1", CreatedAt = now },
            new AuditLog { CompanyId = compId, EntityType = "CourseQuiz", ActionDescription = "Q1", CreatedAt = now },
            new AuditLog { CompanyId = compId, EntityType = "CourseQuiz", ActionDescription = "Q2", CreatedAt = now },
            new AuditLog { CompanyId = compId, EntityType = "PayrollRun", ActionDescription = "Ignored", CreatedAt = now },
            new AuditLog { CompanyId = otherCompId, EntityType = "Course", ActionDescription = "OtherCompany", CreatedAt = now }
        );
        await db.SaveChangesAsync();

        var auditModel = new AuditModel(db, auditNav, companyCtx, new FixedCompanyTimeService(DateOnly.FromDateTime(now.UtcDateTime)))
        {
            PageContext = CreatePageContext(admin)
        };
        var result = await auditModel.OnGetAsync("hr_manager", CancellationToken.None);
        Assert.IsType<PageResult>(result);
        Assert.Equal(9, auditModel.TotalLogsCount);
        Assert.Equal(3, auditModel.CourseOpsCount);
        Assert.Equal(3, auditModel.EnrollmentsCount);
        Assert.Equal(3, auditModel.AssessmentAndCertCount);
    }

    [Fact]
    public async Task Draft_PreAssign_Stages_Learners_Without_Live_Enrollments_And_Enrolls_On_Publish()
    {
        await using var db = fixture.NewContext();
        var (compId, deptId, adminEmpId, adminUserId, emp1Id, emp1UserId, emp2Id, emp2UserId) = await SeedCompanyAndStaffAsync(db);
        Interlocked.Add(ref seed, 100);

        var now = DateTimeOffset.UtcNow;
        var emp3Id = Interlocked.Increment(ref seed);
        var emp4Id = Interlocked.Increment(ref seed);
        var inactiveEmpId = Interlocked.Increment(ref seed);
        db.Employees.AddRange(
            new Employee { Id = emp3Id, CompanyId = compId, DepartmentId = deptId, FullName = "PreAssign Three", EmployeeNo = $"PA_{emp3Id}", IsActive = true, CreatedAt = now },
            new Employee { Id = emp4Id, CompanyId = compId, DepartmentId = deptId, FullName = "PreAssign Four", EmployeeNo = $"PA_{emp4Id}", IsActive = true, CreatedAt = now },
            new Employee { Id = inactiveEmpId, CompanyId = compId, DepartmentId = deptId, FullName = "PreAssign Inactive", EmployeeNo = $"PA_{inactiveEmpId}", IsActive = false, CreatedAt = now }
        );

        // Separate company + employee for cross-company rejection verification
        var otherCompId = Interlocked.Increment(ref seed);
        var otherDeptId = Interlocked.Increment(ref seed);
        var otherEmpId = Interlocked.Increment(ref seed);
        db.Companies.Add(new Company { Id = otherCompId, CompanyName = $"OtherCo {otherCompId}", Timezone = "Asia/Kuala_Lumpur", CreatedAt = now });
        db.Departments.Add(new Department { Id = otherDeptId, CompanyId = otherCompId, DepartmentCode = "OTH", DepartmentName = "Other Dept", IsActive = true, CreatedAt = now });
        db.Employees.Add(new Employee { Id = otherEmpId, CompanyId = otherCompId, DepartmentId = otherDeptId, FullName = "Foreign Emp", EmployeeNo = $"FO_{otherEmpId}", IsActive = true, CreatedAt = now });
        await db.SaveChangesAsync();

        var nav = new TestNavigation(
            ("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, true, false, false)),
            ("learning-assign-users", new ModuleAccess(2, "LEARNING_ASSIGN_USERS", "Assign Users", "learning-assign-users", "Learning", true, true, true, true, false, false)),
            ("my-training", new ModuleAccess(3, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false))
        );
        var learnerNav = new TestNavigation(
            ("my-training", new ModuleAccess(3, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)),
            ("course-catalogue", new ModuleAccess(4, "COURSE_CATALOGUE", "Catalogue", "course-catalogue", "Learning", true, false, false, false, false, false))
        );
        var companyCtx = new TestCompanyContext(compId);
        var audit = new RecordingAuditWriter();
        var contentSvc = new CourseContentService(db);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);
        var learnerAccessSvc = new CourseAccessService(db, learnerNav, companyCtx, audit);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc, courseAccess);
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");
        var learner1 = CreatePrincipal(compId, emp1Id, emp1UserId, "EMPLOYEE");
        var learner2 = CreatePrincipal(compId, emp2Id, emp2UserId, "EMPLOYEE");

        var draftCourse = new Course
        {
            Id = Interlocked.Increment(ref seed),
            CompanyId = compId,
            Title = "Draft PreAssign Lifecycle",
            Status = "Draft",
            TargetAudienceType = "ASSIGNED_ONLY",
            DueDays = 14,
            CreatedAt = now
        };
        db.Courses.Add(draftCourse);
        await db.SaveChangesAsync();

        var v1 = await versionSvc.EnsureDefaultVersionAsync(draftCourse.Id);
        db.CourseModules.Add(new CourseModule
        {
            CourseId = draftCourse.Id,
            CourseVersionId = v1.Id,
            Title = "Draft V1 Module",
            DurationMinutes = 10,
            SortOrder = 1,
            CreatedAt = now,
            Blocks = [new CourseContentBlock { BlockType = "Markdown", Content = "V1 Body", SortOrder = 1, CreatedAt = now }]
        });
        await db.SaveChangesAsync();

        // 1. Standalone Draft v1 automatically enters Pre-Assign Mode in AssignUsersModel
        var assignDraft = new AssignUsersModel(db, nav, companyCtx, courseAccess, audit, versionSvc) { PageContext = CreatePageContext(admin) };
        await assignDraft.OnGetAsync(draftCourse.Id, null, null, "hr_manager", CancellationToken.None);
        Assert.True(assignDraft.IsPreAssignMode);
        Assert.True(assignDraft.CanPreAssignToTargetDraft);
        Assert.False(assignDraft.CanAssignToLatestPublished);
        Assert.Equal(v1.Id, assignDraft.TargetVersionId);
        Assert.Equal(1, assignDraft.TargetVersionNo);

        // Stage Emp 1 with 10-day override; verify ZERO live enrollments and course remains invisible to Emp 1
        await assignDraft.OnPostPreAssignAsync(draftCourse.Id, v1.Id, [emp1Id], 10, null, "hr_manager", CancellationToken.None);
        Assert.Equal(1, await db.CourseVersionPreAssignments.CountAsync(p => p.CourseVersionId == v1.Id && p.DeletedAt == null));
        Assert.Equal(0, await db.CourseEnrollments.CountAsync(e => e.CourseId == draftCourse.Id && e.DeletedAt == null));
        Assert.Equal(0, await db.NotificationRecipients.CountAsync(n => n.EntityId == draftCourse.Id));

        var draftAccess = await learnerAccessSvc.ValidateCourseAccessAsync(draftCourse.Id, learner1);
        Assert.False(draftAccess.IsAllowed);
        var myTrainingDraft = new MyTrainingModel(db, learnerNav, companyCtx, learnerAccessSvc, audit) { PageContext = CreatePageContext(learner1) };
        await myTrainingDraft.OnGetAsync("employee", CancellationToken.None);
        Assert.DoesNotContain(myTrainingDraft.ActionRequired, r => r.CourseId == draftCourse.Id);
        Assert.DoesNotContain(myTrainingDraft.InProgress, r => r.CourseId == draftCourse.Id);
        Assert.DoesNotContain(myTrainingDraft.Completed, r => r.CourseId == draftCourse.Id);

        // Manage reports PreAssignedCount == 1 on Draft v1
        var manage = new ManageModel(db, nav, companyCtx, audit, courseAccess, versionSvc) { PageContext = CreatePageContext(admin) };
        await manage.OnGetAsync("hr_manager", "courses", null, null, null, CancellationToken.None);
        var manageV1Row = Assert.Single(manage.DisplayRows, r => r.Id == draftCourse.Id);
        Assert.Equal(1, manageV1Row.PreAssignedCount);

        // Remove single pre-assignment, re-stage Emp 1 + Emp 2, verify duplicate guard doesn't double-insert
        var stagedId = await db.CourseVersionPreAssignments.Where(p => p.CourseVersionId == v1.Id && p.DeletedAt == null).Select(p => p.Id).SingleAsync();
        await assignDraft.OnPostRemovePreAssignmentAsync(draftCourse.Id, v1.Id, stagedId, "hr_manager", CancellationToken.None);
        Assert.Equal(0, await db.CourseVersionPreAssignments.CountAsync(p => p.CourseVersionId == v1.Id && p.DeletedAt == null));

        await assignDraft.OnPostPreAssignAsync(draftCourse.Id, v1.Id, [emp1Id, emp2Id], 10, null, "hr_manager", CancellationToken.None);
        await assignDraft.OnPostPreAssignAsync(draftCourse.Id, v1.Id, [emp1Id], 10, null, "hr_manager", CancellationToken.None);
        Assert.Equal(2, await db.CourseVersionPreAssignments.CountAsync(p => p.CourseVersionId == v1.Id && p.DeletedAt == null));

        // Security guards: view-only user gets Forbid, cross-company employee rejected
        var readOnlyNav = new TestNavigation(("learning-assign-users", new ModuleAccess(2, "LEARNING_ASSIGN_USERS", "Assign Users", "learning-assign-users", "Learning", false, false, false, false, false, false)));
        var readOnlyAssign = new AssignUsersModel(db, readOnlyNav, companyCtx, courseAccess, audit, versionSvc) { PageContext = CreatePageContext(admin) };
        Assert.IsType<ForbidResult>(await readOnlyAssign.OnPostPreAssignAsync(draftCourse.Id, v1.Id, [emp3Id], null, null, "hr_manager", CancellationToken.None));

        await assignDraft.OnPostPreAssignAsync(draftCourse.Id, v1.Id, [otherEmpId], null, null, "hr_manager", CancellationToken.None);
        Assert.Contains("active company", assignDraft.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // 2. Publish Draft v1 -> automatically enrolls Emp 1 & Emp 2 cleanly and consumes pre-assignments
        var pubV1 = await versionSvc.PublishVersionAsync(draftCourse.Id, v1.Id, admin);
        Assert.True(pubV1.Succeeded);
        Assert.Equal(2, pubV1.PreAssignedEnrolledCount);
        Assert.Equal(0, await db.CourseVersionPreAssignments.CountAsync(p => p.CourseVersionId == v1.Id && p.DeletedAt == null));

        var v1Enrollments = await db.CourseEnrollments.Where(e => e.CourseId == draftCourse.Id && e.CourseVersionId == v1.Id && e.DeletedAt == null).ToListAsync();
        Assert.Equal(2, v1Enrollments.Count);
        Assert.All(v1Enrollments, e =>
        {
            Assert.Equal("ASSIGNED", e.EnrolSource);
            Assert.NotNull(e.DueDate);
            var deltaDays = (e.DueDate!.Value - e.EnrolledAt).TotalDays;
            Assert.InRange(deltaDays, 9.9, 10.1);
        });

        // Cannot pre-assign to an already-published version
        await assignDraft.OnPostPreAssignAsync(draftCourse.Id, v1.Id, [emp3Id], null, null, "hr_manager", CancellationToken.None);
        Assert.Contains("Draft", assignDraft.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // Emp 1 completes v1; Emp 2 stays In Progress on v1
        var e1V1 = v1Enrollments.Single(e => e.EmployeeId == emp1Id);
        e1V1.Status = "Completed";
        e1V1.ProgressPercentage = 100;
        e1V1.CompletionDate = now;
        await db.SaveChangesAsync();

        // 3. Create Draft v2 with AvailableUntil = today + 5 days (Next Version alongside Published v1)
        var companyToday = await new CompanyTimeService(db, companyCtx).GetTodayForCompanyAsync(compId);
        var createV2 = await versionSvc.CreateNewVersionFromAsync(draftCourse.Id, v1.Id, admin, "v2 update");
        Assert.True(createV2.Succeeded);
        var v2DraftId = createV2.VersionId!.Value;
        Assert.True((await versionSvc.UpdateAvailabilityDatesAsync(draftCourse.Id, v2DraftId, null, companyToday.AddDays(5), admin)).Succeeded);

        // Open AssignUsers for Draft v2 via ?versionId=v2DraftId -> Rollover copies only completed v1 learners (Emp 1) into Draft v2 queue
        var assignV2Draft = new AssignUsersModel(db, nav, companyCtx, courseAccess, audit, versionSvc) { PageContext = CreatePageContext(admin) };
        await assignV2Draft.OnGetAsync(draftCourse.Id, null, null, "hr_manager", CancellationToken.None, v2DraftId);
        Assert.True(assignV2Draft.IsPreAssignMode);
        Assert.Equal(v2DraftId, assignV2Draft.TargetVersionId);
        Assert.Equal(2, assignV2Draft.TargetVersionNo);
        Assert.Equal(v1.Id, assignV2Draft.CopySourceVersionId);
        Assert.Equal(1, assignV2Draft.CopyableCompletedCount);
        Assert.Equal(1, assignV2Draft.CopyableIncompleteCount);

        await assignV2Draft.OnPostCopyPreAssignFromVersionAsync(draftCourse.Id, v2DraftId, v1.Id, "completed", 30, null, "hr_manager", CancellationToken.None);
        // Directly pre-assign Emp 3 with an explicit due date beyond v2.AvailableUntil to verify due-date clamping on publish
        await assignV2Draft.OnPostPreAssignAsync(draftCourse.Id, v2DraftId, [emp3Id], null, companyToday.AddDays(20), "hr_manager", CancellationToken.None);

        // Also simulate a stale pre-assignment for an inactive employee
        db.CourseVersionPreAssignments.Add(new CourseVersionPreAssignment
        {
            CompanyId = compId,
            CourseId = draftCourse.Id,
            CourseVersionId = v2DraftId,
            EmployeeId = inactiveEmpId,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        // No live v2 enrollments exist yet while v2 is still Draft
        Assert.Equal(0, await db.CourseEnrollments.CountAsync(e => e.CourseId == draftCourse.Id && e.CourseVersionId == v2DraftId && e.DeletedAt == null));

        // Manage row for Draft v2 exposes PreAssignedCount = 2 (Emp 1 + Emp 3; inactiveEmpId filtered out) and CanAssignStaff = true
        await manage.OnGetAsync("hr_manager", "courses", null, null, null, CancellationToken.None);
        var v2DraftManageRow = Assert.Single(manage.DisplayRows, r => r.Id == draftCourse.Id && r.IsDraftRevisionRow);
        Assert.Equal(2, v2DraftManageRow.PreAssignedCount);
        Assert.True(v2DraftManageRow.CanAssignStaff);

        // 4. Publish Draft v2 -> retires v1, enrolls Emp 1 + Emp 3 (clamped to AvailableUntil), ignores & cleans inactiveEmpId
        var pubV2 = await versionSvc.PublishVersionAsync(draftCourse.Id, v2DraftId, admin);
        Assert.True(pubV2.Succeeded);
        Assert.Equal(2, pubV2.PreAssignedEnrolledCount);
        Assert.Equal(0, await db.CourseVersionPreAssignments.CountAsync(p => p.CourseVersionId == v2DraftId && p.DeletedAt == null));

        var v2Enrollments = await db.CourseEnrollments.Where(e => e.CourseId == draftCourse.Id && e.CourseVersionId == v2DraftId && e.DeletedAt == null).ToListAsync();
        Assert.Equal(2, v2Enrollments.Count);
        Assert.Contains(v2Enrollments, e => e.EmployeeId == emp1Id);
        Assert.Contains(v2Enrollments, e => e.EmployeeId == emp3Id);
        Assert.DoesNotContain(v2Enrollments, e => e.EmployeeId == emp2Id);
        Assert.DoesNotContain(v2Enrollments, e => e.EmployeeId == inactiveEmpId);

        var maxAllowedDueUtc = CourseVersionService.ToEndOfDayUtc(companyToday.AddDays(5), CompanyTimeService.Resolve("Asia/Kuala_Lumpur"))!.Value;
        Assert.All(v2Enrollments, e => Assert.Equal(maxAllowedDueUtc, e.DueDate));

        // 5. Draft v3 with pre-assignments can be cleared and discarded without blocking or affecting Published v2
        var createV3 = await versionSvc.CreateNewVersionFromAsync(draftCourse.Id, v2DraftId, admin, "v3 temp");
        Assert.True(createV3.Succeeded);
        var v3DraftId = createV3.VersionId!.Value;
        await assignV2Draft.OnPostPreAssignAsync(draftCourse.Id, v3DraftId, [emp4Id], null, null, "hr_manager", CancellationToken.None);
        await assignV2Draft.OnPostClearPreAssignmentsAsync(draftCourse.Id, v3DraftId, "hr_manager", CancellationToken.None);
        Assert.Equal(0, await db.CourseVersionPreAssignments.CountAsync(p => p.CourseVersionId == v3DraftId && p.DeletedAt == null));

        await assignV2Draft.OnPostPreAssignAsync(draftCourse.Id, v3DraftId, [emp4Id], null, null, "hr_manager", CancellationToken.None);
        var discardV3 = await versionSvc.DiscardDraftVersionAsync(draftCourse.Id, v3DraftId, admin);
        Assert.True(discardV3.Succeeded);
        Assert.Equal(0, await db.CourseVersionPreAssignments.CountAsync(p => p.CourseVersionId == v3DraftId && p.DeletedAt == null));
        Assert.Equal("Published", (await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == v2DraftId)).Status);

        // 6. AutoEnroll = true course preserves pre-assigned DueDaysOverride before auto-enrolling remaining staff on publish
        var autoCourse = new Course
        {
            Id = Interlocked.Increment(ref seed),
            CompanyId = compId,
            Title = "AutoEnroll PreAssign Course",
            Status = "Draft",
            TargetAudienceType = "ALL",
            AutoEnroll = true,
            DueDays = 30,
            CreatedAt = now
        };
        db.Courses.Add(autoCourse);
        await db.SaveChangesAsync();

        var autoV1 = await versionSvc.EnsureDefaultVersionAsync(autoCourse.Id);
        db.CourseModules.Add(new CourseModule
        {
            CourseId = autoCourse.Id,
            CourseVersionId = autoV1.Id,
            Title = "Auto Module",
            DurationMinutes = 5,
            SortOrder = 1,
            CreatedAt = now,
            Blocks = [new CourseContentBlock { BlockType = "Markdown", Content = "Auto Body", SortOrder = 1, CreatedAt = now }]
        });
        await db.SaveChangesAsync();

        await assignDraft.OnPostPreAssignAsync(autoCourse.Id, autoV1.Id, [emp1Id], 3, null, "hr_manager", CancellationToken.None);
        var pubAuto = await versionSvc.PublishVersionAsync(autoCourse.Id, autoV1.Id, admin);
        Assert.True(pubAuto.Succeeded);
        Assert.Equal(1, pubAuto.PreAssignedEnrolledCount);

        var emp1AutoEnr = await db.CourseEnrollments.SingleAsync(e => e.CourseId == autoCourse.Id && e.EmployeeId == emp1Id && e.DeletedAt == null);
        Assert.Equal("ASSIGNED", emp1AutoEnr.EnrolSource);
        Assert.InRange((emp1AutoEnr.DueDate!.Value - emp1AutoEnr.EnrolledAt).TotalDays, 2.9, 3.1);
        Assert.True(await db.CourseEnrollments.AnyAsync(e => e.CourseId == autoCourse.Id && e.EmployeeId == emp2Id && e.DeletedAt == null));
    }

    [Fact]
    public async Task PerVersion_CourseDetails_Snapshot_Isolates_Draft_And_Refreshes_Overlapping_Skills_On_New_Version_Completion()
    {
        await using var db = fixture.NewContext();
        var (compId, _, adminEmpId, adminUserId, emp1Id, emp1UserId, _, _) = await SeedCompanyAndStaffAsync(db);
        Interlocked.Add(ref seed, 100);

        var nav = new TestNavigation(
            ("courses-training", new ModuleAccess(1, "COURSES_TRAINING", "Course Management", "courses-training", "Learning", true, true, true, true, false, false)),
            ("learning-assign-users", new ModuleAccess(2, "LEARNING_ASSIGN_USERS", "Assign Users", "learning-assign-users", "Learning", true, true, true, true, false, false)),
            ("my-training", new ModuleAccess(3, "MY_TRAINING", "My Training", "my-training", "Learning", true, true, false, false, false, false)),
            ("training-records", new ModuleAccess(4, "TRAINING_RECORDS", "Training Records", "training-records", "Learning", true, false, false, false, false, false))
        );
        var companyCtx = new TestCompanyContext(compId);
        var audit = new RecordingAuditWriter();
        var contentSvc = new CourseContentService(db);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);
        var versionSvc = new CourseVersionService(db, nav, companyCtx, audit, contentSvc, courseAccess);
        var certSvc = new CourseCertificateService(db);
        var skillSvc = new SkillEarningService(db, audit);
        var admin = CreatePrincipal(compId, adminEmpId, adminUserId, "HR_MANAGER");
        var learner1 = CreatePrincipal(compId, emp1Id, emp1UserId, "EMPLOYEE");

        // 1. Create & publish v1 via CourseEditModel
        var createEdit = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc)
        {
            PageContext = CreatePageContext(admin),
            SubmitAction = "publish",
            Input = new CourseEditModel.CourseInputForm
            {
                Title = "Safety Basics v1",
                Category = "Compliance",
                Description = "V1 Desc",
                Skills = "PDPA, Fire Safety",
                DurationMinutes = 10,
                IsMandatory = false,
                TrainingType = "ONLINE",
                CertificateValidityMonths = 12,
                Modules =
                [
                    new CourseEditModel.ModuleInput
                    {
                        Title = "V1 Intro",
                        DurationMinutes = 10,
                        Blocks = [new CourseEditModel.BlockInput { BlockType = "Text", Content = "V1 body" }]
                    }
                ]
            }
        };
        var createRes = Assert.IsType<RedirectToPageResult>(await createEdit.OnPostAsync("hr_manager", CancellationToken.None));
        var courseId = Convert.ToInt64(createRes.RouteValues!["id"]!);
        var v1Id = Convert.ToInt64(createRes.RouteValues!["versionId"]!);

        var v1Entity = await db.CourseVersions.AsNoTracking().SingleAsync(v => v.Id == v1Id);
        Assert.Equal("Safety Basics v1", v1Entity.Title);
        Assert.Equal("Compliance", v1Entity.Category);
        Assert.Equal("PDPA, Fire Safety", v1Entity.Skills);
        Assert.False(v1Entity.IsMandatory);
        Assert.Equal(12, v1Entity.CertificateValidityMonths);

        // 2. Emp 1 completes v1 -> earns PDPA + Fire Safety + 12-month v1 certificate
        Assert.True((await courseAccess.AssignEmployeesAsync(courseId, [emp1Id], admin, v1Id)).Succeeded);
        var enrV1 = await db.CourseEnrollments.SingleAsync(e => e.CourseId == courseId && e.EmployeeId == emp1Id && e.CourseVersionId == v1Id);
        var v1CompletedAt = DateTimeOffset.UtcNow.AddDays(-5);
        enrV1.Status = "Completed";
        enrV1.ProgressPercentage = 100;
        enrV1.CompletionDate = v1CompletedAt;
        await db.SaveChangesAsync();

        var v1Awarded = await skillSvc.AwardSkillsForCourseCompletionAsync(enrV1.Id);
        Assert.Equal(2, v1Awarded.Count);
        var courseForCert1 = await db.Courses.AsNoTracking().SingleAsync(c => c.Id == courseId);
        var certV1 = await certSvc.IssueOrRenewCertificateAsync(enrV1, courseForCert1);
        Assert.NotNull(certV1);
        Assert.NotNull(certV1!.ExpiryDate);
        Assert.InRange((certV1.ExpiryDate!.Value - certV1.IssueDate).TotalDays, 360, 370);

        // 3. Create Draft v2 and edit ALL Step 1 Course Details on Draft v2 (without publishing)
        var createV2 = await versionSvc.CreateNewVersionFromAsync(courseId, v1Id, admin, "v2 overhaul");
        Assert.True(createV2.Succeeded);
        var v2Id = createV2.VersionId!.Value;

        var editV2 = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc)
        {
            PageContext = CreatePageContext(admin),
            CourseId = courseId,
            VersionId = v2Id,
            SubmitAction = "save",
            Input = new CourseEditModel.CourseInputForm
            {
                Title = "Safety Advanced v2",
                Category = "Security",
                Description = "V2 Desc",
                Skills = "PDPA, AI Safety",
                DurationMinutes = 25,
                IsMandatory = true,
                TrainingType = "WEBINAR",
                CertificateValidityMonths = 24,
                Modules =
                [
                    new CourseEditModel.ModuleInput
                    {
                        Title = "V2 Deep Dive",
                        DurationMinutes = 25,
                        Blocks = [new CourseEditModel.BlockInput { BlockType = "Text", Content = "V2 body" }]
                    }
                ]
            }
        };
        Assert.IsType<RedirectToPageResult>(await editV2.OnPostAsync("hr_manager", CancellationToken.None));

        // Live dbo.courses and Published v1 MUST remain 100% untouched while v2 is still Draft!
        var liveCourseWhileDraft = await db.Courses.AsNoTracking().SingleAsync(c => c.Id == courseId);
        Assert.Equal("Safety Basics v1", liveCourseWhileDraft.Title);
        Assert.Equal("Compliance", liveCourseWhileDraft.Category);
        Assert.Equal("V1 Desc", liveCourseWhileDraft.Description);
        Assert.Equal("PDPA, Fire Safety", liveCourseWhileDraft.Skills);
        Assert.False(liveCourseWhileDraft.IsMandatory);
        Assert.Equal("ONLINE", liveCourseWhileDraft.TrainingType);
        Assert.Equal(12, liveCourseWhileDraft.CertificateValidityMonths);
        Assert.Equal(10, liveCourseWhileDraft.DurationMinutes);

        // CourseEdit loads v1 metadata on v1 and v2 metadata on v2 independently
        var viewV1 = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc) { PageContext = CreatePageContext(admin), VersionId = v1Id };
        await viewV1.OnGetAsync(courseId, "hr_manager", CancellationToken.None);
        Assert.Equal("Safety Basics v1", viewV1.Input.Title);
        Assert.Equal("PDPA, Fire Safety", viewV1.Input.Skills);
        Assert.False(viewV1.Input.IsMandatory);

        var viewV2 = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc) { PageContext = CreatePageContext(admin), VersionId = v2Id };
        await viewV2.OnGetAsync(courseId, "hr_manager", CancellationToken.None);
        Assert.Equal("Safety Advanced v2", viewV2.Input.Title);
        Assert.Equal("PDPA, AI Safety", viewV2.Input.Skills);
        Assert.True(viewV2.Input.IsMandatory);

        // Manage shows Published v1 row with v1 metadata and Draft v2 row with v2 metadata
        var manage = new ManageModel(db, nav, companyCtx, audit, courseAccess, versionSvc) { PageContext = CreatePageContext(admin) };
        await manage.OnGetAsync("hr_manager", "courses", null, null, null, CancellationToken.None);
        var pubRow = Assert.Single(manage.DisplayRows, r => r.Id == courseId && !r.IsDraftRevisionRow);
        var draftRow = Assert.Single(manage.DisplayRows, r => r.Id == courseId && r.IsDraftRevisionRow);
        Assert.Equal("Safety Basics v1", pubRow.Title);
        Assert.False(pubRow.IsMandatory);
        Assert.Equal("Safety Advanced v2", draftRow.Title);
        Assert.True(draftRow.IsMandatory);

        // Emp 1 (who only completed v1) must NOT receive v2's new skill "AI Safety"
        var skillsBeforeV2 = await skillSvc.GetEmployeeEarnedSkillsAsync(emp1Id);
        Assert.Equal(2, skillsBeforeV2.Count);
        Assert.DoesNotContain(skillsBeforeV2, s => s.SkillName == "AI Safety");

        // 4. Publish Draft v2 -> promotes v2 metadata onto dbo.courses while v1 keeps its snapshot & cert title
        var pubV2 = await versionSvc.PublishVersionAsync(courseId, v2Id, admin);
        Assert.True(pubV2.Succeeded);

        var liveCourseAfterV2 = await db.Courses.AsNoTracking().SingleAsync(c => c.Id == courseId);
        Assert.Equal("Safety Advanced v2", liveCourseAfterV2.Title);
        Assert.Equal("Security", liveCourseAfterV2.Category);
        Assert.Equal("PDPA, AI Safety", liveCourseAfterV2.Skills);
        Assert.True(liveCourseAfterV2.IsMandatory);
        Assert.Equal("WEBINAR", liveCourseAfterV2.TrainingType);
        Assert.Equal(24, liveCourseAfterV2.CertificateValidityMonths);
        Assert.Equal(25, liveCourseAfterV2.DurationMinutes);

        // Retired v1 certificate still displays "Safety Basics v1"
        var certPage = new CertificateModel(db, nav, companyCtx) { PageContext = CreatePageContext(learner1) };
        Assert.IsType<PageResult>(await certPage.OnGetAsync(certV1.Id, "employee", CancellationToken.None));
        Assert.Equal("Safety Basics v1", certPage.CourseTitle);

        // Even after v2 is published, Emp 1 still does NOT get "AI Safety" until completing v2!
        var skillsAfterV2Publish = await skillSvc.GetEmployeeEarnedSkillsAsync(emp1Id);
        Assert.Equal(2, skillsAfterV2Publish.Count);
        Assert.DoesNotContain(skillsAfterV2Publish, s => s.SkillName == "AI Safety");

        // 5. Emp 1 completes v2 -> refreshes PDPA (no duplicate!), awards AI Safety, preserves Fire Safety
        Assert.True((await courseAccess.AssignEmployeesAsync(courseId, [emp1Id], admin, v2Id)).Succeeded);
        var enrV2 = await db.CourseEnrollments.SingleAsync(e => e.CourseId == courseId && e.EmployeeId == emp1Id && e.CourseVersionId == v2Id);
        var v2CompletedAt = DateTimeOffset.UtcNow;
        enrV2.Status = "Completed";
        enrV2.ProgressPercentage = 100;
        enrV2.CompletionDate = v2CompletedAt;
        await db.SaveChangesAsync();

        var v2Awarded = await skillSvc.AwardSkillsForCourseCompletionAsync(enrV2.Id);
        Assert.Equal(2, v2Awarded.Count); // 1 new (AI Safety) + 1 refreshed (PDPA)
        var certV2 = await certSvc.IssueOrRenewCertificateAsync(enrV2, liveCourseAfterV2);
        Assert.NotNull(certV2);
        Assert.InRange((certV2!.ExpiryDate!.Value - certV2.IssueDate).TotalDays, 725, 740); // ~24 months

        var finalSkills = await skillSvc.GetEmployeeEarnedSkillsAsync(emp1Id);
        Assert.Equal(3, finalSkills.Count);
        var pdpaSkill = Assert.Single(finalSkills, s => s.SkillName == "PDPA");
        Assert.Equal(enrV2.Id, pdpaSkill.EnrollmentId);
        Assert.Equal(certV2.Id, pdpaSkill.CertificateId);
        Assert.Equal("Safety Advanced v2", pdpaSkill.CourseTitle);
        Assert.True(pdpaSkill.EarnedAt >= v2CompletedAt.AddSeconds(-1));

        var aiSkill = Assert.Single(finalSkills, s => s.SkillName == "AI Safety");
        Assert.Equal(enrV2.Id, aiSkill.EnrollmentId);
        Assert.Equal(certV2.Id, aiSkill.CertificateId);

        var fireSkill = Assert.Single(finalSkills, s => s.SkillName == "Fire Safety");
        Assert.Equal(enrV1.Id, fireSkill.EnrollmentId);
        Assert.Equal(certV1.Id, fireSkill.CertificateId);
        Assert.Equal("Safety Basics v1", fireSkill.CourseTitle);

        // Idempotent repeat call on same v2 enrollment returns empty and adds no duplicates
        var repeatAward = await skillSvc.AwardSkillsForCourseCompletionAsync(enrV2.Id);
        Assert.Empty(repeatAward);
        Assert.Equal(3, await db.EmployeeSkills.CountAsync(s => s.EmployeeId == emp1Id && s.CourseId == courseId && s.DeletedAt == null));

        // 6. Clearing nullable fields (Skills, CertificateValidityMonths, Category) on Draft v3 does NOT fall back to v2
        var createV3 = await versionSvc.CreateNewVersionFromAsync(courseId, v2Id, admin, "v3 cleared");
        Assert.True(createV3.Succeeded);
        var v3Id = createV3.VersionId!.Value;
        var editV3 = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc)
        {
            PageContext = CreatePageContext(admin),
            CourseId = courseId,
            VersionId = v3Id,
            SubmitAction = "save",
            Input = new CourseEditModel.CourseInputForm
            {
                Title = "Safety Minimal v3",
                Category = "",
                Description = "",
                Skills = "",
                DurationMinutes = 5,
                IsMandatory = false,
                TrainingType = "ONLINE",
                CertificateValidityMonths = null,
                Modules =
                [
                    new CourseEditModel.ModuleInput
                    {
                        Title = "V3 Short",
                        DurationMinutes = 5,
                        Blocks = [new CourseEditModel.BlockInput { BlockType = "Text", Content = "Short" }]
                    }
                ]
            }
        };
        Assert.IsType<RedirectToPageResult>(await editV3.OnPostAsync("hr_manager", CancellationToken.None));

        var viewV3 = new CourseEditModel(db, nav, companyCtx, audit, contentSvc, versionSvc) { PageContext = CreatePageContext(admin), VersionId = v3Id };
        await viewV3.OnGetAsync(courseId, "hr_manager", CancellationToken.None);
        Assert.Equal("Safety Minimal v3", viewV3.Input.Title);
        Assert.True(string.IsNullOrEmpty(viewV3.Input.Skills));
        Assert.True(string.IsNullOrEmpty(viewV3.Input.Category));
        Assert.Null(viewV3.Input.CertificateValidityMonths);
    }
}
