using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class EmployeeFieldValidationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static int _sequenceCounter;

    [Theory]
    [InlineData("ahmad bin ali", "AHMAD BIN ALI")]
    [InlineData("ravi a/l muthu", "RAVI A/L MUTHU")]
    [InlineData("devi a/p subramaniam", "DEVI A/P SUBRAMANIAM")]
    [InlineData("tan mei@mei ling", "TAN MEI@MEI LING")]
    [InlineData("md.  nurul   huda", "MD. NURUL HUDA")]
    [InlineData("sean o'connor-s/o patrick", "SEAN O'CONNOR-S/O PATRICK")]
    [InlineData("siti nur d/o rahman", "SITI NUR D/O RAHMAN")]
    public void PersonName_accepts_Malaysian_conventions_and_normalizes_to_uppercase(string raw, string expected)
    {
        Assert.Equal(expected, EmployeeFieldValidation.NormalizeUpper(raw));
        Assert.True(EmployeeFieldValidation.IsValidPersonName(raw));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ahmad 123")]
    [InlineData("John2")]
    [InlineData("Ali!")]
    [InlineData("A")]
    [InlineData("-Invalid")]
    public void PersonName_rejects_digits_single_character_or_invalid_symbols(string raw)
    {
        Assert.False(EmployeeFieldValidation.IsValidPersonName(raw));
    }

    [Theory]
    [InlineData("900101141234", "900101-14-1234", true)]
    [InlineData(" 900101-14-1234 ", "900101-14-1234", true)]
    [InlineData("000229101234", "000229-10-1234", true)]
    [InlineData("991301141234", "991301-14-1234", false)]
    [InlineData("90010114123", "90010114123", false)]
    [InlineData("900101-14-ABCD", "900101-14-ABCD", false)]
    public void MalaysianNric_normalizes_hyphenation_and_validates_calendar_dob(string raw, string expectedNormalized, bool valid)
    {
        Assert.Equal(expectedNormalized, EmployeeFieldValidation.NormalizeNric(raw));
        Assert.Equal(valid, EmployeeFieldValidation.IsValidMalaysianNric(raw, Today));
    }

    [Theory]
    [InlineData("a 12345678", "A12345678", true)]
    [InlineData("pass998877", "PASS998877", true)]
    [InlineData("12345", "12345", false)]
    [InlineData("a123-4567", "A123-4567", false)]
    public void Passport_normalizes_uppercase_compact_and_validates_length_6_to_20(string raw, string expectedNormalized, bool valid)
    {
        Assert.Equal(expectedNormalized, EmployeeFieldValidation.NormalizePassport(raw));
        Assert.Equal(valid, EmployeeFieldValidation.IsValidPassport(raw));
    }

    [Theory]
    [InlineData("900101141234", "900101-14-1234", true)]
    [InlineData("a 1234567", "A1234567", true)]
    [InlineData("123", "123", false)]
    public void DependantIdentity_supports_MalaysianNric_or_Passport(string raw, string expectedNormalized, bool valid)
    {
        Assert.Equal(expectedNormalized, EmployeeFieldValidation.NormalizeDependantIdentity(raw, Today));
        Assert.Equal(valid, EmployeeFieldValidation.IsValidDependantIdentity(raw, Today));
    }

    [Theory]
    [InlineData("1234567", "1234567", true)]
    [InlineData("1234-56789", "123456789", true)]
    [InlineData("123456", "123456", false)]
    [InlineData("epf-12345", "EPF12345", false)]
    [InlineData("1234567890", "1234567890", false)]
    public void Epf_validates_7_to_9_digits(string raw, string expectedNormalized, bool valid)
    {
        Assert.Equal(expectedNormalized, EmployeeFieldValidation.NormalizeEpf(raw));
        Assert.Equal(valid, EmployeeFieldValidation.IsValidEpf(raw));
    }

    [Theory]
    [InlineData("900101141234", "900101-14-1234", true)]
    [InlineData("fw-90123456", "FW90123456", true)]
    [InlineData("12345", "12345", false)]
    [InlineData("fw@901234", "FW@901234", false)]
    public void Socso_supports_12_digit_NRIC_or_foreign_alphanumeric_8_to_15(string raw, string expectedNormalized, bool valid)
    {
        Assert.Equal(expectedNormalized, EmployeeFieldValidation.NormalizeSocso(raw, Today));
        Assert.Equal(valid, EmployeeFieldValidation.IsValidSocso(raw, Today));
    }

    [Theory]
    [InlineData("ig 1234567890", "IG1234567890", true)]
    [InlineData("sg123456789012", "SG123456789012", true)]
    [InlineData("og-12345678901", "OG12345678901", true)]
    [InlineData("xg1234567890", "XG1234567890", false)]
    [InlineData("ig123456", "IG123456", false)]
    public void IncomeTaxTin_requires_IG_SG_OG_plus_10_to_12_digits(string raw, string expectedNormalized, bool valid)
    {
        Assert.Equal(expectedNormalized, EmployeeFieldValidation.NormalizeIncomeTaxTin(raw));
        Assert.Equal(valid, EmployeeFieldValidation.IsValidIncomeTaxTin(raw));
    }

    [Theory]
    [InlineData("1234 5678-9012", "123456789012", true)]
    [InlineData("12345678", "12345678", true)]
    [InlineData("1234567", "", false)]
    [InlineData("1234-ABCD", "", false)]
    public void BankAccount_validates_8_to_20_digits(string raw, string expectedDigits, bool valid)
    {
        var ok = EmployeeFieldValidation.IsValidBankAccount(raw, out var digits);
        Assert.Equal(valid, ok);
        if (valid)
            Assert.Equal(expectedDigits, digits);
    }

    [Theory]
    [InlineData("+60 12-345 6789", true)]
    [InlineData("012-3456789", true)]
    [InlineData("+65 9123 4567", true)]
    [InlineData("123456", false)]
    [InlineData("012-ABC-1234", false)]
    public void Phone_validates_8_to_15_digits_local_or_international(string raw, bool valid)
    {
        Assert.Equal(valid, EmployeeFieldValidation.IsValidPhone(raw));
    }

    [Theory]
    [InlineData("50450", "Malaysia", true)]
    [InlineData("50450", null, true)]
    [InlineData("5045", "Malaysia", false)]
    [InlineData("SW1A 1AA", "United Kingdom", true)]
    [InlineData("S1", "Singapore", false)]
    public void Postcode_enforces_5_digits_for_Malaysia_and_allows_international_postcodes(string postcode, string? country, bool valid)
    {
        Assert.Equal(valid, EmployeeFieldValidation.IsValidPostcode(postcode, country));
    }

    [Fact]
    public void Email_normalizes_to_lowercase_never_uppercase()
    {
        Assert.Equal("ahmad.ali@example.com", EmployeeFieldValidation.NormalizeEmail("  Ahmad.Ali@Example.COM "));
        Assert.True(EmployeeFieldValidation.IsValidEmail("Ahmad.Ali@Example.COM"));
        Assert.False(EmployeeFieldValidation.IsValidEmail("not-an-email"));
    }

    [Fact]
    public void RecruitmentPublicValidation_normalizes_uppercase_keeps_emails_lowercase_keeps_fixed_languages_and_free_text()
    {
        var input = new RecruitmentInput
        {
            FullName = "ravi a/l muthu",
            PreferredName = "ravi",
            PersonalEmail = "RAVI.MUTHU@Example.COM",
            MobileNo = "012-3456789",
            HomePhone = "03-77889900",
            IdentityNumber = "900101141234",
            PassportNumber = "a 99887766",
            DateOfBirth = new DateOnly(1990, 1, 1),
            Address = "no 12, jalan ampang",
            AddressCity = "kuala lumpur",
            AddressPostcode = "50450",
            AddressState = "wp kuala lumpur",
            AddressCountry = "malaysia",
            EpfNo = "1234-5678",
            SocsoNo = "900101141234",
            IncomeTaxNo = "ig 12345678900",
            BankId = 1,
            BankAccountNumber = "1234-5678-9012",
            BankAccountHolderName = "ravi a/l muthu",
            CoverNote = "Mixed Case Cover Note Must Stay Untouched.",
            Health = new CandidateHealthInput { MajorIllnessDetails = "Mixed Case Health Note." },
            LanguagesProficiency =
            [
                new CandidateLanguageProficiencyInput { Language = "Bahasa Malaysia", WrittenRating = 4, SpokenRating = 4 },
                new CandidateLanguageProficiencyInput { Language = "English Language", WrittenRating = 5, SpokenRating = 5 },
                new CandidateLanguageProficiencyInput { Language = "mandarin", WrittenRating = 3, SpokenRating = 3 }
            ],
            Employment =
            [
                new EmploymentInput { CompanyName = "acme sdn bhd", Position = "software engineer", ReasonForLeaving = "Career Progression" }
            ],
            EmergencyContacts =
            [
                new EmergencyContactInput { ContactName = "devi a/p subramaniam", RelationshipId = 1, ContactNo = "019-8765432", Email = "DEVI@Example.COM" }
            ],
            Dependants =
            [
                new DependantInput { FullName = "kumar s/o ravi", RelationshipId = 1, DateOfBirth = new DateOnly(2015, 5, 5), IcOrPassport = "150505141234" }
            ],
            TechnicalRatings = new TechnicalRatingsInput { Programming = 8, DatabaseProgramming = 8, MobileAppProgramming = 7, CrystalReportDesign = 6, OvertimeTolerance = 8 },
            InformationDeclaration = true,
            DataConsent = true
        };

        var state = new ModelStateDictionary();
        RecruitmentPublicValidation.ValidateFillUpSubmission(input, null, state);

        Assert.True(state.IsValid);
        Assert.Equal("RAVI A/L MUTHU", input.FullName);
        Assert.Equal("RAVI", input.PreferredName);
        Assert.Equal("ravi.muthu@example.com", input.PersonalEmail);
        Assert.Equal("900101-14-1234", input.IdentityNumber);
        Assert.Equal("A99887766", input.PassportNumber);
        Assert.Equal("NO 12, JALAN AMPANG", input.Address);
        Assert.Equal("12345678", input.EpfNo);
        Assert.Equal("900101-14-1234", input.SocsoNo);
        Assert.Equal("IG12345678900", input.IncomeTaxNo);
        Assert.Equal("RAVI A/L MUTHU", input.BankAccountHolderName);
        Assert.Equal("DEVI A/P SUBRAMANIAM", input.EmergencyContacts[0].ContactName);
        Assert.Equal("devi@example.com", input.EmergencyContacts[0].Email);
        Assert.Equal("KUMAR S/O RAVI", input.Dependants[0].FullName);
        Assert.Equal("150505-14-1234", input.Dependants[0].IcOrPassport);
        Assert.Equal("Bahasa Malaysia", input.LanguagesProficiency[0].Language);
        Assert.Equal("English Language", input.LanguagesProficiency[1].Language);
        Assert.Equal("MANDARIN", input.LanguagesProficiency[2].Language);
        Assert.Equal("Mixed Case Cover Note Must Stay Untouched.", input.CoverNote);
        Assert.Equal("Mixed Case Health Note.", input.Health.MajorIllnessDetails);
        Assert.Equal("Career Progression", input.Employment[0].ReasonForLeaving);
    }

    [Fact]
    public void RecruitmentPublicValidation_rejects_invalid_Malaysian_fields()
    {
        var input = new RecruitmentInput
        {
            FullName = "User 99",
            PersonalEmail = "bad@example.com",
            MobileNo = "1234",
            IdentityNumber = "991399-14-1234",
            DateOfBirth = new DateOnly(1990, 1, 1),
            Address = "jalan ampang",
            AddressPostcode = "504",
            AddressCountry = "Malaysia",
            EpfNo = "EPF99",
            SocsoNo = "BAD!",
            IncomeTaxNo = "XX123",
            BankId = 1,
            BankAccountNumber = "1234",
            BankAccountHolderName = "Holder 1",
            EmergencyContacts = [new() { ContactName = "Contact 1", ContactNo = "123", RelationshipId = 1 }],
            Dependants = [new() { FullName = "Kid 2", IcOrPassport = "123" }],
            TechnicalRatings = new() { Programming = 8, DatabaseProgramming = 8, MobileAppProgramming = 8, CrystalReportDesign = 8, OvertimeTolerance = 8 },
            InformationDeclaration = true,
            DataConsent = true
        };

        var state = new ModelStateDictionary();
        RecruitmentPublicValidation.ValidatePreHireSubmission(input, null, state);

        Assert.False(state.IsValid);
        Assert.True(state.ContainsKey("Input.FullName"));
        Assert.True(state.ContainsKey("Input.MobileNo"));
        Assert.True(state.ContainsKey("Input.AddressPostcode"));
        Assert.True(state.ContainsKey("Input.IdentityNumber"));
        Assert.True(state.ContainsKey("Input.EpfNo"));
        Assert.True(state.ContainsKey("Input.SocsoNo"));
        Assert.True(state.ContainsKey("Input.IncomeTaxNo"));
        Assert.True(state.ContainsKey("Input.BankAccountNumber"));
        Assert.True(state.ContainsKey("Input.BankAccountHolderName"));
        Assert.True(state.ContainsKey("Input.EmergencyContacts[0].ContactName"));
        Assert.True(state.ContainsKey("Input.EmergencyContacts[0].ContactNo"));
        Assert.True(state.ContainsKey("Input.Dependants[0].FullName"));
        Assert.True(state.ContainsKey("Input.Dependants[0].IcOrPassport"));
    }

    [Fact]
    public async Task MyProfile_normalizes_uppercase_and_lowercase_email_and_rejects_invalid_fields()
    {
        await using var db = fixture.NewContext();
        var seed = await SeedProfileAsync(db);
        var protector = PersonalDataProtector.CreateForStandaloneVerifier(
            new EphemeralDataProtectionProvider(),
            new TestEnvironment());
        var nav = new TestProfileNav();

        var contactModel = CreateProfileModel(db, nav, seed, protector);
        var contactRes = await contactModel.OnPostSaveContactAsync(
            "employee",
            new MyProfileModel.ContactForm
            {
                PersonalEmail = "AHMAD.ALI@EXAMPLE.COM",
                MobileNumber = "012-3456789",
                HomePhone = "03-77889900",
                CurrentAddress = "no 5 jalan ampang",
                PermanentAddress = "no 8 jalan tuanku"
            },
            default);
        Assert.IsType<RedirectToPageResult>(contactRes);
        var savedContact = await db.EmployeeContactDetails.AsNoTracking().SingleAsync(c => c.EmployeeId == seed.Employee.Id);
        Assert.Equal("ahmad.ali@example.com", savedContact.PersonalEmail);
        Assert.Equal("NO 5 JALAN AMPANG", savedContact.CurrentAddress);
        Assert.Equal("NO 8 JALAN TUANKU", savedContact.PermanentAddress);

        var emergencyModel = CreateProfileModel(db, nav, seed, protector);
        Assert.IsType<RedirectToPageResult>(await emergencyModel.OnPostSaveEmergencyAsync(
            "employee",
            new MyProfileModel.EmergencyForm
            {
                ContactName = "siti a/p muthu",
                ContactNumber = "019-1112222",
                Email = "SITI@EXAMPLE.COM",
                IsPrimary = true
            },
            default));
        var savedEmergency = await db.EmployeeEmergencyContacts.AsNoTracking().SingleAsync(e => e.EmployeeId == seed.Employee.Id);
        Assert.Equal("SITI A/P MUTHU", savedEmergency.ContactName);
        Assert.Equal("siti@example.com", savedEmergency.Email);

        var invalidEmergencyModel = CreateProfileModel(db, nav, seed, protector);
        var badEmergency = await invalidEmergencyModel.OnPostSaveEmergencyAsync(
            "employee",
            new MyProfileModel.EmergencyForm { ContactName = "Bad 123", ContactNumber = "123", IsPrimary = false },
            default);
        Assert.IsType<PageResult>(badEmergency);
        Assert.False(invalidEmergencyModel.ModelState.IsValid);

        var invalidStatModel = CreateProfileModel(db, nav, seed, protector);
        var badStat = await invalidStatModel.OnPostSaveStatutoryAsync(
            "employee",
            new MyProfileModel.StatutoryForm { EpfNumber = "BAD", SocsoNumber = "BAD", IncomeTaxNumber = "BAD" },
            default);
        Assert.IsType<PageResult>(badStat);
        Assert.False(invalidStatModel.ModelState.IsValid);
    }

    [Fact]
    public async Task BulkImport_normalizes_rows_to_uppercase_keeps_emails_lowercase_and_blocks_invalid_rows()
    {
        await using var db = fixture.NewContext();
        var s = await SeedImportAsync(db);
        var http = new FixedContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, s.ActorId.ToString()),
                    new Claim(CompanyClaims.CompanyId, s.CompanyId.ToString()),
                    new Claim(ClaimTypes.Role, "HR_MANAGER")
                ], "Test"))
            }
        };
        var current = new CurrentCompanyContext(http);
        var audit = new HrmsAuditWriter(db, http);
        var parameters = new SystemParameterService(db, current);
        var time = new CompanyTimeService(db, current);
        var lifecycle = new EmployeeLifecycleService(db, audit, http, current, parameters, time);
        var nav = new TestImportNav();
        var groups = new UserGroupGrantService(db, nav, http);
        var protector = PersonalDataProtector.CreateForStandaloneVerifier(new EphemeralDataProtectionProvider(), new TestEnvironment());
        var creation = new EmployeeCreationService(db, lifecycle, audit, protector, parameters, SqlServerFixture.Hasher, groups);
        var reset = new PasswordResetService(db, SqlServerFixture.Hasher, Options.Create(new AuthenticationOptions()));
        var settings = new RecruitmentSettings(db, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Recruitment:PublicBaseUrl"] = "https://fictional.example.invalid" }).Build());
        var links = new PasswordLinkService(db, reset, new RecordingEmailSender(), settings, NullLogger<PasswordLinkService>.Instance);
        var service = new EmployeeImportService(db, new(nav), creation, lifecycle, groups, new EphemeralDataProtectionProvider(), http, audit, links);

        var validRow = Enumerable.Repeat("", EmployeeImportWorkbook.Headers.Length).ToArray();
        validRow[0] = "ahmad a/l muthu";
        validRow[1] = "ahmad";
        validRow[2] = "HQ";
        validRow[3] = "ENGINEER";
        validRow[4] = s.SupervisorNo;
        validRow[5] = "2026-10-01";
        validRow[6] = "FULL_TIME";
        validRow[7] = "PROBATION";
        validRow[8] = "2027-01-01";
        validRow[10] = "4000.00";
        validRow[11] = "92030414" + (1000 + (Interlocked.Increment(ref _sequenceCounter) % 8999)).ToString("D4");
        validRow[12] = "p 9876543";
        validRow[14] = "012-3456789";
        validRow[15] = "AHMAD.IMPORT@EXAMPLE.COM";
        validRow[16] = "no 10 jalan ampang";
        validRow[17] = "no 12 jalan tuanku";
        validRow[24] = "12345678";
        validRow[25] = "fw90123456";
        validRow[26] = "ig 12345678900";
        validRow[28] = s.BankCode;
        validRow[29] = "ahmad a/l muthu";
        validRow[30] = "1234-5678-9012";

        var batchId = await service.UploadAsync("valid.xlsx", new MemoryStream(EmployeeImportWorkbookTests.Book(validRow)), default);
        var preview = await service.PreviewAsync(batchId, default);
        Assert.True(preview.CanConfirm);
        var confirmResult = await service.ConfirmAsync(batchId, Convert.ToBase64String(preview.Batch.RowVersion), true, default);
        var empId = Assert.Single(confirmResult).EmployeeId;

        var emp = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == empId);
        Assert.Equal("AHMAD A/L MUTHU", emp.FullName);
        Assert.Equal("AHMAD", emp.PreferredName);

        var contact = await db.EmployeeContactDetails.AsNoTracking().SingleAsync(c => c.EmployeeId == empId);
        Assert.Equal("ahmad.import@example.com", contact.PersonalEmail);
        Assert.Equal("NO 10 JALAN AMPANG", contact.CurrentAddress);
        Assert.Equal("NO 12 JALAN TUANKU", contact.PermanentAddress);

        var statutory = await db.EmployeeStatutoryProfiles.AsNoTracking().SingleAsync(st => st.EmployeeId == empId);
        Assert.Equal("FW90123456", protector.DecryptForAuthorizedView(statutory.EncryptedSocsoNumber));
        Assert.Equal("IG12345678900", protector.DecryptForAuthorizedView(statutory.EncryptedIncomeTaxNumber));

        var badRow = (string[])validRow.Clone();
        badRow[0] = "Invalid 123";
        badRow[11] = "BADIC";
        badRow[24] = "EPF";
        var badBatch = await service.UploadAsync("bad.xlsx", new MemoryStream(EmployeeImportWorkbookTests.Book(badRow)), default);
        var badPreview = await service.PreviewAsync(badBatch, default);
        Assert.False(badPreview.CanConfirm);
        Assert.NotEmpty(badPreview.Rows[0].Errors);
    }

    private sealed record ProfileSeed(Company Company, Employee Employee, UserAccount User);
    private sealed record ImportSeed(long CompanyId, long ActorId, string SupervisorNo, string BankCode);

    private static async Task<ProfileSeed> SeedProfileAsync(HrmsDbContext db)
    {
        var code = "V" + Guid.NewGuid().ToString("N")[..7];
        var now = DateTimeOffset.UtcNow;
        var company = new Company { CompanyCode = code, CompanyName = code, IsActive = true, CreatedAt = now };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        var branch = new BranchSite { CompanyId = company.Id, SiteCode = code, SiteName = "Site", CreatedAt = now };
        var dept = new Department { CompanyId = company.Id, DepartmentCode = code, DepartmentName = "Dept", CreatedAt = now };
        var grade = new JobGrade { GradeCode = code, GradeName = "Grade", CreatedAt = now };
        db.AddRange(branch, dept, grade);
        await db.SaveChangesAsync();
        var position = new Position { CompanyId = company.Id, DepartmentId = dept.Id, PositionCode = code, PositionTitle = "Position", CreatedAt = now };
        db.Positions.Add(position);
        await db.SaveChangesAsync();
        var employee = new Employee
        {
            CompanyId = company.Id, BranchId = branch.Id, DepartmentId = dept.Id, PositionId = position.Id, JobGradeId = grade.Id,
            EmployeeNo = "E-" + code, FullName = "TEST EMPLOYEE", IsActive = true, DateOfJoining = Today, CreatedAt = now
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        var user = new UserAccount { EmployeeId = employee.Id, Email = $"{code}@example.test", PasswordHash = "x", IsActive = true, CreatedAt = now };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return new(company, employee, user);
    }

    private static async Task<ImportSeed> SeedImportAsync(HrmsDbContext db)
    {
        var key = Guid.NewGuid().ToString("N")[..10];
        var now = DateTimeOffset.UtcNow;
        var co = new Company { CompanyCode = "V" + key, CompanyName = "Val Co", Timezone = "Asia/Kuala_Lumpur", IsActive = true, CreatedAt = now };
        db.Add(co);
        await db.SaveChangesAsync();
        var site = new BranchSite { CompanyId = co.Id, SiteCode = "HQ", SiteName = "Main", IsActive = true, CreatedAt = now };
        var dep = new Department { CompanyId = co.Id, DepartmentCode = "D" + key, DepartmentName = "Team", IsActive = true, CreatedAt = now };
        var grade = new JobGrade { GradeCode = "G" + key, GradeName = "Grade", GradeLevel = 10, IsActive = true, CreatedAt = now };
        db.AddRange(site, dep, grade);
        await db.SaveChangesAsync();
        var position = new Position { CompanyId = co.Id, DepartmentId = dep.Id, JobGradeId = grade.Id, PositionCode = "ENGINEER", PositionTitle = "Engineer", IsActive = true, CreatedAt = now };
        db.Add(new CompanyJobGrade { CompanyId = co.Id, JobGradeId = grade.Id, IsActive = true, CreatedAt = now });
        db.Add(position);
        await db.SaveChangesAsync();
        var sup = new Employee { CompanyId = co.Id, EmployeeNo = key + "BOSS", FullName = "SUPERVISOR", BranchId = site.Id, PositionId = position.Id, DepartmentId = dep.Id, JobGradeId = grade.Id, IsActive = true, DateOfJoining = new(2020, 1, 1), CreatedAt = now };
        db.Add(sup);
        await db.SaveChangesAsync();
        var actor = new UserAccount { EmployeeId = sup.Id, Email = key + "@example.invalid", IsActive = true, PasswordHash = "unused", CreatedAt = now };
        db.Add(actor);
        await db.SaveChangesAsync();
        foreach (var (type, code) in new[] { ("EMPLOYMENT_TYPE", "FULL_TIME"), ("EMPLOYMENT_STATUS", "PROBATION"), ("EMPLOYMENT_STATUS", "CONFIRMED"), ("SALARY_TYPE", "MONTHLY"), ("BANK", "MBB_" + key) })
        {
            var rt = await db.ReferenceTypes.SingleOrDefaultAsync(x => x.TypeCode == type);
            if (rt == null) { rt = new() { TypeCode = type, Name = type, IsActive = true, CreatedAt = now }; db.Add(rt); await db.SaveChangesAsync(); }
            if (!await db.ReferenceValues.AnyAsync(x => x.ReferenceTypeId == rt.Id && x.ValueCode == code && x.CompanyId == null))
                db.Add(new ReferenceValue { ReferenceTypeId = rt.Id, ValueCode = code, ValueName = code, IsActive = true, CreatedAt = now });
        }
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.test_import_numbers','SO') IS NULL EXEC('CREATE SEQUENCE dbo.test_import_numbers AS bigint START WITH 1');
            IF OBJECT_ID('dbo.sp_next_hrms_business_number','P') IS NULL EXEC('CREATE PROCEDURE dbo.sp_next_hrms_business_number
                @counter_type varchar(50), @company_id bigint=NULL, @prefix varchar(30), @counter_year int=NULL,
                @position_abbreviation varchar(30)=NULL, @generated_number varchar(100) OUTPUT AS
                SET @generated_number=CONCAT(@prefix,''-TEST-'',NEXT VALUE FOR dbo.test_import_numbers)');
            """);
        return new(co.Id, actor.Id, sup.EmployeeNo!, "MBB_" + key);
    }

    private static MyProfileModel CreateProfileModel(HrmsDbContext db, INavigationPermissionService nav, ProfileSeed seed, PersonalDataProtector protector)
    {
        var http = new FixedContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, seed.User.Id.ToString()),
                    new Claim(ClaimTypes.Role, "EMPLOYEE"),
                    new Claim(CompanyClaims.CompanyId, seed.Company.Id.ToString()),
                    new Claim("employee_id", seed.Employee.Id.ToString())
                ], "test"))
            }
        };
        var company = new CurrentCompanyContext(http);
        return new(
            db, nav, new RoleDashboardResolver(new RoleDashboardCatalog()),
            new HrmsAuditWriter(db, http), new SystemParameterService(db, company),
            new TestEnvironment(), company, new CompanyTimeService(db, company), protector)
        {
            PageContext = new PageContext { HttpContext = http.HttpContext! }
        };
    }

    private sealed class FixedContext : IHttpContextAccessor { public HttpContext? HttpContext { get; set; } }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "val-tests-" + Guid.NewGuid());
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class TestProfileNav : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? code) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal u, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal u, CancellationToken ct = default) => Task.FromResult<RoleDashboardDefinition?>(new RoleDashboardCatalog().FindByRoleCode("EMPLOYEE"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal u, string? slug, CancellationToken ct = default) =>
            Task.FromResult<ModuleAccess?>(new(1, "TEST", "Test", slug ?? "my-profile", "Test", true, true, true, true, true, true, "SELF"));
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal u, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed class TestImportNav : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => ["SYSTEM_DEVELOPER", "SUPER_ADMIN"];
        public bool IsSystemRoleCode(string? code) => SystemRoleCodes.Contains(code ?? "");
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal u, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal u, CancellationToken ct = default) => Task.FromResult<RoleDashboardDefinition?>(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal u, string? slug, CancellationToken ct = default) =>
            Task.FromResult<ModuleAccess?>(new(1, "EMPLOYEE_LIST", "Employee List", slug ?? "employee-list", "Employee", true, false, false, false, false, false, DataScope: "COMPANY"));
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal u, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(new Dictionary<long, ModuleAccess>());
    }
}
