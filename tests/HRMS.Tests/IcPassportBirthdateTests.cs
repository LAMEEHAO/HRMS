using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace HRMS.Tests;

public sealed partial class IcPassportBirthdateTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static int _seed = 81000;
    private readonly IDataProtectionProvider _protection = new EphemeralDataProtectionProvider();

    private sealed class HostEnv : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "ic-passport-tests-" + Guid.NewGuid());
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FixedHttp : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class AllowAllNav : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? code) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default)
            => Task.FromResult<RoleDashboardDefinition?>(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken ct = default)
            => Task.FromResult<ModuleAccess?>(new(1, "RECRUITMENT", "Recruitment", slug ?? "recruitment-management", "Recruitment",
                true, true, false, true, false, true, "COMPANY"));
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed record SeedData(
        long CompanyId,
        long BranchId,
        long PositionId,
        long DepartmentId,
        long JobGradeId,
        long UserId,
        long RoleId,
        Dictionary<string, long> Ref);

    private async Task<SeedData> SeedAsync(HrmsDbContext db)
    {
        var id = Interlocked.Add(ref _seed, 250);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.DateTime);

        db.Companies.Add(new Company { Id = id, CompanyCode = "IC" + id, CompanyName = "IC Passport Test Co", IsActive = true, Timezone = "Asia/Kuala_Lumpur", CreatedAt = now });
        db.Departments.Add(new Department { Id = id, CompanyId = id, DepartmentCode = "D" + id, DepartmentName = "Operations", IsActive = true, CreatedAt = now });
        db.BranchSites.Add(new BranchSite { Id = id, CompanyId = id, SiteCode = "HQ" + id, SiteName = "HQ", IsActive = true, CreatedAt = now });
        db.JobGrades.Add(new JobGrade { Id = id, GradeCode = "JG" + id, GradeName = "Standard", GradeLevel = 2, IsActive = true, CreatedAt = now });
        db.CompanyJobGrades.Add(new CompanyJobGrade { Id = id, CompanyId = id, JobGradeId = id, MinimumSalary = 2500m, MaximumSalary = 12000m, IsActive = true, CreatedAt = now });
        db.Positions.Add(new Position { Id = id, CompanyId = id, DepartmentId = id, JobGradeId = id, PositionCode = "POS" + id, PositionTitle = "Analyst", IsActive = true, CreatedAt = now });
        db.Employees.Add(new Employee { Id = id, CompanyId = id, DepartmentId = id, PositionId = id, JobGradeId = id, FullName = "HR Admin", EmployeeNo = "ADM" + id, IsActive = true, CreatedAt = now });
        db.Users.Add(new UserAccount { Id = id, EmployeeId = id, Email = $"hr{id}@ic-test.invalid", PasswordHash = "unused", IsActive = true, CreatedAt = now });
        db.UserCompanyAccesses.Add(new UserCompanyAccess { UserId = id, CompanyId = id, IsDefault = true, ValidFrom = today.AddYears(-1) });

        var role = new Role { RoleCode = "HR_IC_" + id, RoleName = "HR Standard " + id, IsActive = true, CreatedAt = now };
        db.Roles.Add(role);
        await db.SaveChangesAsync();

        var refs = new Dictionary<string, long>();
        foreach (var (type, codes) in new Dictionary<string, string[]>
        {
            ["APPLICATION_STATUS"] = ["SHORTLISTED", "OFFER", "REJECTED", "WITHDRAWN", "HIRED", "NEW"],
            ["VACANCY_STATUS"] = ["OPEN", "CLOSED"],
            ["OFFER_STATUS"] = ["DRAFT", "APPROVED", "SENT", "ACCEPTED", "DECLINED", "EXPIRED"],
            ["EMPLOYMENT_TYPE"] = ["PERMANENT", "FULL_TIME"],
            ["EMPLOYMENT_STATUS"] = ["PROBATION", "CONFIRMED"],
            ["SALARY_TYPE"] = ["MONTHLY"],
            ["RELATIONSHIP"] = ["SPOUSE", "CHILD", "OTHER"],
            ["EDUCATION_LEVEL"] = ["DEGREE"],
            ["BANK"] = ["MAYBANK"]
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

        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.test_ic_passport_seq','SO') IS NULL EXEC('CREATE SEQUENCE dbo.test_ic_passport_seq AS bigint START WITH 1');
            IF OBJECT_ID('dbo.sp_next_hrms_business_number','P') IS NULL EXEC('CREATE PROCEDURE dbo.sp_next_hrms_business_number
                @counter_type varchar(50), @company_id bigint=NULL, @prefix varchar(30), @counter_year int=NULL,
                @position_abbreviation varchar(30)=NULL, @generated_number varchar(100) OUTPUT AS
                SET @generated_number=CONCAT(@prefix,''-IC-'',NEXT VALUE FOR dbo.test_ic_passport_seq)');
            """);

        return new(id, id, id, id, id, id, role.Id, refs);
    }

    private (PersonalDataProtector Protector, EmployeeCreationService Creation, RecruitmentService Recruitment) Services(HrmsDbContext db, SeedData s)
    {
        var http = new FixedHttp
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, s.UserId.ToString()),
                    new Claim(CompanyClaims.CompanyId, s.CompanyId.ToString()),
                    new Claim(ClaimTypes.Role, "HR_MANAGER")
                ], "test"))
            }
        };
        var companyCtx = new CurrentCompanyContext(http);
        var audit = new HrmsAuditWriter(db, http);
        var paramsSvc = new SystemParameterService(db, companyCtx);
        var clock = new CompanyTimeService(db, companyCtx);
        var nav = new AllowAllNav();
        var lifecycle = new EmployeeLifecycleService(db, audit, http, companyCtx, paramsSvc, clock);
        var security = new RecruitmentSecurity(db, nav, http, companyCtx, new CompanyContextService(db));
        var settings = new RecruitmentSettings(db, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Recruitment:PublicBaseUrl"] = "https://hrms.invalid.test"
        }).Build());
        var messaging = new RecruitmentMessaging(db, _protection, settings, templates: EmailTemplateTestSetup.Renderer(db));
        var protector = PersonalDataProtector.CreateForStandaloneVerifier(_protection, new HostEnv());
        var groups = new UserGroupGrantService(db, nav, http);
        var creation = new EmployeeCreationService(db, lifecycle, audit, protector, paramsSvc, SqlServerFixture.Hasher, groups);
        var recruitment = new RecruitmentService(db, lifecycle, audit, protector, creation, security, messaging, settings, clock);
        return (protector, creation, recruitment);
    }

    private static EmployeeCreationInput ValidEmployeeInput(SeedData s, string fullName, string? ic, string? passport, DateOnly? dob) => new()
    {
        Employment = new()
        {
            FullName = fullName,
            BranchId = s.BranchId,
            PositionId = s.PositionId,
            EmploymentTypeId = s.Ref["EMPLOYMENT_TYPE:FULL_TIME"],
            StatusId = s.Ref["EMPLOYMENT_STATUS:PROBATION"],
            DateOfJoining = new DateOnly(2026, 2, 1),
            ProbationEndDate = new DateOnly(2026, 5, 1),
            BasicSalary = 4500m
        },
        Personal = new()
        {
            IdentityNumber = ic,
            PassportNumber = passport,
            DateOfBirth = dob
        },
        Contact = new()
        {
            PersonalEmail = $"{Guid.NewGuid():N}@ic-emp.invalid",
            MobileNumber = "0123456789",
            CurrentAddress = "10 Jalan Uji"
        },
        Bank = new()
        {
            BankId = s.Ref["BANK:MAYBANK"],
            AccountHolder = fullName,
            AccountNumber = "1234567890"
        },
        EmergencyContacts =
        [
            new() { ContactName = "Emergency Kin", RelationshipId = s.Ref["RELATIONSHIP:SPOUSE"], ContactNumber = "0198887766" }
        ],
        LoginAccount = new() { CreateLogin = false }
    };

    [Fact]
    public void MalaysianNricParser_ExtractsDatesCalculatesAgeAndRejectsInvalidOrPassport()
    {
        var today = new DateOnly(2026, 6, 1);

        Assert.True(MalaysianNricParser.TryParseDateOfBirth("900101-14-1234", today, out var dob1990));
        Assert.Equal(new DateOnly(1990, 1, 1), dob1990);

        Assert.True(MalaysianNricParser.TryParseDateOfBirth("900101141234", today, out var dobNoDash));
        Assert.Equal(new DateOnly(1990, 1, 1), dobNoDash);

        Assert.True(MalaysianNricParser.TryParseDateOfBirth("040815-10-5678", today, out var dob2004));
        Assert.Equal(new DateOnly(2004, 8, 15), dob2004);

        Assert.True(MalaysianNricParser.TryParseDateOfBirth("000229-14-1234", today, out var leap2000));
        Assert.Equal(new DateOnly(2000, 2, 29), leap2000);

        Assert.False(MalaysianNricParser.TryParseDateOfBirth("010229-14-1234", today, out _));

        // 261231 is in the future relative to 2026-06-01, so it rolls back to 1926-12-31.
        Assert.True(MalaysianNricParser.TryParseDateOfBirth("261231-14-1234", today, out var rollover1926));
        Assert.Equal(new DateOnly(1926, 12, 31), rollover1926);

        Assert.False(MalaysianNricParser.TryParseDateOfBirth("901301-14-1234", today, out _));
        Assert.False(MalaysianNricParser.TryParseDateOfBirth("900230-14-1234", today, out _));
        Assert.False(MalaysianNricParser.TryParseDateOfBirth("900101-14-123", today, out _));
        Assert.False(MalaysianNricParser.TryParseDateOfBirth("A12345678", today, out _));

        var birth = new DateOnly(1990, 6, 15);
        Assert.Equal(35, MalaysianNricParser.CalculateAge(birth, new DateOnly(2026, 6, 14)));
        Assert.Equal(36, MalaysianNricParser.CalculateAge(birth, new DateOnly(2026, 6, 15)));
        Assert.Equal(36, MalaysianNricParser.CalculateAge(birth, new DateOnly(2026, 6, 16)));
    }

    [Fact]
    public async Task EmployeeCreationService_HandlesSplitIcPassportAutoDobDuplicatesAckTokensAndDependants()
    {
        await using var db = fixture.NewContext();
        var s = await SeedAsync(db);
        var (protector, creation, _) = Services(db, s);

        // 1. IC-only with null DOB + dependant IC with null DOB -> both auto-detected
        var icInput = ValidEmployeeInput(s, "Ic Only Worker", "920315-14-1234", null, null);
        icInput.Dependants.Add(new()
        {
            FullName = "Child One",
            RelationshipId = s.Ref["RELATIONSHIP:CHILD"],
            DateOfBirth = null,
            IcOrPassport = "080520-10-1234"
        });
        var icCreated = await creation.CreateAsync(icInput, default);
        var icProfile = await db.EmployeePersonalProfiles.AsNoTracking().SingleAsync(p => p.EmployeeId == icCreated.EmployeeId);
        Assert.Equal(new DateOnly(1992, 3, 15), icProfile.DateOfBirth);
        Assert.NotNull(icProfile.EncryptedNricOrPassport);
        Assert.NotNull(icProfile.NricOrPassportBlindIndex);
        Assert.Null(icProfile.EncryptedPassportNo);
        Assert.Null(icProfile.PassportNoBlindIndex);
        var dep = await db.EmployeeDependents.AsNoTracking().SingleAsync(d => d.EmployeeId == icCreated.EmployeeId);
        Assert.Equal(new DateOnly(2008, 5, 20), dep.DateOfBirth);

        // 2. Passport-only with manual DOB -> only passport columns populated
        var passportCreated = await creation.CreateAsync(
            ValidEmployeeInput(s, "Passport Only Worker", null, "A88776655", new DateOnly(1988, 7, 10)),
            default);
        var passportProfile = await db.EmployeePersonalProfiles.AsNoTracking().SingleAsync(p => p.EmployeeId == passportCreated.EmployeeId);
        Assert.Null(passportProfile.EncryptedNricOrPassport);
        Assert.Null(passportProfile.NricOrPassportBlindIndex);
        Assert.Equal("A88776655", protector.DecryptForAuthorizedView(passportProfile.EncryptedPassportNo));
        Assert.Equal(protector.BlindIndex("A88776655"), passportProfile.PassportNoBlindIndex);

        // 3. Both IC and Passport -> both encrypted & blind-indexed, DOB auto-detected
        var bothCreated = await creation.CreateAsync(
            ValidEmployeeInput(s, "Dual Id Worker", "950420-08-3344", "B11223344", null),
            default);
        var bothProfile = await db.EmployeePersonalProfiles.AsNoTracking().SingleAsync(p => p.EmployeeId == bothCreated.EmployeeId);
        Assert.Equal(new DateOnly(1995, 4, 20), bothProfile.DateOfBirth);
        Assert.NotNull(bothProfile.EncryptedNricOrPassport);
        Assert.Equal("B11223344", protector.DecryptForAuthorizedView(bothProfile.EncryptedPassportNo));

        // 4. Neither IC nor Passport -> rejected
        await Assert.ThrowsAsync<EmployeeRuleException>(() =>
            creation.CreateAsync(ValidEmployeeInput(s, "Missing Id Worker", null, "   ", new DateOnly(1990, 1, 1)), default));

        // 5. Duplicate detection on Passport and IC + acknowledgement token binding
        var dupPassportEx = await Assert.ThrowsAsync<DuplicateIdentityException>(() =>
            creation.CreateAsync(ValidEmployeeInput(s, "Dup Passport", null, "a88776655", new DateOnly(1988, 7, 10)), default));
        Assert.True(creation.IsAcknowledgementForIdentity(dupPassportEx.AcknowledgementToken, null, "A88776655"));
        Assert.False(creation.IsAcknowledgementForIdentity(dupPassportEx.AcknowledgementToken, null, "A99999999"));
        Assert.False(creation.IsAcknowledgementForIdentity(dupPassportEx.AcknowledgementToken, "900101-14-9999", "A88776655"));

        var dupIcEx = await Assert.ThrowsAsync<DuplicateIdentityException>(() =>
            creation.CreateAsync(ValidEmployeeInput(s, "Dup Ic", "920315-14-1234", null, null), default));
        Assert.True(creation.IsAcknowledgementForIdentity(dupIcEx.AcknowledgementToken, "920315-14-1234", null));
        Assert.False(creation.IsAcknowledgementForIdentity(dupIcEx.AcknowledgementToken, "920315-14-1234", "EXTRA123"));

        // 6. Legacy row storing passport inside EncryptedNricOrPassport is still caught when entered in PassportNumber
        var legacyEmp = new Employee
        {
            CompanyId = s.CompanyId,
            EmployeeNo = "LEG" + Guid.NewGuid().ToString("N")[..6],
            FullName = "Legacy Passport Employee",
            BranchId = s.BranchId,
            PositionId = s.PositionId,
            DepartmentId = s.DepartmentId,
            JobGradeId = s.JobGradeId,
            IsActive = true,
            DateOfJoining = new DateOnly(2020, 1, 1),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Employees.Add(legacyEmp);
        await db.SaveChangesAsync();
        db.EmployeePersonalProfiles.Add(new EmployeePersonalProfile
        {
            EmployeeId = legacyEmp.Id,
            EncryptedNricOrPassport = protector.Encrypt("LEGACY998877"),
            NricOrPassportBlindIndex = protector.BlindIndex("LEGACY998877"),
            DateOfBirth = new DateOnly(1985, 5, 5),
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<DuplicateIdentityException>(() =>
            creation.CreateAsync(ValidEmployeeInput(s, "Matches Legacy", null, "LEGACY998877", new DateOnly(1985, 5, 5)), default));
    }

    [Fact]
    public void RecruitmentPublicValidation_ValidatesSplitIdentityAndAutoDetectsBirthdate()
    {
        static RecruitmentInput BaseInput() => new()
        {
            FullName = "Candidate Name",
            PersonalEmail = "cand@ic-test.invalid",
            MobileNo = "0123456789",
            Address = "10 Jalan Uji",
            BankId = 1,
            BankAccountNumber = "1234567890",
            BankAccountHolderName = "Candidate Name",
            InformationDeclaration = true,
            DataConsent = true,
            EmergencyContacts = [new() { ContactName = "Kin", RelationshipId = 1, ContactNo = "0198887766" }],
            TechnicalRatings = new() { Programming = 5, DatabaseProgramming = 5, MobileAppProgramming = 5, CrystalReportDesign = 5, OvertimeTolerance = 5 }
        };

        // Neither IC nor Passport on FillUp
        var fillMissing = BaseInput();
        fillMissing.DateOfBirth = new DateOnly(1994, 1, 1);
        var stateMissing = new ModelStateDictionary();
        RecruitmentPublicValidation.ValidateFillUpSubmission(fillMissing, null, stateMissing);
        Assert.True(stateMissing.ContainsKey("Input.IdentityNumber"));

        // Passport-only on FillUp passes identity check
        var fillPassport = BaseInput();
        fillPassport.PassportNumber = "P12345678";
        fillPassport.DateOfBirth = new DateOnly(1994, 1, 1);
        var statePassport = new ModelStateDictionary();
        RecruitmentPublicValidation.ValidateFillUpSubmission(fillPassport, null, statePassport);
        Assert.False(statePassport.ContainsKey("Input.IdentityNumber"));
        Assert.False(statePassport.ContainsKey("Input.PassportNumber"));

        // IC-only with blank DOB & Age auto-populates both on FillUp
        var fillAuto = BaseInput();
        fillAuto.IdentityNumber = "930708-14-1234";
        var stateAuto = new ModelStateDictionary();
        RecruitmentPublicValidation.ValidateFillUpSubmission(fillAuto, null, stateAuto);
        Assert.Equal(new DateOnly(1993, 7, 8), fillAuto.DateOfBirth);
        Assert.Equal(MalaysianNricParser.CalculateAge(new DateOnly(1993, 7, 8), DateOnly.FromDateTime(DateTime.UtcNow)), fillAuto.Age);
        Assert.False(stateAuto.ContainsKey("Input.DateOfBirth"));

        // PreHire neither -> error; PreHire IC-only + dependant IC auto-populates both DOBs
        var preMissing = BaseInput();
        preMissing.DateOfBirth = new DateOnly(1991, 2, 14);
        var preMissingState = new ModelStateDictionary();
        RecruitmentPublicValidation.ValidatePreHireSubmission(preMissing, null, preMissingState);
        Assert.True(preMissingState.ContainsKey("Input.IdentityNumber"));

        var preAuto = BaseInput();
        preAuto.IdentityNumber = "910214-10-4455";
        preAuto.Dependants = [new() { FullName = "Dep Child", RelationshipId = 1, IcOrPassport = "101112-10-2233", DateOfBirth = null }];
        var preAutoState = new ModelStateDictionary();
        RecruitmentPublicValidation.ValidatePreHireSubmission(preAuto, null, preAutoState);
        Assert.Equal(new DateOnly(1991, 2, 14), preAuto.DateOfBirth);
        Assert.Equal(new DateOnly(2010, 11, 12), preAuto.Dependants[0].DateOfBirth);
        Assert.False(preAutoState.ContainsKey("Input.Dependants[0].DateOfBirth"));
    }

    [Fact]
    public async Task RecruitmentService_FillUpAutoDetectsDobAndPassportOnlyCandidateConvertsWithPassportColumns()
    {
        await using var db = fixture.NewContext();
        var s = await SeedAsync(db);
        var (protector, _, recruitment) = Services(db, s);

        var vacancy = new JobVacancy
        {
            CompanyId = s.CompanyId,
            PositionId = s.PositionId,
            VacancyCode = $"VAC-IC-{Guid.NewGuid():N}",
            Title = "Engineer",
            Openings = 5,
            StatusId = s.Ref["VACANCY_STATUS:OPEN"],
            EmploymentTypeId = s.Ref["EMPLOYMENT_TYPE:PERMANENT"],
            OpeningDate = DateOnly.FromDateTime(DateTime.UtcNow),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(vacancy);
        await db.SaveChangesAsync();

        async Task<(JobApplication App, string Token)> CreateShortlistedAndInviteAsync(string email)
        {
            var app = new JobApplication
            {
                VacancyId = vacancy.Id,
                AppliedCompanyId = s.CompanyId,
                AppliedPositionId = s.PositionId,
                ApplicationNo = $"APP-{Guid.NewGuid():N}",
                StatusId = s.Ref["APPLICATION_STATUS:SHORTLISTED"],
                AvailabilityDate = new DateOnly(2026, 8, 1),
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.Add(app);
            await db.SaveChangesAsync();
            db.Add(new ApplicantPersonalDetail
            {
                ApplicationId = app.Id,
                FullName = "FillUp Candidate",
                PersonalEmail = email,
                MobileNo = "0123456789",
                Address = "12 Jalan Uji",
                CreatedAt = DateTimeOffset.UtcNow
            });
            db.Add(new ApplicantDeclaration
            {
                ApplicationId = app.Id,
                DataConsent = true,
                PrivacyNoticeVersion = "RECRUITMENT_V1",
                SubmittedAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow
            });
            db.Add(new ApplicantDocument
            {
                ApplicationId = app.Id,
                FileObjectKey = "cv.pdf",
                Metadata = "{\"kind\":\"CV\"}",
                UploadedAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();

            var appVersion = Convert.ToBase64String(app.RowVersion);
            await recruitment.InviteFillUpAsync(app.Id, appVersion, default);
            var row = await db.Set<RecruitmentEmail>().AsNoTracking()
                .Where(e => e.ApplicationId == app.Id && e.TemplateCode == "FILLUP")
                .OrderByDescending(e => e.Id)
                .FirstAsync();
            var mail = JsonSerializer.Deserialize<RecruitmentMail>(_protection.CreateProtector("Recruitment.Email.v1").Unprotect(row.Payload))!;
            var token = Regex.Match(mail.Body, @"token=([A-Za-z0-9_-]+)").Groups[1].Value;
            return (app, token);
        }

        // 1. IC-only FillUp with null DOB/Age -> server auto-populates both on save
        var (appIc, tokenIc) = await CreateShortlistedAndInviteAsync($"ic.{Guid.NewGuid():N}@cand.invalid");
        var viewIc = await recruitment.CandidateViewAsync(tokenIc, _protection, default);
        var postedIc = new RecruitmentInput
        {
            RowVersion = viewIc.Input.RowVersion,
            FullName = "IC Candidate",
            PersonalEmail = $"ic2.{Guid.NewGuid():N}@cand.invalid",
            MobileNo = "0123456789",
            Address = "12 Jalan Uji",
            IdentityNumber = "940925-14-5678",
            DateOfBirth = null,
            Age = null,
            BankId = s.Ref["BANK:MAYBANK"],
            BankAccountNumber = "1234567890",
            EmergencyContacts = [new() { ContactName = "Kin", RelationshipId = s.Ref["RELATIONSHIP:SPOUSE"], ContactNo = "0198887766" }],
            TechnicalRatings = new() { Programming = 7, DatabaseProgramming = 7, MobileAppProgramming = 7, CrystalReportDesign = 7, OvertimeTolerance = 7 },
            InformationDeclaration = true,
            DataConsent = true
        };
        await recruitment.SubmitCandidateAsync(tokenIc, postedIc, "submit", _protection, "127.0.0.1", default);

        var savedIcPersonal = await db.Set<ApplicantPersonalDetail>().AsNoTracking().SingleAsync(p => p.ApplicationId == appIc.Id);
        Assert.Equal(new DateOnly(1994, 9, 25), savedIcPersonal.DateOfBirth);
        var savedSubmission = await db.Set<ApplicantFillUpSubmission>().AsNoTracking().SingleAsync(x => x.ApplicationId == appIc.Id);
        var snapshot = JsonSerializer.Deserialize<RecruitmentInput>(_protection.CreateProtector("Recruitment.FillUpSubmission.v1").Unprotect(savedSubmission.ProtectedPayload))!;
        Assert.Equal(MalaysianNricParser.CalculateAge(new DateOnly(1994, 9, 25), DateOnly.FromDateTime(DateTime.UtcNow)), snapshot.Age);

        // 2. Passport-only FillUp -> conversion readiness passes -> ConvertAsync populates Passport columns on EmployeePersonalProfile
        var (appPass, tokenPass) = await CreateShortlistedAndInviteAsync($"pass.{Guid.NewGuid():N}@cand.invalid");
        var viewPass = await recruitment.CandidateViewAsync(tokenPass, _protection, default);
        var postedPass = new RecruitmentInput
        {
            RowVersion = viewPass.Input.RowVersion,
            FullName = "Passport Candidate",
            PersonalEmail = $"pass2.{Guid.NewGuid():N}@cand.invalid",
            MobileNo = "0123456789",
            Address = "99 Jalan Uji",
            IdentityNumber = null,
            PassportNumber = "P55667788",
            DateOfBirth = new DateOnly(1991, 5, 1),
            BankId = s.Ref["BANK:MAYBANK"],
            BankAccountNumber = "5555666677",
            EmergencyContacts = [new() { ContactName = "Kin Pass", RelationshipId = s.Ref["RELATIONSHIP:SPOUSE"], ContactNo = "0197776655" }],
            TechnicalRatings = new() { Programming = 8, DatabaseProgramming = 8, MobileAppProgramming = 8, CrystalReportDesign = 8, OvertimeTolerance = 8 },
            InformationDeclaration = true,
            DataConsent = true
        };
        await recruitment.SubmitCandidateAsync(tokenPass, postedPass, "submit", _protection, "127.0.0.1", default);

        Assert.Contains(appPass.Id, await RecruitmentConversionReadiness.ReadyApplicationIds(db).ToListAsync());

        var appPassEntity = await db.Set<JobApplication>().SingleAsync(a => a.Id == appPass.Id);
        appPassEntity.StatusId = s.Ref["APPLICATION_STATUS:OFFER"];
        var offer = new JobOffer
        {
            ApplicationId = appPass.Id,
            StatusId = s.Ref["OFFER_STATUS:ACCEPTED"],
            AcceptedAt = DateTimeOffset.UtcNow,
            PositionId = s.PositionId,
            ProposedStartDate = new DateOnly(2026, 9, 1),
            BasicSalary = 6000m,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(offer);
        await db.SaveChangesAsync();

        var converted = await recruitment.ConvertAsync(new RecruitmentInput
        {
            Id = offer.Id,
            RowVersion = Convert.ToBase64String(offer.RowVersion),
            LoginEmail = $"converted.{Guid.NewGuid():N}@ic-test.invalid",
            BranchId = s.BranchId,
            SuperiorId = s.UserId,
            UserGroupId = s.RoleId
        }, default);

        var convertedProfile = await db.EmployeePersonalProfiles.AsNoTracking().SingleAsync(p => p.EmployeeId == converted.EmployeeId);
        Assert.Null(convertedProfile.EncryptedNricOrPassport);
        Assert.Null(convertedProfile.NricOrPassportBlindIndex);
        Assert.Equal("P55667788", protector.DecryptForAuthorizedView(convertedProfile.EncryptedPassportNo));
        Assert.Equal(protector.BlindIndex("P55667788"), convertedProfile.PassportNoBlindIndex);
    }

    [Fact]
    public async Task EaStatementService_MapsSplitIcPassportAndLegacyPassportFallback()
    {
        await using var db = fixture.NewContext();
        var s = await SeedAsync(db);
        var (protector, _, _) = Services(db, s);
        var now = DateTimeOffset.UtcNow;

        Employee MakeEmp(string tag) => new()
        {
            CompanyId = s.CompanyId,
            EmployeeNo = tag,
            FullName = "EA Employee " + tag,
            BranchId = s.BranchId,
            DepartmentId = s.DepartmentId,
            PositionId = s.PositionId,
            JobGradeId = s.JobGradeId,
            IsActive = true,
            DateOfJoining = new DateOnly(2025, 1, 1),
            CreatedAt = now
        };

        var eBoth = MakeEmp("EA1-" + Guid.NewGuid().ToString("N")[..6]);
        var ePass = MakeEmp("EA2-" + Guid.NewGuid().ToString("N")[..6]);
        var eLegacy = MakeEmp("EA3-" + Guid.NewGuid().ToString("N")[..6]);
        db.Employees.AddRange(eBoth, ePass, eLegacy);
        await db.SaveChangesAsync();

        db.EmployeePersonalProfiles.AddRange(
            new EmployeePersonalProfile
            {
                EmployeeId = eBoth.Id,
                EncryptedNricOrPassport = protector.Encrypt("900101141234"),
                EncryptedPassportNo = protector.Encrypt("M12345678"),
                DateOfBirth = new DateOnly(1990, 1, 1),
                CreatedAt = now
            },
            new EmployeePersonalProfile
            {
                EmployeeId = ePass.Id,
                EncryptedNricOrPassport = null,
                EncryptedPassportNo = protector.Encrypt("A88887777"),
                DateOfBirth = new DateOnly(1989, 2, 2),
                CreatedAt = now
            },
            new EmployeePersonalProfile
            {
                EmployeeId = eLegacy.Id,
                EncryptedNricOrPassport = protector.Encrypt("B99998888"),
                EncryptedPassportNo = null,
                DateOfBirth = new DateOnly(1987, 3, 3),
                CreatedAt = now
            });

        var run = new PayrollRun
        {
            CompanyId = s.CompanyId,
            PayPeriod = "2026-03",
            PayDate = new DateTime(2026, 3, 28),
            Status = "Approved",
            CreatedAt = now.DateTime
        };
        db.PayrollRuns.Add(run);
        await db.SaveChangesAsync();

        db.PayrollItems.AddRange(
            new PayrollItem { PayrollRunId = run.PayrollRunID, EmployeeId = eBoth.Id, EmployeeName = eBoth.FullName!, EmployeeNumber = eBoth.EmployeeNo!, BasicSalary = 5000m, GrossSalary = 5000m, NetSalary = 4500m },
            new PayrollItem { PayrollRunId = run.PayrollRunID, EmployeeId = ePass.Id, EmployeeName = ePass.FullName!, EmployeeNumber = ePass.EmployeeNo!, BasicSalary = 5000m, GrossSalary = 5000m, NetSalary = 4500m },
            new PayrollItem { PayrollRunId = run.PayrollRunID, EmployeeId = eLegacy.Id, EmployeeName = eLegacy.FullName!, EmployeeNumber = eLegacy.EmployeeNo!, BasicSalary = 5000m, GrossSalary = 5000m, NetSalary = 4500m });
        await db.SaveChangesAsync();

        var service = new EaStatementService(db, protector);
        var result = await service.GenerateAsync(s.CompanyId, 2026, "tester", default);
        Assert.Equal(3, result.Created);

        var statements = await db.Set<EaStatement>().AsNoTracking()
            .Where(x => x.CompanyId == s.CompanyId && x.TaxYear == 2026)
            .ToDictionaryAsync(x => x.EmployeeId);

        Assert.Equal("900101141234", protector.DecryptForAuthorizedView(statements[eBoth.Id].EncIcNo));
        Assert.Equal("M12345678", protector.DecryptForAuthorizedView(statements[eBoth.Id].EncPassportNo));

        Assert.True(statements[ePass.Id].EncIcNo == null || statements[ePass.Id].EncIcNo!.Length == 0);
        Assert.Equal("A88887777", protector.DecryptForAuthorizedView(statements[ePass.Id].EncPassportNo));

        Assert.True(statements[eLegacy.Id].EncIcNo == null || statements[eLegacy.Id].EncIcNo!.Length == 0);
        Assert.Equal("B99998888", protector.DecryptForAuthorizedView(statements[eLegacy.Id].EncPassportNo));
    }
}

public sealed partial class IcPassportMigrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static async Task ExecuteSqlBatchesAsync(HrmsDbContext db, string relativePath)
    {
        var fullPath = Path.Combine(ModuleAuditNavigationMigrationTests.Root(), relativePath);
        var sql = await File.ReadAllTextAsync(fullPath);
        var batches = GoSeparator().Split(sql);
        foreach (var batch in batches)
        {
            if (string.IsNullOrWhiteSpace(batch)) continue;
#pragma warning disable EF1002
            await db.Database.ExecuteSqlRawAsync(batch);
#pragma warning restore EF1002
        }
    }

    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex GoSeparator();

    [Fact]
    public async Task SplitIcAndPassport_Migration_IsIdempotent_AndPassesVerification()
    {
        await using var db = fixture.NewContext();

        await db.Database.ExecuteSqlRawAsync("""
            IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.employee_personal_profiles') AND name = N'IX_employee_personal_profiles_passport_blind_index')
                DROP INDEX [IX_employee_personal_profiles_passport_blind_index] ON dbo.employee_personal_profiles;
            IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.applicant_personal_details') AND name = N'IX_applicant_personal_details_passport_blind_index')
                DROP INDEX [IX_applicant_personal_details_passport_blind_index] ON dbo.applicant_personal_details;
            IF COL_LENGTH(N'dbo.employee_personal_profiles', N'encrypted_passport_no') IS NOT NULL
                ALTER TABLE dbo.employee_personal_profiles DROP COLUMN encrypted_passport_no;
            IF COL_LENGTH(N'dbo.employee_personal_profiles', N'passport_no_blind_index') IS NOT NULL
                ALTER TABLE dbo.employee_personal_profiles DROP COLUMN passport_no_blind_index;
            IF COL_LENGTH(N'dbo.applicant_personal_details', N'encrypted_passport_no') IS NOT NULL
                ALTER TABLE dbo.applicant_personal_details DROP COLUMN encrypted_passport_no;
            IF COL_LENGTH(N'dbo.applicant_personal_details', N'passport_no_blind_index') IS NOT NULL
                ALTER TABLE dbo.applicant_personal_details DROP COLUMN passport_no_blind_index;
            """);

        await ExecuteSqlBatchesAsync(db, "Database/221_SplitIcAndPassport.sql");
        await ExecuteSqlBatchesAsync(db, "Database/222_VerifySplitIcAndPassport.sql");

        // Re-running migration and verification proves idempotency.
        await ExecuteSqlBatchesAsync(db, "Database/221_SplitIcAndPassport.sql");
        await ExecuteSqlBatchesAsync(db, "Database/222_VerifySplitIcAndPassport.sql");
    }
}
