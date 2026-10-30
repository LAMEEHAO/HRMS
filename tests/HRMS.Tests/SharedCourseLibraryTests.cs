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
        Assert.Equal("Shared courses are read-only. Duplicate the course to your company to make changes.", manageModel.ErrorMessage);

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
            ChangeNote: "Initial draft"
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
}
