using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class CourseCertificateServiceUnitTests
{
    [Fact]
    public void Generates_valid_certificate_code_format()
    {
        var code = CourseCertificateService.GenerateCertificateCode();

        Assert.NotNull(code);
        Assert.StartsWith("CERT-", code);
        Assert.Equal(13, code.Length); // "CERT-" + 8 hex chars
    }

    [Fact]
    public void Generates_unique_codes_for_consecutive_invocations()
    {
        var code1 = CourseCertificateService.GenerateCertificateCode();
        var code2 = CourseCertificateService.GenerateCertificateCode();

        Assert.NotEqual(code1, code2);
    }
}

public sealed class LearningDatabaseIntegrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long seed = 960000;

    private async Task<(long CompanyId, long EmployeeId, long CourseId)> SeedLearningEnvironment(HrmsDbContext db)
    {
        var id = Interlocked.Add(ref seed, 30);
        var now = DateTimeOffset.UtcNow;

        var company = new Company { Id = id, CompanyCode = "C" + id, CompanyName = "Learning Corp", IsActive = true };
        db.Companies.Add(company);

        var branch = new BranchSite { Id = id, CompanyId = id, SiteCode = "HQ", SiteName = "HQ Branch" };
        var dept = new Department { Id = id, CompanyId = id, DepartmentCode = "HR", DepartmentName = "Human Resources" };
        var grade = new JobGrade { Id = id, GradeCode = "JG" + id, GradeName = "Grade " + id };
        var pos = new Position { Id = id, CompanyId = id, DepartmentId = id, JobGradeId = id, PositionCode = "P" + id, PositionTitle = "Specialist" };
        db.BranchSites.Add(branch);
        db.Departments.Add(dept);
        db.JobGrades.Add(grade);
        db.Positions.Add(pos);

        var emp = new Employee
        {
            Id = id,
            CompanyId = id,
            BranchId = id,
            DepartmentId = id,
            PositionId = id,
            JobGradeId = id,
            EmployeeNo = "EMP" + id,
            FullName = "Student Employee",
            DateOfJoining = DateOnly.FromDateTime(DateTime.Today.AddYears(-1)),
            IsActive = true,
            CreatedAt = now
        };
        db.Employees.Add(emp);

        var course = new Course
        {
            Id = id,
            CompanyId = id,
            Title = "Anti-Bribery and Corruption 101",
            Category = "Compliance",
            Description = "Comprehensive compliance course",
            DurationMinutes = 45,
            IsMandatory = true,
            TrainingType = "ONLINE",
            Status = "Published",
            CertificateValidityMonths = 12,
            CreatedAt = now
        };
        db.Courses.Add(course);

        var mod1 = new CourseModule { Id = id, CourseId = id, Title = "Module 1: Principles", DurationMinutes = 15, SortOrder = 1, CreatedAt = now };
        var mod2 = new CourseModule { Id = id + 1, CourseId = id, Title = "Module 2: Scenarios", DurationMinutes = 20, SortOrder = 2, CreatedAt = now };
        db.CourseModules.AddRange(mod1, mod2);

        var block1 = new CourseContentBlock { Id = id, ModuleId = id, BlockType = "Markdown", Content = "# Principles\r\nAlways adhere to company anti-bribery policies.", SortOrder = 1, CreatedAt = now };
        var block2 = new CourseContentBlock { Id = id + 1, ModuleId = id + 1, BlockType = "Video", Content = "https://www.youtube.com/watch?v=dQw4w9WgXcQ", SortOrder = 1, CreatedAt = now };
        db.CourseContentBlocks.AddRange(block1, block2);

        var quiz = new CourseQuiz { Id = id, CourseId = id, Title = "Compliance Assessment", PassingScore = 80, DurationMinutes = 10, CreatedAt = now };
        db.CourseQuizzes.Add(quiz);

        var q1 = new QuizQuestion { Id = id, QuizId = id, QuestionText = "Can an employee accept a secret kickback?", CorrectOptionIndex = 1, SortOrder = 1, CreatedAt = now };
        var q2 = new QuizQuestion { Id = id + 1, QuizId = id, QuestionText = "Whom should suspicious gifts be reported to?", CorrectOptionIndex = 0, SortOrder = 2, CreatedAt = now };
        db.QuizQuestions.AddRange(q1, q2);

        db.QuizOptions.AddRange(
            new QuizOption { Id = id, QuestionId = id, OptionText = "Yes, unconditionally", OptionIndex = 0, CreatedAt = now },
            new QuizOption { Id = id + 1, QuestionId = id, OptionText = "No, strictly forbidden", OptionIndex = 1, CreatedAt = now },
            new QuizOption { Id = id + 2, QuestionId = id + 1, OptionText = "HR / Compliance officer", OptionIndex = 0, CreatedAt = now },
            new QuizOption { Id = id + 3, QuestionId = id + 1, OptionText = "Ignore it", OptionIndex = 1, CreatedAt = now }
        );

        await db.SaveChangesAsync();
        return (id, id, id);
    }

    [Fact]
    public async Task Can_load_course_with_full_module_content_and_quiz_hierarchy()
    {
        await using var db = fixture.NewContext();
        var (companyId, employeeId, courseId) = await SeedLearningEnvironment(db);

        var course = await db.Courses
            .Include(c => c.Modules)
                .ThenInclude(m => m.Blocks)
            .Include(c => c.Quizzes)
                .ThenInclude(q => q.Questions)
                    .ThenInclude(q => q.Options)
            .FirstOrDefaultAsync(c => c.Id == courseId);

        Assert.NotNull(course);
        Assert.Equal("Anti-Bribery and Corruption 101", course.Title);
        Assert.Equal(2, course.Modules.Count);
        Assert.Single(course.Modules[0].Blocks);
        Assert.Equal("Markdown", course.Modules[0].Blocks[0].BlockType);
        Assert.NotNull(course.Quiz);
        Assert.Equal(80, course.Quiz.PassingScore);
        Assert.Equal(2, course.Quiz.Questions.Count);
        Assert.Equal(2, course.Quiz.Questions[0].Options.Count);
    }

    [Fact]
    public async Task Can_enroll_progress_and_issue_certificate_with_validity()
    {
        await using var db = fixture.NewContext();
        var (companyId, employeeId, courseId) = await SeedLearningEnvironment(db);
        var now = DateTimeOffset.UtcNow;

        var enrollmentId = Interlocked.Add(ref seed, 1);
        var enrollment = new CourseEnrollment
        {
            Id = enrollmentId,
            CompanyId = companyId,
            CourseId = courseId,
            EmployeeId = employeeId,
            Status = "In Progress",
            ProgressPercentage = 0,
            CompletedItemsCsv = string.Empty,
            EnrolledAt = now,
            CreatedAt = now
        };
        db.CourseEnrollments.Add(enrollment);
        await db.SaveChangesAsync();

        // 1. Mark first module completed
        var course = await db.Courses.Include(c => c.Modules).FirstAsync(c => c.Id == courseId);
        var firstModuleId = course.Modules.First().Id;
        var completedItems = new HashSet<string> { $"mod_{firstModuleId}" };
        enrollment.CompletedItemsCsv = string.Join(",", completedItems);
        var totalTrackable = course.Modules.Count + 1; // 2 modules + 1 quiz = 3
        enrollment.ProgressPercentage = (int)Math.Round((double)completedItems.Count / totalTrackable * 100);
        await db.SaveChangesAsync();

        Assert.Equal(33, enrollment.ProgressPercentage);
        Assert.Equal("In Progress", enrollment.Status);

        // 2. Complete all modules & pass quiz
        var secondModuleId = course.Modules.Last().Id;
        completedItems.Add($"mod_{secondModuleId}");
        completedItems.Add("quiz");
        enrollment.CompletedItemsCsv = string.Join(",", completedItems);
        enrollment.ProgressPercentage = 100;
        enrollment.QuizScore = 100;
        enrollment.Status = "Completed";
        enrollment.CompletionDate = DateTimeOffset.UtcNow;

        // 3. Issue certificate via CourseCertificateService
        var certService = new CourseCertificateService(db);
        var cert = await certService.IssueIfNotExistsAsync(enrollment, course);
        Assert.NotNull(cert);
        await db.SaveChangesAsync();

        // Verify certificate properties
        Assert.StartsWith("CERT-", cert.CertificateCode);
        Assert.Equal(courseId, cert.CourseId);
        Assert.Equal(employeeId, cert.EmployeeId);
        Assert.NotNull(cert.ExpiryDate); // course has 12 months validity
        Assert.True(cert.ExpiryDate > cert.IssueDate.AddMonths(11));

        // 4. Test idempotency: calling issue again returns the same certificate
        var certAgain = await certService.IssueIfNotExistsAsync(enrollment, course);
        Assert.NotNull(certAgain);
        Assert.Equal(cert.Id, certAgain.Id);

        // 5. Verify enrollment now has certificate linked via navigation
        var reloadedEnrollment = await db.CourseEnrollments
            .Include(e => e.Certificates)
            .Include(e => e.Course)
            .Include(e => e.Employee)
            .FirstAsync(e => e.Id == enrollmentId);

        Assert.Equal("Completed", reloadedEnrollment.Status);
        Assert.Equal(100, reloadedEnrollment.ProgressPercentage);
        Assert.NotNull(reloadedEnrollment.Certificate);
        Assert.Equal(cert.CertificateCode, reloadedEnrollment.Certificate.CertificateCode);
    }

    [Fact]
    public async Task Can_configure_target_audience_and_auto_enroll_by_department()
    {
        await using var db = fixture.NewContext();
        var (companyId, employeeId, courseId) = await SeedLearningEnvironment(db);
        var now = DateTimeOffset.UtcNow;

        var course = await db.Courses.FirstAsync(c => c.Id == courseId);
        course.TargetAudienceType = "DEPARTMENT";
        course.AutoEnroll = true;
        course.DueDays = 14;

        var targetDept = new CourseTargetDepartment
        {
            Id = Interlocked.Add(ref seed, 1),
            CourseId = courseId,
            DepartmentId = employeeId,
            CreatedAt = now
        };
        db.CourseTargetDepartments.Add(targetDept);
        await db.SaveChangesAsync();

        var reloadedCourse = await db.Courses
            .Include(c => c.TargetDepartments)
            .FirstAsync(c => c.Id == courseId);

        Assert.Equal("DEPARTMENT", reloadedCourse.TargetAudienceType);
        Assert.True(reloadedCourse.AutoEnroll);
        Assert.Equal(14, reloadedCourse.DueDays);
        Assert.Single(reloadedCourse.TargetDepartments);

        var dueDate = DateTimeOffset.UtcNow.AddDays(course.DueDays.Value);
        var autoEnrollment = new CourseEnrollment
        {
            Id = Interlocked.Add(ref seed, 1),
            CompanyId = companyId,
            CourseId = courseId,
            EmployeeId = employeeId,
            Status = "In Progress",
            ProgressPercentage = 0,
            CompletedItemsCsv = string.Empty,
            EnrolledAt = now,
            DueDate = dueDate,
            CreatedAt = now
        };
        db.CourseEnrollments.Add(autoEnrollment);
        await db.SaveChangesAsync();

        var reloadedEnrollment = await db.CourseEnrollments.FirstAsync(e => e.Id == autoEnrollment.Id);
        Assert.NotNull(reloadedEnrollment.DueDate);
        Assert.True(reloadedEnrollment.DueDate > DateTimeOffset.UtcNow.AddDays(13));
    }

    [Fact]
    public async Task Can_configure_target_audience_by_individual_employee()
    {
        await using var db = fixture.NewContext();
        var (companyId, employeeId, courseId) = await SeedLearningEnvironment(db);
        var now = DateTimeOffset.UtcNow;

        var course = await db.Courses.FirstAsync(c => c.Id == courseId);
        course.TargetAudienceType = "INDIVIDUAL";

        var targetEmp = new CourseTargetEmployee
        {
            Id = Interlocked.Add(ref seed, 1),
            CourseId = courseId,
            EmployeeId = employeeId,
            CreatedAt = now
        };
        db.CourseTargetEmployees.Add(targetEmp);
        await db.SaveChangesAsync();

        var reloadedCourse = await db.Courses
            .Include(c => c.TargetEmployees)
            .FirstAsync(c => c.Id == courseId);

        Assert.Equal("INDIVIDUAL", reloadedCourse.TargetAudienceType);
        Assert.Single(reloadedCourse.TargetEmployees);
        Assert.Equal(employeeId, reloadedCourse.TargetEmployees[0].EmployeeId);
    }

    [Fact]
    public async Task Can_recertify_and_renew_expired_certificate()
    {
        await using var db = fixture.NewContext();
        var (companyId, employeeId, courseId) = await SeedLearningEnvironment(db);
        var now = DateTimeOffset.UtcNow;

        var enrollmentId = Interlocked.Add(ref seed, 1);
        var enrollment = new CourseEnrollment
        {
            Id = enrollmentId,
            CompanyId = companyId,
            CourseId = courseId,
            EmployeeId = employeeId,
            Status = "Completed",
            ProgressPercentage = 100,
            CompletedItemsCsv = "mod_1,mod_2,quiz",
            EnrolledAt = now.AddYears(-2),
            CompletionDate = now.AddYears(-2),
            CreatedAt = now.AddYears(-2)
        };
        db.CourseEnrollments.Add(enrollment);
        await db.SaveChangesAsync();

        var course = await db.Courses.FirstAsync(c => c.Id == courseId);
        var certService = new CourseCertificateService(db);

        var oldCert = new CourseCertificate
        {
            Id = Interlocked.Add(ref seed, 1),
            EnrollmentId = enrollment.Id,
            EmployeeId = employeeId,
            CourseId = courseId,
            CertificateCode = "CERT-OLDEXPIRED",
            IssueDate = now.AddYears(-2),
            ExpiryDate = now.AddYears(-1),
            CreatedAt = now.AddYears(-2)
        };
        db.CourseCertificates.Add(oldCert);
        await db.SaveChangesAsync();

        Assert.True(oldCert.ExpiryDate < DateTimeOffset.UtcNow);

        var renewedCert = await certService.IssueIfNotExistsAsync(enrollment, course);
        await db.SaveChangesAsync();

        Assert.NotNull(renewedCert);
        Assert.NotEqual(oldCert.Id, renewedCert.Id);
        Assert.NotEqual("CERT-OLDEXPIRED", renewedCert.CertificateCode);
        Assert.True(renewedCert.ExpiryDate > DateTimeOffset.UtcNow);

        // F.1: Verify old certificate row is preserved and marked superseded
        var reloadedOldCert = await db.CourseCertificates.FirstAsync(c => c.Id == oldCert.Id);
        Assert.NotNull(reloadedOldCert.SupersededAt);
    }

    [Fact]
    public void Lms_audit_defines_all_required_lms_entity_types()
    {
        var types = HrmsLogin.Pages.Learning.AuditModel.LmsEntityTypes;

        Assert.Contains("Course", types);
        Assert.Contains("CourseModule", types);
        Assert.Contains("CourseQuiz", types);
        Assert.Contains("CourseEnrollment", types);
        Assert.Contains("CourseCertificate", types);
        Assert.Contains("LearningNudge", types);
    }

    [Fact]
    public void AuditTrailDisplay_renders_lms_audit_events_cleanly()
    {
        var log = new AuditLog
        {
            Id = 8888,
            ActionTypeId = 159,
            EntityType = "Course",
            EntityId = 101,
            ActionDescription = "Published course 'Cybersecurity Awareness'",
            MetadataJson = "{\"action\":\"publish\",\"courseTitle\":\"Cybersecurity Awareness\",\"isPublished\":true}",
            CreatedAt = DateTimeOffset.UtcNow
        };

        var row = AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, "Admin User", true);

        Assert.Equal("Published", row.Action);
        Assert.Equal("Course", row.EntityType);
        Assert.Equal(101L, row.EntityId);
    }

    [Fact]
    public void AuditTrailDisplay_renders_certificate_issuance_outcome_as_passed()
    {
        var log = new AuditLog
        {
            Id = 8889,
            ActionTypeId = 158,
            EntityType = "CourseCertificate",
            EntityId = 502,
            ActionDescription = "Passed quiz for 'Data Privacy' and issued certificate",
            MetadataJson = "{\"action\":\"certificate_issued\",\"passed\":true,\"score\":95,\"certificateNumber\":\"CERT-TEST99\"}",
            CreatedAt = DateTimeOffset.UtcNow
        };

        var row = AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, "Learner User", true);

        Assert.Equal("Certificate Issued", row.Action);
        Assert.Equal("Passed", row.Outcome);
    }

    [Fact]
    public void AuditTrailDisplay_renders_shared_course_platform_events_cleanly()
    {
        var log = new AuditLog
        {
            Id = 8890,
            ActionTypeId = 159,
            EntityType = "SharedCourse",
            EntityId = 707,
            ActionDescription = "Published shared course 'Group Safety Policy' (Version 2)",
            MetadataJson = "{\"courseId\":707,\"title\":\"Group Safety Policy\",\"versionNo\":2,\"status\":\"Published\",\"mode\":\"ASSIGNED_ONLY\",\"scope\":\"ALL\"}",
            CreatedAt = DateTimeOffset.UtcNow
        };

        var row = AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, "Platform Admin", true);

        Assert.Equal("Published", row.Action);
        Assert.Equal("SharedCourse", row.EntityType);
        Assert.Equal(707L, row.EntityId);
        Assert.Contains(row.Changes, c => c.Field == "versionNo" && c.After == "2");
        Assert.Contains(row.Changes, c => c.Field == "mode" && c.After == "ASSIGNED_ONLY");
    }

    [Fact]
    public async Task Lms_audit_events_are_recorded_and_queryable_in_database()
    {
        await using var db = fixture.NewContext();
        var (companyId, employeeId, courseId) = await SeedLearningEnvironment(db);

        var auditLog = new AuditLog
        {
            CompanyId = companyId,
            EntityType = "Course",
            EntityId = courseId,
            ActionTypeId = 158,
            ActionDescription = "Created course 'Anti-Bribery and Corruption 101'",
            MetadataJson = "{\"action\":\"create\",\"title\":\"Anti-Bribery and Corruption 101\",\"category\":\"Compliance\",\"audience\":\"ALL\"}",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.AuditLogs.Add(auditLog);
        await db.SaveChangesAsync();

        var retrieved = await db.AuditLogs
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.CompanyId == companyId && a.EntityType == "Course" && a.EntityId == courseId);

        Assert.NotNull(retrieved);
        Assert.Equal("Created course 'Anti-Bribery and Corruption 101'", retrieved.ActionDescription);
        Assert.Contains("\"action\":\"create\"", retrieved.MetadataJson);
    }
}