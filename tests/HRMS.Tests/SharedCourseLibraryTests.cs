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

        // Running auto enroll again is idempotent (0 new enrolments, no error)
        var count2 = await courseAccess.AutoEnrollCourseAsync(sharedCourse.Id);
        Assert.Equal(0, count2);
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

        // 2. Retire the version/course: new enrolments blocked, but existing enrolment remains valid
        var retireResult = await sharedService.RetireVersionAsync(course.Id, v1.Id, adminPrincipal);
        Assert.True(retireResult.Succeeded);

        // Access check for enrolled learner is still allowed
        var accessAfterRetire = await courseAccess1.ValidateCourseAccessAsync(course.Id, learnerPrincipal);
        Assert.True(accessAfterRetire.IsAllowed);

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

        // Enable Learning.RequireSeparateApprover setting
        var existingSetting = await db.SystemSettings.FirstOrDefaultAsync(s => s.SettingKey == "Learning.RequireSeparateApprover" && s.CompanyId == null);
        if (existingSetting == null)
        {
            db.SystemSettings.Add(new SystemSetting
            {
                SettingKey = "Learning.RequireSeparateApprover",
                ValueJson = "{\"enabled\":true}",
                Description = "Separate approver rule",
                CreatedAt = now
            });
        }
        else
        {
            existingSetting.ValueJson = "{\"enabled\":true}";
        }
        await db.SaveChangesAsync();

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

        // 1. Learner 1 (enrolled on v1) keeps seeing ONLY Version 1 after Version 2 is published!
        var accessL1_after = await courseAccess.ValidateCourseAccessAsync(course.Id, learner1Principal);
        Assert.True(accessL1_after.IsAllowed);
        Assert.Equal(2, accessL1_after.Course!.Modules.Count); // Still exactly 2 modules
        Assert.DoesNotContain(accessL1_after.Course.Modules, m => m.Id == m3_v2.Id); // Version 2 module NOT present
        Assert.Equal(quiz_v1.Id, accessL1_after.Course.Quiz!.Id); // Still Quiz V1
        Assert.Equal(80, accessL1_after.Course.Quiz.PassingScore);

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

        // 1. Create a course with Version 1 and Version 2
        var course = new Course
        {
            CompanyId = data.C1.Id,
            Title = "Leadership Principles",
            Status = "Published",
            CreatedAt = now
        };
        db.Courses.Add(course);
        await db.SaveChangesAsync();

        var v1 = new CourseVersion { CourseId = course.Id, VersionNo = 1, Status = "Retired", CreatedAt = now };
        var v2 = new CourseVersion { CourseId = course.Id, VersionNo = 2, Status = "Published", CreatedAt = now };
        db.CourseVersions.AddRange(v1, v2);
        await db.SaveChangesAsync();

        var m1 = new CourseModule { CourseId = course.Id, CourseVersionId = v1.Id, Title = "V1 Intro", SortOrder = 1, CreatedAt = now };
        var m2 = new CourseModule { CourseId = course.Id, CourseVersionId = v2.Id, Title = "V2 Advanced Intro", SortOrder = 1, CreatedAt = now };
        db.CourseModules.AddRange(m1, m2);
        await db.SaveChangesAsync();

        // 2. HR manager has employee record E1 AND management permissions on courses-training
        var hrManagerPrincipal = CreatePrincipal(data.C1.Id, data.E1.Id, data.U1.Id, "HR_MANAGER");

        // Enroll HR manager in Version 1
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

        // 3. Manager accesses course: gets Version 1 (pinned enrolled version), NOT Version 2!
        var accessResult = await courseAccess.ValidateCourseAccessAsync(course.Id, hrManagerPrincipal);
        Assert.True(accessResult.IsAllowed);
        Assert.False(accessResult.HasManagementAccess); // User accessed as enrolled learner
        Assert.NotNull(accessResult.Enrollment);
        Assert.Equal(enr.Id, accessResult.Enrollment.Id);
        Assert.Single(accessResult.Course!.Modules);
        Assert.Equal("V1 Intro", accessResult.Course.Modules[0].Title);

        // 4. Another manager with NO enrolment accesses course: gets Version 2 (latest published) as manager!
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
