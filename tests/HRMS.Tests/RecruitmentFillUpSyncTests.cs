using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace HRMS.Tests;

public sealed class RecruitmentFillUpSyncTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static int _seed = 60000;
    private readonly IDataProtectionProvider _protection = new EphemeralDataProtectionProvider();

    private sealed class HostEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FixedHttpContext : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class OfferNavigation(bool canCreate, bool canEdit, bool canApprove, bool canSensitive, string scope = "COMPANY") : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? code) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default)
            => Task.FromResult<RoleDashboardDefinition?>(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken ct = default)
            => Task.FromResult<ModuleAccess?>(new(1, "RECRUITMENT", "Recruitment", slug ?? "recruitment-management", "Recruitment",
                canCreate, canEdit, false, canApprove, false, canSensitive, scope));
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed record TestScenario(
        long CompanyId,
        long PositionId,
        long BranchId,
        long UserId,
        long RoleId,
        Dictionary<string, long> Ref);

    private async Task<TestScenario> SeedScenarioAsync(HrmsDbContext db)
    {
        var id = Interlocked.Add(ref _seed, 200);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.DateTime);

        var company = new Company { Id = id, CompanyCode = "C" + id, CompanyName = "Sync Co", IsActive = true, Timezone = "Asia/Kuala_Lumpur" };
        db.Companies.Add(company);

        var dept = new Department { Id = id, CompanyId = id, DepartmentCode = "ENG" + id, DepartmentName = "Engineering", IsActive = true };
        db.Departments.Add(dept);

        var branch = new BranchSite { Id = id, CompanyId = id, SiteCode = "HQ" + id, SiteName = "Main Office", IsActive = true, CreatedAt = now };
        db.BranchSites.Add(branch);

        var grade = new JobGrade { Id = id, GradeCode = "G" + id, GradeName = "Standard", GradeLevel = 3, IsActive = true };
        db.JobGrades.Add(grade);
        db.CompanyJobGrades.Add(new CompanyJobGrade { Id = id, CompanyId = id, JobGradeId = id, MinimumSalary = 3000m, MaximumSalary = 9000m, IsActive = true });

        var pos = new Position { Id = id, CompanyId = id, DepartmentId = id, JobGradeId = id, PositionCode = "DEV" + id, PositionTitle = "Developer", IsActive = true };
        db.Positions.Add(pos);

        var emp = new Employee { Id = id, CompanyId = id, DepartmentId = id, PositionId = id, JobGradeId = id, FullName = "HR Manager", EmployeeNo = "HR" + id, IsActive = true };
        db.Employees.Add(emp);

        var user = new UserAccount { Id = id, EmployeeId = id, Email = $"hr{id}@test.company", PasswordHash = "hash", IsActive = true, CreatedAt = now };
        db.Users.Add(user);
        db.UserCompanyAccesses.Add(new UserCompanyAccess { UserId = id, CompanyId = id, IsDefault = true, ValidFrom = today.AddYears(-1) });

        var role = await db.Roles.FirstOrDefaultAsync(r => r.RoleCode == "HR_MANAGER");
        if (role == null)
        {
            role = new Role { RoleCode = "HR_MANAGER", RoleName = "HR Manager", IsActive = true, CreatedAt = now };
            db.Roles.Add(role);
            await db.SaveChangesAsync();
        }

        var refs = new Dictionary<string, long>();
        foreach (var (type, codes) in new Dictionary<string, string[]>
        {
            ["APPLICATION_STATUS"] = ["READY_FOR_INTERVIEW", "INTERVIEW", "OFFER", "REJECTED", "WITHDRAWN", "HIRED", "NEW"],
            ["VACANCY_STATUS"] = ["OPEN", "CLOSED"],
            ["OFFER_STATUS"] = ["DRAFT", "PENDING_APPROVAL", "RETURNED_FOR_REVISION", "REJECTED", "APPROVED", "SENT", "ACCEPTED", "DECLINED", "EXPIRED"],
            ["EMPLOYMENT_TYPE"] = ["PERMANENT", "CONTRACT"],
            ["EMPLOYMENT_STATUS"] = ["PROBATION", "CONFIRMED"],
            ["SALARY_TYPE"] = ["MONTHLY"],
            ["RELATIONSHIP"] = ["SPOUSE", "CHILD", "OTHER"],
            ["EDUCATION_LEVEL"] = ["DEGREE", "DIPLOMA"],
            ["BANK"] = ["MAYBANK", "CIMB"]
        })
        {
            var rt = await db.ReferenceTypes.SingleOrDefaultAsync(t => t.TypeCode == type);
            if (rt == null)
            {
                rt = new ReferenceType { TypeCode = type, Name = type, IsActive = true, CreatedAt = now };
                db.ReferenceTypes.Add(rt);
                await db.SaveChangesAsync();
            }
            foreach (var code in codes)
            {
                var rv = await db.ReferenceValues.SingleOrDefaultAsync(v => v.ReferenceTypeId == rt.Id && v.ValueCode == code && v.CompanyId == null);
                if (rv == null)
                {
                    rv = new ReferenceValue { ReferenceTypeId = rt.Id, ValueCode = code, ValueName = code, IsActive = true, CreatedAt = now };
                    db.ReferenceValues.Add(rv);
                    await db.SaveChangesAsync();
                }
                refs[$"{type}:{code}"] = rv.Id;
            }
        }

        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.test_sync_numbers','SO') IS NULL EXEC('CREATE SEQUENCE dbo.test_sync_numbers AS bigint START WITH 1');
            IF OBJECT_ID('dbo.sp_next_hrms_business_number','P') IS NULL EXEC('CREATE PROCEDURE dbo.sp_next_hrms_business_number
                @counter_type varchar(50), @company_id bigint=NULL, @prefix varchar(30), @counter_year int=NULL,
                @position_abbreviation varchar(30)=NULL, @generated_number varchar(100) OUTPUT AS
                SET @generated_number=CONCAT(@prefix,''-TEST-'',NEXT VALUE FOR dbo.test_sync_numbers)');
            """);

        return new TestScenario(
            company.Id,
            pos.Id,
            branch.Id,
            user.Id,
            role.Id,
            refs);
    }

    private RecruitmentService CreateService(
        HrmsDbContext db,
        long companyId,
        long actorId)
    {
        var http = new FixedHttpContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, actorId.ToString()),
                    new Claim(CompanyClaims.CompanyId, companyId.ToString())
                ], "test"))
            }
        };
        var companyCtx = new CurrentCompanyContext(http);
        var audit = new HrmsAuditWriter(db, http);
        var clock = new CompanyTimeService(db, companyCtx);
        var nav = new OfferNavigation(true, true, true, true);
        var lifecycle = new EmployeeLifecycleService(db, audit, http, companyCtx, new SystemParameterService(db, companyCtx), clock);
        var security = new RecruitmentSecurity(db, nav, http, companyCtx, new CompanyContextService(db));
        var settings = new RecruitmentSettings(db, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Recruitment:PublicBaseUrl"] = "https://hrms.invalid.test"
        }).Build());
        var protector = PersonalDataProtector.CreateForStandaloneVerifier(_protection, new HostEnvironment());
        var messaging = new RecruitmentMessaging(db, _protection, settings, null, null, EmailTemplateTestSetup.Renderer(db));
        var parameters = new SystemParameterService(db, companyCtx);
        var userGroups = new UserGroupGrantService(db, nav, http);
        var creation = new EmployeeCreationService(db, lifecycle, audit, protector, parameters, SqlServerFixture.Hasher, userGroups);
        return new RecruitmentService(db, lifecycle, audit, protector, creation, security, messaging, settings, clock);
    }

    [Fact]
    public async Task Stage1_AvailabilityDate_Occupation_CommencingSalary_PlaceOfBirth_ArePersisted()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s.CompanyId, s.UserId);

        var vacancy = new JobVacancy
        {
            CompanyId = s.CompanyId,
            PositionId = s.PositionId,
            VacancyCode = $"VAC_{Guid.NewGuid():N}",
            Title = "Dev Role",
            Openings = 2,
            StatusId = s.Ref["VACANCY_STATUS:OPEN"],
            EmploymentTypeId = s.Ref["EMPLOYMENT_TYPE:PERMANENT"],
            OpeningDate = DateOnly.FromDateTime(DateTime.UtcNow),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(vacancy);
        await db.SaveChangesAsync();

        var availability = new DateOnly(2027, 3, 1);
        var input = new RecruitmentInput
        {
            VacancyId = vacancy.Id,
            PositionId = s.PositionId,
            Status = "NEW",
            FullName = "Jane Candidate",
            PersonalEmail = $"jane.{Guid.NewGuid():N}@test.mail",
            MobileNo = "0123456789",
            IdentityNumber = "950101-14-1234",
            DateOfBirth = new DateOnly(1995, 1, 1),
            PlaceOfBirth = "Penang",
            Address = "123 Test St",
            AvailabilityDate = availability,
            ExpectedSalary = 5500m,
            DataConsent = true,
            PrivacyNoticeVersion = "RECRUITMENT_V1",
            Education =
            [
                new EducationInput
                {
                    Institution = "Universiti Malaya",
                    EducationLevelId = s.Ref["EDUCATION_LEVEL:DEGREE"],
                    FieldOfStudy = "Computer Science",
                    GradeOrCgpa = "First Class",
                    StartYear = 2014,
                    EndYear = 2018,
                    HonorsAwards = "Dean's List 2016-2018"
                }
            ],
            Employment =
            [
                new EmploymentInput
                {
                    CompanyName = "Tech Corp",
                    Position = "Junior Dev",
                    StartDate = new DateOnly(2019, 1, 1),
                    EndDate = new DateOnly(2022, 1, 1),
                    CommencingSalary = 3500m,
                    LastSalary = 4800m,
                    ReasonForLeaving = "Career growth"
                }
            ],
            References =
            [
                new RefereeInput
                {
                    RefereeName = "Dr. Smith",
                    Relationship = "Manager",
                    ContactNo = "0129998888",
                    Email = "smith@techcorp.test",
                    CompanyName = "Tech Corp",
                    Occupation = "Engineering VP",
                    YearsKnown = 4,
                    ConsentObtained = true
                }
            ]
        };

        // Create application
        var appId = await svc.SaveAsync("candidates-applicants", input, default);
        Assert.True(appId > 0);

        // Verify entities in database
        var app = await db.Set<JobApplication>().SingleAsync(a => a.Id == appId);
        Assert.Equal(availability, app.AvailabilityDate);

        var personal = await db.Set<ApplicantPersonalDetail>().SingleAsync(p => p.ApplicationId == appId);
        Assert.Equal("Penang", personal.PlaceOfBirth);

        var edu = await db.Set<ApplicantEducation>().SingleAsync(e => e.ApplicationId == appId);
        Assert.Equal("Dean's List 2016-2018", edu.HonorsAwards);

        var empHist = await db.Set<ApplicantEmploymentHistory>().SingleAsync(e => e.ApplicationId == appId);
        Assert.Equal(3500m, empHist.CommencingSalary);

        var referee = await db.Set<ApplicantReference>().SingleAsync(r => r.ApplicationId == appId);
        Assert.Equal("Engineering VP", referee.Occupation);
        Assert.Equal(4, referee.YearsKnown);
    }

    [Fact]
    public async Task Stage2_ConvertAsync_SyncsLanguages_Memberships_ConflictsOfInterest_AndEducationHonors()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s.CompanyId, s.UserId);

        var vacancy = new JobVacancy
        {
            CompanyId = s.CompanyId,
            PositionId = s.PositionId,
            VacancyCode = $"VAC_{Guid.NewGuid():N}",
            Title = "Senior Dev",
            Openings = 2,
            StatusId = s.Ref["VACANCY_STATUS:OPEN"],
            EmploymentTypeId = s.Ref["EMPLOYMENT_TYPE:PERMANENT"],
            OpeningDate = DateOnly.FromDateTime(DateTime.UtcNow),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(vacancy);
        await db.SaveChangesAsync();

        var app = new JobApplication
        {
            VacancyId = vacancy.Id,
            AppliedCompanyId = s.CompanyId,
            ApplicationNo = $"APP_{Guid.NewGuid():N}",
            StatusId = s.Ref["APPLICATION_STATUS:OFFER"],
            AvailabilityDate = new DateOnly(2027, 4, 1),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(app);
        await db.SaveChangesAsync();

        var protector = PersonalDataProtector.CreateForStandaloneVerifier(_protection, new HostEnvironment());

        var personal = new ApplicantPersonalDetail
        {
            ApplicationId = app.Id,
            FullName = "Alex Tan",
            PersonalEmail = $"alex.{Guid.NewGuid():N}@test.co",
            MobileNo = "01122334455",
            Address = "456 Main St, Penang",
            PlaceOfBirth = "Georgetown, Penang",
            AcademicHonors = "National Scholarship Award 2011",
            EncryptedNricOrPassport = protector.Encrypt("920615-07-5555"),
            NricOrPassportBlindIndex = protector.BlindIndex("920615-07-5555"),
            DateOfBirth = new DateOnly(1992, 6, 15),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(personal);

        db.Add(new ApplicantDeclaration
        {
            ApplicationId = app.Id,
            DataConsent = true,
            SubmittedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        });

        db.Add(new ApplicantStatutoryInfo
        {
            ApplicationId = app.Id,
            BankId = s.Ref["BANK:MAYBANK"],
            EncryptedBankAccountNo = protector.Encrypt("1234567890"),
            BankAccountNoLast4 = "7890",
            CreatedAt = DateTimeOffset.UtcNow
        });

        db.Add(new ApplicantEmergencyContact
        {
            ApplicationId = app.Id,
            ContactName = "Mary Tan",
            RelationshipId = s.Ref["RELATIONSHIP:SPOUSE"],
            ContactNo = "0199988776",
            IsPrimary = true,
            CreatedAt = DateTimeOffset.UtcNow
        });

        db.Add(new ApplicantEducation
        {
            ApplicationId = app.Id,
            Institution = "Universiti Sains Malaysia",
            EducationLevelId = s.Ref["EDUCATION_LEVEL:DEGREE"],
            FieldOfStudy = "Software Engineering",
            GradeOrCgpa = "3.85",
            StartYear = 2011,
            EndYear = 2015,
            HonorsAwards = "Top Graduate Award 2015",
            CreatedAt = DateTimeOffset.UtcNow
        });

        db.Add(new ApplicantEmploymentHistory
        {
            ApplicationId = app.Id,
            CompanyName = "Global Systems",
            Position = "Software Engineer",
            StartDate = new DateOnly(2015, 8, 1),
            EndDate = new DateOnly(2020, 12, 31),
            CommencingSalary = 3200m,
            LastSalary = 6000m,
            ReasonForLeaving = "Relocation",
            CreatedAt = DateTimeOffset.UtcNow
        });

        // Store FillUp submission with Stage 2 collections
        var fillUpForm = new ApplicantFillUpForm
        {
            ApplicationId = app.Id,
            Status = "FILLUP_SUBMITTED",
            CurrentSubmissionVersion = 1,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(fillUpForm);
        await db.SaveChangesAsync();

        var submissionInput = new RecruitmentInput
        {
            ApplicationId = app.Id,
            AcademicHonors = "National Scholarship Award 2011",
            LanguagesProficiency =
            [
                new CandidateLanguageProficiencyInput { Language = "English", WrittenRating = 5, SpokenRating = 5 },
                new CandidateLanguageProficiencyInput { Language = "Malay", WrittenRating = 4, SpokenRating = 4 }
            ],
            ProfessionalMemberships =
            [
                new ProfessionalMembershipInput { Institution = "Board of Engineers Malaysia", GradeOfMembership = "Graduate Member", DateJoined = "2016" }
            ],
            OtherInfo = new CandidateOtherInfoInput
            {
                Relatives =
                [
                    new CompanyRelativeInput { Name = "Uncle Bob", Relationship = "Uncle", Designation = "Senior Manager" }
                ],
                Directorships =
                [
                    new CompanyDirectorshipInput { CompanyName = "Tan Holdings Sdn Bhd", Occupation = "Director", DateOfAppointment = "2018-05-01", TotalSharesHeld = "1000", Remark = "Family business" }
                ]
            }
        };

        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(submissionInput);
        var protectedPayload = _protection.CreateProtector("Recruitment.FillUpSubmission.v1").Protect(payloadBytes);
        db.Add(new ApplicantFillUpSubmission
        {
            FillUpFormId = fillUpForm.Id,
            ApplicationId = app.Id,
            VersionNo = 1,
            ProtectedPayload = protectedPayload,
            SubmittedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        });

        var offer = new JobOffer
        {
            ApplicationId = app.Id,
            StatusId = s.Ref["OFFER_STATUS:ACCEPTED"],
            AcceptedAt = DateTimeOffset.UtcNow,
            PositionId = s.PositionId,
            ProposedStartDate = app.AvailabilityDate,
            BasicSalary = 7500m,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(offer);
        await db.SaveChangesAsync();

        // Perform conversion
        var convertInput = new RecruitmentInput
        {
            Id = offer.Id,
            RowVersion = Convert.ToBase64String(offer.RowVersion),
            LoginEmail = $"alex.{Guid.NewGuid():N}@sync.company.test",
            BranchId = s.BranchId,
            SuperiorId = s.UserId,
            UserGroupId = s.RoleId
        };

        var result = await svc.ConvertAsync(convertInput, default);
        Assert.NotNull(result);
        Assert.True(result.EmployeeId > 0);

        // Verify Stage 1 Employee data
        var empProfile = await db.EmployeePersonalProfiles.SingleAsync(p => p.EmployeeId == result.EmployeeId);
        Assert.Equal("Georgetown, Penang", empProfile.PlaceOfBirth);
        Assert.Equal("National Scholarship Award 2011", empProfile.AcademicHonors);

        var empEdu = await db.Set<EmployeeEducation>().SingleAsync(e => e.EmployeeId == result.EmployeeId);
        Assert.Equal("Top Graduate Award 2015", empEdu.HonorsAwards);

        var empHist = await db.Set<EmployeeEmploymentHistory>().SingleAsync(e => e.EmployeeId == result.EmployeeId);
        Assert.Equal(3200m, empHist.CommencingSalary);

        // Verify Stage 2: EmployeeLanguages
        var languages = await db.EmployeeLanguages.Where(l => l.EmployeeId == result.EmployeeId).ToListAsync();
        Assert.Equal(2, languages.Count);
        Assert.Contains(languages, l => l.Language == "English" && l.WrittenRating == 5 && l.SpokenRating == 5);
        Assert.Contains(languages, l => l.Language == "Malay" && l.WrittenRating == 4 && l.SpokenRating == 4);

        // Verify Stage 2: EmployeeProfessionalMemberships
        var memberships = await db.EmployeeProfessionalMemberships.Where(m => m.EmployeeId == result.EmployeeId).ToListAsync();
        Assert.Single(memberships);
        Assert.Equal("Board of Engineers Malaysia", memberships[0].Institution);
        Assert.Equal("Graduate Member", memberships[0].GradeOfMembership);
        Assert.Equal("2016", memberships[0].DateJoined);

        // Verify Stage 2: EmployeeConflictsOfInterest
        var conflicts = await db.EmployeeConflictsOfInterest.Where(c => c.EmployeeId == result.EmployeeId).ToListAsync();
        Assert.Equal(2, conflicts.Count);
        var relative = conflicts.Single(c => c.DeclarationType == "RELATIVE_IN_COMPANY");
        Assert.Equal("Uncle Bob", relative.PersonOrEntityName);
        Assert.Equal("Uncle", relative.RelationshipOrPosition);
        Assert.Equal("Senior Manager", relative.Details);

        var directorship = conflicts.Single(c => c.DeclarationType == "DIRECTORSHIP");
        Assert.Equal("Tan Holdings Sdn Bhd", directorship.PersonOrEntityName);
        Assert.Equal("Director", directorship.RelationshipOrPosition);
        Assert.Contains("Appointed: 2018-05-01", directorship.Details);
        Assert.Contains("Shares: 1000", directorship.Details);
        Assert.Contains("Remark: Family business", directorship.Details);
    }

    [Fact]
    public async Task ConvertAsync_ThrowsWhenPayloadCannotBeDecrypted()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s.CompanyId, s.UserId);

        var vacancy = new JobVacancy
        {
            CompanyId = s.CompanyId,
            PositionId = s.PositionId,
            VacancyCode = $"VAC_{Guid.NewGuid():N}",
            Title = "Senior Dev",
            Openings = 1,
            StatusId = s.Ref["VACANCY_STATUS:OPEN"],
            EmploymentTypeId = s.Ref["EMPLOYMENT_TYPE:PERMANENT"],
            OpeningDate = DateOnly.FromDateTime(DateTime.UtcNow),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(vacancy);
        await db.SaveChangesAsync();

        var app = new JobApplication
        {
            VacancyId = vacancy.Id,
            AppliedCompanyId = s.CompanyId,
            ApplicationNo = $"APP_{Guid.NewGuid():N}",
            StatusId = s.Ref["APPLICATION_STATUS:OFFER"],
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(app);
        await db.SaveChangesAsync();

        var protector = PersonalDataProtector.CreateForStandaloneVerifier(_protection, new HostEnvironment());
        db.Add(new ApplicantPersonalDetail
        {
            ApplicationId = app.Id,
            FullName = "Corrupt Payload Candidate",
            PersonalEmail = $"corrupt.{Guid.NewGuid():N}@test.co",
            MobileNo = "01122334455",
            Address = "123 Main St",
            DateOfBirth = new DateOnly(1992, 6, 15),
            EncryptedNricOrPassport = protector.Encrypt("920615-07-5555"),
            NricOrPassportBlindIndex = protector.BlindIndex("920615-07-5555"),
            CreatedAt = DateTimeOffset.UtcNow
        });
        db.Add(new ApplicantDeclaration { ApplicationId = app.Id, DataConsent = true, CreatedAt = DateTimeOffset.UtcNow });
        db.Add(new ApplicantStatutoryInfo { ApplicationId = app.Id, BankId = s.Ref["BANK:MAYBANK"], EncryptedBankAccountNo = protector.Encrypt("123456"), BankAccountNoLast4 = "3456", CreatedAt = DateTimeOffset.UtcNow });
        db.Add(new ApplicantEmergencyContact { ApplicationId = app.Id, ContactName = "Contact", ContactNo = "0199988776", IsPrimary = true, CreatedAt = DateTimeOffset.UtcNow });

        var fillUpForm = new ApplicantFillUpForm
        {
            ApplicationId = app.Id,
            Status = "FILLUP_SUBMITTED",
            CurrentSubmissionVersion = 1,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(fillUpForm);
        await db.SaveChangesAsync();

        // Add a submission with un-decryptable bytes
        db.Add(new ApplicantFillUpSubmission
        {
            FillUpFormId = fillUpForm.Id,
            ApplicationId = app.Id,
            VersionNo = 1,
            ProtectedPayload = [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03, 0x04],
            SubmittedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        });

        var offer = new JobOffer
        {
            ApplicationId = app.Id,
            StatusId = s.Ref["OFFER_STATUS:ACCEPTED"],
            AcceptedAt = DateTimeOffset.UtcNow,
            PositionId = s.PositionId,
            ProposedStartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)),
            BasicSalary = 5000m,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(offer);
        await db.SaveChangesAsync();

        var convertInput = new RecruitmentInput
        {
            Id = offer.Id,
            RowVersion = Convert.ToBase64String(offer.RowVersion),
            LoginEmail = $"corrupt.{Guid.NewGuid():N}@sync.company.test",
            BranchId = s.BranchId,
            SuperiorId = s.UserId,
            UserGroupId = s.RoleId
        };

        var ex = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.ConvertAsync(convertInput, default));
        Assert.Contains("Unable to decrypt candidate fill-up submission", ex.Message);
    }

    [Fact]
    public async Task Migration_181_And_182_AreIdempotent()
    {
        await using var db = fixture.NewContext();
        await ExecuteSqlScriptAsync(db, "181_RecruitmentFillUpSyncExtensions.sql");
        await ExecuteSqlScriptAsync(db, "181_RecruitmentFillUpSyncExtensions.sql");
        await ExecuteSqlScriptAsync(db, "182_VerifyRecruitmentFillUpSyncExtensions.sql");
    }

    [Fact]
    public async Task CorrectionLink_PrefersLatestSubmissionDraft_OverPriorDraft()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s.CompanyId, s.UserId);

        var vacancy = new JobVacancy
        {
            CompanyId = s.CompanyId,
            PositionId = s.PositionId,
            VacancyCode = $"VAC_{Guid.NewGuid():N}",
            Title = "Dev",
            Openings = 1,
            StatusId = s.Ref["VACANCY_STATUS:OPEN"],
            EmploymentTypeId = s.Ref["EMPLOYMENT_TYPE:PERMANENT"],
            OpeningDate = DateOnly.FromDateTime(DateTime.UtcNow),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(vacancy);
        await db.SaveChangesAsync();

        var app = new JobApplication
        {
            VacancyId = vacancy.Id,
            AppliedCompanyId = s.CompanyId,
            ApplicationNo = $"APP_{Guid.NewGuid():N}",
            StatusId = s.Ref["APPLICATION_STATUS:READY_FOR_INTERVIEW"],
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(app);
        await db.SaveChangesAsync();

        var protector = PersonalDataProtector.CreateForStandaloneVerifier(_protection, new HostEnvironment());
        db.Add(new ApplicantPersonalDetail
        {
            ApplicationId = app.Id,
            FullName = "Correction Candidate",
            PersonalEmail = $"correction.{Guid.NewGuid():N}@test.co",
            MobileNo = "01122334455",
            Address = "123 Main St",
            EncryptedNricOrPassport = protector.Encrypt("920615-07-5555"),
            NricOrPassportBlindIndex = protector.BlindIndex("920615-07-5555"),
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        // 1. Initial old invitation with old draft
        var oldDraftBytes = JsonSerializer.SerializeToUtf8Bytes(new RecruitmentInput { FullName = "Old Draft Name" });
        var oldDraftCipher = _protection.CreateProtector("Recruitment.CandidateDraft.v1").Protect(oldDraftBytes);
        var oldInvitation = new ApplicationInvitation
        {
            ApplicationId = app.Id,
            Purpose = "FILLUP",
            TokenHash = [1, 2, 3],
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(7),
            DraftCiphertext = oldDraftCipher,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(oldInvitation);

        // 2. Form in submitted state
        var form = new ApplicantFillUpForm
        {
            ApplicationId = app.Id,
            Status = "FILLUP_SUBMITTED",
            CurrentSubmissionVersion = 1,
            LatestInvitationId = oldInvitation.Id,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(form);
        await db.SaveChangesAsync();

        // 3. Latest submission with submitted name
        var submittedBytes = JsonSerializer.SerializeToUtf8Bytes(new RecruitmentInput { FullName = "Latest Submitted Name" });
        var submittedCipher = _protection.CreateProtector("Recruitment.FillUpSubmission.v1").Protect(submittedBytes);
        db.Add(new ApplicantFillUpSubmission
        {
            FillUpFormId = form.Id,
            ApplicationId = app.Id,
            VersionNo = 1,
            ProtectedPayload = submittedCipher,
            SubmittedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        // 4. Request correction
        var updated = await svc.UpdateFillUpAsync(new FillUpActionInput
        {
            FormId = form.Id,
            Action = "CORRECTION",
            Reason = "Please correct IC document",
            RowVersion = Convert.ToBase64String(form.RowVersion)
        }, default);
        Assert.True(updated);

        // 5. Verify the new invitation draft contains "Latest Submitted Name", NOT "Old Draft Name"
        var newInvitation = await db.Set<ApplicationInvitation>()
            .Where(i => i.ApplicationId == app.Id && i.Id != oldInvitation.Id)
            .OrderByDescending(i => i.Id)
            .FirstAsync();
        Assert.NotNull(newInvitation.DraftCiphertext);

        var decryptedBytes = _protection.CreateProtector("Recruitment.CandidateDraft.v1").Unprotect(newInvitation.DraftCiphertext);
        var decryptedDraft = JsonSerializer.Deserialize<RecruitmentInput>(decryptedBytes);
        Assert.NotNull(decryptedDraft);
        Assert.Equal("Latest Submitted Name", decryptedDraft.FullName);
    }

    [Fact]
    public async Task LoadCandidateReviewAsync_LoadsWorkPassPassportExpiryDependantsAndPrivacyConsent()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s.CompanyId, s.UserId);
        var protector = PersonalDataProtector.CreateForStandaloneVerifier(_protection, new HostEnvironment());

        var vacancy = new JobVacancy
        {
            CompanyId = s.CompanyId,
            PositionId = s.PositionId,
            VacancyCode = $"VAC_{Guid.NewGuid():N}",
            Title = "Global Engineer",
            Openings = 1,
            StatusId = s.Ref["VACANCY_STATUS:OPEN"],
            EmploymentTypeId = s.Ref["EMPLOYMENT_TYPE:PERMANENT"],
            OpeningDate = DateOnly.FromDateTime(DateTime.UtcNow),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(vacancy);
        await db.SaveChangesAsync();

        var app = new JobApplication
        {
            VacancyId = vacancy.Id,
            AppliedCompanyId = s.CompanyId,
            ApplicationNo = $"APP_{Guid.NewGuid():N}",
            StatusId = s.Ref["APPLICATION_STATUS:OFFER"],
            ExpectedSalary = 6500m,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(app);
        await db.SaveChangesAsync();

        db.Add(new ApplicantPersonalDetail
        {
            ApplicationId = app.Id,
            FullName = "Expat Candidate",
            PersonalEmail = $"expat.{Guid.NewGuid():N}@test.co",
            MobileNo = "0198887766",
            Address = "Jalan Bukit Bintang",
            DateOfBirth = new DateOnly(1993, 4, 10),
            PassportExpiryDate = new DateOnly(2030, 8, 15),
            WorkPassType = "Employment Pass Category I",
            WorkPassExpiryDate = new DateOnly(2028, 12, 31),
            EncryptedNricOrPassport = protector.Encrypt("A99112233"),
            NricOrPassportBlindIndex = protector.BlindIndex("A99112233"),
            CreatedAt = DateTimeOffset.UtcNow
        });
        db.Add(new ApplicantDependent
        {
            ApplicationId = app.Id,
            FullName = "Dependent Child",
            RelationshipId = s.Ref["RELATIONSHIP:CHILD"],
            DateOfBirth = new DateOnly(2021, 5, 2),
            EncryptedIcOrPassport = protector.Encrypt("210502-14-0001"),
            CreatedAt = DateTimeOffset.UtcNow
        });
        db.Add(new ApplicantDeclaration
        {
            ApplicationId = app.Id,
            DataConsent = true,
            PrivacyNoticeVersion = "RECRUITMENT_FILLUP_V1",
            SubmittedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var refs = await db.ReferenceValues.AsNoTracking().Include(r => r.ReferenceType).Where(r => r.DeletedAt == null).ToListAsync();
        var review = await svc.LoadCandidateReviewAsync(app, refs, includeSensitive: true, _protection, default);

        Assert.Equal(new DateOnly(2030, 8, 15), review.Input.PassportExpiryDate);
        Assert.Equal("Employment Pass Category I", review.Input.WorkPassType);
        Assert.Equal(new DateOnly(2028, 12, 31), review.Input.WorkPassExpiryDate);
        Assert.Equal("RECRUITMENT_FILLUP_V1", review.Input.PrivacyNoticeVersion);
        var dep = Assert.Single(review.Input.Dependants);
        Assert.Equal("Dependent Child", dep.FullName);
        Assert.Equal("210502-14-0001", dep.IcOrPassport);
    }

    private static async Task ExecuteSqlScriptAsync(HrmsDbContext db, string name)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "HRMS.Login.csproj"))) root = root.Parent;
        var sql = await File.ReadAllTextAsync(Path.Combine(root!.FullName, "Database", name));
        foreach (var batch in System.Text.RegularExpressions.Regex.Split(sql, @"^\s*GO\s*(?:--.*)?$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(batch))
            {
                await db.Database.ExecuteSqlRawAsync(batch);
            }
        }
    }
}
