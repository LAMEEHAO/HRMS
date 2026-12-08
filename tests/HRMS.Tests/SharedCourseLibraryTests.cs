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

public sealed class SharedCourseLibraryTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long seed = 980000;

    private static ModuleAccess CreateAccess(string slug, bool create = true, bool edit = true, bool delete = true, bool approve = true)
        => new(1, slug.ToUpperInvariant().Replace('-', '_'), slug, slug, "Learning", create, edit, delete, approve, true, true);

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

        public void Record(HrmsDbContext context, string entityType, AuditAction action, long entityId, string description, object metadata)
        {
            Records.Add((entityType, action, entityId, description));
            context.AuditLogs.Add(new AuditLog
            {
                EntityType = entityType,
                EntityId = entityId,
                ActionDescription = description,
                MetadataJson = System.Text.Json.JsonSerializer.Serialize(metadata),
                CreatedAt = DateTimeOffset.UtcNow
            });
        }

        public void RecordChanges(string entityType, AuditAction action, long entityId, string description, string? section, IReadOnlyList<AuditChange> changes)
        {
            Records.Add((entityType, action, entityId, description));
        }
    }

    private static ClaimsPrincipal CreatePrincipal(long? companyId, long? employeeId, long userId, string role = "EMPLOYEE")
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Role, role)
        };
        if (employeeId.HasValue) claims.Add(new("employee_id", employeeId.Value.ToString()));
        if (companyId.HasValue) claims.Add(new("company_id", companyId.Value.ToString()));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
    }

    private static PageContext CreatePageContext(ClaimsPrincipal user)
    {
        var httpContext = new DefaultHttpContext { User = user };
        var modelState = new ModelStateDictionary();
        var actionContext = new ActionContext(httpContext, new RouteData(), new Microsoft.AspNetCore.Mvc.RazorPages.PageActionDescriptor(), modelState);
        return new PageContext(actionContext);
    }

    private async Task<(Company C1, Company C2, Department D1, Department D2, Employee E1, Employee E2, UserAccount U1, UserAccount U2, UserAccount AdminUser, Role PlatformRole)> SetupTestDataAsync(HrmsDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.seq_user_platform_roles', 'SO') IS NULL
                CREATE SEQUENCE dbo.seq_user_platform_roles AS bigint START WITH 1 INCREMENT BY 1;

            IF OBJECT_ID('dbo.user_platform_roles', 'U') IS NULL
            BEGIN
                CREATE TABLE dbo.user_platform_roles(
                    id bigint NOT NULL CONSTRAINT DF_user_platform_roles_id DEFAULT(NEXT VALUE FOR dbo.seq_user_platform_roles) PRIMARY KEY,
                    user_id bigint NOT NULL REFERENCES dbo.users(id),
                    role_id bigint NOT NULL REFERENCES dbo.roles(id),
                    is_primary bit NOT NULL CONSTRAINT DF_user_platform_roles_is_primary DEFAULT 0,
                    valid_from date NOT NULL CONSTRAINT DF_user_platform_roles_valid_from DEFAULT CAST(SYSDATETIMEOFFSET() AS date),
                    valid_until date NULL,
                    legacy_user_role_id bigint NULL,
                    CONSTRAINT UQ_user_platform_roles UNIQUE(user_id, role_id)
                );
            END
        """);

        var id = Interlocked.Add(ref seed, 100);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var c1 = new Company { Id = id, CompanyCode = "SC1_" + id, CompanyName = "Shared Co 1", IsActive = true };
        var c2 = new Company { Id = id + 1, CompanyCode = "SC2_" + id, CompanyName = "Shared Co 2", IsActive = true };
        db.Companies.AddRange(c1, c2);

        var d1 = new Department { Id = id, CompanyId = c1.Id, DepartmentCode = "HR", DepartmentName = "Human Resources" };
        var d2 = new Department { Id = id + 1, CompanyId = c2.Id, DepartmentCode = "ENG", DepartmentName = "Engineering" };
        db.Departments.AddRange(d1, d2);

        var e1 = new Employee { Id = id, CompanyId = c1.Id, DepartmentId = d1.Id, FullName = "Emp One", EmployeeNo = "SE1_" + id, IsActive = true, CreatedAt = now };
        var e2 = new Employee { Id = id + 1, CompanyId = c2.Id, DepartmentId = d2.Id, FullName = "Emp Two", EmployeeNo = "SE2_" + id, IsActive = true, CreatedAt = now };
        db.Employees.AddRange(e1, e2);

        var u1 = new UserAccount { Id = id, EmployeeId = e1.Id, Email = $"emp1_{id}@hrms.test", PasswordHash = "hash", IsActive = true, CreatedAt = now };
        var u2 = new UserAccount { Id = id + 1, EmployeeId = e2.Id, Email = $"emp2_{id}@hrms.test", PasswordHash = "hash", IsActive = true, CreatedAt = now };
        var adminUser = new UserAccount { Id = id + 2, Email = $"platform_admin_{id}@hrms.test", PasswordHash = "hash", IsActive = true, CreatedAt = now };
        db.Users.AddRange(u1, u2, adminUser);

        var role = new Role { Id = id, RoleCode = "PLATFORM_MGR_" + id, RoleName = "Platform Manager", IsActive = true, CreatedAt = now };
        db.Roles.Add(role);

        var pur = new PlatformUserRole
        {
            Id = id,
            UserId = adminUser.Id,
            RoleId = role.Id,
            ValidFrom = today.AddDays(-10),
            ValidUntil = today.AddDays(100)
        };
        db.PlatformUserRoles.Add(pur);

        await db.SaveChangesAsync();
        return (c1, c2, d1, d2, e1, e2, u1, u2, adminUser, role);
    }

    [Fact]
    public async Task PlatformAuthorization_BothPlatformMembershipAndModuleRightRequired()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        // 1. User has PlatformUserRole but NO permission on shared-course-library
        var navNoRight = new TestNavigation();
        var companyCtx = new TestCompanyContext(null);
        var courseAccessNoRight = new CourseAccessService(db, navNoRight, companyCtx, audit);
        var serviceNoRight = new SharedCourseLibraryService(db, navNoRight, courseAccessNoRight, audit);

        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");
        var isAuth1 = await serviceNoRight.IsAuthorizedAsync(adminPrincipal);
        Assert.False(isAuth1);

        // 2. User has module right on shared-course-library but is NOT in PlatformUserRoles
        var navWithRight = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var nonPlatformUserPrincipal = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "EMPLOYEE");
        var courseAccessWithRight = new CourseAccessService(db, navWithRight, companyCtx, audit);
        var serviceWithRight = new SharedCourseLibraryService(db, navWithRight, courseAccessWithRight, audit);

        var isAuth2 = await serviceWithRight.IsAuthorizedAsync(nonPlatformUserPrincipal);
        Assert.False(isAuth2);

        // 3. User has BOTH active PlatformUserRole AND module right
        var isAuth3 = await serviceWithRight.IsAuthorizedAsync(adminPrincipal);
        Assert.True(isAuth3);
    }

    [Fact]
    public async Task CompanyUser_CannotEditOrDeleteSharedCourse_AndCannotSeeDraftOrRetired()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;

        var sharedPublished = new Course
        {
            CompanyId = null,
            Title = "Global Code of Conduct",
            Status = "Published",
            EnrolmentMode = "SELF",
            AudienceScope = "ALL",
            CreatedAt = now
        };
        var sharedDraft = new Course
        {
            CompanyId = null,
            Title = "Draft Cyber Policy",
            Status = "Draft",
            EnrolmentMode = "SELF",
            AudienceScope = "ALL",
            CreatedAt = now
        };
        db.Courses.AddRange(sharedPublished, sharedDraft);
        await db.SaveChangesAsync();

        var navHr = new TestNavigation(("courses-training", CreateAccess("courses-training")));
        var companyCtx = new TestCompanyContext(data.C1.Id);
        var courseAccess = new CourseAccessService(db, navHr, companyCtx, audit);

        var hrPrincipal = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "HR_MANAGER");

        // Attempting to toggle publish on shared course from company HR
        var manageModel = new ManageModel(db, navHr, companyCtx, audit, courseAccess)
        {
            PageContext = new PageContext(new ActionContext(new DefaultHttpContext { User = hrPrincipal }, new RouteData(), new PageActionDescriptor()))
        };

        var toggleResult = await manageModel.OnPostTogglePublishAsync(sharedPublished.Id, default);
        Assert.Equal("Shared courses are read-only and cannot be modified by company users.", manageModel.ErrorMessage);

        // Attempting to archive shared course from company HR
        var archiveResult = await manageModel.OnPostArchiveAsync(sharedPublished.Id, default);
        Assert.Equal("Shared courses cannot be archived by company users.", manageModel.ErrorMessage);

        // Manage OnGetAsync: HR can only see Published shared courses, never Draft
        await manageModel.OnGetAsync(null, default);
        Assert.Contains(manageModel.AdminCourses, c => c.Id == sharedPublished.Id);
        Assert.DoesNotContain(manageModel.AdminCourses, c => c.Id == sharedDraft.Id);
    }

    [Fact]
    public async Task Eligibility_AudienceScopes_EvaluatedAccurately()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;

        var nav = new TestNavigation();
        var companyCtx1 = new TestCompanyContext(data.C1.Id);
        var courseAccess1 = new CourseAccessService(db, nav, companyCtx1, audit);

        // 1. Scope ALL: Both C1 and C2 employees eligible
        var courseAll = new Course
        {
            CompanyId = null,
            Title = "Scope ALL Course",
            Status = "Published",
            AudienceScope = "ALL",
            EnrolmentMode = "SELF",
            CreatedAt = now
        };
        db.Courses.Add(courseAll);
        await db.SaveChangesAsync();

        Assert.True(await courseAccess1.IsEligibleLearnerAsync(courseAll, data.C1.Id, data.D1.Id, data.E1.Id));
        Assert.True(await courseAccess1.IsEligibleLearnerAsync(courseAll, data.C2.Id, data.D2.Id, data.E2.Id));

        // 2. Scope SELECTED with AllDepartments: Only C1 eligible
        var courseSelectedCo = new Course
        {
            CompanyId = null,
            Title = "Selected C1 All Depts",
            Status = "Published",
            AudienceScope = "SELECTED",
            EnrolmentMode = "SELF",
            CreatedAt = now
        };
        db.Courses.Add(courseSelectedCo);
        await db.SaveChangesAsync();

        db.CourseAudienceCompanies.Add(new CourseAudienceCompany
        {
            CourseId = courseSelectedCo.Id,
            CompanyId = data.C1.Id,
            AllDepartments = true,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        Assert.True(await courseAccess1.IsEligibleLearnerAsync(courseSelectedCo, data.C1.Id, data.D1.Id, data.E1.Id));
        Assert.False(await courseAccess1.IsEligibleLearnerAsync(courseSelectedCo, data.C2.Id, data.D2.Id, data.E2.Id));

        // 3. Scope SELECTED with Specific Department: Only C1 and D1 eligible
        var extraDept = new Department { CompanyId = data.C1.Id, DepartmentCode = "SALES", DepartmentName = "Sales", IsActive = true };
        db.Departments.Add(extraDept);
        await db.SaveChangesAsync();

        var courseSelectedDept = new Course
        {
            CompanyId = null,
            Title = "Selected C1 D1 Only",
            Status = "Published",
            AudienceScope = "SELECTED",
            EnrolmentMode = "SELF",
            CreatedAt = now
        };
        db.Courses.Add(courseSelectedDept);
        await db.SaveChangesAsync();

        db.CourseAudienceCompanies.Add(new CourseAudienceCompany
        {
            CourseId = courseSelectedDept.Id,
            CompanyId = data.C1.Id,
            AllDepartments = false,
            CreatedAt = now
        });
        db.CourseAudienceDepartments.Add(new CourseAudienceDepartment
        {
            CourseId = courseSelectedDept.Id,
            CompanyId = data.C1.Id,
            DepartmentId = data.D1.Id,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        Assert.True(await courseAccess1.IsEligibleLearnerAsync(courseSelectedDept, data.C1.Id, data.D1.Id, data.E1.Id));
        Assert.False(await courseAccess1.IsEligibleLearnerAsync(courseSelectedDept, data.C1.Id, extraDept.Id, data.E1.Id));

        // Department transfer: when employee changes department to D1, they become eligible
        Assert.True(await courseAccess1.IsEligibleLearnerAsync(courseSelectedDept, data.C1.Id, data.D1.Id, data.E1.Id));
    }

    [Fact]
    public async Task SelfMode_AllowsExplicitSelfEnrollOnPost_NeverOnGet()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;

        var sharedCourse = new Course
        {
            CompanyId = null,
            Title = "Voluntary Safety",
            Status = "Published",
            EnrolmentMode = "SELF",
            AudienceScope = "ALL",
            CreatedAt = now
        };
        db.Courses.Add(sharedCourse);
        await db.SaveChangesAsync();

        var v1 = new CourseVersion { CourseId = sharedCourse.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("course-catalogue", CreateAccess("course-catalogue", create: false, edit: false)));
        var companyCtx = new TestCompanyContext(data.C1.Id);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);

        var learnerPrincipal = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "EMPLOYEE");

        // Check CanSelfEnroll
        var canSelf = await courseAccess.CanSelfEnrollAsync(sharedCourse, learnerPrincipal);
        Assert.True(canSelf);

        // GET Catalog does not enrol
        var catalogModel = new CatalogModel(db, nav, companyCtx, courseAccess, audit)
        {
            PageContext = new PageContext(new ActionContext(new DefaultHttpContext { User = learnerPrincipal }, new RouteData(), new PageActionDescriptor()))
        };

        await catalogModel.OnGetAsync(null, null, null, default);
        var enrBefore = await db.CourseEnrollments.FirstOrDefaultAsync(e => e.CourseId == sharedCourse.Id && e.EmployeeId == data.E1.Id);
        Assert.Null(enrBefore);

        // POST Enroll enrols and pins version
        var postResult = await catalogModel.OnPostEnrollAsync(sharedCourse.Id, default);
        Assert.IsType<RedirectToPageResult>(postResult);

        var enrAfter = await db.CourseEnrollments.FirstOrDefaultAsync(e => e.CourseId == sharedCourse.Id && e.EmployeeId == data.E1.Id);
        Assert.NotNull(enrAfter);
        Assert.Equal("SELF", enrAfter.EnrolSource);
        Assert.Equal(v1.Id, enrAfter.CourseVersionId);
    }

    [Fact]
    public async Task RequiredMode_AutoEnrollsOnPublish_AndIsIdempotent()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;

        var sharedCourse = new Course
        {
            CompanyId = null,
            Title = "Mandatory Anti-Harassment",
            Status = "Published",
            EnrolmentMode = "REQUIRED",
            AudienceScope = "ALL",
            DueDays = 30,
            CreatedAt = now
        };
        db.Courses.Add(sharedCourse);
        await db.SaveChangesAsync();

        var v1 = new CourseVersion { CourseId = sharedCourse.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        var nav = new TestNavigation();
        var companyCtx = new TestCompanyContext(data.C1.Id);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);

        // Run auto enroll for course
        var count1 = await courseAccess.AutoEnrollCourseAsync(sharedCourse.Id);
        Assert.True(count1 >= 2); // E1 and E2 both enrolled

        var enrE1 = await db.CourseEnrollments.FirstOrDefaultAsync(e => e.CourseId == sharedCourse.Id && e.EmployeeId == data.E1.Id);
        Assert.NotNull(enrE1);
        Assert.Equal("AUTO_REQUIRED", enrE1.EnrolSource);
        Assert.NotNull(enrE1.DueDate);
        Assert.Equal(v1.Id, enrE1.CourseVersionId);

        // Running auto enroll again is idempotent (0 new enrolments, no error)
        var count2 = await courseAccess.AutoEnrollCourseAsync(sharedCourse.Id);
        Assert.Equal(0, count2);
        var recipients = await db.NotificationRecipients.AsNoTracking()
            .Where(row => row.EntityType == "Course" && row.EntityId == sharedCourse.Id
                && (row.UserId == data.U1.Id || row.UserId == data.U2.Id))
            .Include(row => row.Event)
            .ToListAsync();
        Assert.Equal(2, recipients.Count);
        Assert.Equal(data.C1.Id, Assert.Single(recipients, row => row.UserId == data.U1.Id).CompanyId);
        Assert.Equal(data.C2.Id, Assert.Single(recipients, row => row.UserId == data.U2.Id).CompanyId);
        Assert.All(recipients, row =>
        {
            Assert.NotNull(row.Event);
            Assert.Equal("PROCESSED", row.Event.Status);
            Assert.Equal(sharedCourse.Id, row.Event.EntityId);
        });
    }

    [Fact]
    public async Task AssignedOnlyMode_BlocksSelfEnroll_AndAllowsOnlySameCompanyAssignment()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;

        var sharedCourse = new Course
        {
            CompanyId = null,
            Title = "Special Leadership Track",
            Status = "Published",
            EnrolmentMode = "ASSIGNED_ONLY",
            AudienceScope = "ALL",
            CreatedAt = now
        };
        db.Courses.Add(sharedCourse);
        await db.SaveChangesAsync();

        var v1 = new CourseVersion { CourseId = sharedCourse.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        var navHr = new TestNavigation(("courses-training", CreateAccess("courses-training")));
        var companyCtx1 = new TestCompanyContext(data.C1.Id);
        var courseAccess1 = new CourseAccessService(db, navHr, companyCtx1, audit);

        var learnerPrincipal = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "EMPLOYEE");
        var hr1Principal = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "HR_MANAGER");

        // 1. Learner cannot self-enrol
        var canSelf = await courseAccess1.CanSelfEnrollAsync(sharedCourse, learnerPrincipal);
        Assert.False(canSelf);

        // 2. Company 1 HR tries to assign employee from Company 2 (foreign ID) -> Rejected!
        var assignForeignResult = await courseAccess1.AssignEmployeesAsync(sharedCourse.Id, [data.E2.Id], hr1Principal);
        Assert.False(assignForeignResult.Succeeded);
        Assert.Contains("must belong to the active company", assignForeignResult.Message);

        // 3. Company 1 HR assigns employee from Company 1 -> Succeeded!
        var assignOwnResult = await courseAccess1.AssignEmployeesAsync(sharedCourse.Id, [data.E1.Id], hr1Principal);
        Assert.True(assignOwnResult.Succeeded);
        Assert.Equal(1, assignOwnResult.AssignedCount);

        var enr = await db.CourseEnrollments.FirstOrDefaultAsync(e => e.CourseId == sharedCourse.Id && e.EmployeeId == data.E1.Id);
        Assert.NotNull(enr);
        Assert.Equal("ASSIGNED", enr.EnrolSource);
        Assert.Equal(data.U1.Id, enr.AssignedByUserId);
    }

    [Fact]
    public async Task ChangingAudience_KeepsExistingEnrolments_RetireBlocksNew_DeleteBlockedWhenEnrolmentsExist()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;

        var course = new Course
        {
            CompanyId = null,
            Title = "Evolution Test Course",
            Status = "Published",
            EnrolmentMode = "SELF",
            AudienceScope = "ALL",
            CreatedAt = now
        };
        db.Courses.Add(course);
        await db.SaveChangesAsync();

        var v1 = new CourseVersion { CourseId = course.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        var navPlatform = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var companyCtx1 = new TestCompanyContext(data.C1.Id);
        var courseAccess1 = new CourseAccessService(db, navPlatform, companyCtx1, audit);
        var sharedService = new SharedCourseLibraryService(db, navPlatform, courseAccess1, audit);

        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");
        var learnerPrincipal = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "EMPLOYEE");

        // Enrol E1
        var enr = await courseAccess1.EnrollAsync(course.Id, learnerPrincipal);
        Assert.NotNull(enr);

        // 1. Change audience scope to SELECTED excluding C1
        course.AudienceScope = "SELECTED";
        db.CourseAudienceCompanies.Add(new CourseAudienceCompany
        {
            CourseId = course.Id,
            CompanyId = data.C2.Id,
            AllDepartments = true,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        // Validate access for existing enrolled learner: Still allowed!
        var accessCheck = await courseAccess1.ValidateCourseAccessAsync(course.Id, learnerPrincipal);
        Assert.True(accessCheck.IsAllowed);
        Assert.NotNull(accessCheck.Enrollment);

        // 2. Retire the version/course: learner access is blocked (cannot stay on retired v1), but enrolment remains preserved
        var retireResult = await sharedService.RetireVersionAsync(course.Id, v1.Id, adminPrincipal);
        Assert.True(retireResult.Succeeded);

        // Access check for enrolled learner is now blocked for retired v1
        var accessAfterRetire = await courseAccess1.ValidateCourseAccessAsync(course.Id, learnerPrincipal);
        Assert.False(accessAfterRetire.IsAllowed);

        // 3. Delete course is blocked because enrolments exist
        var deleteResult = await sharedService.DeleteCourseAsync(course.Id, adminPrincipal);
        Assert.False(deleteResult.Succeeded);
        Assert.Contains("cannot be deleted", deleteResult.Message);
        Assert.Contains("Retire", deleteResult.Message);
    }

    [Fact]
    public async Task Phase2_SeparateApproverRule_EnforcedViaSystemSetting()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Add a second platform admin
        var admin2 = new UserAccount { Email = "admin2@hrms.test", PasswordHash = "hash", IsActive = true, CreatedAt = now };
        db.Users.Add(admin2);
        await db.SaveChangesAsync();

        db.PlatformUserRoles.Add(new PlatformUserRole
        {
            UserId = admin2.Id,
            RoleId = data.PlatformRole.Id,
            ValidFrom = today.AddDays(-5)
        });

        // Enable Learning.RequireSeparateApprover setting (restored in finally so sibling tests stay order-independent)
        var existingSetting = await db.SystemSettings.FirstOrDefaultAsync(s => s.SettingKey == "Learning.RequireSeparateApprover" && s.CompanyId == null);
        var previousSettingJson = existingSetting?.ValueJson;
        var addedSetting = existingSetting is null;
        if (existingSetting == null)
        {
            existingSetting = new SystemSetting
            {
                SettingKey = "Learning.RequireSeparateApprover",
                ValueJson = "{\"enabled\":true}",
                Description = "Separate approver rule",
                CreatedAt = now
            };
            db.SystemSettings.Add(existingSetting);
        }
        else
        {
            existingSetting.ValueJson = "{\"enabled\":true}";
        }
        await db.SaveChangesAsync();

        try
        {
            var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
            var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
            var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);

            var editorPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");
            var approverPrincipal = CreatePrincipal(null, null, admin2.Id, "SUPER_ADMIN");

            // Create course with Draft v1 by AdminUser
            var createResult = await sharedService.SaveCourseAsync(new SharedCourseInput(
                CourseId: null,
                VersionId: null,
                Title: "Anti-Bribery Policy",
                Category: "Compliance",
                Description: "Guidance on hospitality",
                DurationMinutes: 20,
                CertificateValidityMonths: 12,
                DueDays: 30,
                EnrolmentMode: "SELF",
                AudienceScope: "ALL",
                SelectedCompanyIds: null,
                AllDepartmentsCompanyIds: null,
                SelectedDepartments: null,
                ChangeNote: "Initial draft",
                Modules: new List<ModuleContentInput>
                {
                    new(null, "Module 1", 10, "Markdown", "Content")
                }
            ), editorPrincipal);

            Assert.True(createResult.Succeeded);
            var courseId = createResult.CourseId!.Value;
            var versionId = createResult.VersionId!.Value;

            // Submit for approval by Editor
            var submitResult = await sharedService.SubmitVersionAsync(courseId, versionId, editorPrincipal);
            Assert.True(submitResult.Succeeded);

            // Editor attempts to publish their own version -> Rejected!
            var selfPublishResult = await sharedService.PublishVersionAsync(courseId, versionId, editorPrincipal);
            Assert.False(selfPublishResult.Succeeded);
            Assert.Contains("must differ from the last editor", selfPublishResult.Message);

            // Second platform admin publishes -> Succeeded!
            var secondAdminPublishResult = await sharedService.PublishVersionAsync(courseId, versionId, approverPrincipal);
            Assert.True(secondAdminPublishResult.Succeeded);
        }
        finally
        {
            if (addedSetting)
            {
                db.SystemSettings.Remove(existingSetting);
            }
            else
            {
                existingSetting.ValueJson = previousSettingJson ?? "{\"enabled\":false}";
            }
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task MoveLearnersToLatestVersion_ResetsProgressAndIsAudited()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;

        var course = new Course
        {
            CompanyId = null,
            Title = "Multi-Version Course",
            Status = "Published",
            EnrolmentMode = "SELF",
            AudienceScope = "ALL",
            CreatedAt = now
        };
        db.Courses.Add(course);
        await db.SaveChangesAsync();

        var v1 = new CourseVersion { CourseId = course.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        // Enrol E1 into version 1
        var enr = new CourseEnrollment
        {
            CompanyId = data.C1.Id,
            CourseId = course.Id,
            CourseVersionId = v1.Id,
            EmployeeId = data.E1.Id,
            Status = "In Progress",
            ProgressPercentage = 50,
            CompletedItemsCsv = "mod-1",
            EnrolledAt = now,
            CreatedAt = now
        };
        db.CourseEnrollments.Add(enr);
        await db.SaveChangesAsync();

        // Create and publish Version 2
        var v2 = new CourseVersion { CourseId = course.Id, VersionNo = 2, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(v2);
        v1.Status = "Retired";
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);

        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        // Move learners to latest version
        var moveResult = await sharedService.MoveLearnersToLatestVersionAsync(course.Id, adminPrincipal);
        Assert.True(moveResult.Succeeded);

        var updatedEnr = await db.CourseEnrollments.FindAsync(enr.Id);
        Assert.NotNull(updatedEnr);
        Assert.Equal(v2.Id, updatedEnr.CourseVersionId);
        Assert.Equal(0, updatedEnr.ProgressPercentage); // Progress reset
        Assert.Empty(updatedEnr.CompletedItemsCsv);
    }

    [Fact]
    public async Task PlatformAggregateReport_ContainsCountsOnly_NoLearnerNames()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;

        var course = new Course
        {
            CompanyId = null,
            Title = "Aggregate Report Course",
            Status = "Published",
            EnrolmentMode = "SELF",
            AudienceScope = "ALL",
            CreatedAt = now
        };
        db.Courses.Add(course);
        await db.SaveChangesAsync();

        var enr1 = new CourseEnrollment
        {
            CompanyId = data.C1.Id,
            CourseId = course.Id,
            EmployeeId = data.E1.Id,
            Status = "Completed",
            ProgressPercentage = 100,
            EnrolledAt = now,
            CreatedAt = now
        };
        var enr2 = new CourseEnrollment
        {
            CompanyId = data.C2.Id,
            CourseId = course.Id,
            EmployeeId = data.E2.Id,
            Status = "In Progress",
            DueDate = now.AddDays(-2), // overdue
            ProgressPercentage = 20,
            EnrolledAt = now,
            CreatedAt = now
        };
        db.CourseEnrollments.AddRange(enr1, enr2);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);

        var report = await sharedService.GetAggregateReportAsync(course.Id);
        Assert.NotEmpty(report);

        // Verify report items contain only summary counts
        var r1 = report.FirstOrDefault(r => r.CompanyId == data.C1.Id);
        Assert.NotNull(r1);
        Assert.Equal(1, r1.CompletedCount);
        Assert.Equal(0, r1.OverdueCount);

        var r2 = report.FirstOrDefault(r => r.CompanyId == data.C2.Id);
        Assert.NotNull(r2);
        Assert.Equal(1, r2.InProgressCount);
        Assert.Equal(1, r2.OverdueCount);

        // Verify the record definition contains no employee names or PII
        var propNames = typeof(SharedCourseAggregateReportItem).GetProperties().Select(p => p.Name).ToList();
        Assert.DoesNotContain("EmployeeName", propNames);
        Assert.DoesNotContain("LearnerName", propNames);
        Assert.DoesNotContain("EmployeeId", propNames);
        Assert.DoesNotContain("FullName", propNames);
    }

    [Fact]
    public async Task SharedAndCompanyCourse_LearnerEnrolmentReport_TracksWhoEnrolledWhoCompletedAndPercentages()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(
            ("shared-course-library", CreateAccess("shared-course-library")),
            ("courses-training", CreateAccess("courses-training")),
            ("training-records", CreateAccess("training-records"))
        );
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);

        var id = Interlocked.Add(ref seed, 30);
        var now = DateTimeOffset.UtcNow;

        // 1. Setup shared course
        var sharedCourse = new Course
        {
            Id = id,
            CompanyId = null,
            Title = "PDPA & Cybersecurity Masterclass " + id,
            Category = "Compliance",
            AudienceScope = "ALL",
            EnrolmentMode = "SELF",
            Status = "Published",
            CreatedAt = now.AddDays(-10)
        };
        db.Courses.Add(sharedCourse);

        // Learner 1 (Company 1): Completed with 100% progress and 95% quiz score
        var enr1 = new CourseEnrollment
        {
            Id = id + 1,
            CourseId = sharedCourse.Id,
            CompanyId = data.C1.Id,
            EmployeeId = data.E1.Id,
            Status = "Completed",
            ProgressPercentage = 100,
            QuizScore = 95,
            EnrolledAt = now.AddDays(-5),
            CompletionDate = now.AddDays(-1),
            DueDate = now.AddDays(5)
        };

        // Learner 2 (Company 2): In progress, 45% progress, overdue
        var enr2 = new CourseEnrollment
        {
            Id = id + 2,
            CourseId = sharedCourse.Id,
            CompanyId = data.C2.Id,
            EmployeeId = data.E2.Id,
            Status = "In Progress",
            ProgressPercentage = 45,
            QuizScore = null,
            EnrolledAt = now.AddDays(-10),
            DueDate = now.AddDays(-2) // Past due
        };

        // 2. Setup company-specific course for Company 1
        var companyCourse = new Course
        {
            Id = id + 10,
            CompanyId = data.C1.Id,
            Title = "Company 1 Internal Onboarding " + id,
            Category = "Onboarding",
            TargetAudienceType = "ALL",
            Status = "Published",
            CreatedAt = now.AddDays(-15)
        };
        db.Courses.Add(companyCourse);

        // Employee 1 enrolled in company course: In Progress, 75%
        var enr3 = new CourseEnrollment
        {
            Id = id + 11,
            CourseId = companyCourse.Id,
            CompanyId = data.C1.Id,
            EmployeeId = data.E1.Id,
            Status = "In Progress",
            ProgressPercentage = 75,
            EnrolledAt = now.AddDays(-4),
            DueDate = now.AddDays(10)
        };

        db.CourseEnrollments.AddRange(enr1, enr2, enr3);
        await db.SaveChangesAsync();

        // --- PART A: Verify Shared Course Aggregate & Learner Reports ---
        var aggReport = await sharedService.GetAggregateReportAsync(sharedCourse.Id);
        Assert.NotEmpty(aggReport);
        var rC1 = aggReport.FirstOrDefault(r => r.CompanyId == data.C1.Id);
        var rC2 = aggReport.FirstOrDefault(r => r.CompanyId == data.C2.Id);
        Assert.NotNull(rC1);
        Assert.NotNull(rC2);
        Assert.Equal(1, rC1.CompletedCount);
        Assert.Equal(100, rC1.CompletionPercentage);
        Assert.Equal(1, rC2.InProgressCount);
        Assert.Equal(1, rC2.OverdueCount);
        Assert.Equal(0, rC2.CompletionPercentage);

        // Test GetLearnerReportAsync returns who enrolled, who completed, percentages
        var allLearners = await sharedService.GetLearnerReportAsync(sharedCourse.Id);
        Assert.Equal(2, allLearners.Count);

        var l1 = allLearners.FirstOrDefault(l => l.EmployeeId == data.E1.Id);
        Assert.NotNull(l1);
        Assert.Equal(data.E1.FullName, l1.FullName);
        Assert.Equal(data.E1.EmployeeNo, l1.EmployeeNo);
        Assert.Equal("Completed", l1.Status);
        Assert.Equal(100, l1.ProgressPercentage);
        Assert.Equal(95, l1.QuizScore);
        Assert.False(l1.IsOverdue);
        Assert.NotNull(l1.CompletionDate);

        var l2 = allLearners.FirstOrDefault(l => l.EmployeeId == data.E2.Id);
        Assert.NotNull(l2);
        Assert.Equal(data.E2.FullName, l2.FullName);
        Assert.Equal("In Progress", l2.Status);
        Assert.Equal(45, l2.ProgressPercentage);
        Assert.Null(l2.QuizScore);
        Assert.True(l2.IsOverdue);

        // Test status filters
        var completedOnly = await sharedService.GetLearnerReportAsync(sharedCourse.Id, status: "Completed");
        Assert.Single(completedOnly);
        Assert.Equal(data.E1.Id, completedOnly[0].EmployeeId);

        var inProgressOnly = await sharedService.GetLearnerReportAsync(sharedCourse.Id, status: "In Progress");
        Assert.Single(inProgressOnly);
        Assert.Equal(data.E2.Id, inProgressOnly[0].EmployeeId);

        var overdueOnly = await sharedService.GetLearnerReportAsync(sharedCourse.Id, status: "Overdue");
        Assert.Single(overdueOnly);
        Assert.Equal(data.E2.Id, overdueOnly[0].EmployeeId);

        // Test SharedLibraryModel OnGetAsync with tab = "report"
        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");
        var sharedModel = new SharedLibraryModel(sharedService, nav, db)
        {
            PageContext = CreatePageContext(adminPrincipal)
        };
        var getSharedResult = await sharedModel.OnGetAsync("report", null, null, sharedCourse.Id, null, CancellationToken.None);
        Assert.IsType<PageResult>(getSharedResult);
        Assert.Equal("report", sharedModel.CurrentTab);
        Assert.NotEmpty(sharedModel.Report);
        Assert.NotEmpty(sharedModel.LearnerReport);
        Assert.Equal(2, sharedModel.ReportTotalEnrolled);
        Assert.Equal(1, sharedModel.ReportCompleted);
        Assert.Equal(1, sharedModel.ReportInProgress);
        Assert.Equal(1, sharedModel.ReportOverdue);
        Assert.Equal(50, sharedModel.ReportCompletionRate); // 1 out of 2 = 50%

        // --- PART B: Verify Company-Based Course Management Enrolment Report ---
        var hrPrincipal = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "HR_MANAGER");
        var companyCtx = new TestCompanyContext(data.C1.Id);
        var manageModel = new ManageModel(db, nav, companyCtx, audit, courseAccess)
        {
            PageContext = CreatePageContext(hrPrincipal)
        };

        var getManageResult = await manageModel.OnGetAsync(null, "report", companyCourse.Id, null, null, CancellationToken.None);
        Assert.IsType<PageResult>(getManageResult);
        Assert.Equal("report", manageModel.CurrentTab);

        // Course summary checks
        Assert.NotEmpty(manageModel.CourseReports);
        var compReportItem = manageModel.CourseReports.FirstOrDefault(r => r.CourseId == companyCourse.Id);
        Assert.NotNull(compReportItem);
        Assert.True(compReportItem.EligibleStaff > 0);
        Assert.Equal(1, compReportItem.EnrolledCount);
        Assert.Equal(1, compReportItem.InProgressCount);
        Assert.Equal(0, compReportItem.CompletedCount);
        Assert.Equal(0, compReportItem.OverdueCount);
        Assert.Equal(0, compReportItem.CompletionRate);

        // Learner breakdown checks: who enrolled, progress %
        Assert.NotEmpty(manageModel.LearnerProgress);
        var companyLearner = manageModel.LearnerProgress.FirstOrDefault(l => l.EmployeeId == data.E1.Id);
        Assert.NotNull(companyLearner);
        Assert.Equal(data.E1.FullName, companyLearner.FullName);
        Assert.Equal(data.E1.EmployeeNo, companyLearner.EmployeeNo);
        Assert.Equal("In Progress", companyLearner.Status);
        Assert.Equal(75, companyLearner.ProgressPercentage); // 75% done
        Assert.False(companyLearner.IsOverdue);
    }

    [Fact]
    public async Task AuditTrail_SharedCourseOperations_LoggedUnderSharedCourseWithNullCompany()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);

        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        var createResult = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: null,
            VersionId: null,
            Title: "Audited Shared Course",
            Category: "Security",
            Description: "Audit test",
            DurationMinutes: 15,
            CertificateValidityMonths: null,
            DueDays: null,
            EnrolmentMode: "SELF",
            AudienceScope: "ALL",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: "v1 note"
        ), adminPrincipal);

        Assert.True(createResult.Succeeded);

        var auditEntries = await db.AuditLogs
            .Where(a => a.EntityType == "SharedCourse" && a.EntityId == createResult.CourseId)
            .ToListAsync();

        Assert.NotEmpty(auditEntries);
        var firstLog = auditEntries.First();
        Assert.Equal("SharedCourse", firstLog.EntityType);
        Assert.Null(firstLog.CompanyId); // Must be NULL for platform shared course operations
    }

    [Fact]
    public async Task LearnerPages_AreVersionAware_LearnerPinsToEnrolledVersion_NewLearnerGetsLatestPublished_DraftNeverVisible()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;

        var course = new Course
        {
            CompanyId = null,
            Title = "Multi-Version Course",
            Status = "Published",
            EnrolmentMode = "SELF",
            AudienceScope = "ALL",
            CreatedAt = now
        };
        db.Courses.Add(course);
        await db.SaveChangesAsync();

        // Version 1 (Published): 2 modules, Quiz V1 (passing score 80)
        var v1 = new CourseVersion { CourseId = course.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        var m1_v1 = new CourseModule { CourseId = course.Id, CourseVersionId = v1.Id, Title = "V1 Mod 1", SortOrder = 1, CreatedAt = now };
        var m2_v1 = new CourseModule { CourseId = course.Id, CourseVersionId = v1.Id, Title = "V1 Mod 2", SortOrder = 2, CreatedAt = now };
        db.CourseModules.AddRange(m1_v1, m2_v1);

        var quiz_v1 = new CourseQuiz { CourseId = course.Id, CourseVersionId = v1.Id, Title = "Quiz V1", PassingScore = 80, DurationMinutes = 15, CreatedAt = now };
        db.CourseQuizzes.Add(quiz_v1);
        await db.SaveChangesAsync();

        var q1_v1 = new QuizQuestion { QuizId = quiz_v1.Id, QuestionText = "V1 Question?", CorrectOptionIndex = 0, SortOrder = 1, CreatedAt = now };
        db.QuizQuestions.Add(q1_v1);
        await db.SaveChangesAsync();
        db.QuizOptions.Add(new QuizOption { QuestionId = q1_v1.Id, OptionText = "Correct V1", OptionIndex = 0, CreatedAt = now });
        await db.SaveChangesAsync();

        var nav = new TestNavigation(
            ("my-training", CreateAccess("my-training", create: false, edit: false)),
            ("course-catalogue", CreateAccess("course-catalogue", create: false, edit: false))
        );
        var companyCtx = new TestCompanyContext(data.C1.Id);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);

        var learner1Principal = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "EMPLOYEE");

        // Learner 1 self-enrols on Version 1
        var enr1 = await courseAccess.EnrollAsync(course.Id, learner1Principal);
        Assert.NotNull(enr1);
        Assert.Equal(v1.Id, enr1.CourseVersionId);

        // Learner 1 validates access: sees only Version 1 (2 modules, Quiz V1)
        var accessL1_before = await courseAccess.ValidateCourseAccessAsync(course.Id, learner1Principal);
        Assert.True(accessL1_before.IsAllowed);
        Assert.Equal(2, accessL1_before.Course!.Modules.Count);
        Assert.Contains(accessL1_before.Course.Modules, m => m.Id == m1_v1.Id);
        Assert.Contains(accessL1_before.Course.Modules, m => m.Id == m2_v1.Id);
        Assert.NotNull(accessL1_before.Course.Quiz);
        Assert.Equal(quiz_v1.Id, accessL1_before.Course.Quiz!.Id);
        Assert.Equal(80, accessL1_before.Course.Quiz.PassingScore);

        // Now create and publish Version 2: 3 modules, Quiz V2 (passing score 90)
        var v2 = new CourseVersion { CourseId = course.Id, VersionNo = 2, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(v2);
        await db.SaveChangesAsync();

        var m1_v2 = new CourseModule { CourseId = course.Id, CourseVersionId = v2.Id, Title = "V2 Mod 1", SortOrder = 1, CreatedAt = now };
        var m2_v2 = new CourseModule { CourseId = course.Id, CourseVersionId = v2.Id, Title = "V2 Mod 2", SortOrder = 2, CreatedAt = now };
        var m3_v2 = new CourseModule { CourseId = course.Id, CourseVersionId = v2.Id, Title = "V2 Mod 3 (New)", SortOrder = 3, CreatedAt = now };
        db.CourseModules.AddRange(m1_v2, m2_v2, m3_v2);

        var quiz_v2 = new CourseQuiz { CourseId = course.Id, CourseVersionId = v2.Id, Title = "Quiz V2", PassingScore = 90, DurationMinutes = 20, CreatedAt = now };
        db.CourseQuizzes.Add(quiz_v2);
        await db.SaveChangesAsync();

        var q1_v2 = new QuizQuestion { QuizId = quiz_v2.Id, QuestionText = "V2 Question?", CorrectOptionIndex = 1, SortOrder = 1, CreatedAt = now };
        db.QuizQuestions.Add(q1_v2);
        await db.SaveChangesAsync();
        db.QuizOptions.Add(new QuizOption { QuestionId = q1_v2.Id, OptionText = "Option 1", OptionIndex = 0, CreatedAt = now });
        db.QuizOptions.Add(new QuizOption { QuestionId = q1_v2.Id, OptionText = "Option 2 Correct", OptionIndex = 1, CreatedAt = now });
        await db.SaveChangesAsync();

        // 1. Learner 1 (previously enrolled on v1) can no longer stay on retired v1 after Version 2 is published!
        v1.Status = "Retired";
        await db.SaveChangesAsync();

        var accessL1_after = await courseAccess.ValidateCourseAccessAsync(course.Id, learner1Principal);
        Assert.True(accessL1_after.IsAllowed);
        Assert.Null(accessL1_after.Enrollment); // Superseded v1 enrolment is hidden
        Assert.Equal(3, accessL1_after.Course!.Modules.Count); // Sees Version 2 (open SELF course), not v1
        Assert.Contains(accessL1_after.Course.Modules, m => m.Id == m3_v2.Id);
        Assert.Equal(quiz_v2.Id, accessL1_after.Course.Quiz!.Id);
        Assert.Equal(90, accessL1_after.Course.Quiz.PassingScore);

        var enr1V2 = await courseAccess.EnrollAsync(course.Id, learner1Principal);
        Assert.NotNull(enr1V2);
        Assert.Equal(v2.Id, enr1V2.CourseVersionId);

        // 2. Learner 2 (new learner, not yet enrolled) gets Version 2
        var emp2InC1 = new Employee
        {
            Id = Interlocked.Add(ref seed, 10),
            CompanyId = data.C1.Id,
            DepartmentId = data.D1.Id,
            FullName = "Learner Two C1",
            EmployeeNo = "E2_C1_" + seed,
            IsActive = true,
            CreatedAt = now
        };
        var user2InC1 = new UserAccount
        {
            Id = Interlocked.Add(ref seed, 10),
            EmployeeId = emp2InC1.Id,
            Email = $"user2_c1_{seed}@hrms.test",
            PasswordHash = "hash",
            IsActive = true,
            CreatedAt = now
        };
        db.Employees.Add(emp2InC1);
        db.Users.Add(user2InC1);
        await db.SaveChangesAsync();

        var learner2Principal = CreatePrincipal(data.C1.Id, emp2InC1.Id, user2InC1.Id, "EMPLOYEE");
        var accessL2 = await courseAccess.ValidateCourseAccessAsync(course.Id, learner2Principal);
        Assert.True(accessL2.IsAllowed);
        Assert.Equal(3, accessL2.Course!.Modules.Count); // Version 2 has 3 modules
        Assert.Contains(accessL2.Course.Modules, m => m.Id == m3_v2.Id);
        Assert.Equal(quiz_v2.Id, accessL2.Course.Quiz!.Id); // Quiz V2
        Assert.Equal(90, accessL2.Course.Quiz.PassingScore);

        // When Learner 2 enrols, their enrolment is pinned to Version 2
        var enr2 = await courseAccess.EnrollAsync(course.Id, learner2Principal);
        Assert.NotNull(enr2);
        Assert.Equal(v2.Id, enr2.CourseVersionId);

        // 3. Draft or PendingApproval version is never visible to learners
        var v3_draft = new CourseVersion { CourseId = course.Id, VersionNo = 3, Status = "Draft", CreatedAt = now };
        db.CourseVersions.Add(v3_draft);
        await db.SaveChangesAsync();

        var m1_v3 = new CourseModule { CourseId = course.Id, CourseVersionId = v3_draft.Id, Title = "V3 Secret Draft Mod", SortOrder = 1, CreatedAt = now };
        db.CourseModules.Add(m1_v3);
        await db.SaveChangesAsync();

        // An unenrolled 3rd employee visits
        var extraEmp = new Employee { Id = Interlocked.Add(ref seed, 10), CompanyId = data.C1.Id, DepartmentId = data.D1.Id, FullName = "Learner Three", EmployeeNo = "E3_" + seed, IsActive = true, CreatedAt = now };
        var extraUser = new UserAccount { Id = Interlocked.Add(ref seed, 10), EmployeeId = extraEmp.Id, Email = $"user3_{seed}@hrms.test", PasswordHash = "hash", IsActive = true, CreatedAt = now };
        db.Employees.Add(extraEmp);
        db.Users.Add(extraUser);
        await db.SaveChangesAsync();

        var learner3Principal = CreatePrincipal(data.C1.Id, extraEmp.Id, extraUser.Id, "EMPLOYEE");
        var accessL3 = await courseAccess.ValidateCourseAccessAsync(course.Id, learner3Principal);
        Assert.True(accessL3.IsAllowed);
        // Learner 3 sees Version 2 (the latest Published version), NOT Version 3 Draft!
        Assert.Equal(3, accessL3.Course!.Modules.Count);
        Assert.DoesNotContain(accessL3.Course.Modules, m => m.Id == m1_v3.Id);

        // If a course is entirely Draft (no published versions at all), it is completely not visible
        var draftCourse = new Course { CompanyId = null, Title = "Draft Only Course", Status = "Draft", EnrolmentMode = "SELF", AudienceScope = "ALL", CreatedAt = now };
        db.Courses.Add(draftCourse);
        await db.SaveChangesAsync();
        var draftV1 = new CourseVersion { CourseId = draftCourse.Id, VersionNo = 1, Status = "Draft", CreatedAt = now };
        db.CourseVersions.Add(draftV1);
        await db.SaveChangesAsync();

        var accessDraft = await courseAccess.ValidateCourseAccessAsync(draftCourse.Id, learner3Principal);
        Assert.False(accessDraft.IsAllowed);
        Assert.True(accessDraft.IsNotFound);
    }

    [Fact]
    public async Task QuizzesPerVersion_CreateDraftFromPublished_CopiesQuizQuestionsOptionsIndependently()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var companyCtx = new TestCompanyContext(null);
        var courseAccess = new CourseAccessService(db, nav, companyCtx, audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);

        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        var course = new Course
        {
            CompanyId = null,
            Title = "Shared Course With Quiz",
            Status = "Published",
            EnrolmentMode = "SELF",
            AudienceScope = "ALL",
            CreatedAt = now
        };
        db.Courses.Add(course);
        await db.SaveChangesAsync();

        var v1 = new CourseVersion { CourseId = course.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync();

        var mod1 = new CourseModule { CourseId = course.Id, CourseVersionId = v1.Id, Title = "Module 1", SortOrder = 1, CreatedAt = now };
        db.CourseModules.Add(mod1);

        var quiz1 = new CourseQuiz
        {
            CourseId = course.Id,
            CourseVersionId = v1.Id,
            Title = "V1 Assessment Quiz",
            PassingScore = 80,
            DurationMinutes = 15,
            MaxAttempts = 3,
            RetakeCooldownMinutes = 10,
            CreatedAt = now
        };
        db.CourseQuizzes.Add(quiz1);
        await db.SaveChangesAsync();

        var q1 = new QuizQuestion { QuizId = quiz1.Id, QuestionText = "Is data security important?", CorrectOptionIndex = 0, SortOrder = 1, CreatedAt = now };
        db.QuizQuestions.Add(q1);
        await db.SaveChangesAsync();

        db.QuizOptions.AddRange(
            new QuizOption { QuestionId = q1.Id, OptionIndex = 0, OptionText = "Yes", CreatedAt = now },
            new QuizOption { QuestionId = q1.Id, OptionIndex = 1, OptionText = "No", CreatedAt = now }
        );
        await db.SaveChangesAsync();

        // Call CreateDraftFromPublishedAsync
        var result = await sharedService.CreateDraftFromPublishedAsync(course.Id, adminPrincipal, "Draft for version 2");
        Assert.True(result.Succeeded);

        // Fetch both versions and verify they have separate quizzes
        var v2 = await db.CourseVersions.Include(v => v.Quiz).ThenInclude(q => q!.Questions).ThenInclude(x => x.Options)
            .FirstOrDefaultAsync(v => v.CourseId == course.Id && v.VersionNo == 2);
        Assert.NotNull(v2);
        Assert.Equal("Draft", v2.Status);

        var v1Reloaded = await db.CourseVersions.Include(v => v.Quiz).ThenInclude(q => q!.Questions).ThenInclude(x => x.Options)
            .FirstOrDefaultAsync(v => v.Id == v1.Id);
        Assert.NotNull(v1Reloaded);

        Assert.NotNull(v1Reloaded.Quiz);
        Assert.NotNull(v2.Quiz);

        // Both versions have distinct quiz records
        Assert.NotEqual(v1Reloaded.Quiz!.Id, v2.Quiz!.Id);
        Assert.Equal(v1.Id, v1Reloaded.Quiz.CourseVersionId);
        Assert.Equal(v2.Id, v2.Quiz.CourseVersionId);
        Assert.Equal("V1 Assessment Quiz", v2.Quiz.Title);
        Assert.Equal(80, v2.Quiz.PassingScore);

        // Questions and options are independently copied
        Assert.Single(v2.Quiz.Questions);
        Assert.NotEqual(v1Reloaded.Quiz.Questions[0].Id, v2.Quiz.Questions[0].Id);
        Assert.Equal(2, v2.Quiz.Questions[0].Options.Count);

        // Modifying Version 2 quiz does NOT affect Version 1 quiz
        v2.Quiz.Title = "V2 Revamped Assessment";
        v2.Quiz.PassingScore = 95;
        await db.SaveChangesAsync();

        var v1Check = await db.CourseQuizzes.AsNoTracking().FirstAsync(q => q.Id == quiz1.Id);
        Assert.Equal("V1 Assessment Quiz", v1Check.Title);
        Assert.Equal(80, v1Check.PassingScore);
    }

    [Fact]
    public async Task SqlMigration_Enforces_FilteredUniqueIndexes_OnCourseQuizzes()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);

        // Run Migration 155 and Verification 156
        await ExecuteSqlFile(db, "155_CourseQuizVersionAndBackfillFix.sql");
        await ExecuteSqlFile(db, "156_VerifyCourseQuizVersionAndBackfillFix.sql");

        var course = new Course { CompanyId = null, Title = "Index Enforcement Course", Status = "Published", CreatedAt = DateTimeOffset.UtcNow };
        db.Courses.Add(course);
        await db.SaveChangesAsync();

        var v1 = new CourseVersion { CourseId = course.Id, VersionNo = 1, Status = "Published", CreatedAt = DateTimeOffset.UtcNow };
        var v2 = new CourseVersion { CourseId = course.Id, VersionNo = 2, Status = "Draft", CreatedAt = DateTimeOffset.UtcNow };
        db.CourseVersions.AddRange(v1, v2);
        await db.SaveChangesAsync();

        // 1. Quizzes with DIFFERENT course_version_id on same course succeed
        var q1 = new CourseQuiz { CourseId = course.Id, CourseVersionId = v1.Id, Title = "V1 Quiz" };
        var q2 = new CourseQuiz { CourseId = course.Id, CourseVersionId = v2.Id, Title = "V2 Quiz" };
        db.CourseQuizzes.AddRange(q1, q2);
        await db.SaveChangesAsync();

        // 2. Duplicate quiz with SAME course_version_id violates UQ_course_quizzes_version in SQL Server
        await using (var isolatedDb = fixture.NewScopedContext())
        {
            var qDuplicate = new CourseQuiz { CourseId = course.Id, CourseVersionId = v1.Id, Title = "Another V1 Quiz" };
            isolatedDb.CourseQuizzes.Add(qDuplicate);
            await Assert.ThrowsAnyAsync<DbUpdateException>(async () => await isolatedDb.SaveChangesAsync());
        }

        // 3. Duplicate legacy quiz with course_version_id IS NULL on SAME course violates UQ_course_quizzes_course_legacy
        var legacy1 = new CourseQuiz { CourseId = course.Id, CourseVersionId = null, Title = "Legacy Quiz 1" };
        db.CourseQuizzes.Add(legacy1);
        await db.SaveChangesAsync();

        await using (var isolatedDb2 = fixture.NewScopedContext())
        {
            var legacyDuplicate = new CourseQuiz { CourseId = course.Id, CourseVersionId = null, Title = "Legacy Quiz 2" };
            isolatedDb2.CourseQuizzes.Add(legacyDuplicate);
            await Assert.ThrowsAnyAsync<DbUpdateException>(async () => await isolatedDb2.SaveChangesAsync());
        }

        // 4. Soft-deleting q1 allows a new quiz on v1
        q1.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        var qNew = new CourseQuiz { CourseId = course.Id, CourseVersionId = v1.Id, Title = "Replaced V1 Quiz" };
        db.CourseQuizzes.Add(qNew);
        await db.SaveChangesAsync(); // Succeeds because index is filtered on deleted_at IS NULL
    }

    [Fact]
    public async Task Migration153_Backfill_EnforcesValidStatuses_And_SystemSettingsSchema()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);

        var cArchived = new Course { CompanyId = null, Title = "Archived Course", Status = "Archived", CreatedAt = DateTimeOffset.UtcNow };
        db.Courses.Add(cArchived);
        await db.SaveChangesAsync();

        var vArchived = new CourseVersion { CourseId = cArchived.Id, VersionNo = 1, Status = "Archived", CreatedAt = DateTimeOffset.UtcNow };
        db.CourseVersions.Add(vArchived);
        await db.SaveChangesAsync();

        // Run Migration 155
        await ExecuteSqlFile(db, "155_CourseQuizVersionAndBackfillFix.sql");
        await ExecuteSqlFile(db, "156_VerifyCourseQuizVersionAndBackfillFix.sql");

        db.ChangeTracker.Clear();
        var reloadedV = await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == vArchived.Id);
        Assert.Equal("Retired", reloadedV.Status);

        // Verify system_setting Learning.RequireSeparateApprover exists
        var setting = await db.SystemSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.SettingKey == "Learning.RequireSeparateApprover" && s.CompanyId == null);
        Assert.NotNull(setting);
        Assert.False(string.IsNullOrWhiteSpace(setting.ValueJson));
    }

    [Fact]
    public async Task PlatformAuthor_AddsModulesAndQuizToDraft_Publishes_AndLearnerCompletes()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var navPlatform = new TestNavigation(
            ("shared-course-library", CreateAccess("shared-course-library")),
            ("my-training", CreateAccess("my-training", approve: false))
        );
        var courseAccess = new CourseAccessService(db, navPlatform, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, navPlatform, courseAccess, audit);

        var authorPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        // 1. Author creates draft with module and quiz
        var createResult = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: null,
            VersionId: null,
            Title: "Platform Cybersecurity Essentials",
            Category: "Security",
            Description: "Covers safe browsing and phishing defense",
            DurationMinutes: 30,
            CertificateValidityMonths: 12,
            DueDays: 14,
            EnrolmentMode: "SELF",
            AudienceScope: "ALL",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: "Initial curriculum with quiz",
            Modules:
            [
                new ModuleContentInput(null, "Module 1: Phishing Awareness", 15, "Markdown", "Never click suspicious links.")
            ],
            Quiz: new QuizContentInput
            {
                EnableQuiz = true,
                QuizTitle = "Cybersecurity Exam",
                QuizPassingScore = 80,
                QuizDurationMinutes = 10,
                Questions =
                [
                    new QuestionContentInput(null, "What should you do with a suspicious email?", 0, "Report to IT", "Click all links", null, null)
                ]
            }
        ), authorPrincipal);

        Assert.True(createResult.Succeeded, createResult.Message);
        var courseId = createResult.CourseId!.Value;
        var versionId = createResult.VersionId!.Value;

        // Verify module and quiz were saved in DB
        var savedModule = await db.CourseModules.FirstOrDefaultAsync(m => m.CourseVersionId == versionId && m.DeletedAt == null);
        Assert.NotNull(savedModule);
        Assert.Equal("Module 1: Phishing Awareness", savedModule.Title);

        var savedQuiz = await db.CourseQuizzes.Include(q => q.Questions).ThenInclude(x => x.Options)
            .FirstOrDefaultAsync(q => q.CourseVersionId == versionId && q.DeletedAt == null);
        Assert.NotNull(savedQuiz);
        Assert.Single(savedQuiz.Questions);

        // 2. Submit and publish version
        var submitResult = await sharedService.SubmitVersionAsync(courseId, versionId, authorPrincipal);
        Assert.True(submitResult.Succeeded, submitResult.Message);

        var publishResult = await sharedService.PublishVersionAsync(courseId, versionId, authorPrincipal);
        Assert.True(publishResult.Succeeded, publishResult.Message);

        // 3. Learner in Company 1 accesses and enrolls
        var learnerCtx = new TestCompanyContext(data.C1.Id);
        var learnerAccess = new CourseAccessService(db, navPlatform, learnerCtx, audit);
        var learnerPrincipal = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "EMPLOYEE");

        var enrollResult = await learnerAccess.EnrollAsync(courseId, learnerPrincipal);
        Assert.NotNull(enrollResult);

        // 4. Learner completes module via Player
        var certService = new CourseCertificateService(db);
        var playerModel = new PlayerModel(db, navPlatform, certService, learnerAccess, audit)
        {
            PageContext = CreatePageContext(learnerPrincipal)
        };
        var completeResult = await playerModel.OnPostCompleteModuleAsync(courseId, savedModule.Id, "employee", CancellationToken.None);
        Assert.NotNull(completeResult);

        // 5. Learner takes and passes Quiz
        var quizModel = new QuizModel(db, navPlatform, certService, learnerAccess, audit)
        {
            PageContext = CreatePageContext(learnerPrincipal),
            Answers = new Dictionary<long, int>
            {
                { savedQuiz.Questions[0].Id, 0 } // Correct option
            }
        };

        await quizModel.OnGetAsync(courseId, "employee", CancellationToken.None);
        var quizPostResult = await quizModel.OnPostSubmitAsync(courseId, "employee", CancellationToken.None);
        Assert.IsType<PageResult>(quizPostResult);

        Assert.True(quizModel.ResultPassed);
        Assert.Equal(100, quizModel.ResultScore);
        Assert.NotNull(quizModel.GeneratedCertificateId);

        // Verify enrollment is now Completed
        var completedEnrollment = await db.CourseEnrollments.Include(e => e.Certificates).FirstAsync(e => e.Id == enrollResult.Id);
        Assert.Equal("Completed", completedEnrollment.Status);
        Assert.Equal(100, completedEnrollment.ProgressPercentage);
        Assert.NotNull(completedEnrollment.Certificate);
    }

    [Fact]
    public async Task EmptyVersion_Or_InvalidQuiz_Or_RequiredModeWithoutDueDays_CannotBeSubmittedOrPublished()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);

        var authorPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        // 1. Course with 0 modules cannot be submitted or published
        var emptyCourse = new Course
        {
            CompanyId = null,
            Title = "Empty Shared Course",
            Status = "Draft",
            EnrolmentMode = "SELF",
            AudienceScope = "ALL",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Courses.Add(emptyCourse);
        await db.SaveChangesAsync();

        var emptyVersion = new CourseVersion
        {
            CourseId = emptyCourse.Id,
            VersionNo = 1,
            Status = "Draft",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseVersions.Add(emptyVersion);
        await db.SaveChangesAsync();

        var submitEmpty = await sharedService.SubmitVersionAsync(emptyCourse.Id, emptyVersion.Id, authorPrincipal);
        Assert.False(submitEmpty.Succeeded);
        Assert.Contains("must contain at least one module", submitEmpty.Message);

        var publishEmpty = await sharedService.PublishVersionAsync(emptyCourse.Id, emptyVersion.Id, authorPrincipal);
        Assert.False(publishEmpty.Succeeded);
        Assert.Contains("must contain at least one module", publishEmpty.Message);

        // 2. Add module, but add an INVALID quiz (e.g. question with only 1 option)
        var mod = new CourseModule
        {
            CourseId = emptyCourse.Id,
            CourseVersionId = emptyVersion.Id,
            Title = "Module 1",
            SortOrder = 1,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseModules.Add(mod);

        var invalidQuiz = new CourseQuiz
        {
            CourseId = emptyCourse.Id,
            CourseVersionId = emptyVersion.Id,
            Title = "Invalid Quiz",
            PassingScore = 80,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.CourseQuizzes.Add(invalidQuiz);
        await db.SaveChangesAsync();

        var invalidQuestion = new QuizQuestion
        {
            QuizId = invalidQuiz.Id,
            QuestionText = "Only one option question?",
            CorrectOptionIndex = 0,
            SortOrder = 1,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.QuizQuestions.Add(invalidQuestion);
        await db.SaveChangesAsync();

        db.QuizOptions.Add(new QuizOption
        {
            QuestionId = invalidQuestion.Id,
            OptionIndex = 0,
            OptionText = "The Only Option",
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var submitInvalidQuiz = await sharedService.SubmitVersionAsync(emptyCourse.Id, emptyVersion.Id, authorPrincipal);
        Assert.False(submitInvalidQuiz.Succeeded);
        Assert.Contains("Quiz validation failed", submitInvalidQuiz.Message);

        var publishInvalidQuiz = await sharedService.PublishVersionAsync(emptyCourse.Id, emptyVersion.Id, authorPrincipal);
        Assert.False(publishInvalidQuiz.Succeeded);
        Assert.Contains("Quiz validation failed", publishInvalidQuiz.Message);

        // 3. Fix quiz, but set mode REQUIRED with due_days = null
        db.QuizOptions.Add(new QuizOption
        {
            QuestionId = invalidQuestion.Id,
            OptionIndex = 1,
            OptionText = "Second Option",
            CreatedAt = DateTimeOffset.UtcNow
        });
        emptyCourse.EnrolmentMode = "REQUIRED";
        emptyCourse.DueDays = null;
        await db.SaveChangesAsync();

        var submitMissingDueDays = await sharedService.SubmitVersionAsync(emptyCourse.Id, emptyVersion.Id, authorPrincipal);
        Assert.False(submitMissingDueDays.Succeeded);
        Assert.Contains("REQUIRED enrolment mode must specify due days greater than 0", submitMissingDueDays.Message);

        var publishMissingDueDays = await sharedService.PublishVersionAsync(emptyCourse.Id, emptyVersion.Id, authorPrincipal);
        Assert.False(publishMissingDueDays.Succeeded);
        Assert.Contains("REQUIRED enrolment mode must specify due days greater than 0", publishMissingDueDays.Message);
    }

    [Fact]
    public async Task PublishedOrRetiredVersion_ContentCannotBeEdited_ShowsReadOnly()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);

        var authorPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        // 1. Create and publish version 1
        var createResult = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: null,
            VersionId: null,
            Title: "Published Version Safety Course",
            Category: "Safety",
            Description: "Safety at work",
            DurationMinutes: 20,
            CertificateValidityMonths: 12,
            DueDays: 14,
            EnrolmentMode: "SELF",
            AudienceScope: "ALL",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: "v1 initial",
            Modules: [new ModuleContentInput(null, "Safety Basics", 10, "Markdown", "Wear helmets.")],
            Quiz: null
        ), authorPrincipal);

        Assert.True(createResult.Succeeded);
        var courseId = createResult.CourseId!.Value;
        var v1Id = createResult.VersionId!.Value;

        var publishResult = await sharedService.PublishVersionAsync(courseId, v1Id, authorPrincipal);
        Assert.True(publishResult.Succeeded);

        // 2. Attempt to save / edit content on published version -> Refused!
        var editPublishedResult = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: courseId,
            VersionId: v1Id,
            Title: "Illegal Edit of Published Course",
            Category: "Safety",
            Description: "Should be blocked",
            DurationMinutes: 25,
            CertificateValidityMonths: 12,
            DueDays: 14,
            EnrolmentMode: "SELF",
            AudienceScope: "ALL",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: "Sneaky modification"
        ), authorPrincipal);

        Assert.False(editPublishedResult.Succeeded);
        Assert.Contains("cannot be edited", editPublishedResult.Message);

        // 3. SharedCourseEdit page model OnGetAsync sets IsReadOnly = true
        var pageModel = new SharedCourseEditModel(sharedService, nav, db)
        {
            PageContext = CreatePageContext(authorPrincipal)
        };
        await pageModel.OnGetAsync(courseId, v1Id, CancellationToken.None);
        Assert.True(pageModel.IsReadOnly);

        // 4. SharedCourseEdit page model OnPostAsync refuses to edit published version
        pageModel.Input.Title = "Another Illegal Edit Attempt";
        var onPostResult = await pageModel.OnPostAsync(CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(onPostResult);
        Assert.Contains("cannot be edited", pageModel.ErrorMessage);

        // 5. Creating a new draft from published succeeds and produces an editable draft v2
        var createDraftResult = await pageModel.OnPostCreateDraftAsync(courseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(createDraftResult);

        var v2 = await db.CourseVersions.FirstOrDefaultAsync(v => v.CourseId == courseId && v.VersionNo == 2);
        Assert.NotNull(v2);
        Assert.Equal("Draft", v2.Status);

        // v2 is editable!
        var editV2Result = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: courseId,
            VersionId: v2.Id,
            Title: "Published Version Safety Course - Updated",
            Category: "Safety",
            Description: "Revised content",
            DurationMinutes: 30,
            CertificateValidityMonths: 12,
            DueDays: 14,
            EnrolmentMode: "SELF",
            AudienceScope: "ALL",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: "Draft 2 updates",
            Modules: [new ModuleContentInput(null, "Updated Safety Basics", 15, "Markdown", "Wear goggles too.")],
            Quiz: null
        ), authorPrincipal);

        Assert.True(editV2Result.Succeeded, editV2Result.Message);
    }

    [Fact]
    public async Task CompanyUser_CannotAccess_SharedCourseEditor()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(
            ("courses-training", CreateAccess("courses-training")),
            ("shared-course-library", null!)
        );
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(data.C1.Id), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);

        // Company HR user who is NOT a platform member and has no shared-course-library right
        var companyUserPrincipal = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "HR_MANAGER");

        var pageModel = new SharedCourseEditModel(sharedService, nav, db)
        {
            PageContext = CreatePageContext(companyUserPrincipal)
        };

        var getResult = await pageModel.OnGetAsync(null, null, CancellationToken.None);
        Assert.IsType<ForbidResult>(getResult);

        var postResult = await pageModel.OnPostAsync(CancellationToken.None);
        Assert.IsType<ForbidResult>(postResult);

        var createDraftResult = await pageModel.OnPostCreateDraftAsync(123, CancellationToken.None);
        Assert.IsType<ForbidResult>(createDraftResult);

        var saveResult = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: null,
            VersionId: null,
            Title: "Illegal Shared Course",
            Category: null,
            Description: null,
            DurationMinutes: 30,
            CertificateValidityMonths: null,
            DueDays: null,
            EnrolmentMode: "SELF",
            AudienceScope: "ALL",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: null
        ), companyUserPrincipal);

        Assert.False(saveResult.Succeeded);
        Assert.Contains("not authorized", saveResult.Message);
    }

    [Fact]
    public async Task ManagementUser_WhoIsAlsoLearner_LoadsPinnedEnrolledVersion_NotLatestPublished()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(
            ("courses-training", CreateAccess("courses-training", create: true, edit: true)),
            ("shared-course-library", CreateAccess("shared-course-library"))
        );
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(data.C1.Id), audit);
        var now = DateTimeOffset.UtcNow;

        // 1. Create a course with Published Version 1 and Draft Version 2
        var course = new Course
        {
            CompanyId = data.C1.Id,
            Title = "Leadership Principles",
            Status = "Published",
            CreatedAt = now
        };
        db.Courses.Add(course);
        await db.SaveChangesAsync();

        var v1 = new CourseVersion { CourseId = course.Id, VersionNo = 1, Status = "Published", CreatedAt = now };
        var v2 = new CourseVersion { CourseId = course.Id, VersionNo = 2, Status = "Draft", CreatedAt = now };
        db.CourseVersions.AddRange(v1, v2);
        await db.SaveChangesAsync();

        var m1 = new CourseModule { CourseId = course.Id, CourseVersionId = v1.Id, Title = "V1 Intro", SortOrder = 1, CreatedAt = now };
        var m2 = new CourseModule { CourseId = course.Id, CourseVersionId = v2.Id, Title = "V2 Advanced Intro", SortOrder = 1, CreatedAt = now };
        db.CourseModules.AddRange(m1, m2);
        await db.SaveChangesAsync();

        // 2. HR manager has employee record E1 AND management permissions on courses-training
        var hrManagerPrincipal = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "HR_MANAGER");

        // Enroll HR manager in active Published Version 1
        var enr = new CourseEnrollment
        {
            CompanyId = data.C1.Id,
            CourseId = course.Id,
            CourseVersionId = v1.Id,
            EmployeeId = data.E1.Id,
            UserId = data.U1.Id,
            Status = "In Progress",
            ProgressPercentage = 50,
            CreatedAt = now
        };
        db.CourseEnrollments.Add(enr);
        await db.SaveChangesAsync();

        // 3. While v1 is current/published (and v2 is still Draft), manager sees their pinned v1 enrolment instead of Draft v2
        var accessResult = await courseAccess.ValidateCourseAccessAsync(course.Id, hrManagerPrincipal);
        Assert.True(accessResult.IsAllowed);
        Assert.False(accessResult.HasManagementAccess); // User accessed as enrolled learner
        Assert.NotNull(accessResult.Enrollment);
        Assert.Equal(enr.Id, accessResult.Enrollment.Id);
        Assert.Single(accessResult.Course!.Modules);
        Assert.Equal("V1 Intro", accessResult.Course.Modules[0].Title);

        // 4. Once v2 is published and v1 is retired, retired v1 cannot be stayed on: manager previews v2, and another manager also previews v2
        v1.Status = "Retired";
        v2.Status = "Published";
        await db.SaveChangesAsync();

        var accessAfterV2 = await courseAccess.ValidateCourseAccessAsync(course.Id, hrManagerPrincipal);
        Assert.True(accessAfterV2.IsAllowed);
        Assert.True(accessAfterV2.HasManagementAccess);
        Assert.Null(accessAfterV2.Enrollment);
        Assert.Single(accessAfterV2.Course!.Modules);
        Assert.Equal("V2 Advanced Intro", accessAfterV2.Course.Modules[0].Title);

        var anotherManagerPrincipal = CreatePrincipal(data.C1.Id, data.E2.Id, data.U2.Id, "HR_MANAGER");
        var managerPreviewResult = await courseAccess.ValidateCourseAccessAsync(course.Id, anotherManagerPrincipal);
        Assert.True(managerPreviewResult.IsAllowed);
        Assert.True(managerPreviewResult.HasManagementAccess); // Applied management branch
        Assert.Null(managerPreviewResult.Enrollment);
        Assert.Single(managerPreviewResult.Course!.Modules);
        Assert.Equal("V2 Advanced Intro", managerPreviewResult.Course.Modules[0].Title);
    }

    [Fact]
    public async Task SaveCourseAsync_AtomicityAndValidation_RollsBackOnFailure()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);

        var authorPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        // 1. Invalid enrolment_mode fails
        var resInvalidMode = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: null,
            VersionId: null,
            Title: "Invalid Mode Course",
            Category: null,
            Description: null,
            DurationMinutes: 30,
            CertificateValidityMonths: null,
            DueDays: null,
            EnrolmentMode: "INVALID_MODE",
            AudienceScope: "ALL",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: null
        ), authorPrincipal);
        Assert.False(resInvalidMode.Succeeded);
        Assert.Contains("Enrolment mode must be one of", resInvalidMode.Message);

        // 2. Invalid audience_scope fails
        var resInvalidScope = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: null,
            VersionId: null,
            Title: "Invalid Scope Course",
            Category: null,
            Description: null,
            DurationMinutes: 30,
            CertificateValidityMonths: null,
            DueDays: null,
            EnrolmentMode: "SELF",
            AudienceScope: "INVALID_SCOPE",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: null
        ), authorPrincipal);
        Assert.False(resInvalidScope.Succeeded);
        Assert.Contains("Audience scope must be one of", resInvalidScope.Message);

        // 3. Scope SELECTED with empty company list fails
        var resEmptyCompanies = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: null,
            VersionId: null,
            Title: "Selected No Companies",
            Category: null,
            Description: null,
            DurationMinutes: 30,
            CertificateValidityMonths: null,
            DueDays: null,
            EnrolmentMode: "SELF",
            AudienceScope: "SELECTED",
            SelectedCompanyIds: [],
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: null
        ), authorPrincipal);
        Assert.False(resEmptyCompanies.Succeeded);
        Assert.Contains("At least one company must be selected", resEmptyCompanies.Message);

        // 4. Scope SELECTED with inactive company fails
        var inactiveCompany = new Company { CompanyCode = "INACT", CompanyName = "Inactive Co", IsActive = false };
        db.Companies.Add(inactiveCompany);
        await db.SaveChangesAsync();

        var resInactiveCo = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: null,
            VersionId: null,
            Title: "Selected Inactive Co",
            Category: null,
            Description: null,
            DurationMinutes: 30,
            CertificateValidityMonths: null,
            DueDays: null,
            EnrolmentMode: "SELF",
            AudienceScope: "SELECTED",
            SelectedCompanyIds: [inactiveCompany.Id],
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: null
        ), authorPrincipal);
        Assert.False(resInactiveCo.Succeeded);
        Assert.Contains("invalid or inactive", resInactiveCo.Message);

        // 5. Forced failure atomicity: when content validation or an operation fails, transaction rolls back leaving NOTHING half-saved
        var countBefore = await db.Courses.CountAsync();
        var versionsBefore = await db.CourseVersions.CountAsync();

        var forcedFailInput = new SharedCourseInput(
            CourseId: null,
            VersionId: null,
            Title: "Course That Should Roll Back",
            Category: "Test",
            Description: "Atomic test",
            DurationMinutes: 30,
            CertificateValidityMonths: 12,
            DueDays: 14,
            EnrolmentMode: "SELF",
            AudienceScope: "ALL",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: null,
            Modules:
            [
                new ModuleContentInput(null, "Bad Video Module", 10, "Video", "http://insecure-http-url.com/video") // Validation fails! (must be https)
            ]
        );

        var failResult = await sharedService.SaveCourseAsync(forcedFailInput, authorPrincipal);
        Assert.False(failResult.Succeeded);
        Assert.Contains("https", failResult.Message);

        // Confirm nothing was committed
        var countAfter = await db.Courses.CountAsync();
        var versionsAfter = await db.CourseVersions.CountAsync();
        Assert.Equal(countBefore, countAfter);
        Assert.Equal(versionsBefore, versionsAfter);
    }

    [Fact]
    public async Task ListCoursesAsync_ReturnsParityMetadata_AndFiltersScheduledAndExpired()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);
        var authorPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var marker = $"ParityFilter_{Guid.NewGuid():N}";

        QuizContentInput MakeQuiz(int drawCount) => new()
        {
            EnableQuiz = true,
            QuizTitle = "Compliance Assessment",
            QuizPassingScore = 80,
            QuizDurationMinutes = 15,
            QuizMaxAttempts = 3,
            QuizRetakeCooldownMinutes = null,
            QuestionsToDraw = drawCount,
            ShuffleQuestions = true,
            ShuffleOptions = true,
            Questions =
            [
                new QuestionContentInput(null, "Q1?", 0, "A", "B", "C", "D"),
                new QuestionContentInput(null, "Q2?", 1, "A", "B", "C", "D"),
                new QuestionContentInput(null, "Q3?", 2, "A", "B", "C", "D")
            ]
        };

        // 1. Active course with Published v1 + Draft v2 + 2 modules + 2/3 randomized quiz
        var activeSave = await sharedService.SaveCourseAsync(new SharedCourseInput(
            null, null, $"{marker} Active", "Compliance", null, 30, null, 14,
            "ASSIGNED_ONLY", "ALL", null, null, null, "v1",
            Modules:
            [
                new ModuleContentInput(null, "Mod 1", 15, "Markdown", "Intro"),
                new ModuleContentInput(null, "Mod 2", 15, "Markdown", "Body")
            ],
            Quiz: MakeQuiz(2),
            AvailableFrom: today.AddDays(-2),
            AvailableUntil: today.AddDays(10)
        ), authorPrincipal);
        Assert.True(activeSave.Succeeded);
        Assert.True((await sharedService.PublishVersionAsync(activeSave.CourseId!.Value, activeSave.VersionId!.Value, authorPrincipal)).Succeeded);
        var draftV2 = await sharedService.CreateDraftFromPublishedAsync(activeSave.CourseId.Value, authorPrincipal, "Draft v2");
        Assert.True(draftV2.Succeeded);

        // 2. Scheduled (Upcoming) course
        var schedSave = await sharedService.SaveCourseAsync(new SharedCourseInput(
            null, null, $"{marker} Scheduled", "Safety", null, 20, null, null,
            "SELF", "ALL", null, null, null, "sched",
            Modules: [new ModuleContentInput(null, "Sched Mod", 20, "Markdown", "Wait")],
            AvailableFrom: today.AddDays(5),
            AvailableUntil: today.AddDays(20)
        ), authorPrincipal);
        Assert.True(schedSave.Succeeded);
        Assert.True((await sharedService.PublishVersionAsync(schedSave.CourseId!.Value, schedSave.VersionId!.Value, authorPrincipal)).Succeeded);

        // 3. Expired course
        var expSave = await sharedService.SaveCourseAsync(new SharedCourseInput(
            null, null, $"{marker} Expired", "Legacy", null, 10, null, null,
            "SELF", "ALL", null, null, null, "exp",
            Modules: [new ModuleContentInput(null, "Exp Mod", 10, "Markdown", "Old")],
            AvailableFrom: today.AddDays(-20),
            AvailableUntil: today.AddDays(-1)
        ), authorPrincipal);
        Assert.True(expSave.Succeeded);
        Assert.True((await sharedService.PublishVersionAsync(expSave.CourseId!.Value, expSave.VersionId!.Value, authorPrincipal)).Succeeded);

        // Inspect parity metadata
        var allTagged = await sharedService.ListCoursesAsync(marker, null);
        Assert.Equal(3, allTagged.Count);

        var activeItem = Assert.Single(allTagged, x => x.Id == activeSave.CourseId.Value);
        Assert.Equal(draftV2.VersionId, activeItem.CurrentVersionId);
        Assert.Equal(activeSave.VersionId, activeItem.PublishedVersionId);
        Assert.Equal(1, activeItem.PublishedVersionNo);
        Assert.True(activeItem.HasDraftVersion);
        Assert.Equal(draftV2.VersionId, activeItem.DraftVersionId);
        Assert.Equal(2, activeItem.DraftVersionNo);
        Assert.Equal("Draft", activeItem.DraftVersionStatus);
        Assert.Equal(CourseAvailabilityState.Active, activeItem.AvailabilityState);
        Assert.Equal(2, activeItem.ModulesCount);
        Assert.True(activeItem.HasQuiz);
        Assert.Equal(2, activeItem.QuizQuestionsToDraw);
        Assert.Equal(3, activeItem.QuizBankCount);

        // Scheduled & Expired filters
        var onlyScheduled = await sharedService.ListCoursesAsync(marker, "Scheduled");
        var schedItem = Assert.Single(onlyScheduled);
        Assert.Equal(schedSave.CourseId.Value, schedItem.Id);
        Assert.Equal(CourseAvailabilityState.Scheduled, schedItem.AvailabilityState);

        var onlyExpired = await sharedService.ListCoursesAsync(marker, "Expired");
        var expItem = Assert.Single(onlyExpired);
        Assert.Equal(expSave.CourseId.Value, expItem.Id);
        Assert.Equal(CourseAvailabilityState.Expired, expItem.AvailabilityState);
    }

    [Fact]
    public async Task CreateDraftFromVersionAsync_CopiesSelectedOlderVersion_AndClearsAvailabilityDates()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);
        var authorPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var v1Quiz = new QuizContentInput
        {
            EnableQuiz = true,
            QuizTitle = "V1 Quiz",
            QuizPassingScore = 75,
            QuizDurationMinutes = 12,
            QuizMaxAttempts = 2,
            QuizRetakeCooldownMinutes = null,
            QuestionsToDraw = 1,
            ShuffleQuestions = true,
            ShuffleOptions = false,
            Questions =
            [
                new QuestionContentInput(null, "V1 Q1", 0, "A1", "B1", "C1", "D1"),
                new QuestionContentInput(null, "V1 Q2", 1, "A2", "B2", "C2", "D2")
            ]
        };

        // Create and publish v1 with dates
        var createV1 = await sharedService.SaveCourseAsync(new SharedCourseInput(
            null, null, "Version Clone Test", "Compliance", "Desc", 15, 12, 30,
            "ASSIGNED_ONLY", "ALL", null, null, null, "v1 initial",
            Modules: [new ModuleContentInput(null, "V1 Legacy Module", 15, "Markdown", "V1 content")],
            Quiz: v1Quiz,
            AvailableFrom: today.AddDays(-3),
            AvailableUntil: today.AddDays(30)
        ), authorPrincipal);
        Assert.True(createV1.Succeeded);
        var courseId = createV1.CourseId!.Value;
        var v1Id = createV1.VersionId!.Value;
        Assert.True((await sharedService.PublishVersionAsync(courseId, v1Id, authorPrincipal)).Succeeded);

        // Create v2 with different module, publish v2 (retiring v1)
        var createV2 = await sharedService.CreateDraftFromPublishedAsync(courseId, authorPrincipal, "v2 draft");
        Assert.True(createV2.Succeeded);
        var v2Id = createV2.VersionId!.Value;
        Assert.True((await sharedService.SaveCourseAsync(new SharedCourseInput(
            courseId, v2Id, "Version Clone Test", "Compliance", "Desc", 25, 12, 30,
            "ASSIGNED_ONLY", "ALL", null, null, null, "v2 modules",
            Modules:
            [
                new ModuleContentInput(null, "V2 New Module A", 10, "Markdown", "A"),
                new ModuleContentInput(null, "V2 New Module B", 15, "Markdown", "B")
            ],
            Quiz: null
        ), authorPrincipal)).Succeeded);
        Assert.True((await sharedService.PublishVersionAsync(courseId, v2Id, authorPrincipal)).Succeeded);

        // Now copy specifically from retired v1 into v3
        var createV3 = await sharedService.CreateDraftFromVersionAsync(courseId, v1Id, authorPrincipal, "Restore v1 baseline");
        Assert.True(createV3.Succeeded, createV3.Message);

        var loaded = await sharedService.GetCourseAsync(courseId);
        Assert.NotNull(loaded);
        var v3 = Assert.Single(loaded.Versions, v => v.Id == createV3.VersionId!.Value);
        Assert.Equal(3, v3.VersionNo);
        Assert.Equal("Draft", v3.Status);
        Assert.Null(v3.AvailableFrom);
        Assert.Null(v3.AvailableUntil);

        var v3Module = Assert.Single(v3.Modules, m => m.DeletedAt == null);
        Assert.Equal("V1 Legacy Module", v3Module.Title);

        Assert.NotNull(v3.Quiz);
        Assert.Equal(1, v3.Quiz.QuestionsToDraw);
        Assert.True(v3.Quiz.ShuffleQuestions);
        Assert.False(v3.Quiz.ShuffleOptions);
        Assert.Equal(2, v3.Quiz.Questions.Count(q => q.DeletedAt == null));
    }

    [Fact]
    public async Task SharedLibraryModel_PreservesUnfilteredKpis_AndVersionHandlersUseVersionIds()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);
        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        var marker = $"PageModelCheck_{Guid.NewGuid():N}";
        var createDraft = await sharedService.SaveCourseAsync(new SharedCourseInput(
            null, null, $"{marker} Course", "HR", null, 10, null, null,
            "ASSIGNED_ONLY", "ALL", null, null, null, "Initial draft",
            Modules: [new ModuleContentInput(null, "Mod 1", 10, "Markdown", "Hello")]
        ), adminPrincipal);
        Assert.True(createDraft.Succeeded);
        var courseId = createDraft.CourseId!.Value;
        var versionId = createDraft.VersionId!.Value;

        var pageModel = new SharedLibraryModel(sharedService, nav, db)
        {
            PageContext = CreatePageContext(adminPrincipal)
        };

        // 1. Filtering still keeps total KPI counts unfiltered
        await pageModel.OnGetAsync("courses", null, null, null, null, CancellationToken.None);
        var totalBefore = pageModel.TotalCourses;
        var draftBefore = pageModel.DraftCourses;
        Assert.True(totalBefore >= 1);
        Assert.True(draftBefore >= 1);

        await pageModel.OnGetAsync("courses", "__non_existent_query_xyz__", "Published", null, null, CancellationToken.None);
        Assert.Empty(pageModel.Courses);
        Assert.Equal(totalBefore, pageModel.TotalCourses);
        Assert.Equal(draftBefore, pageModel.DraftCourses);

        // 2. Submit -> Publish handlers with real CourseVersion.Id succeed, and Archive -> Restore matches company flow
        await pageModel.OnPostSubmitVersionAsync(courseId, versionId, CancellationToken.None);
        var afterSubmit = await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == versionId);
        Assert.Equal("PendingApproval", afterSubmit.Status);

        await pageModel.OnPostPublishVersionAsync(courseId, versionId, CancellationToken.None);
        var afterPublish = await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == versionId);
        Assert.Equal("Published", afterPublish.Status);

        await pageModel.OnPostArchiveCourseAsync(courseId, CancellationToken.None);
        var afterArchive = await db.Courses.AsNoTracking().FirstAsync(c => c.Id == courseId);
        Assert.NotNull(afterArchive.DeletedAt);

        await pageModel.OnGetAsync("courses", null, "Archived", null, null, CancellationToken.None);
        Assert.True(pageModel.ArchivedCoursesCount >= 1);
        Assert.Contains(pageModel.Courses, c => c.Id == courseId && c.IsArchived);

        await pageModel.OnPostRestoreCourseAsync(courseId, CancellationToken.None);
        var afterRestore = await db.Courses.AsNoTracking().FirstAsync(c => c.Id == courseId);
        Assert.Null(afterRestore.DeletedAt);
    }

    [Fact]
    public async Task CourseAccessService_AllowsPlatformManagerToPreviewSharedCourse_EvenOutsideCompanyAudience()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        // Admin user has ONLY shared-course-library (NO courses-training right)
        var navPlatformOnly = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var sharedService = new SharedCourseLibraryService(
            db, navPlatformOnly, new CourseAccessService(db, navPlatformOnly, new TestCompanyContext(null), audit), audit);
        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        // Shared course scoped ONLY to Company 2 (C2)
        var create = await sharedService.SaveCourseAsync(new SharedCourseInput(
            null, null, "C2 Only Shared Policy", "Governance", null, 15, null, null,
            "ASSIGNED_ONLY", "SELECTED", [data.C2.Id], [data.C2.Id], null, "v1",
            Modules: [new ModuleContentInput(null, "Policy Section 1", 15, "Markdown", "Read carefully")]
        ), adminPrincipal);
        Assert.True(create.Succeeded);
        var courseId = create.CourseId!.Value;

        // 1. Preview with NO active company (null companyContext)
        var accessNoCompany = new CourseAccessService(db, navPlatformOnly, new TestCompanyContext(null), audit);
        var previewNoCo = await accessNoCompany.ValidateCourseAccessAsync(courseId, adminPrincipal);
        Assert.True(previewNoCo.IsAllowed);
        Assert.True(previewNoCo.HasManagementAccess);
        Assert.Single(previewNoCo.Course!.Modules);

        // 2. Preview while active company is C1 (outside course audience)
        var accessC1 = new CourseAccessService(db, navPlatformOnly, new TestCompanyContext(data.C1.Id), audit);
        var previewOutsideCo = await accessC1.ValidateCourseAccessAsync(courseId, adminPrincipal);
        Assert.True(previewOutsideCo.IsAllowed);
        Assert.True(previewOutsideCo.HasManagementAccess);
        Assert.Single(previewOutsideCo.Course!.Modules);
    }

    [Fact]
    public async Task UpdateCourseAudienceAsync_UpdatesPublishedCourse_AutoEnrollsRequired_AndBlocksRetired()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);
        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        // Create and publish as ASSIGNED_ONLY across ALL companies
        var create = await sharedService.SaveCourseAsync(new SharedCourseInput(
            null, null, "Group Audience Policy", "Compliance", null, 20, null, null,
            "ASSIGNED_ONLY", "ALL", null, null, null, "v1",
            Modules: [new ModuleContentInput(null, "Mod 1", 20, "Markdown", "Content")]
        ), adminPrincipal);
        Assert.True(create.Succeeded);
        var courseId = create.CourseId!.Value;
        var v1Id = create.VersionId!.Value;
        Assert.True((await sharedService.PublishVersionAsync(courseId, v1Id, adminPrincipal)).Succeeded);

        // 1. Validation: REQUIRED without DueDays rejected
        var invalidReq = await sharedService.UpdateCourseAudienceAsync(new SharedCourseAudienceInput(
            courseId, "REQUIRED", null, "SELECTED", [data.C1.Id], [data.C1.Id], null
        ), adminPrincipal);
        Assert.False(invalidReq.Succeeded);
        Assert.Contains("due days greater than 0", invalidReq.Message);

        // 2. Switch Published course to REQUIRED for C1 D1 only -> succeeds & auto-enrols E1 (in C1 D1)
        var updateReq = await sharedService.UpdateCourseAudienceAsync(new SharedCourseAudienceInput(
            courseId, "REQUIRED", 21, "SELECTED", [data.C1.Id], [], [new CompanyDepartmentSelection(data.C1.Id, data.D1.Id)]
        ), adminPrincipal);
        Assert.True(updateReq.Succeeded, updateReq.Message);

        var updatedCourse = await sharedService.GetCourseAsync(courseId);
        Assert.NotNull(updatedCourse);
        Assert.Equal("REQUIRED", updatedCourse.EnrolmentMode);
        Assert.True(updatedCourse.IsMandatory);
        Assert.Equal(21, updatedCourse.DueDays);
        Assert.Equal("SELECTED", updatedCourse.AudienceScope);

        var enrE1 = await db.CourseEnrollments.AsNoTracking().FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == data.E1.Id && e.DeletedAt == null);
        var enrE2 = await db.CourseEnrollments.AsNoTracking().FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == data.E2.Id && e.DeletedAt == null);
        Assert.NotNull(enrE1);
        Assert.Null(enrE2);

        // 3. Narrow audience to C2 only -> existing E1 enrolment preserved
        var switchC2 = await sharedService.UpdateCourseAudienceAsync(new SharedCourseAudienceInput(
            courseId, "SELF", null, "SELECTED", [data.C2.Id], [data.C2.Id], null
        ), adminPrincipal);
        Assert.True(switchC2.Succeeded);
        Assert.True(await db.CourseEnrollments.AnyAsync(e => e.CourseId == courseId && e.EmployeeId == data.E1.Id && e.DeletedAt == null));

        // 4. Retire course -> audience updates rejected
        Assert.True((await sharedService.RetireVersionAsync(courseId, v1Id, adminPrincipal)).Succeeded);
        var retiredUpdate = await sharedService.UpdateCourseAudienceAsync(new SharedCourseAudienceInput(
            courseId, "ASSIGNED_ONLY", null, "ALL", null, null, null
        ), adminPrincipal);
        Assert.False(retiredUpdate.Succeeded);
        Assert.Contains("Retired", retiredUpdate.Message);
    }

    [Fact]
    public async Task SharedCourseEditModel_DefaultsNewToAssignedOnly_AndPreservesExistingAudienceRules()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);
        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        // 1. New course submitted from SharedCourseEdit defaults to ASSIGNED_ONLY + ALL
        var createModel = new SharedCourseEditModel(sharedService, nav, db)
        {
            PageContext = CreatePageContext(adminPrincipal),
            Input = new SharedCourseEditModel.SharedCourseFormInput
            {
                Title = "Author Only Shared Course",
                Category = "Security",
                Modules = [new SharedCourseEditModel.ModuleInput { Title = "Mod 1", DurationMinutes = 15, BlockType = "Markdown", Content = "Body" }]
            }
        };
        var createRes = await createModel.OnPostAsync(CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(createRes);

        var createdCourse = await db.Courses
            .Include(c => c.Versions)
            .FirstAsync(c => c.Title == "Author Only Shared Course" && c.CompanyId == null && c.DeletedAt == null);
        Assert.Equal("ASSIGNED_ONLY", createdCourse.EnrolmentMode);
        Assert.Equal("ALL", createdCourse.AudienceScope);

        // 2. Configure specific audience rules via UpdateCourseAudienceAsync (REQUIRED, 30 days, C1 D1 only)
        var audRes = await sharedService.UpdateCourseAudienceAsync(new SharedCourseAudienceInput(
            createdCourse.Id, "REQUIRED", 30, "SELECTED", [data.C1.Id], [], [new CompanyDepartmentSelection(data.C1.Id, data.D1.Id)]
        ), adminPrincipal);
        Assert.True(audRes.Succeeded);

        // 3. Edit course title/content from SharedCourseEdit -> audience rules remain preserved!
        var versionId = createdCourse.Versions.First().Id;
        var editModel = new SharedCourseEditModel(sharedService, nav, db)
        {
            PageContext = CreatePageContext(adminPrincipal),
            Input = new SharedCourseEditModel.SharedCourseFormInput
            {
                CourseId = createdCourse.Id,
                VersionId = versionId,
                Title = "Author Only Shared Course - Revised",
                Category = "Security",
                EnrolmentMode = "SELF", // Even if default/stale form field is sent, existing rules must win
                AudienceScope = "ALL",
                Modules = [new SharedCourseEditModel.ModuleInput { Title = "Mod 1 Revised", DurationMinutes = 25, BlockType = "Markdown", Content = "Updated body" }]
            }
        };
        var editRes = await editModel.OnPostAsync(CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(editRes);

        var reloaded = await sharedService.GetCourseAsync(createdCourse.Id);
        Assert.NotNull(reloaded);
        Assert.Equal("Author Only Shared Course - Revised", reloaded.Title);
        Assert.Equal("REQUIRED", reloaded.EnrolmentMode);
        Assert.Equal(30, reloaded.DueDays);
        Assert.Equal("SELECTED", reloaded.AudienceScope);
        Assert.Single(reloaded.AudienceCompanies, ac => ac.DeletedAt == null && ac.CompanyId == data.C1.Id);
        Assert.Single(reloaded.AudienceDepartments, ad => ad.DeletedAt == null && ad.CompanyId == data.C1.Id && ad.DepartmentId == data.D1.Id);
    }

    [Fact]
    public async Task SharedAudienceModel_LoadsAndSavesRules_AndSyncsEligibleStaff()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);
        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        var create = await sharedService.SaveCourseAsync(new SharedCourseInput(
            null, null, "SharedAudience Page Test", "Operations", null, 15, null, null,
            "ASSIGNED_ONLY", "ALL", null, null, null, "v1",
            Modules: [new ModuleContentInput(null, "Ops 1", 15, "Markdown", "Ops notes")]
        ), adminPrincipal);
        Assert.True(create.Succeeded);
        var courseId = create.CourseId!.Value;
        Assert.True((await sharedService.PublishVersionAsync(courseId, create.VersionId!.Value, adminPrincipal)).Succeeded);

        // GET loads course options & input
        var pageModel = new SharedAudienceModel(sharedService, nav, db)
        {
            PageContext = CreatePageContext(adminPrincipal)
        };
        var getRes = await pageModel.OnGetAsync(courseId, null, CancellationToken.None);
        Assert.IsType<PageResult>(getRes);
        Assert.NotNull(pageModel.SelectedCourse);
        Assert.Equal("ASSIGNED_ONLY", pageModel.Input.EnrolmentMode);
        Assert.Contains(pageModel.AvailableCompanies, c => c.CompanyId == data.C1.Id);

        // POST SaveAudience switches to REQUIRED + C1 D1
        pageModel.Input = new SharedAudienceModel.AudienceFormInput
        {
            CourseId = courseId,
            EnrolmentMode = "REQUIRED",
            DueDays = 14,
            AudienceScope = "SELECTED",
            SelectedCompanyIds = [data.C1.Id],
            AllDepartmentsCompanyIds = [],
            SelectedDepartmentKeys = [$"{data.C1.Id}_{data.D1.Id}"]
        };
        var saveRes = await pageModel.OnPostSaveAudienceAsync(CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(saveRes);
        Assert.Null(pageModel.ErrorMessage);
        Assert.NotNull(pageModel.Message);

        // Add new eligible employee in C1 D1, then trigger SyncEligible
        var lateHire = new Employee
        {
            CompanyId = data.C1.Id,
            DepartmentId = data.D1.Id,
            FullName = "Late Joiner",
            EmployeeNo = $"LJ_{data.C1.Id}",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Employees.Add(lateHire);
        await db.SaveChangesAsync();

        var syncRes = await pageModel.OnPostSyncEligibleAsync(courseId, CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(syncRes);
        Assert.Contains("1 new enrolment(s)", pageModel.Message);
        Assert.True(await db.CourseEnrollments.AnyAsync(e => e.CourseId == courseId && e.EmployeeId == lateHire.Id && e.DeletedAt == null));
    }

    [Fact]
    public async Task SaveCourseAsync_PersistsUpdatesAndValidatesThumbnailUrl()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);
        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        // 1. Create shared course with local thumbnail upload path
        var createRes = await sharedService.SaveCourseAsync(new SharedCourseInput(
            null, null, "Shared Thumbnail Test", "Compliance", null, 15, null, null,
            "ASSIGNED_ONLY", "ALL", null, null, null, "v1",
            Modules: [new ModuleContentInput(null, "Intro", 15, "Markdown", "Lesson content")],
            ThumbnailUrl: " /uploads/learning/thumbnails/shared-cover.png "
        ), adminPrincipal);
        Assert.True(createRes.Succeeded);
        var courseId = createRes.CourseId!.Value;
        var versionId = createRes.VersionId!.Value;

        var createdCourse = await sharedService.GetCourseAsync(courseId);
        Assert.NotNull(createdCourse);
        Assert.Equal("/uploads/learning/thumbnails/shared-cover.png", createdCourse.ThumbnailUrl);

        // 2. SharedCourseEditModel GET loads existing ThumbnailUrl & POST updates it
        var editModel = new SharedCourseEditModel(sharedService, nav, db)
        {
            PageContext = CreatePageContext(adminPrincipal)
        };
        var getRes = await editModel.OnGetAsync(courseId, versionId, CancellationToken.None);
        Assert.IsType<PageResult>(getRes);
        Assert.Equal("/uploads/learning/thumbnails/shared-cover.png", editModel.Input.ThumbnailUrl);

        editModel.Input.ThumbnailUrl = "/uploads/learning/thumbnails/shared-cover-v2.webp";
        var postRes = await editModel.OnPostAsync(CancellationToken.None);
        Assert.IsType<RedirectToPageResult>(postRes);

        var updatedCourse = await sharedService.GetCourseAsync(courseId);
        Assert.NotNull(updatedCourse);
        Assert.Equal("/uploads/learning/thumbnails/shared-cover-v2.webp", updatedCourse.ThumbnailUrl);

        // 3. Reject unsafe URLs in both service and PageModel without altering persisted ThumbnailUrl
        var jsRes = await sharedService.SaveCourseAsync(new SharedCourseInput(
            courseId, versionId, "Shared Thumbnail Test", "Compliance", null, 15, null, null,
            "ASSIGNED_ONLY", "ALL", null, null, null, "v1",
            Modules: [new ModuleContentInput(null, "Intro", 15, "Markdown", "Lesson content")],
            ThumbnailUrl: "javascript:alert(1)"
        ), adminPrincipal);
        Assert.False(jsRes.Succeeded);

        var httpRes = await sharedService.SaveCourseAsync(new SharedCourseInput(
            courseId, versionId, "Shared Thumbnail Test", "Compliance", null, 15, null, null,
            "ASSIGNED_ONLY", "ALL", null, null, null, "v1",
            Modules: [new ModuleContentInput(null, "Intro", 15, "Markdown", "Lesson content")],
            ThumbnailUrl: "http://insecure.example/img.png"
        ), adminPrincipal);
        Assert.False(httpRes.Succeeded);

        var postBadModel = new SharedCourseEditModel(sharedService, nav, db)
        {
            PageContext = CreatePageContext(adminPrincipal),
            Input = new SharedCourseEditModel.SharedCourseFormInput
            {
                CourseId = courseId,
                VersionId = versionId,
                Title = "Shared Thumbnail Test",
                Category = "Compliance",
                DurationMinutes = 15,
                ThumbnailUrl = "javascript:alert(1)",
                Modules = [new SharedCourseEditModel.ModuleInput { Title = "Intro", DurationMinutes = 15, BlockType = "Markdown", Content = "Lesson content" }]
            }
        };
        var invalidPageRes = await postBadModel.OnPostAsync(CancellationToken.None);
        Assert.IsType<PageResult>(invalidPageRes);
        Assert.True(postBadModel.ModelState.ContainsKey("Input.ThumbnailUrl"));

        var unchangedCourse = await sharedService.GetCourseAsync(courseId);
        Assert.NotNull(unchangedCourse);
        Assert.Equal("/uploads/learning/thumbnails/shared-cover-v2.webp", unchangedCourse.ThumbnailUrl);

        // 4. Clearing ThumbnailUrl removes it cleanly
        var clearRes = await sharedService.SaveCourseAsync(new SharedCourseInput(
            courseId, versionId, "Shared Thumbnail Test", "Compliance", null, 15, null, null,
            "ASSIGNED_ONLY", "ALL", null, null, null, "v1",
            Modules: [new ModuleContentInput(null, "Intro", 15, "Markdown", "Lesson content")],
            ThumbnailUrl: "   "
        ), adminPrincipal);
        Assert.True(clearRes.Succeeded);

        var clearedCourse = await sharedService.GetCourseAsync(courseId);
        Assert.NotNull(clearedCourse);
        Assert.Null(clearedCourse.ThumbnailUrl);
    }

    [Fact]
    public async Task ArchiveAndRestoreSharedCourse_SoftDeletesHidesAndRestoresEvenWithEnrolments()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var navFull = new TestNavigation(
            ("shared-course-library", CreateAccess("shared-course-library")),
            ("course-catalogue", CreateAccess("course-catalogue", create: false, edit: false)),
            ("my-training", CreateAccess("my-training", create: false, edit: false)));
        var navNoDelete = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library", create: true, edit: true, delete: false)));
        var navViewOnly = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library", create: false, edit: false, delete: false)));

        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");
        var learnerPrincipal = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "EMPLOYEE");
        var companyCtxC1 = new TestCompanyContext(data.C1.Id);

        var sharedService = new SharedCourseLibraryService(db, navFull, new CourseAccessService(db, navFull, companyCtxC1, audit), audit);
        var sharedNoDelete = new SharedCourseLibraryService(db, navNoDelete, new CourseAccessService(db, navNoDelete, new TestCompanyContext(null), audit), audit);
        var sharedViewOnly = new SharedCourseLibraryService(db, navViewOnly, new CourseAccessService(db, navViewOnly, new TestCompanyContext(null), audit), audit);

        // 1. Create and publish shared course (SELF, ALL companies) and enrol E1
        var create = await sharedService.SaveCourseAsync(new SharedCourseInput(
            null, null, "Shared Archive Flow Course", "Compliance", null, 20, null, null,
            "SELF", "ALL", null, null, null, "v1",
            Modules: [new ModuleContentInput(null, "Intro", 20, "Markdown", "Lesson content")]
        ), adminPrincipal);
        Assert.True(create.Succeeded);
        var courseId = create.CourseId!.Value;
        var versionId = create.VersionId!.Value;
        Assert.True((await sharedService.PublishVersionAsync(courseId, versionId, adminPrincipal)).Succeeded);

        var learnerAccessSvc = new CourseAccessService(db, navFull, companyCtxC1, audit);
        var enrollment = await learnerAccessSvc.EnrollAsync(courseId, learnerPrincipal);
        Assert.NotNull(enrollment);

        // 2. Permission check: CanDelete == false cannot archive
        var deniedArchive = await sharedNoDelete.ArchiveCourseAsync(courseId, adminPrincipal);
        Assert.False(deniedArchive.Succeeded);

        // 3. Archive succeeds even with active enrolment; version stays intact; hidden from Catalog, MyTraining, and active list
        var archiveRes = await sharedService.ArchiveCourseAsync(courseId, adminPrincipal);
        Assert.True(archiveRes.Succeeded);

        var archivedCourse = await db.Courses.AsNoTracking().FirstAsync(c => c.Id == courseId);
        var versionAfterArchive = await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == versionId);
        Assert.NotNull(archivedCourse.DeletedAt);
        Assert.Null(versionAfterArchive.DeletedAt);

        var activeListAfterArchive = await sharedService.ListCoursesAsync(null, null);
        Assert.DoesNotContain(activeListAfterArchive, c => c.Id == courseId);

        var archivedList = await sharedService.ListCoursesAsync(null, "Archived");
        var archivedItem = Assert.Single(archivedList, c => c.Id == courseId);
        Assert.True(archivedItem.IsArchived);
        Assert.NotNull(archivedItem.ArchivedAt);

        var catalogModel = new CatalogModel(db, navFull, companyCtxC1, learnerAccessSvc, audit)
        {
            PageContext = CreatePageContext(learnerPrincipal)
        };
        await catalogModel.OnGetAsync(null, null, null, CancellationToken.None);
        Assert.DoesNotContain(catalogModel.CatalogCourses, c => c.Id == courseId);

        var myTrainingModel = new MyTrainingModel(db, navFull, companyCtxC1, learnerAccessSvc, audit)
        {
            PageContext = CreatePageContext(learnerPrincipal)
        };
        await myTrainingModel.OnGetAsync(null, CancellationToken.None);
        Assert.DoesNotContain(myTrainingModel.InProgress, e => e.CourseId == courseId);

        // 4. Permission check: CanEdit == false && CanDelete == false cannot restore
        var deniedRestore = await sharedViewOnly.RestoreCourseAsync(courseId, adminPrincipal);
        Assert.False(deniedRestore.Succeeded);

        // 5. Restore clears DeletedAt, brings course back to active list + Catalog + MyTraining, and clears Archived list
        var restoreRes = await sharedService.RestoreCourseAsync(courseId, adminPrincipal);
        Assert.True(restoreRes.Succeeded);

        var restoredCourse = await db.Courses.AsNoTracking().FirstAsync(c => c.Id == courseId);
        Assert.Null(restoredCourse.DeletedAt);
        Assert.Equal("Published", restoredCourse.Status);

        var activeListAfterRestore = await sharedService.ListCoursesAsync(null, null);
        var restoredItem = Assert.Single(activeListAfterRestore, c => c.Id == courseId);
        Assert.False(restoredItem.IsArchived);
        Assert.Equal("Published", restoredItem.CourseStatus);

        var archivedAfterRestore = await sharedService.ListCoursesAsync(null, "Archived");
        Assert.DoesNotContain(archivedAfterRestore, c => c.Id == courseId);

        await catalogModel.OnGetAsync(null, null, null, CancellationToken.None);
        Assert.Contains(catalogModel.CatalogCourses, c => c.Id == courseId);

        await myTrainingModel.OnGetAsync(null, CancellationToken.None);
        Assert.Contains(myTrainingModel.InProgress, e => e.CourseId == courseId);
    }

    [Fact]
    public async Task SharedLibrary_Version_Rollover_Separates_Current_And_Previous_Version_Counts_And_Reports()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);
        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        var createV1 = await sharedService.SaveCourseAsync(new SharedCourseInput(
            null, null, "Shared Versioned Policy", "Compliance", "Desc", 15, 12, 30,
            "ASSIGNED_ONLY", "ALL", null, null, null, "v1",
            Modules: [new ModuleContentInput(null, "Mod 1", 15, "Markdown", "Content 1")]
        ), adminPrincipal);
        Assert.True(createV1.Succeeded);
        var courseId = createV1.CourseId!.Value;
        var v1Id = createV1.VersionId!.Value;
        Assert.True((await sharedService.PublishVersionAsync(courseId, v1Id, adminPrincipal)).Succeeded);

        // E1 (Company 1) completes v1; E2 (Company 2) remains In Progress on v1
        db.CourseEnrollments.AddRange(
            new CourseEnrollment
            {
                CompanyId = data.C1.Id,
                CourseId = courseId,
                CourseVersionId = v1Id,
                EmployeeId = data.E1.Id,
                UserId = data.U1.Id,
                Status = "Completed",
                ProgressPercentage = 100,
                EnrolledAt = now.AddDays(-5),
                CompletionDate = now.AddDays(-2),
                CreatedAt = now.AddDays(-5)
            },
            new CourseEnrollment
            {
                CompanyId = data.C2.Id,
                CourseId = courseId,
                CourseVersionId = v1Id,
                EmployeeId = data.E2.Id,
                UserId = data.U2.Id,
                Status = "In Progress",
                ProgressPercentage = 50,
                EnrolledAt = now.AddDays(-4),
                CreatedAt = now.AddDays(-4)
            });
        await db.SaveChangesAsync();

        // Publish v2 with 0 enrollments on v2 yet
        var createV2 = await sharedService.CreateDraftFromPublishedAsync(courseId, adminPrincipal, "v2 update");
        Assert.True(createV2.Succeeded);
        var v2Id = createV2.VersionId!.Value;
        Assert.True((await sharedService.PublishVersionAsync(courseId, v2Id, adminPrincipal)).Succeeded);

        var list = await sharedService.ListCoursesAsync(null, null);
        var item = Assert.Single(list, c => c.Id == courseId);
        Assert.Equal(2, item.PublishedVersionNo);
        Assert.Equal(0, item.TotalEnrolments);
        Assert.Equal(0, item.CompletedCount);
        Assert.Equal(1, item.PreviousCompletedCount);

        var aggAll = await sharedService.GetAggregateReportAsync(courseId, "all");
        var c1All = Assert.Single(aggAll, r => r.CompanyId == data.C1.Id);
        var c2All = Assert.Single(aggAll, r => r.CompanyId == data.C2.Id);
        Assert.Equal(1, c1All.EnrolledCount);
        Assert.Equal(1, c1All.CompletedCount);
        Assert.Equal(0, c2All.EnrolledCount);

        var aggCurrent = await sharedService.GetAggregateReportAsync(courseId, "current");
        Assert.All(aggCurrent, r => Assert.Equal(0, r.EnrolledCount));

        var aggPrevious = await sharedService.GetAggregateReportAsync(courseId, "previous");
        var c1Prev = Assert.Single(aggPrevious, r => r.CompanyId == data.C1.Id);
        Assert.Equal(1, c1Prev.EnrolledCount);
        Assert.Equal(1, c1Prev.CompletedCount);

        Assert.Empty(await sharedService.GetLearnerReportAsync(courseId, versionFilter: "current"));
        var prevLearner = Assert.Single(await sharedService.GetLearnerReportAsync(courseId, versionFilter: "previous"));
        Assert.Equal(data.E1.Id, prevLearner.EmployeeId);
        Assert.Equal(1, prevLearner.VersionNo);
        var allLearner = Assert.Single(await sharedService.GetLearnerReportAsync(courseId, versionFilter: "all"));
        Assert.Equal(data.E1.Id, allLearner.EmployeeId);
    }

    [Fact]
    public async Task SharedLibrary_Separate_Draft_Row_Submit_Publish_And_DiscardDraft()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var courseAccess = new CourseAccessService(db, nav, new TestCompanyContext(null), audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);
        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        var createV1 = await sharedService.SaveCourseAsync(new SharedCourseInput(
            null, null, "Shared Split Row Policy", "Compliance", "Desc", 15, 12, 30,
            "SELF", "ALL", null, null, null, "v1",
            Modules: [new ModuleContentInput(null, "Mod 1", 15, "Markdown", "V1")]
        ), adminPrincipal);
        Assert.True(createV1.Succeeded);
        var courseId = createV1.CourseId!.Value;
        var v1Id = createV1.VersionId!.Value;
        Assert.True((await sharedService.PublishVersionAsync(courseId, v1Id, adminPrincipal)).Succeeded);

        var createV2 = await sharedService.CreateDraftFromPublishedAsync(courseId, adminPrincipal, "v2 revision");
        Assert.True(createV2.Succeeded);
        var v2Id = createV2.VersionId!.Value;

        var pageModel = new SharedLibraryModel(sharedService, nav, db)
        {
            PageContext = CreatePageContext(adminPrincipal)
        };
        await pageModel.OnGetAsync("courses", null, null, null, null, CancellationToken.None);

        var rowsForCourse = pageModel.CourseRows.Where(r => r.Course.Id == courseId).ToList();
        Assert.Equal(2, rowsForCourse.Count);
        var pubRow = Assert.Single(rowsForCourse, r => !r.IsDraftRevisionRow);
        var draftRow = Assert.Single(rowsForCourse, r => r.IsDraftRevisionRow);
        Assert.Equal("Published", pubRow.RowStatus);
        Assert.Equal(1, pubRow.VersionNo);
        Assert.Equal("Draft", draftRow.RowStatus);
        Assert.Equal(2, draftRow.VersionNo);

        await pageModel.OnGetAsync("courses", null, "Draft", null, null, CancellationToken.None);
        var draftFiltered = Assert.Single(pageModel.CourseRows, r => r.Course.Id == courseId);
        Assert.True(draftFiltered.IsDraftRevisionRow);
        Assert.Equal(2, draftFiltered.VersionNo);

        // Discard v2 draft keeps v1 Published active
        await pageModel.OnPostDiscardDraftAsync(courseId, v2Id, CancellationToken.None);
        Assert.NotNull((await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == v2Id)).DeletedAt);
        Assert.Equal("Published", (await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == v1Id)).Status);

        await pageModel.OnGetAsync("courses", null, null, null, null, CancellationToken.None);
        var afterDiscard = Assert.Single(pageModel.CourseRows, r => r.Course.Id == courseId);
        Assert.False(afterDiscard.IsDraftRevisionRow);
        Assert.Equal(1, afterDiscard.VersionNo);

        // Create v3 PendingApproval and publish -> retires v1 leaving 1 live Published row
        var createV3 = await sharedService.CreateDraftFromPublishedAsync(courseId, adminPrincipal, "v3 revision");
        Assert.True(createV3.Succeeded);
        var v3Id = createV3.VersionId!.Value;
        Assert.True((await sharedService.SubmitVersionAsync(courseId, v3Id, adminPrincipal)).Succeeded);
        await pageModel.OnPostPublishVersionAsync(courseId, v3Id, CancellationToken.None);

        Assert.Equal("Retired", (await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == v1Id)).Status);
        Assert.Equal("Published", (await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == v3Id)).Status);

        await pageModel.OnGetAsync("courses", null, null, null, null, CancellationToken.None);
        var afterPublish = Assert.Single(pageModel.CourseRows, r => r.Course.Id == courseId);
        Assert.False(afterPublish.IsDraftRevisionRow);
        Assert.Equal(3, afterPublish.VersionNo);
        Assert.Equal("Published", afterPublish.RowStatus);
    }

    [Fact]
    public async Task SharedLibrary_LearnerReport_Paginates_By_25_While_Preserving_TotalLearnerRecords()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;

        var nav = new TestNavigation(
            ("shared-course-library", CreateAccess("shared-course-library")),
            ("learning-assign-users", CreateAccess("learning-assign-users"))
        );
        var sharedCompanyCtx = new TestCompanyContext(null);
        var courseAccess = new CourseAccessService(db, nav, sharedCompanyCtx, audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);
        var adminPrincipal = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        var createRes = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: null,
            VersionId: null,
            Title: "Paginated Shared Report Course " + data.C1.Id,
            Category: "Compliance",
            Description: "Pagination verification",
            DurationMinutes: 10,
            CertificateValidityMonths: null,
            DueDays: 30,
            EnrolmentMode: "ASSIGNED_ONLY",
            AudienceScope: "SELECTED",
            SelectedCompanyIds: [data.C1.Id],
            AllDepartmentsCompanyIds: [data.C1.Id],
            SelectedDepartments: null,
            ChangeNote: "Initial",
            Modules: [new ModuleContentInput(null, "M1", 10, "Markdown", "Content")]
        ), adminPrincipal);
        Assert.True(createRes.Succeeded);
        var courseId = createRes.CourseId!.Value;
        var v1Id = createRes.VersionId!.Value;
        Assert.True((await sharedService.SubmitVersionAsync(courseId, v1Id, adminPrincipal)).Succeeded);
        Assert.True((await sharedService.PublishVersionAsync(courseId, v1Id, adminPrincipal)).Succeeded);

        Interlocked.Add(ref seed, 50);
        for (var i = 0; i < 28; i++)
        {
            var eId = Interlocked.Increment(ref seed);
            db.Employees.Add(new Employee
            {
                Id = eId,
                CompanyId = data.C1.Id,
                DepartmentId = data.D1.Id,
                FullName = $"Shared Learner {i:00}",
                EmployeeNo = $"SL_{eId}",
                IsActive = true,
                CreatedAt = now
            });
            db.CourseEnrollments.Add(new CourseEnrollment
            {
                CompanyId = data.C1.Id,
                CourseId = courseId,
                CourseVersionId = v1Id,
                EmployeeId = eId,
                Status = i < 10 ? "Completed" : "In Progress",
                ProgressPercentage = i < 10 ? 100 : 20,
                EnrolledAt = now.AddMinutes(-i),
                CompletionDate = i < 10 ? now : null,
                CreatedAt = now
            });
        }
        await db.SaveChangesAsync();

        var page1 = new SharedLibraryModel(sharedService, nav, db)
        {
            PageContext = CreatePageContext(adminPrincipal),
            PageNumber = 1
        };
        await page1.OnGetAsync("report", null, null, courseId, null, CancellationToken.None);
        Assert.Equal(25, page1.LearnerReport.Count);
        Assert.Equal(28, page1.TotalLearnerRecords);
        Assert.Equal(2, page1.LearnerTotalPages);
        Assert.Equal(1, page1.PageNumber);

        var page2 = new SharedLibraryModel(sharedService, nav, db)
        {
            PageContext = CreatePageContext(adminPrincipal),
            PageNumber = 2
        };
        await page2.OnGetAsync("report", null, null, courseId, null, CancellationToken.None);
        Assert.Equal(3, page2.LearnerReport.Count);
        Assert.Equal(28, page2.TotalLearnerRecords);
        Assert.Equal(2, page2.LearnerTotalPages);
        Assert.Equal(2, page2.PageNumber);
    }

    [Fact]
    public async Task SharedCourse_PreManageAudience_DraftV1AndDraftV2_IsolatedUntilPublished_AndCompanyHrAssignsPublished()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var navAdmin = new TestNavigation(
            ("shared-course-library", CreateAccess("shared-course-library")),
            ("learning-assign-users", CreateAccess("learning-assign-users")),
            ("courses-training", CreateAccess("courses-training"))
        );
        var navHr = new TestNavigation(
            ("learning-assign-users", CreateAccess("learning-assign-users")),
            ("courses-training", CreateAccess("courses-training"))
        );
        var navLearner = new TestNavigation(
            ("my-training", CreateAccess("my-training", create: false, edit: false, delete: false)),
            ("course-catalogue", CreateAccess("course-catalogue", create: false, edit: false, delete: false))
        );

        var platformCtx = new TestCompanyContext(null);
        var c1Ctx = new TestCompanyContext(data.C1.Id);
        var c2Ctx = new TestCompanyContext(data.C2.Id);

        var platformAccess = new CourseAccessService(db, navAdmin, platformCtx, audit);
        var sharedService = new SharedCourseLibraryService(db, navAdmin, platformAccess, audit);

        var adminNoCo = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");
        var hrC1 = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "HR_MANAGER");
        var hrC2 = CreatePrincipal(data.C2.Id, data.E2.Id, data.U2.Id, "HR_MANAGER");
        var learnerC1 = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "EMPLOYEE");
        var learnerC2 = CreatePrincipal(data.C2.Id, data.E2.Id, data.U2.Id, "EMPLOYEE");

        // 1. Create Draft v1 shared course (initially ASSIGNED_ONLY, ALL companies)
        var createRes = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: null,
            VersionId: null,
            Title: "Group PreManage Audience v1 " + data.C1.Id,
            Category: "Governance",
            Description: "Initial draft",
            DurationMinutes: 15,
            CertificateValidityMonths: 12,
            DueDays: 14,
            EnrolmentMode: "ASSIGNED_ONLY",
            AudienceScope: "ALL",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: "v1 draft",
            Modules: [new ModuleContentInput(null, "M1", 15, "Text", "Lesson 1")],
            Skills: "Governance, Ethics"
        ), adminNoCo);
        Assert.True(createRes.Succeeded);
        var courseId = createRes.CourseId!.Value;
        var v1Id = createRes.VersionId!.Value;

        // 2. Non-platform HR gets Forbid on SharedAudience AND cannot see unpublished Shared Draft in Company AssignUsers
        var hrSharedService = new SharedCourseLibraryService(db, navHr, new CourseAccessService(db, navHr, c1Ctx, audit), audit);
        var hrSharedAudience = new SharedAudienceModel(hrSharedService, navHr, db)
        {
            PageContext = CreatePageContext(hrC1)
        };
        Assert.IsType<ForbidResult>(await hrSharedAudience.OnGetAsync(courseId, v1Id, CancellationToken.None));

        var hrAssignPage = new AssignUsersModel(db, navHr, c1Ctx, new CourseAccessService(db, navHr, c1Ctx, audit), audit)
        {
            PageContext = CreatePageContext(hrC1)
        };
        await hrAssignPage.OnGetAsync(courseId, null, null, null, CancellationToken.None, v1Id);
        Assert.DoesNotContain(hrAssignPage.CourseOptions, c => c.Id == courseId);
        await hrAssignPage.OnPostPreAssignAsync(courseId, v1Id, [data.E1.Id], 10, null, null, CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(hrAssignPage.ErrorMessage));

        // 3. Platform Admin (with NO active company!) Pre-Manages Audience for Draft v1 -> SELECTED [Company 1 only], ASSIGNED_ONLY
        var adminAudience = new SharedAudienceModel(sharedService, navAdmin, db)
        {
            PageContext = CreatePageContext(adminNoCo)
        };
        Assert.IsType<PageResult>(await adminAudience.OnGetAsync(courseId, v1Id, CancellationToken.None));
        Assert.True(adminAudience.IsPreManageMode);
        Assert.False(adminAudience.HasSeparatePublishedVersion);
        Assert.Equal(v1Id, adminAudience.TargetVersionId);

        adminAudience.Input = new SharedAudienceModel.AudienceFormInput
        {
            CourseId = courseId,
            VersionId = v1Id,
            EnrolmentMode = "ASSIGNED_ONLY",
            DueDays = 10,
            AudienceScope = "SELECTED",
            SelectedCompanyIds = [data.C1.Id],
            AllDepartmentsCompanyIds = [data.C1.Id],
            SelectedDepartmentKeys = []
        };
        await adminAudience.OnPostSaveAudienceAsync(CancellationToken.None);
        Assert.Null(adminAudience.ErrorMessage);

        // Learners CANNOT see Draft v1 while unpublished and 0 enrollments exist
        Assert.Equal(0, await db.CourseEnrollments.CountAsync(e => e.CourseId == courseId && e.DeletedAt == null));
        var myTrainingBefore = new MyTrainingModel(db, navLearner, c1Ctx, new CourseAccessService(db, navLearner, c1Ctx, audit), audit)
        {
            PageContext = CreatePageContext(learnerC1)
        };
        await myTrainingBefore.OnGetAsync(null, CancellationToken.None);
        Assert.DoesNotContain(myTrainingBefore.InProgress, x => x.CourseId == courseId);

        // 4. Publish Draft v1 -> Company 1 HR can now assign E1 in Company AssignUsers; Company 2 HR cannot see it!
        Assert.True((await sharedService.SubmitVersionAsync(courseId, v1Id, adminNoCo)).Succeeded);
        Assert.True((await sharedService.PublishVersionAsync(courseId, v1Id, adminNoCo)).Succeeded);

        var hrC1AssignPublished = new AssignUsersModel(db, navHr, c1Ctx, new CourseAccessService(db, navHr, c1Ctx, audit), audit)
        {
            PageContext = CreatePageContext(hrC1)
        };
        await hrC1AssignPublished.OnGetAsync(courseId, null, null, null, CancellationToken.None, null);
        Assert.Contains(hrC1AssignPublished.CourseOptions, c => c.Id == courseId);
        await hrC1AssignPublished.OnPostAssignAsync(courseId, [data.E1.Id], null, null, null, CancellationToken.None);
        Assert.Null(hrC1AssignPublished.ErrorMessage);

        var hrC2AssignPage = new AssignUsersModel(db, navHr, c2Ctx, new CourseAccessService(db, navHr, c2Ctx, audit), audit)
        {
            PageContext = CreatePageContext(hrC2)
        };
        await hrC2AssignPage.OnGetAsync(courseId, null, null, null, CancellationToken.None, null);
        Assert.DoesNotContain(hrC2AssignPage.CourseOptions, c => c.Id == courseId);

        var myTrainingAfterV1 = new MyTrainingModel(db, navLearner, c1Ctx, new CourseAccessService(db, navLearner, c1Ctx, audit), audit)
        {
            PageContext = CreatePageContext(learnerC1)
        };
        await myTrainingAfterV1.OnGetAsync(null, CancellationToken.None);
        Assert.Contains(myTrainingAfterV1.InProgress, x => x.CourseId == courseId);

        // 5. Create Draft v2 -> Company HR Manage must NOT leak HasDraftVersion (Bug #4) and Company AssignUsers stays on live v1
        var draftV2Res = await sharedService.CreateDraftFromPublishedAsync(courseId, adminNoCo, "v2 expand group");
        Assert.True(draftV2Res.Succeeded);
        var v2Id = draftV2Res.VersionId!.Value;

        var manageHrPage = new ManageModel(db, navHr, c1Ctx, audit, new CourseAccessService(db, navHr, c1Ctx, audit))
        {
            PageContext = CreatePageContext(hrC1)
        };
        await manageHrPage.OnGetAsync(null, null, null, null, null, CancellationToken.None);
        var hrSharedRow = Assert.Single(manageHrPage.AdminCourses, c => c.Id == courseId);
        Assert.False(hrSharedRow.HasDraftVersion);
        Assert.Null(hrSharedRow.DraftRevision);

        await hrAssignPage.OnGetAsync(courseId, null, null, null, CancellationToken.None, v2Id);
        Assert.False(hrAssignPage.IsPreAssignMode);
        Assert.Equal(v1Id, hrAssignPage.TargetVersionId);

        // 6. Platform Admin Pre-Manages Audience for Draft v2 -> REQUIRED (14 days), ALL companies
        await adminAudience.OnGetAsync(courseId, v2Id, CancellationToken.None);
        Assert.True(adminAudience.IsPreManageMode);
        Assert.True(adminAudience.HasSeparatePublishedVersion);
        Assert.False(adminAudience.HasCustomDraftPlan);
        Assert.Equal("ASSIGNED_ONLY", adminAudience.Input.EnrolmentMode); // inherited from live v1 initially

        adminAudience.Input = new SharedAudienceModel.AudienceFormInput
        {
            CourseId = courseId,
            VersionId = v2Id,
            EnrolmentMode = "REQUIRED",
            DueDays = 14,
            AudienceScope = "ALL",
            SelectedCompanyIds = [],
            AllDepartmentsCompanyIds = [],
            SelectedDepartmentKeys = []
        };
        await adminAudience.OnPostSaveAudienceAsync(CancellationToken.None);
        Assert.Null(adminAudience.ErrorMessage);

        // Verify 100% isolation: live course is STILL ASSIGNED_ONLY / SELECTED [C1] / IsMandatory=false, and E2 has 0 enrollments!
        var liveBeforeV2Pub = await db.Courses.AsNoTracking().Include(c => c.AudienceCompanies).FirstAsync(c => c.Id == courseId);
        Assert.Equal("ASSIGNED_ONLY", liveBeforeV2Pub.EnrolmentMode);
        Assert.Equal("SELECTED", liveBeforeV2Pub.AudienceScope);
        Assert.False(liveBeforeV2Pub.IsMandatory);
        Assert.Single(liveBeforeV2Pub.AudienceCompanies, ac => ac.DeletedAt == null && ac.CompanyId == data.C1.Id);
        Assert.Equal(0, await db.CourseEnrollments.CountAsync(e => e.CourseId == courseId && e.EmployeeId == data.E2.Id && e.DeletedAt == null));

        // Verify SharedAudience shows live v1 vs planned Draft v2 separately, and SharedLibrary reflects Draft v2 planned rules
        await adminAudience.OnGetAsync(courseId, v1Id, CancellationToken.None);
        Assert.False(adminAudience.IsPreManageMode);
        Assert.Equal("ASSIGNED_ONLY", adminAudience.Input.EnrolmentMode);
        Assert.Equal("SELECTED", adminAudience.Input.AudienceScope);

        await adminAudience.OnGetAsync(courseId, v2Id, CancellationToken.None);
        Assert.True(adminAudience.IsPreManageMode);
        Assert.True(adminAudience.HasCustomDraftPlan);
        Assert.Equal("REQUIRED", adminAudience.Input.EnrolmentMode);
        Assert.Equal("ALL", adminAudience.Input.AudienceScope);
        Assert.Contains(adminAudience.CompanyStats, s => s.CompanyId == data.C1.Id);
        Assert.Contains(adminAudience.CompanyStats, s => s.CompanyId == data.C2.Id);

        var sharedLibPage = new SharedLibraryModel(sharedService, navAdmin, db)
        {
            PageContext = CreatePageContext(adminNoCo)
        };
        await sharedLibPage.OnGetAsync("courses", null, null, null, null, CancellationToken.None);
        var pubRow = Assert.Single(sharedLibPage.CourseRows, r => r.Course.Id == courseId && !r.IsDraftRevisionRow);
        var draftRow = Assert.Single(sharedLibPage.CourseRows, r => r.Course.Id == courseId && r.IsDraftRevisionRow);
        Assert.Equal("ASSIGNED_ONLY", pubRow.EffectiveEnrolmentMode);
        Assert.Equal("SELECTED", pubRow.EffectiveAudienceScope);
        Assert.True(draftRow.HasPlannedAudience);
        Assert.Equal("REQUIRED", draftRow.EffectiveEnrolmentMode);
        Assert.Equal("ALL", draftRow.EffectiveAudienceScope);

        // 7. Test ResetDraftAudience resets Draft v2 back to inheriting live v1, then re-save planned audience and Publish Draft v2
        await adminAudience.OnPostResetDraftAudienceAsync(courseId, v2Id, CancellationToken.None);
        Assert.Null(adminAudience.ErrorMessage);
        await adminAudience.OnGetAsync(courseId, v2Id, CancellationToken.None);
        Assert.False(adminAudience.HasCustomDraftPlan);
        Assert.Equal("ASSIGNED_ONLY", adminAudience.Input.EnrolmentMode);

        adminAudience.Input = new SharedAudienceModel.AudienceFormInput
        {
            CourseId = courseId,
            VersionId = v2Id,
            EnrolmentMode = "REQUIRED",
            DueDays = 14,
            AudienceScope = "ALL",
            SelectedCompanyIds = [],
            AllDepartmentsCompanyIds = [],
            SelectedDepartmentKeys = []
        };
        await adminAudience.OnPostSaveAudienceAsync(CancellationToken.None);
        Assert.Null(adminAudience.ErrorMessage);

        Assert.True((await sharedService.SubmitVersionAsync(courseId, v2Id, adminNoCo)).Succeeded);
        var pubV2 = await sharedService.PublishVersionAsync(courseId, v2Id, adminNoCo);
        Assert.True(pubV2.Succeeded);

        // Live course now has Draft v2's planned audience active AND E2 (Company 2) was auto-enrolled on v2!
        var liveAfterV2Pub = await db.Courses.AsNoTracking().FirstAsync(c => c.Id == courseId);
        Assert.Equal("REQUIRED", liveAfterV2Pub.EnrolmentMode);
        Assert.Equal("ALL", liveAfterV2Pub.AudienceScope);
        Assert.Equal(14, liveAfterV2Pub.DueDays);
        Assert.True(liveAfterV2Pub.IsMandatory);
        var v2Entity = await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == v2Id);
        Assert.Null(v2Entity.PlannedAudienceJson);

        var e2Enr = await db.CourseEnrollments.AsNoTracking().FirstOrDefaultAsync(e => e.CourseId == courseId && e.CourseVersionId == v2Id && e.EmployeeId == data.E2.Id && e.DeletedAt == null);
        Assert.NotNull(e2Enr);
        Assert.Equal("AUTO_REQUIRED", e2Enr.EnrolSource);

        var myTrainingC2 = new MyTrainingModel(db, navLearner, c2Ctx, new CourseAccessService(db, navLearner, c2Ctx, audit), audit)
        {
            PageContext = CreatePageContext(learnerC2)
        };
        await myTrainingC2.OnGetAsync(null, CancellationToken.None);
        Assert.Contains(myTrainingC2.InProgress, x => x.CourseId == courseId);

        // 8. Create Draft v3, set custom planned audience, then Discard Draft v3 -> live v2 stays untouched
        var draftV3Res = await sharedService.CreateDraftFromPublishedAsync(courseId, adminNoCo, "v3 temp");
        Assert.True(draftV3Res.Succeeded);
        var v3Id = draftV3Res.VersionId!.Value;

        var preV3 = await sharedService.UpdateCourseAudienceAsync(new SharedCourseAudienceInput(
            CourseId: courseId,
            EnrolmentMode: "SELF",
            DueDays: null,
            AudienceScope: "SELECTED",
            SelectedCompanyIds: [data.C1.Id],
            AllDepartmentsCompanyIds: [data.C1.Id],
            SelectedDepartments: [],
            VersionId: v3Id
        ), adminNoCo);
        Assert.True(preV3.Succeeded);

        Assert.True((await sharedService.DiscardDraftVersionAsync(courseId, v3Id, adminNoCo)).Succeeded);
        var liveAfterDiscard = await db.Courses.AsNoTracking().FirstAsync(c => c.Id == courseId);
        Assert.Equal("REQUIRED", liveAfterDiscard.EnrolmentMode);
        Assert.Equal("ALL", liveAfterDiscard.AudienceScope);
        Assert.True(liveAfterDiscard.IsMandatory);
    }

    [Fact]
    public async Task SharedCourse_DraftV2_IsolatesLiveAudienceAndAutoEnroll_AndPublishPreservesIsMandatoryInvariant()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();

        var nav = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var platformCtx = new TestCompanyContext(null);
        var courseAccess = new CourseAccessService(db, nav, platformCtx, audit);
        var sharedService = new SharedCourseLibraryService(db, nav, courseAccess, audit);
        var admin = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        // Publish v1 as ASSIGNED_ONLY (IsMandatory = false), ALL companies
        var createRes = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: null,
            VersionId: null,
            Title: "Safety Compliance v1 " + data.C1.Id,
            Category: "Safety",
            Description: "v1 desc",
            DurationMinutes: 10,
            CertificateValidityMonths: 12,
            DueDays: null,
            EnrolmentMode: "ASSIGNED_ONLY",
            AudienceScope: "ALL",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: "v1",
            Modules: [new ModuleContentInput(null, "M1", 10, "Text", "Content")],
            Skills: "OSHA"
        ), admin);
        Assert.True(createRes.Succeeded);
        var courseId = createRes.CourseId!.Value;
        var v1Id = createRes.VersionId!.Value;
        Assert.True((await sharedService.SubmitVersionAsync(courseId, v1Id, admin)).Succeeded);
        Assert.True((await sharedService.PublishVersionAsync(courseId, v1Id, admin)).Succeeded);

        // Create Draft v2
        var draftV2 = await sharedService.CreateDraftFromPublishedAsync(courseId, admin, "v2 draft");
        Assert.True(draftV2.Succeeded);
        var v2Id = draftV2.VersionId!.Value;

        // Bug #2 check: Editing Draft v2 with different title/skills AND different audience/mode MUST NOT touch live v1 or trigger live auto-enroll
        var saveV2 = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: courseId,
            VersionId: v2Id,
            Title: "Safety Compliance 2026 Renamed " + data.C1.Id,
            Category: "Safety 2026",
            Description: "v2 desc",
            DurationMinutes: 20,
            CertificateValidityMonths: 24,
            DueDays: 14,
            EnrolmentMode: "REQUIRED",
            AudienceScope: "SELECTED",
            SelectedCompanyIds: [data.C1.Id],
            AllDepartmentsCompanyIds: [data.C1.Id],
            SelectedDepartments: null,
            ChangeNote: "Updated title and tried mode change",
            Modules: [new ModuleContentInput(null, "M1 v2", 20, "Text", "Updated content")],
            Skills: "OSHA, Fire Safety"
        ), admin);
        Assert.True(saveV2.Succeeded);

        var liveCourse = await db.Courses.AsNoTracking().FirstAsync(c => c.Id == courseId);
        Assert.Equal("Safety Compliance v1 " + data.C1.Id, liveCourse.Title);
        Assert.Equal("ASSIGNED_ONLY", liveCourse.EnrolmentMode);
        Assert.Equal("ALL", liveCourse.AudienceScope);
        Assert.False(liveCourse.IsMandatory);
        Assert.Equal(0, await db.CourseEnrollments.CountAsync(e => e.CourseId == courseId && e.DeletedAt == null));

        // Bug #1 check: Change Audience via Manage Audience to REQUIRED while Draft v2 exists -> publish v2 -> IsMandatory MUST stay true!
        var audToRequired = await sharedService.UpdateCourseAudienceAsync(new SharedCourseAudienceInput(
            CourseId: courseId,
            EnrolmentMode: "REQUIRED",
            DueDays: 14,
            AudienceScope: "SELECTED",
            SelectedCompanyIds: [data.C1.Id],
            AllDepartmentsCompanyIds: [data.C1.Id],
            SelectedDepartments: null
        ), admin);
        Assert.True(audToRequired.Succeeded);

        var draftV2AfterAud = await db.CourseVersions.AsNoTracking().FirstAsync(v => v.Id == v2Id);
        Assert.True(draftV2AfterAud.IsMandatory);

        Assert.True((await sharedService.SubmitVersionAsync(courseId, v2Id, admin)).Succeeded);
        Assert.True((await sharedService.PublishVersionAsync(courseId, v2Id, admin)).Succeeded);

        var courseAfterV2 = await db.Courses.AsNoTracking().FirstAsync(c => c.Id == courseId);
        Assert.Equal("Safety Compliance 2026 Renamed " + data.C1.Id, courseAfterV2.Title);
        Assert.Equal("REQUIRED", courseAfterV2.EnrolmentMode);
        Assert.True(courseAfterV2.IsMandatory);

        // Reverse Bug #1 check: Create Draft v3 (IsMandatory=true), switch Audience to SELF -> publish v3 -> IsMandatory MUST become false!
        var draftV3 = await sharedService.CreateDraftFromPublishedAsync(courseId, admin, "v3");
        Assert.True(draftV3.Succeeded);
        var v3Id = draftV3.VersionId!.Value;

        var audToSelf = await sharedService.UpdateCourseAudienceAsync(new SharedCourseAudienceInput(
            CourseId: courseId,
            EnrolmentMode: "SELF",
            DueDays: null,
            AudienceScope: "ALL",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null
        ), admin);
        Assert.True(audToSelf.Succeeded);

        Assert.True((await sharedService.SubmitVersionAsync(courseId, v3Id, admin)).Succeeded);
        Assert.True((await sharedService.PublishVersionAsync(courseId, v3Id, admin)).Succeeded);

        var courseAfterV3 = await db.Courses.AsNoTracking().FirstAsync(c => c.Id == courseId);
        Assert.Equal("SELF", courseAfterV3.EnrolmentMode);
        Assert.False(courseAfterV3.IsMandatory);
    }

    [Fact]
    public async Task SharedCourse_MyTrainingActionRequired_SharedLibrarySearch_AndHistoricalReportTitles_WorkAccurately()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;

        var navAdmin = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var navLearner = new TestNavigation(("my-training", CreateAccess("my-training", create: false, edit: false, delete: false)));
        var navRecords = new TestNavigation(("training-records", CreateAccess("training-records", create: false, edit: false, delete: false)));

        var platformCtx = new TestCompanyContext(null);
        var c1Ctx = new TestCompanyContext(data.C1.Id);
        var c2Ctx = new TestCompanyContext(data.C2.Id);
        var sharedService = new SharedCourseLibraryService(db, navAdmin, new CourseAccessService(db, navAdmin, platformCtx, audit), audit);
        var admin = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        // Bug #3a: Shared course with EnrolmentMode = SELF even with stale IsMandatory = true MUST NOT appear in ActionRequired
        var selfCourse = new Course
        {
            CompanyId = null,
            Title = "Optional Self Shared " + data.C1.Id,
            Status = "Published",
            EnrolmentMode = "SELF",
            IsMandatory = true, // simulate legacy stale flag
            AudienceScope = "ALL",
            CreatedAt = now
        };
        db.Courses.Add(selfCourse);
        await db.SaveChangesAsync();
        var selfV1 = new CourseVersion { CourseId = selfCourse.Id, VersionNo = 1, Status = "Published", Title = selfCourse.Title, CreatedAt = now };
        db.CourseVersions.Add(selfV1);

        // Bug #3b: Shared course with EnrolmentMode = REQUIRED and SELECTED = C1 ONLY -> shows for E1, NOT E2!
        var reqC1Only = new Course
        {
            CompanyId = null,
            Title = "Mandatory C1 Only Shared " + data.C1.Id,
            Status = "Published",
            EnrolmentMode = "REQUIRED",
            IsMandatory = true,
            DueDays = 14,
            AudienceScope = "SELECTED",
            CreatedAt = now
        };
        db.Courses.Add(reqC1Only);
        await db.SaveChangesAsync();
        db.CourseVersions.Add(new CourseVersion { CourseId = reqC1Only.Id, VersionNo = 1, Status = "Published", Title = reqC1Only.Title, CreatedAt = now });
        db.CourseAudienceCompanies.Add(new CourseAudienceCompany { CourseId = reqC1Only.Id, CompanyId = data.C1.Id, AllDepartments = true, CreatedAt = now });
        await db.SaveChangesAsync();

        var myTrainC1 = new MyTrainingModel(db, navLearner, c1Ctx, new CourseAccessService(db, navLearner, c1Ctx, audit), audit)
        {
            PageContext = CreatePageContext(CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "EMPLOYEE"))
        };
        await myTrainC1.OnGetAsync(null, CancellationToken.None);
        Assert.DoesNotContain(myTrainC1.ActionRequired, a => a.CourseId == selfCourse.Id);
        Assert.Contains(myTrainC1.ActionRequired, a => a.CourseId == reqC1Only.Id);

        var myTrainC2 = new MyTrainingModel(db, navLearner, c2Ctx, new CourseAccessService(db, navLearner, c2Ctx, audit), audit)
        {
            PageContext = CreatePageContext(CreatePrincipal(data.C2.Id, data.E2.Id, data.U2.Id, "EMPLOYEE"))
        };
        await myTrainC2.OnGetAsync(null, CancellationToken.None);
        Assert.DoesNotContain(myTrainC2.ActionRequired, a => a.CourseId == selfCourse.Id);
        Assert.DoesNotContain(myTrainC2.ActionRequired, a => a.CourseId == reqC1Only.Id);

        // Bug #5: Draft v2 renamed title searchable in SharedLibrary, and historical v1 title preserved in reports after v2 publishes
        var histRes = await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: null,
            VersionId: null,
            Title: "PDPA Policy 2025 " + data.C1.Id,
            Category: "Compliance",
            Description: "v1",
            DurationMinutes: 10,
            CertificateValidityMonths: null,
            DueDays: null,
            EnrolmentMode: "ASSIGNED_ONLY",
            AudienceScope: "ALL",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: "v1",
            Modules: [new ModuleContentInput(null, "M1", 10, "Text", "Content")]
        ), admin);
        Assert.True(histRes.Succeeded);
        var histCourseId = histRes.CourseId!.Value;
        var histV1Id = histRes.VersionId!.Value;
        Assert.True((await sharedService.SubmitVersionAsync(histCourseId, histV1Id, admin)).Succeeded);
        Assert.True((await sharedService.PublishVersionAsync(histCourseId, histV1Id, admin)).Succeeded);

        // E1 completes v1
        db.CourseEnrollments.Add(new CourseEnrollment
        {
            CompanyId = data.C1.Id,
            CourseId = histCourseId,
            CourseVersionId = histV1Id,
            EmployeeId = data.E1.Id,
            Status = "Completed",
            ProgressPercentage = 100,
            EnrolledAt = now.AddDays(-5),
            CompletionDate = now.AddDays(-4),
            CreatedAt = now.AddDays(-5)
        });
        await db.SaveChangesAsync();

        // Create Draft v2 and rename it to a distinct searchable token
        var uniqueV2Token = $"QuantumPDPA_{data.C1.Id}";
        var histDraft = await sharedService.CreateDraftFromPublishedAsync(histCourseId, admin, "v2");
        Assert.True(histDraft.Succeeded);
        var histV2Id = histDraft.VersionId!.Value;
        Assert.True((await sharedService.SaveCourseAsync(new SharedCourseInput(
            CourseId: histCourseId,
            VersionId: histV2Id,
            Title: uniqueV2Token,
            Category: "Privacy 2026",
            Description: "v2",
            DurationMinutes: 12,
            CertificateValidityMonths: null,
            DueDays: null,
            EnrolmentMode: "ASSIGNED_ONLY",
            AudienceScope: "ALL",
            SelectedCompanyIds: null,
            AllDepartmentsCompanyIds: null,
            SelectedDepartments: null,
            ChangeNote: "v2 rename",
            Modules: [new ModuleContentInput(null, "M1", 12, "Text", "Content v2")]
        ), admin)).Succeeded);

        // Search in SharedLibrary by Draft v2's renamed title finds Draft v2!
        var libSearchPage = new SharedLibraryModel(sharedService, navAdmin, db)
        {
            PageContext = CreatePageContext(admin)
        };
        await libSearchPage.OnGetAsync("courses", uniqueV2Token, null, null, null, CancellationToken.None);
        var matchedDraftRow = Assert.Single(libSearchPage.CourseRows, r => r.Course.Id == histCourseId);
        Assert.True(matchedDraftRow.IsDraftRevisionRow);
        Assert.Equal(uniqueV2Token, matchedDraftRow.Course.Title);

        // Publish v2 -> historical v1 learner still shows v1's original title in SharedLibrary Learner Report AND Company Records!
        Assert.True((await sharedService.SubmitVersionAsync(histCourseId, histV2Id, admin)).Succeeded);
        Assert.True((await sharedService.PublishVersionAsync(histCourseId, histV2Id, admin)).Succeeded);

        var learnerReport = await sharedService.GetLearnerReportAsync(histCourseId, data.C1.Id, null, null, "all", CancellationToken.None);
        var repRow = Assert.Single(learnerReport, r => r.EmployeeId == data.E1.Id && r.VersionNo == 1);
        Assert.Equal("PDPA Policy 2025 " + data.C1.Id, repRow.CourseTitle);

        var recordsPage = new RecordsModel(db, navRecords, c1Ctx)
        {
            PageContext = CreatePageContext(CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "HR_MANAGER")),
            CourseId = histCourseId,
            VersionFilter = "all"
        };
        await recordsPage.OnGetAsync(null, CancellationToken.None);
        var recRow = Assert.Single(recordsPage.Records, r => r.EmployeeId == data.E1.Id && r.VersionNo == 1);
        Assert.Equal("PDPA Policy 2025 " + data.C1.Id, recRow.CourseTitle);
    }

    [Fact]
    public async Task SharedLibrary_AggregateReport_AppliesAllFilters_HandlesExpiredCertsAndWindows_AndExportsSanitizedCsv()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var audit = new RecordingAuditWriter();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Give E2 a formula-like name to test CSV formula sanitization
        var emp2 = await db.Employees.FirstAsync(e => e.Id == data.E2.Id);
        emp2.FullName = "=HYPERLINK(\"http://evil\",\"Bob\")";

        // Published Shared Course A (with quiz passing score = 80)
        var courseA = new Course
        {
            Id = Interlocked.Add(ref seed, 10),
            CompanyId = null,
            Title = "Group Security Compliance " + data.C1.Id,
            Category = "Security",
            Status = "Published",
            AudienceScope = "ALL",
            CreatedAt = now.AddMonths(-14)
        };
        var vA = new CourseVersion { Id = Interlocked.Add(ref seed, 1), CourseId = courseA.Id, VersionNo = 1, Title = courseA.Title, Category = "Security", Status = "Published", CreatedAt = now.AddMonths(-14) };
        var quizA = new CourseQuiz { Id = Interlocked.Add(ref seed, 1), CourseId = courseA.Id, CourseVersionId = vA.Id, Title = "Security Quiz", PassingScore = 80, CreatedAt = now.AddMonths(-14) };

        // Published Shared Course B (Upcoming: AvailableFrom = today + 10 days)
        var courseB = new Course
        {
            Id = Interlocked.Add(ref seed, 10),
            CompanyId = null,
            Title = "Upcoming Shared Rollout " + data.C1.Id,
            Category = "General",
            Status = "Published",
            AudienceScope = "ALL",
            CreatedAt = now
        };
        var vB = new CourseVersion { Id = Interlocked.Add(ref seed, 1), CourseId = courseB.Id, VersionNo = 1, Title = courseB.Title, Status = "Published", AvailableFrom = today.AddDays(10), CreatedAt = now };

        // Draft Shared Course C (0 enrollments -> MUST NOT appear in Aggregate Report)
        var courseDraft = new Course
        {
            Id = Interlocked.Add(ref seed, 10),
            CompanyId = null,
            Title = "Unpublished Shared Draft " + data.C1.Id,
            Status = "Draft",
            AudienceScope = "ALL",
            CreatedAt = now
        };

        db.Courses.AddRange(courseA, courseB, courseDraft);
        db.CourseVersions.AddRange(vA, vB);
        db.CourseQuizzes.Add(quizA);

        // E1 in C1 completed Course A but certificate EXPIRED 5 days ago
        var enrExp = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = data.C1.Id, CourseId = courseA.Id, CourseVersionId = vA.Id, EmployeeId = data.E1.Id, UserId = data.U1.Id, Status = "Completed", ProgressPercentage = 100, QuizScore = 92, CompletionDate = now.AddMonths(-13), CreatedAt = now.AddMonths(-14) };
        var certExp = new CourseCertificate { Id = Interlocked.Add(ref seed, 1), CourseId = courseA.Id, EnrollmentId = enrExp.Id, EmployeeId = data.E1.Id, CertificateCode = "SH-EXP-" + Interlocked.Add(ref seed, 1), IssueDate = now.AddMonths(-13), ExpiryDate = now.AddDays(-5), CreatedAt = now.AddMonths(-13) };

        // E2 in C2 failed quiz (40% < 80%) and is Overdue on Course A
        var enrFailOverdue = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = data.C2.Id, CourseId = courseA.Id, CourseVersionId = vA.Id, EmployeeId = data.E2.Id, UserId = data.U2.Id, Status = "In Progress", ProgressPercentage = 50, QuizScore = 40, DueDate = now.AddDays(-3), CreatedAt = now.AddDays(-10) };

        // E1 in C1 enrolled in Upcoming Course B (should NOT count as InProgress or Overdue)
        var enrUpcoming = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = data.C1.Id, CourseId = courseB.Id, CourseVersionId = vB.Id, EmployeeId = data.E1.Id, UserId = data.U1.Id, Status = "In Progress", ProgressPercentage = 0, DueDate = now.AddDays(-1), CreatedAt = now };

        db.CourseEnrollments.AddRange(enrExp, enrFailOverdue, enrUpcoming);
        db.CourseCertificates.Add(certExp);
        await db.SaveChangesAsync();

        var navExport = new TestNavigation(("shared-course-library", new ModuleAccess(368, "SHARED_COURSE_LIBRARY", "Shared Course Library", "shared-course-library", "Platform", true, true, true, true, true, false)));
        var navNoExport = new TestNavigation(("shared-course-library", new ModuleAccess(368, "SHARED_COURSE_LIBRARY", "Shared Course Library", "shared-course-library", "Platform", false, false, false, false, false, false)));
        var sharedSvc = new SharedCourseLibraryService(db, navExport, new CourseAccessService(db, navExport, new TestCompanyContext(null), audit), audit);
        var sharedSvcNoExport = new SharedCourseLibraryService(db, navNoExport, new CourseAccessService(db, navNoExport, new TestCompanyContext(null), audit), audit);

        var platformViewer = CreatePrincipal(null, null, data.AdminUser.Id, "SUPER_ADMIN");

        // 1. Draft course excluded; Company + Status filters apply to BOTH Report & KPIs and LearnerReport
        var model = new SharedLibraryModel(sharedSvc, navExport, db) { PageContext = CreatePageContext(platformViewer) };
        await model.OnGetAsync("report", null, null, null, null, CancellationToken.None);
        Assert.DoesNotContain(model.Report, r => r.CourseId == courseDraft.Id);

        var rowAC1 = model.Report.Single(r => r.CourseId == courseA.Id && r.CompanyId == data.C1.Id);
        Assert.Equal(1, rowAC1.ExpiredCertCount);
        Assert.Equal(0, rowAC1.CompletedCount);

        var rowBC1 = model.Report.Single(r => r.CourseId == courseB.Id && r.CompanyId == data.C1.Id);
        Assert.Equal(0, rowBC1.InProgressCount);
        Assert.Equal(0, rowBC1.OverdueCount);

        // Filter by Company C2 + Status Overdue -> BOTH Report and LearnerReport filter to C2's overdue row
        await model.OnGetAsync("report", null, "Overdue", courseA.Id, data.C2.Id, CancellationToken.None);
        var filteredSummary = Assert.Single(model.Report);
        Assert.Equal(data.C2.Id, filteredSummary.CompanyId);
        Assert.Equal(1, filteredSummary.OverdueCount);
        var failedLearner = Assert.Single(model.LearnerReport);
        Assert.Equal(data.E2.Id, failedLearner.EmployeeId);
        Assert.Equal(false, failedLearner.QuizPassed);

        // Filter by Status ExpiredCert -> isolates E1's expired certificate
        await model.OnGetAsync("report", null, "ExpiredCert", courseA.Id, null, CancellationToken.None);
        var expSummary = Assert.Single(model.Report);
        Assert.Equal(data.C1.Id, expSummary.CompanyId);
        var expLearner = Assert.Single(model.LearnerReport);
        Assert.True(expLearner.IsCertificateExpired);
        Assert.False(expLearner.IsCompletedValid);

        // 2. CSV export enforces CanExport: false -> ForbidResult; true -> sanitized CSV for both summary and learners
        var noExportModel = new SharedLibraryModel(sharedSvcNoExport, navNoExport, db) { PageContext = CreatePageContext(platformViewer) };
        await noExportModel.OnGetAsync("report", null, null, courseA.Id, null, CancellationToken.None);
        Assert.False(noExportModel.CanExport);
        Assert.IsType<ForbidResult>(await noExportModel.OnGetExportReportCsvAsync("learners", null, null, courseA.Id, null, null, null, CancellationToken.None));

        var sumCsvRes = Assert.IsType<FileContentResult>(await model.OnGetExportReportCsvAsync("summary", null, null, courseA.Id, data.C2.Id, null, null, CancellationToken.None));
        var sumCsv = System.Text.Encoding.UTF8.GetString(sumCsvRes.FileContents).Trim('\uFEFF', '\r', '\n');
        Assert.Equal(2, sumCsv.Split('\n').Length);
        Assert.Contains("Expired Certs", sumCsv);

        var learnerCsvRes = Assert.IsType<FileContentResult>(await model.OnGetExportReportCsvAsync("learners", null, null, courseA.Id, data.C2.Id, null, null, CancellationToken.None));
        var learnerCsv = System.Text.Encoding.UTF8.GetString(learnerCsvRes.FileContents).Trim('\uFEFF', '\r', '\n');
        Assert.Contains("'=HYPERLINK(", learnerCsv); // Formula neutralized
        Assert.Contains(",Failed,", learnerCsv);
    }

    [Fact]
    public async Task CertificateModel_AllowsPlatformAdminToViewSharedCourseCertificateAcrossOperatingCompanies()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var now = DateTimeOffset.UtcNow;

        // Shared course completed by E2 (in Company C2)
        var sharedCourse = new Course { Id = Interlocked.Add(ref seed, 10), CompanyId = null, Title = "Group Ethics Cert", Status = "Published", AudienceScope = "ALL", CreatedAt = now };
        var enrShared = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = data.C2.Id, CourseId = sharedCourse.Id, EmployeeId = data.E2.Id, UserId = data.U2.Id, Status = "Completed", ProgressPercentage = 100, CompletionDate = now, CreatedAt = now };
        var certShared = new CourseCertificate { Id = Interlocked.Add(ref seed, 1), CourseId = sharedCourse.Id, EnrollmentId = enrShared.Id, EmployeeId = data.E2.Id, CertificateCode = "CERT-SH-XCOMP-" + Interlocked.Add(ref seed, 1), IssueDate = now, CreatedAt = now };

        // Company C2 private course completed by E2
        var privateCourse = new Course { Id = Interlocked.Add(ref seed, 10), CompanyId = data.C2.Id, Title = "C2 Private Course", Status = "Published", TargetAudienceType = "ALL", CreatedAt = now };
        var enrPrivate = new CourseEnrollment { Id = Interlocked.Add(ref seed, 1), CompanyId = data.C2.Id, CourseId = privateCourse.Id, EmployeeId = data.E2.Id, UserId = data.U2.Id, Status = "Completed", ProgressPercentage = 100, CompletionDate = now, CreatedAt = now };
        var certPrivate = new CourseCertificate { Id = Interlocked.Add(ref seed, 1), CourseId = privateCourse.Id, EnrollmentId = enrPrivate.Id, EmployeeId = data.E2.Id, CertificateCode = "CERT-C2-PRIV-" + Interlocked.Add(ref seed, 1), IssueDate = now, CreatedAt = now };

        db.Courses.AddRange(sharedCourse, privateCourse);
        db.CourseEnrollments.AddRange(enrShared, enrPrivate);
        db.CourseCertificates.AddRange(certShared, certPrivate);
        await db.SaveChangesAsync();

        // Platform admin working inside Company C1 (different active company from E2 in C2)
        var navPlatform = new TestNavigation(("shared-course-library", CreateAccess("shared-course-library")));
        var platformAdminInC1 = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "PLATFORM_ADMIN");
        var certModel = new CertificateModel(db, navPlatform, new TestCompanyContext(data.C1.Id))
        {
            PageContext = CreatePageContext(platformAdminInC1)
        };

        // Shared course certificate across companies -> Allowed!
        Assert.IsType<PageResult>(await certModel.OnGetAsync(certShared.Id, "platform_admin", CancellationToken.None));

        // Private C2 company course certificate -> Still Forbidden from C1!
        Assert.IsType<ForbidResult>(await certModel.OnGetAsync(certPrivate.Id, "platform_admin", CancellationToken.None));
    }

    [Fact]
    public async Task SharedLibrary_PlatformAuditTrail_ShowsLegacyCompanyStampedAndNullEntries_ResolvesActors_Filters_AndExportsCsv()
    {
        await using var db = fixture.NewScopedContext();
        var data = await SetupTestDataAsync(db);
        var now = DateTimeOffset.UtcNow;

        var courseId = Interlocked.Add(ref seed, 10);
        db.Courses.Add(new Course
        {
            Id = courseId,
            CompanyId = null,
            Title = "Audit Trail Shared Policy",
            Status = "Published",
            AudienceScope = "ALL",
            CreatedAt = now
        });

        // 1. Verify HrmsAuditWriter stores CompanyId = null for SharedCourse even when platform admin has company_id claim
        var adminInC1 = CreatePrincipal(data.C1.Id, null, data.AdminUser.Id, "SUPER_ADMIN");
        var httpContext = new DefaultHttpContext { User = adminInC1 };
        var writer = new HrmsAuditWriter(db, new HttpContextAccessor { HttpContext = httpContext });
        writer.Record(
            "SharedCourse",
            AuditAction.Update,
            courseId,
            "Published shared course 'Audit Trail Shared Policy' (Version 2)",
            new { courseId, versionNo = 2, status = "Published", mode = "ASSIGNED_ONLY", scope = "ALL" });

        // 2. Also insert a legacy historical SharedCourse audit row that was stamped with company_id = C1.Id
        db.AuditLogs.Add(new AuditLog
        {
            CompanyId = data.C1.Id,
            UserId = data.U1.Id,
            ActionTypeId = 158,
            EntityType = "SharedCourse",
            EntityId = courseId,
            ActionDescription = "Created shared course 'Audit Trail Shared Policy' (Version 1)",
            MetadataJson = "{\"courseId\":" + courseId + ",\"versionNo\":1,\"mode\":\"SELF\",\"scope\":\"ALL\"}",
            CreatedAt = now.AddMinutes(-5)
        });
        await db.SaveChangesAsync();

        var newlyWritten = await db.AuditLogs.FirstAsync(a => a.EntityType == "SharedCourse" && a.EntityId == courseId && a.ActionDescription!.Contains("Published"));
        Assert.Null(newlyWritten.CompanyId);

        var navExport = new TestNavigation(("shared-course-library", new ModuleAccess(368, "SHARED_COURSE_LIBRARY", "Shared Course Library", "shared-course-library", "Platform", true, true, true, true, true, false)));
        var navNoExport = new TestNavigation(("shared-course-library", new ModuleAccess(368, "SHARED_COURSE_LIBRARY", "Shared Course Library", "shared-course-library", "Platform", false, false, false, false, false, false)));
        var sharedSvc = new SharedCourseLibraryService(db, navExport, new CourseAccessService(db, navExport, new TestCompanyContext(null), new RecordingAuditWriter()), new RecordingAuditWriter());
        var sharedSvcNoExport = new SharedCourseLibraryService(db, navNoExport, new CourseAccessService(db, navNoExport, new TestCompanyContext(null), new RecordingAuditWriter()), new RecordingAuditWriter());

        var model = new SharedLibraryModel(sharedSvc, navExport, db) { PageContext = CreatePageContext(adminInC1) };
        await model.OnGetAsync("audit", null, null, courseId, null, CancellationToken.None);

        // Both legacy company_id=C1 AND new company_id=null SharedCourse rows appear!
        Assert.Equal(2, model.TotalAuditRecords);
        Assert.Equal(2, model.AuditEntries.Count);
        Assert.NotNull(model.PlatformAuditView);
        Assert.Equal(2, model.PlatformAuditView!.Result.Total);
        Assert.Equal(1, model.PlatformAuditView.Result.ActionCounts["Created"]);
        Assert.Equal(1, model.PlatformAuditView.Result.ActionCounts["Updated"]);
        Assert.Equal(14, model.PlatformAuditView.Result.Activity.Count);

        var createdEntry = model.AuditEntries.Single(e => e.ActionLabel == "Created");
        Assert.Equal(data.E1.FullName, createdEntry.ActorName); // Employee-linked actor resolved to FullName

        var pubEntry = model.AuditEntries.Single(e => e.ActionLabel == "Published");
        Assert.Equal(data.AdminUser.Email, pubEntry.ActorName); // Email-only platform admin resolved to Email
        Assert.Contains("v2", pubEntry.DetailChips);
        Assert.Contains("Assigned Only", pubEntry.DetailChips);

        // Action filter = published isolates just the Published entry
        model.AuditActionFilter = "published";
        await model.OnGetAsync("audit", null, null, courseId, null, CancellationToken.None);
        Assert.Single(model.AuditEntries, e => e.ActionLabel == "Published");

        // Export Audit CSV enforces CanExport
        var noExportModel = new SharedLibraryModel(sharedSvcNoExport, navNoExport, db) { PageContext = CreatePageContext(adminInC1) };
        Assert.IsType<ForbidResult>(await noExportModel.OnGetExportAuditCsvAsync(null, null, courseId, CancellationToken.None));

        var csvRes = Assert.IsType<FileContentResult>(await model.OnGetExportAuditCsvAsync(null, "published", courseId, CancellationToken.None));
        var csvText = System.Text.Encoding.UTF8.GetString(csvRes.FileContents).Trim('\uFEFF', '\r', '\n');
        Assert.Equal(2, csvText.Split('\n').Length);
        Assert.Contains("Published shared course", csvText);
    }

    private static async Task ExecuteSqlFile(HrmsDbContext db, string name)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "HRMS.Login.csproj"))) root = root.Parent;
        var sql = await File.ReadAllTextAsync(Path.Combine(root!.FullName, "Database", name));
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
        {
            await conn.OpenAsync();
        }

        foreach (var batch in System.Text.RegularExpressions.Regex.Split(sql, @"^\s*GO\s*(?:--.*)?$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(batch))
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = batch;
                await cmd.ExecuteNonQueryAsync();
            }
        }
    }
}
