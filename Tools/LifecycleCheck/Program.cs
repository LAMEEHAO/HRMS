using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

var root = Path.GetFullPath(args.FirstOrDefault() ?? Directory.GetCurrentDirectory());
var config = new ConfigurationBuilder()
    .SetBasePath(root)
    .AddJsonFile("appsettings.json")
    .AddUserSecrets("hqhrms-local-development")
    .AddEnvironmentVariables()
    .Build();
await using var db = new HrmsDbContext(
    new DbContextOptionsBuilder<HrmsDbContext>()
        .UseSqlServer(config.GetConnectionString("HRMS"))
        .Options
);
if (args.Length > 1)
{
    await HttpChecks.Run(db, root, args[1]);
    return;
}
var testKeys = Directory.CreateTempSubdirectory("hrms-lifecycle-check-").FullName;
var env = new TestEnvironment { ContentRootPath = testKeys };
var actor = await db
    .UserRoles.Where(row =>
        row.User.IsActive
        && row.User.DeletedAt == null
        && (row.Role.RoleCode == "SYSTEM_DEVELOPER" || row.Role.RoleCode == "SUPER_ADMIN")
        && row.Role.IsActive
        && row.Role.DeletedAt == null
    )
    .Select(row => row.UserId)
    .FirstOrDefaultAsync();
if (actor == 0)
    actor = await db
        .Users.Where(u => u.IsActive && u.DeletedAt == null)
        .Select(u => u.Id)
        .FirstAsync();
var companyId = await db
    .Companies.Where(c => c.IsActive && c.DeletedAt == null)
    .Select(c => c.Id)
    .FirstAsync();
var http = new HttpContextAccessor
{
    HttpContext = new DefaultHttpContext
    {
        User = new ClaimsPrincipal(
            new ClaimsIdentity(
                new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, actor.ToString()),
                    new Claim("company_id", companyId.ToString()),
                },
                "test"
            )
        ),
    },
};
var company = new CurrentCompanyContext(http);
var parameters = new SystemParameterService(db, company);
await parameters.GetRuntimeValuesAsync();
var lifecycle = new EmployeeLifecycleService(
    db,
    new HrmsAuditWriter(db, http),
    http,
    company,
    parameters
);
var testDataProtection = DataProtectionProvider.Create(new DirectoryInfo(testKeys));
var protection = PersonalDataProtector.CreateForStandaloneVerifier(testDataProtection, env);

// A random, strong TEST onboarding default password, injected through in-memory configuration only.
// It is generated per run and never printed, logged or persisted.
var testDefaultPassword =
    "Rb-"
    + Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12))
    + "aA1!";
var onboarding = new OnboardingPasswordProvider(
    new ConfigurationBuilder()
        .AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                [OnboardingPasswordProvider.ConfigurationKey] = testDefaultPassword,
            }
        )
        .Build()
);
var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<UserAccount>();
var topNavigation = new NavigationPermissionService(
    db,
    new RoleDashboardCatalog(),
    new Microsoft.Extensions.Caching.Memory.MemoryCache(
        new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()
    ),
    new NavigationCacheSignal(),
    Microsoft.Extensions.Options.Options.Create(
        new HrmsLogin.Options.NavigationOptions { DatabaseDriven = true, CacheSeconds = 0 }
    ),
    Microsoft.Extensions.Logging.Abstractions.NullLogger<NavigationPermissionService>.Instance
);
var creation = new EmployeeCreationService(
    db,
    lifecycle,
    new HrmsAuditWriter(db, http),
    protection,
    parameters,
    hasher,
    new UserGroupGrantService(db, topNavigation, http)
);
var recruitment = new RecruitmentService(
    db,
    lifecycle,
    new HrmsAuditWriter(db, http),
    protection,
    creation
);
var ct = CancellationToken.None;
void Assert(bool ok, string message)
{
    if (!ok)
        throw new Exception(message);
    Console.WriteLine("PASS " + message);
}
async Task Reject(Func<Task> action, string message)
{
    try
    {
        await action();
    }
    catch (EmployeeRuleException)
    {
        Console.WriteLine("PASS " + message);
        return;
    }
    throw new Exception("Expected rejection: " + message);
}
var onlyCompany = new CompanyChoice(10, "OI", "Original Intelligence Sdn Bhd", false, true);
Assert(
    CompanyContextService.SelectDefault([onlyCompany])?.Id == onlyCompany.Id,
    "single assigned company automatically becomes the login default"
);
var hqCompany = new CompanyChoice(1, "HQ", "HQ Holdings Sdn Bhd", false, false);
var savedOther = new CompanyChoice(2, "OI", "Original Intelligence Sdn Bhd", true, true);
Assert(
    CompanyContextService.SelectDefault([savedOther, hqCompany])?.Id == hqCompany.Id,
    "HQ Holdings is the login default when the user has multiple assigned companies"
);
var configuredOther = new CompanyChoice(3, "IR", "i-Ruma", true, false);
Assert(
    CompanyContextService.SelectDefault([onlyCompany, configuredOther])?.Id == configuredOther.Id,
    "configured default remains effective for a multi-company user without HQ"
);
Assert(
    CompanyContextService.SelectDefault([]) == null,
    "an account without assigned companies receives no company context"
);
await CompanyContextChecks.Run();
var companyContextCheck = new CompanyContextService(db);
var activeLoginIds = await db
    .Users.AsNoTracking()
    .Where(user => user.IsActive && user.DeletedAt == null)
    .Select(user => user.Id)
    .ToListAsync(ct);
var persistedCompanyRulesValid = true;
foreach (var loginId in activeLoginIds)
{
    var choices = await companyContextCheck.GetAllowedAsync(loginId, ct);
    var authorized = (
        await companyContextCheck.GetAuthorizedCompanyIdsAsync(loginId, cancellationToken: ct)
    ).ToHashSet();
    persistedCompanyRulesValid &= choices.All(choice => authorized.Contains(choice.Id));
    if (choices.Count > 0)
        persistedCompanyRulesValid &= choices.Count(choice => choice.IsDefault) == 1;
    if (
        choices.Count > 1
        && choices.Any(choice => choice.Code.Equals("HQ", StringComparison.OrdinalIgnoreCase))
    )
        persistedCompanyRulesValid &= choices
            .Single(choice => choice.IsDefault)
            .Code.Equals("HQ", StringComparison.OrdinalIgnoreCase);
}
Assert(
    persistedCompanyRulesValid,
    "all current users resolve one authorized default and multi-company HQ users default to HQ"
);
foreach (
    var type in new[]
    {
        typeof(JobVacancy),
        typeof(JobApplication),
        typeof(JobOffer),
        typeof(OnboardingCase),
        typeof(ApplicantPersonalDetail),
        typeof(ApplicantStatutoryInfo),
        typeof(ApplicantDeclaration),
        typeof(ApplicantEducation),
        typeof(ApplicantEmploymentHistory),
        typeof(ApplicantReference),
        typeof(ApplicationInterview),
        typeof(EmployeeEducation),
        typeof(EmployeeEmploymentHistory),
        typeof(EmployeeSalaryHistory),
        typeof(EmployeeExit),
        typeof(EmployeeChangeHistory),
        typeof(EmployeePersonalProfile),
        typeof(EmployeeContactDetail),
        typeof(EmployeeStatutoryProfile),
        typeof(EmployeeBankAccount),
        typeof(EmployeeEmergencyContact),
        typeof(EmployeeDependent),
    }
)
{
    var table = db.Model.FindEntityType(type)!.GetTableName();
    var cols = db
        .Model.FindEntityType(type)!
        .GetProperties()
        .Select(p => "[" + p.GetColumnName() + "]");
#pragma warning disable EF1002 // Identifiers come exclusively from the application's EF model, never user input.
    await db.Database.ExecuteSqlRawAsync(
        $"SELECT TOP(0) {string.Join(',', cols)} FROM dbo.[{table}]"
    );
#pragma warning restore EF1002
    Console.WriteLine("PASS model mapping " + type.Name);
}
var before = await db.Employees.CountAsync();
await using (
    var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
)
{
    try
    {
        var secureDefault = new DatabaseOnboardingPasswordProvider(
            db,
            testDataProtection,
            new ConfigurationBuilder().Build(),
            hasher,
            new HrmsAuditWriter(db, http)
        );
        await secureDefault.SaveAsync(testDefaultPassword, actor, ct);
        var secureRow = await db
            .SystemSettings.AsNoTracking()
            .SingleAsync(
                s =>
                    s.CompanyId == null
                    && s.SettingKey == DatabaseOnboardingPasswordProvider.SettingKey
                    && s.DeletedAt == null,
                ct
            );
        Assert(
            secureRow.IsSensitive
                && !secureRow.ValueJson.Contains(testDefaultPassword, StringComparison.Ordinal)
                && secureRow.ValueJson.Contains("passwordHash", StringComparison.OrdinalIgnoreCase)
                && await secureDefault.IsConfiguredAsync(ct)
                && await secureDefault.IsDefaultAsync(testDefaultPassword, ct),
            "global default new-user password is hashed, masked and verifiable through its provider"
        );
        var secondDeviceKeys = Directory.CreateDirectory(
            Path.Combine(testKeys, "second-device-keys")
        );
        var secondDevice = new DatabaseOnboardingPasswordProvider(
            db,
            DataProtectionProvider.Create(secondDeviceKeys),
            new ConfigurationBuilder().Build(),
            hasher,
            new HrmsAuditWriter(db, http)
        );
        Assert(
            await secondDevice.IsConfiguredAsync(ct)
                && await secondDevice.IsDefaultAsync(testDefaultPassword, ct),
            "global default new-user password works with a different laptop key ring"
        );
        var submissionTokens = new FormSubmissionTokenService(db);
        var submissionToken = await submissionTokens.IssueAsync(
            actor,
            companyId,
            "ADD_EMPLOYEE",
            ct
        );
        Assert(
            await submissionTokens.ConsumeAsync(
                submissionToken,
                actor,
                companyId,
                "ADD_EMPLOYEE",
                ct
            ),
            "shared form submission token is consumed once"
        );
        Assert(
            !await submissionTokens.ConsumeAsync(
                submissionToken,
                actor,
                companyId,
                "ADD_EMPLOYEE",
                ct
            ),
            "shared form submission token blocks a replay"
        );
        db.ChangeTracker.Clear();

        var position = await db
            .Positions.Include(p => p.Department)
            .FirstAsync(p =>
                p.CompanyId == companyId
                && p.IsActive
                && p.DeletedAt == null
                && p.Department.IsActive
            );
        var branch =
            position.Department.BranchId
            ?? await db
                .BranchSites.Where(b =>
                    b.CompanyId == companyId && b.IsActive && b.DeletedAt == null
                )
                .Select(b => b.Id)
                .FirstAsync();
        var superior = await db
            .Employees.Where(e => e.CompanyId == companyId && e.IsActive && e.DeletedAt == null)
            .Select(e => e.Id)
            .FirstAsync();
        var vacancy = await recruitment.SaveAsync(
            "job-vacancies",
            new()
            {
                Title = "ROLLBACK TEST VACANCY",
                PositionId = position.Id,
                Openings = 1,
                OpeningDate = EmployeeLifecycleService.Today.AddDays(-20),
                Status = "OPEN",
            },
            ct
        );
        var applicationsBefore = await db.Set<JobApplication>().CountAsync();
        await Reject(
            async () =>
            {
                await recruitment.SaveAsync(
                    "candidates-applicants",
                    new()
                    {
                        VacancyId = vacancy,
                        FullName = "Invalid education",
                        PersonalEmail = "test@example.invalid",
                        DataConsent = true,
                        PrivacyNoticeVersion = "test",
                        Status = "NEW",
                        Education = [new() { Institution = "Invalid", EducationLevelId = -1 }],
                    },
                    ct
                );
            },
            "failed multi-record application rejected"
        );
        Assert(
            await db.Set<JobApplication>().CountAsync() == applicationsBefore,
            "partial application writes rolled back"
        );
        var educationLevel = await db
            .ReferenceValues.Where(r =>
                r.ReferenceType.TypeCode == "EDUCATION_LEVEL"
                && r.IsActive
                && r.DeletedAt == null
                && (r.CompanyId == null || r.CompanyId == companyId)
            )
            .Select(r => r.Id)
            .FirstAsync();
        var application = await recruitment.SaveAsync(
            "candidates-applicants",
            new()
            {
                VacancyId = vacancy,
                FullName = "Rollback Test Applicant",
                PersonalEmail = "rollback@example.invalid",
                MobileNo = "0123456789",
                DateOfBirth = new DateOnly(1990, 1, 1),
                DataConsent = true,
                PrivacyNoticeVersion = "test",
                Status = "NEW",
                IdentityNumber = "TEST-ROLLBACK-IDENTITY",
                EpfNo = "TEST",
                Education = [new() { Institution = "Test", EducationLevelId = educationLevel }],
                Employment = [new() { CompanyName = "Test", Position = "Test" }],
            },
            ct
        );
        var interview = await recruitment.SaveAsync(
            "interviews",
            new() { ApplicationId = application, Status = "SCHEDULED" },
            ct
        );
        var offerDate = EmployeeLifecycleService.Today.AddDays(-10);
        var startDate = EmployeeLifecycleService.Today.AddDays(-5);
        var expiryDate = EmployeeLifecycleService.Today.AddDays(5);
        var offer = await recruitment.SaveAsync(
            "job-offers",
            new()
            {
                ApplicationId = application,
                PositionId = position.Id,
                OfferDate = offerDate,
                ProposedStartDate = startDate,
                ExpiryDate = expiryDate,
                BasicSalary = 3000,
                Status = "SENT",
            },
            ct
        );
        var offerRow = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offer);
        await recruitment.SaveAsync(
            "job-offers",
            new()
            {
                Id = offer,
                RowVersion = Convert.ToBase64String(offerRow.RowVersion),
                ApplicationId = application,
                PositionId = position.Id,
                OfferDate = offerDate,
                ProposedStartDate = startDate,
                ExpiryDate = expiryDate,
                BasicSalary = 3000,
                Status = "ACCEPTED",
            },
            ct
        );
        offerRow = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offer);
        var conversionRole = await db
            .Roles.Where(role =>
                role.IsActive
                && role.DeletedAt == null
                && role.RoleCode != "SYSTEM_DEVELOPER"
                && role.RoleCode != "SUPER_ADMIN"
            )
            .OrderBy(role => role.Id)
            .Select(role => role.Id)
            .FirstAsync();
        var convert = new RecruitmentInput
        {
            Id = offer,
            RowVersion = Convert.ToBase64String(offerRow.RowVersion),
            BranchId = branch,
            SuperiorId = superior,
            EmploymentTypeId = await lifecycle.ReferenceAsync("EMPLOYMENT_TYPE", "FULL_TIME", ct),
            ProbationMonths = 3,
            LoginEmail = "rollback.convert@example.invalid",
            UserGroupId = conversionRole,
        };
        var converted = await recruitment.ConvertAsync(convert, ct);
        Assert(await db.Employees.CountAsync() == before + 1, "conversion creates one employee");
        Assert(
            await db.EmployeeAssignmentHistories.CountAsync(h =>
                h.EmployeeId == converted.EmployeeId
            ) == 1,
            "initial assignment created"
        );
        Assert(
            await db.Set<EmployeeSalaryHistory>()
                .AnyAsync(s => s.EmployeeId == converted.EmployeeId && s.BasicSalary == 3000),
            "offer salary copied"
        );
        Assert(
            await db.Set<EmployeeEducation>().AnyAsync(e => e.EmployeeId == converted.EmployeeId),
            "education copied"
        );
        Assert(
            await db.Set<EmployeeEmploymentHistory>()
                .AnyAsync(e => e.EmployeeId == converted.EmployeeId),
            "employment history copied"
        );
        Assert(
            await db.Set<OnboardingCase>()
                .AnyAsync(o =>
                    o.ApplicationId == application && o.EmployeeId == converted.EmployeeId
                ),
            "onboarding linked"
        );
        var source = await db.Set<ApplicantPersonalDetail>()
            .AsNoTracking()
            .SingleAsync(p => p.ApplicationId == application);
        var copied = await db
            .EmployeePersonalProfiles.AsNoTracking()
            .SingleAsync(p => p.EmployeeId == converted.EmployeeId);
        Assert(
            source.EncryptedNricOrPassport!.SequenceEqual(copied.EncryptedNricOrPassport!),
            "identity ciphertext copied unchanged"
        );
        await Reject(
            async () =>
            {
                await recruitment.ConvertAsync(convert, ct);
            },
            "duplicate conversion blocked"
        );
        async Task<OnboardingInput> Onboarding(string operation)
        {
            db.ChangeTracker.Clear();
            var o = await db.Set<OnboardingCase>()
                .AsNoTracking()
                .SingleAsync(o => o.EmployeeId == converted.EmployeeId);
            var e = await db
                .Employees.AsNoTracking()
                .SingleAsync(e => e.Id == converted.EmployeeId);
            return new()
            {
                Id = o.Id,
                RowVersion = Convert.ToBase64String(o.RowVersion),
                EmployeeVersion = Convert.ToBase64String(e.RowVersion),
                Operation = operation,
            };
        }
        var ob = await Onboarding("complete");
        ob.DependantsReviewed = true;
        await Reject(
            async () =>
            {
                await recruitment.SaveOnboardingAsync(ob, ct);
            },
            "incomplete onboarding blocked"
        );
        ob = await Onboarding("bank");
        ob.BankId = await db
            .ReferenceValues.Where(r =>
                r.ReferenceType.TypeCode == "BANK"
                && r.IsActive
                && r.DeletedAt == null
                && (r.CompanyId == null || r.CompanyId == companyId)
            )
            .Select(r => r.Id)
            .FirstAsync();
        ob.AccountHolder = "Rollback Test";
        ob.AccountNumber = "1234567890";
        await recruitment.SaveOnboardingAsync(ob, ct);
        Assert(
            await db.EmployeeBankAccounts.AnyAsync(b =>
                b.EmployeeId == converted.EmployeeId
                && b.AccountNumberLast4 == "7890"
                && b.EncryptedAccountNumber != null
            ),
            "onboarding bank saved encrypted"
        );
        ob = await Onboarding("emergency");
        ob.ContactName = "Rollback Contact";
        ob.ContactNumber = "0123456789";
        ob.RelationshipId = await db
            .ReferenceValues.Where(r =>
                r.ReferenceType.TypeCode == "RELATIONSHIP"
                && r.IsActive
                && r.DeletedAt == null
                && (r.CompanyId == null || r.CompanyId == companyId)
            )
            .Select(r => r.Id)
            .FirstAsync();
        await recruitment.SaveOnboardingAsync(ob, ct);
        ob = await Onboarding("complete");
        ob.DependantsReviewed = true;
        await recruitment.SaveOnboardingAsync(ob, ct);
        Assert(
            await db.Set<OnboardingCase>()
                .AnyAsync(o => o.EmployeeId == converted.EmployeeId && o.CompletedAt != null),
            "onboarding completed with required records"
        );
        var emp = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == converted.EmployeeId);
        await Reject(
            async () =>
            {
                await lifecycle.EmployeeAsync(emp.Id, Convert.ToBase64String(new byte[8]), ct);
            },
            "stale row version blocked"
        );
        await Reject(
            async () =>
            {
                await lifecycle.ValidateAssignmentAsync(
                    emp.Id,
                    new(branch, position.Id, emp.Id),
                    true,
                    ct
                );
            },
            "self supervisor blocked"
        );
        var other = await db
            .Employees.AsNoTracking()
            .FirstAsync(e => e.CompanyId != companyId && e.DeletedAt == null);
        await Reject(
            async () =>
            {
                await lifecycle.EmployeeAsync(
                    other.Id,
                    Convert.ToBase64String(other.RowVersion),
                    ct
                );
            },
            "cross-company employee blocked"
        );
        await Reject(
            async () =>
            {
                await lifecycle.ValidateAssignmentAsync(
                    emp.Id,
                    new(branch, position.Id, other.Id),
                    true,
                    ct
                );
            },
            "cross-company supervisor blocked"
        );
        Assert(
            (await lifecycle.DownlineAsync(superior, ct)).Contains(emp.Id),
            "team downline includes hire"
        );
        await Reject(
            async () =>
            {
                await lifecycle.ValidateAssignmentAsync(
                    superior,
                    new(branch, position.Id, emp.Id),
                    true,
                    ct
                );
            },
            "reporting cycle blocked"
        );
        var changeReason = await db
            .ReferenceValues.Where(r =>
                r.ReferenceType.TypeCode == "EMPLOYEE_CHANGE_REASON"
                && r.IsActive
                && r.DeletedAt == null
                && (r.CompanyId == null || r.CompanyId == companyId)
            )
            .Select(r => r.Id)
            .FirstAsync();
        var alternate = await db
            .Employees.Where(e =>
                e.CompanyId == companyId
                && e.IsActive
                && e.DeletedAt == null
                && e.Id != emp.Id
                && e.Id != superior
            )
            .Select(e => e.Id)
            .FirstAsync();
        await lifecycle.ChangeAsync(
            new()
            {
                EmployeeId = emp.Id,
                RowVersion = Convert.ToBase64String(emp.RowVersion),
                BranchId = branch,
                PositionId = position.Id,
                SuperiorId = alternate,
                EffectiveDate = EmployeeLifecycleService.Today.AddDays(-2),
                ReasonId = changeReason,
                AcknowledgeWarning = true,
            },
            ct
        );
        Assert(
            await db.EmployeeAssignmentHistories.CountAsync(h => h.EmployeeId == emp.Id) == 2
                && await db.EmployeeAssignmentHistories.CountAsync(h =>
                    h.EmployeeId == emp.Id && h.EffectiveTo == null
                ) == 1,
            "assignment change closes prior history and opens one row"
        );
        db.ChangeTracker.Clear();
        emp = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == emp.Id);
        var usedPosition = await db.Positions.SingleAsync(p => p.Id == position.Id);
        usedPosition.IsActive = false;
        await Reject(
            async () =>
            {
                await new HrSetupWriteService(db, new HrmsAuditWriter(db, http), company).SaveAsync(
                    ct
                );
            },
            "deactivating occupied position blocked"
        );
        db.ChangeTracker.Clear();
        var exitType = await lifecycle.ReferenceAsync("EXIT_TYPE", "RESIGNATION", ct);
        var exitReason = await db
            .ReferenceValues.Where(r =>
                r.ReferenceType.TypeCode == "EXIT_REASON"
                && r.IsActive
                && r.DeletedAt == null
                && (r.CompanyId == null || r.CompanyId == companyId)
            )
            .Select(r => r.Id)
            .FirstAsync();
        // Recruitment conversion now creates the login through the same workflow as Add Employee.
        var linkedUser = await db.Users.SingleAsync(u =>
            u.EmployeeId == emp.Id && u.IsActive && u.DeletedAt == null
        );
        var linkedUserId = linkedUser.Id;
        var input = new LifecycleInput
        {
            EmployeeId = emp.Id,
            RowVersion = Convert.ToBase64String(emp.RowVersion),
            NoticeDate = EmployeeLifecycleService.Today.AddDays(-3),
            LastWorkingDate = EmployeeLifecycleService.Today.AddDays(-1),
            ExitTypeId = exitType,
            ReasonId = exitReason,
        };
        await lifecycle.ExitAsync(input, false, ct);
        var exited = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == emp.Id);
        Assert(!exited.IsActive, "exit derives inactive state");
        Assert(
            !await db.Users.AnyAsync(u => u.Id == linkedUserId && u.IsActive),
            "final exit disables linked login"
        );
        Assert(
            (await new CompanyContextService(db).GetAllowedAsync(linkedUserId)).Count == 0,
            "disabled login cannot retain company access"
        );
        Assert(
            !await db.EmployeeAssignmentHistories.AnyAsync(h =>
                h.EmployeeId == emp.Id && h.EffectiveTo == null
            ),
            "exit closes assignment"
        );
        input.RowVersion = Convert.ToBase64String(exited.RowVersion);
        input.EffectiveDate = EmployeeLifecycleService.Today;
        input.BranchId = branch;
        input.PositionId = position.Id;
        input.SuperiorId = superior;
        input.AcknowledgeWarning = true;
        input.ReasonId = await db
            .ReferenceValues.Where(r =>
                r.ReferenceType.TypeCode == "EMPLOYEE_CHANGE_REASON"
                && r.IsActive
                && r.DeletedAt == null
                && (r.CompanyId == null || r.CompanyId == companyId)
            )
            .Select(r => r.Id)
            .FirstAsync();
        await lifecycle.ReactivateAsync(input, ct);
        Assert(
            await db.EmployeeAssignmentHistories.CountAsync(h =>
                h.EmployeeId == emp.Id && h.EffectiveTo == null
            ) == 1,
            "reactivation opens exactly one assignment"
        );
        Assert(
            !await db.Users.AnyAsync(u => u.Id == linkedUserId && u.IsActive),
            "rehire does not silently re-enable login"
        );
    }
    finally
    {
        await tx.RollbackAsync();
        db.ChangeTracker.Clear();
    }
}

// Add Employee (EmployeeCreationService). All test data lives in this rolled-back transaction only.
await using (
    var tx2 = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
)
{
    try
    {
        var position = await db
            .Positions.Include(p => p.Department)
            .FirstAsync(p =>
                p.CompanyId == companyId
                && p.IsActive
                && p.DeletedAt == null
                && p.Department.IsActive
            );
        var branch =
            position.Department.BranchId
            ?? await db
                .BranchSites.Where(b =>
                    b.CompanyId == companyId && b.IsActive && b.DeletedAt == null
                )
                .Select(b => b.Id)
                .FirstAsync();
        var superior = await db
            .Employees.Where(e => e.CompanyId == companyId && e.IsActive && e.DeletedAt == null)
            .Select(e => e.Id)
            .FirstAsync();
        async Task<long> RefId(string type) =>
            await db
                .ReferenceValues.Where(r =>
                    r.ReferenceType.TypeCode == type
                    && r.IsActive
                    && r.DeletedAt == null
                    && (r.CompanyId == null || r.CompanyId == companyId)
                )
                .OrderBy(r => r.SortOrder)
                .Select(r => r.Id)
                .FirstAsync();
        var probation = await lifecycle.ReferenceAsync("EMPLOYMENT_STATUS", "PROBATION", ct);
        var fullTime = await lifecycle.ReferenceAsync("EMPLOYMENT_TYPE", "FULL_TIME", ct);
        var relationship = await RefId("RELATIONSHIP");
        var bank = await RefId("BANK");
        var level = await RefId("EDUCATION_LEVEL");
        var today = EmployeeLifecycleService.Today;
        string NewIdentity() => "RB-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        EmployeeCreationInput NewInput(string identity) =>
            new()
            {
                Employment = new()
                {
                    FullName = "Rollback Add Employee",
                    BranchId = branch,
                    PositionId = position.Id,
                    SuperiorId = superior,
                    DateOfJoining = today.AddDays(-5),
                    EmploymentTypeId = fullTime,
                    StatusId = probation,
                    ProbationEndDate = today.AddDays(80),
                    BasicSalary = 3500,
                },
                Personal = new()
                {
                    IdentityNumber = identity,
                    DateOfBirth = new DateOnly(1990, 1, 1),
                },
                Contact = new()
                {
                    MobileNumber = "0123456789",
                    CurrentAddress = "1 Rollback Street",
                    PermanentSameAsCurrent = true,
                },
                Statutory = new() { EpfNumber = "EPF-RB-1", SocsoNumber = "SOCSO-RB-1" },
                Bank = new()
                {
                    BankId = bank,
                    AccountHolder = "Rollback Test",
                    AccountNumber = "1234-5678-90",
                },
                EmergencyContacts =
                [
                    new()
                    {
                        ContactName = "Rollback Contact",
                        RelationshipId = relationship,
                        ContactNumber = "0123456780",
                    },
                ],
                Dependants =
                [
                    new()
                    {
                        FullName = "Rollback Dependant",
                        RelationshipId = relationship,
                        DateOfBirth = new DateOnly(2015, 1, 1),
                        IcOrPassport = "RB-DEP-01",
                    },
                ],
                Education =
                [
                    new()
                    {
                        Institution = "Rollback University",
                        EducationLevelId = level,
                        StartYear = 2008,
                        EndYear = 2012,
                    },
                ],
                EmploymentHistory =
                [
                    new()
                    {
                        CompanyName = "Rollback Co",
                        Position = "Clerk",
                        StartDate = new DateOnly(2013, 1, 1),
                        EndDate = new DateOnly(2019, 12, 31),
                        LastSalary = 2500,
                    },
                ],
            };

        // (a) Full create writes every row and an audit entry without sensitive numbers.
        var employeesBefore = await db.Employees.CountAsync();
        var identity = NewIdentity();
        var created = await creation.CreateAsync(NewInput(identity), ct);
        db.ChangeTracker.Clear();
        var id = created.EmployeeId;
        Assert(
            await db.Employees.CountAsync() == employeesBefore + 1
                && !string.IsNullOrEmpty(created.EmployeeNo),
            "add employee creates one employee with a generated number"
        );
        Assert(
            await db.EmployeeAssignmentHistories.CountAsync(h =>
                h.EmployeeId == id && h.EffectiveTo == null && h.DeletedAt == null
            ) == 1,
            "add employee opens exactly one assignment"
        );
        Assert(
            await db.Set<EmployeeSalaryHistory>()
                .AnyAsync(s => s.EmployeeId == id && s.BasicSalary == 3500 && s.SalaryTypeId > 0),
            "add employee salary history saved"
        );
        var profile = await db
            .EmployeePersonalProfiles.AsNoTracking()
            .SingleAsync(p => p.EmployeeId == id);
        Assert(
            profile.EncryptedNricOrPassport != null
                && !profile.EncryptedNricOrPassport.SequenceEqual(
                    System.Text.Encoding.UTF8.GetBytes(identity)
                )
                && profile.NricOrPassportBlindIndex?.Length == 32
                && profile.DependentsCount == 1,
            "identity stored as ciphertext with blind index"
        );
        Assert(
            await db.EmployeeContactDetails.AnyAsync(c =>
                c.EmployeeId == id
                && c.MobileNumber == "0123456789"
                && c.PermanentAddress == "1 Rollback Street"
            ),
            "contact details saved"
        );
        var statutoryRow = await db
            .EmployeeStatutoryProfiles.AsNoTracking()
            .SingleAsync(s => s.EmployeeId == id);
        Assert(
            statutoryRow.EncryptedEpfNumber != null
                && !statutoryRow.EncryptedEpfNumber.SequenceEqual(
                    System.Text.Encoding.UTF8.GetBytes("EPF-RB-1")
                ),
            "statutory numbers encrypted"
        );
        Assert(
            await db.EmployeeBankAccounts.AnyAsync(b =>
                b.EmployeeId == id
                && b.AccountNumberLast4 == "7890"
                && b.EncryptedAccountNumber != null
                && b.IsPrimary
            ),
            "bank account saved encrypted with last 4"
        );
        Assert(
            await db.EmployeeEmergencyContacts.CountAsync(c => c.EmployeeId == id && c.IsPrimary)
                == 1,
            "one primary emergency contact"
        );
        Assert(
            await db.EmployeeDependents.AnyAsync(d =>
                d.EmployeeId == id && d.EncryptedIcOrPassport != null
            ),
            "dependant saved with encrypted IC"
        );
        Assert(
            await db.Set<EmployeeEducation>().AnyAsync(e => e.EmployeeId == id)
                && await db.Set<EmployeeEmploymentHistory>().AnyAsync(e => e.EmployeeId == id),
            "education and previous employment saved"
        );
        var auditRow = await db
            .AuditLogs.AsNoTracking()
            .SingleAsync(a =>
                a.EntityType == "Employee"
                && a.EntityId == id
                && a.ActionDescription == "Employee created from Add Employee."
            );
        var metadata = auditRow.MetadataJson ?? "";
        Assert(
            auditRow.ActionTypeId.HasValue
                && !new[]
                {
                    identity,
                    "EPF-RB-1",
                    "SOCSO-RB-1",
                    "1234567890",
                    "1234-5678-90",
                    "RB-DEP-01",
                }.Any(metadata.Contains),
            "audit metadata excludes identity, statutory and bank numbers"
        );

        // (b) A late failure (after the employee insert) leaves no rows behind.
        // Every table the create writes, so a late failure must leave each count unchanged.
        async Task<long[]> RowCounts() =>
            [
                await db.Employees.CountAsync(),
                await db.EmployeePersonalProfiles.CountAsync(),
                await db.EmployeeContactDetails.CountAsync(),
                await db.EmployeeAssignmentHistories.CountAsync(),
                await db.Set<EmployeeSalaryHistory>().CountAsync(),
                await db.EmployeeStatutoryProfiles.CountAsync(),
                await db.EmployeeBankAccounts.CountAsync(),
                await db.EmployeeEmergencyContacts.CountAsync(),
                await db.EmployeeDependents.CountAsync(),
                await db.Set<EmployeeEducation>().CountAsync(),
                await db.Set<EmployeeEmploymentHistory>().CountAsync(),
            ];
        var countsBefore = await RowCounts();
        var badEducation = NewInput(NewIdentity());
        badEducation.Education = [new() { Institution = "Rollback", EducationLevelId = -1 }];
        await Reject(
            async () =>
            {
                await creation.CreateAsync(badEducation, ct);
            },
            "invalid education reference rejected"
        );
        var badBank = NewInput(NewIdentity());
        badBank.Bank.BankId = -1;
        await Reject(
            async () =>
            {
                await creation.CreateAsync(badBank, ct);
            },
            "invalid bank reference rejected"
        );
        db.ChangeTracker.Clear();
        Assert(
            (await RowCounts()).SequenceEqual(countsBefore),
            "failed add employee leaves no partial rows (employee, profile, contact, assignment, salary, statutory, bank, emergency, dependant, education, history)"
        );

        // (c) Ids from another company are rejected.
        var otherCompany = await db
            .Companies.Where(c => c.Id != companyId && c.IsActive && c.DeletedAt == null)
            .Select(c => (long?)c.Id)
            .FirstOrDefaultAsync();
        if (otherCompany is not { } other)
            Console.WriteLine("SKIP cross-company add employee checks: no other active company");
        else
        {
            var otherBranch = await db
                .BranchSites.Where(b => b.CompanyId == other && b.DeletedAt == null)
                .Select(b => (long?)b.Id)
                .FirstOrDefaultAsync();
            if (otherBranch.HasValue)
            {
                var input = NewInput(NewIdentity());
                input.Employment.BranchId = otherBranch.Value;
                await Reject(
                    async () =>
                    {
                        await creation.CreateAsync(input, ct);
                    },
                    "cross-company branch rejected"
                );
            }
            else
                Console.WriteLine("SKIP cross-company branch: none in other company");
            var otherPosition = await db
                .Positions.Where(p => p.CompanyId == other && p.DeletedAt == null)
                .Select(p => (long?)p.Id)
                .FirstOrDefaultAsync();
            if (otherPosition.HasValue)
            {
                var input = NewInput(NewIdentity());
                input.Employment.PositionId = otherPosition.Value;
                await Reject(
                    async () =>
                    {
                        await creation.CreateAsync(input, ct);
                    },
                    "cross-company position rejected"
                );
            }
            else
                Console.WriteLine("SKIP cross-company position: none in other company");
            var otherEmployee = await db
                .Employees.Where(e => e.CompanyId == other && e.DeletedAt == null)
                .Select(e => (long?)e.Id)
                .FirstOrDefaultAsync();
            if (otherEmployee.HasValue)
            {
                var input = NewInput(NewIdentity());
                input.Employment.SuperiorId = otherEmployee.Value;
                await Reject(
                    async () =>
                    {
                        await creation.CreateAsync(input, ct);
                    },
                    "cross-company superior rejected"
                );
            }
            else
                Console.WriteLine("SKIP cross-company superior: none in other company");
            var relationshipType = await db
                .ReferenceTypes.Where(t => t.TypeCode == "RELATIONSHIP")
                .Select(t => t.Id)
                .FirstAsync();
            var foreignReference = new ReferenceValue
            {
                ReferenceTypeId = relationshipType,
                CompanyId = other,
                ValueCode = "RB_" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
                ValueName = "Rollback test",
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.ReferenceValues.Add(foreignReference);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var foreignInput = NewInput(NewIdentity());
            foreignInput.EmergencyContacts[0].RelationshipId = foreignReference.Id;
            await Reject(
                async () =>
                {
                    await creation.CreateAsync(foreignInput, ct);
                },
                "cross-company reference value rejected"
            );
        }

        // (d) A duplicate identity needs an explicit acknowledgement.
        var duplicateIdentity = NewIdentity();
        await creation.CreateAsync(NewInput(duplicateIdentity), ct);
        db.ChangeTracker.Clear();
        string ackToken;
        try
        {
            await creation.CreateAsync(NewInput(duplicateIdentity), ct);
            throw new Exception("Expected rejection: duplicate identity without acknowledgement");
        }
        catch (DuplicateIdentityException ex)
        {
            ackToken = ex.AcknowledgementToken;
            Assert(
                ex.Message == EmployeeCreationService.DuplicateIdentityMessage
                    && ackToken.Length > 0
                    && !ackToken.Contains(duplicateIdentity, StringComparison.OrdinalIgnoreCase),
                "duplicate identity requires acknowledgement and issues an opaque token"
            );
        }
        db.ChangeTracker.Clear();
        var tickOnly = NewInput(duplicateIdentity);
        tickOnly.AcknowledgeDuplicate = true;
        await Reject(
            async () =>
            {
                await creation.CreateAsync(tickOnly, ct);
            },
            "duplicate acknowledgement without its identity token rejected"
        );
        var tokenOnly = NewInput(duplicateIdentity);
        tokenOnly.DuplicateAcknowledgementToken = ackToken;
        await Reject(
            async () =>
            {
                await creation.CreateAsync(tokenOnly, ct);
            },
            "duplicate token without the ticked acknowledgement rejected"
        );
        // Identity X was acknowledged; the user then changes the identity to Y, which matches a different employee.
        var otherIdentity = NewIdentity();
        await creation.CreateAsync(NewInput(otherIdentity), ct);
        db.ChangeTracker.Clear();
        var switched = NewInput(otherIdentity);
        switched.AcknowledgeDuplicate = true;
        switched.DuplicateAcknowledgementToken = ackToken;
        try
        {
            await creation.CreateAsync(switched, ct);
            throw new Exception(
                "Expected rejection: acknowledgement for identity X reused for identity Y"
            );
        }
        catch (DuplicateIdentityException ex)
        {
            Assert(
                ex.AcknowledgementToken != ackToken,
                "acknowledgement for identity X rejected for identity Y (fresh warning issued)"
            );
        }
        db.ChangeTracker.Clear();
        Assert(
            creation.IsAcknowledgementForIdentity(ackToken, duplicateIdentity)
                && creation.IsAcknowledgementForIdentity(
                    ackToken,
                    " " + duplicateIdentity.ToLowerInvariant() + " "
                )
                && !creation.IsAcknowledgementForIdentity(ackToken, otherIdentity)
                && !creation.IsAcknowledgementForIdentity(
                    ackToken[..20] + (ackToken[20] == 'A' ? 'B' : 'A') + ackToken[21..],
                    duplicateIdentity
                ),
            "acknowledgement token bound to its identity and tamper-evident"
        );
        var acknowledged = NewInput(duplicateIdentity);
        acknowledged.AcknowledgeDuplicate = true;
        acknowledged.DuplicateAcknowledgementToken = ackToken;
        var rehire = await creation.CreateAsync(acknowledged, ct);
        db.ChangeTracker.Clear();
        var blind = (
            await db
                .EmployeePersonalProfiles.AsNoTracking()
                .SingleAsync(p => p.EmployeeId == rehire.EmployeeId)
        ).NricOrPassportBlindIndex!;
        Assert(
            await db.EmployeePersonalProfiles.CountAsync(p => p.NricOrPassportBlindIndex == blind)
                == 2,
            "acknowledged duplicate identity saved"
        );

        // (e) Static rules run before any write.
        var partialBank = NewInput(NewIdentity());
        partialBank.Bank = new() { AccountHolder = "Rollback Test" };
        await Reject(
            async () =>
            {
                await creation.CreateAsync(partialBank, ct);
            },
            "partial bank details rejected"
        );

        // ---- Part B: login account, user group, forced password change ----
        await PartB.Run(
            db,
            http,
            parameters,
            protection,
            creation,
            onboarding,
            hasher,
            testDefaultPassword,
            NewInput,
            NewIdentity,
            companyId,
            ct
        );
    }
    finally
    {
        await tx2.RollbackAsync();
        db.ChangeTracker.Clear();
    }
}

// System accounts, the Add Employee access rule and system-group protection.
// Every module, group, permission and membership below exists only in this rolled-back transaction.
await using (
    var tx3 = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
)
{
    try
    {
        using var navCache = new Microsoft.Extensions.Caching.Memory.MemoryCache(
            new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()
        );
        var navOptions = new HrmsLogin.Options.NavigationOptions
        {
            DatabaseDriven = true,
            CacheSeconds = 0,
        };
        var navigation = new NavigationPermissionService(
            db,
            new RoleDashboardCatalog(),
            navCache,
            new NavigationCacheSignal(),
            Microsoft.Extensions.Options.Options.Create(navOptions),
            Microsoft
                .Extensions
                .Logging
                .Abstractions
                .NullLogger<NavigationPermissionService>
                .Instance
        );
        Assert(
            navOptions.EffectiveSystemAccountRoleCodes.SequenceEqual([
                "SYSTEM_DEVELOPER",
                "SUPER_ADMIN",
            ])
                && navigation.IsSystemRoleCode("super_admin")
                && !navigation.IsSystemRoleCode("HR_MANAGER"),
            "system-account groups default to System Developer and Super Admin"
        );
        var systemCodes = navOptions.EffectiveSystemAccountRoleCodes.ToArray();
        var systemRoleIds = await db
            .Roles.Where(r => systemCodes.Contains(r.RoleCode))
            .Select(r => r.Id)
            .ToListAsync();
        var superAdminRole = await db
            .Roles.Where(r => r.RoleCode == "SUPER_ADMIN" && r.IsActive && r.DeletedAt == null)
            .Select(r => r.Id)
            .FirstAsync();
        var employeeGroup = await db
            .Modules.Where(m =>
                m.ModuleCode == "EMPLOYEE"
                && m.ModuleType == "GROUP"
                && m.ParentModuleId == null
                && m.IsActive
                && m.DeletedAt == null
            )
            .Select(m => m.Id)
            .FirstAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var validFrom = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        Module TestModule(string code) =>
            new()
            {
                ModuleCode = $"RB_{code}_{suffix}",
                ModuleName = "Rollback access test " + code,
                ParentModuleId = employeeGroup,
                ModuleType = "PAGE",
                RouteSlug = $"rb-{code.ToLowerInvariant()}-{suffix.ToLowerInvariant()}",
                SortOrder = 999,
                IsActive = true,
                SupportsCreate = true,
                SupportsEdit = true,
                SupportsApprove = true,
                IsSensitive = true,
                WorkspaceScope = "COMPANY",
                DataScope = "COMPANY",
                CreatedAt = DateTimeOffset.UtcNow,
            };
        var unconfigured = TestModule("NOROWS");
        var viewOnlyModule = TestModule("VIEWONLY");
        db.Modules.AddRange(unconfigured, viewOnlyModule);
        var plainRole = new Role
        {
            RoleCode = "RB_PLAIN_" + suffix,
            RoleName = "Rollback plain group",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Roles.Add(plainRole);
        await db.SaveChangesAsync();
        db.RoleModulePermissions.Add(
            new RoleModulePermission
            {
                CompanyId = companyId,
                RoleId = plainRole.Id,
                ModuleId = viewOnlyModule.Id,
                CanView = true,
            }
        );
        // An active login without any system-account group, linked (inside this transaction only)
        // to an employee of this company when it is not already; their memberships are replaced
        // by the plain group only.
        async Task<(long Id, long EmployeeId)> LinkedTestUser(long excludeUserId)
        {
            var userId = await db
                .Users.Where(u =>
                    u.IsActive
                    && u.DeletedAt == null
                    && u.Id != excludeUserId
                    && !db.UserRoles.Any(r => r.UserId == u.Id && systemRoleIds.Contains(r.RoleId))
                )
                .OrderBy(u => u.Id)
                .Select(u => u.Id)
                .FirstAsync();
            var account = await db.Users.SingleAsync(u => u.Id == userId);
            if (
                account.EmployeeId is not { } linkedEmployee
                || !await db.Employees.AnyAsync(e =>
                    e.Id == linkedEmployee && e.CompanyId == companyId && e.DeletedAt == null
                )
            )
            {
                account.EmployeeId = await db
                    .Employees.Where(e =>
                        e.CompanyId == companyId
                        && e.DeletedAt == null
                        && !db.Users.Any(x => x.EmployeeId == e.Id && x.DeletedAt == null)
                    )
                    .OrderBy(e => e.Id)
                    .Select(e => e.Id)
                    .FirstAsync();
                await db.SaveChangesAsync();
            }
            return (userId, account.EmployeeId!.Value);
        }
        var candidateUser = await LinkedTestUser(0);
        var candidate = new { Id = candidateUser.Id, EmployeeId = (long?)candidateUser.EmployeeId };
        db.UserRoles.RemoveRange(
            await db.UserRoles.Where(r => r.UserId == candidate.Id).ToListAsync()
        );
        db.UserRoles.Add(
            new UserRole
            {
                UserId = candidate.Id,
                RoleId = plainRole.Id,
                IsPrimary = true,
                ValidFrom = validFrom,
            }
        );
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        ClaimsPrincipal Principal(long userId, string roleCode, long? employeeId) =>
            new(
                new ClaimsIdentity(
                    new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                        new Claim(ClaimTypes.Role, roleCode),
                        new Claim("company_id", companyId.ToString()),
                    }.Concat(
                        employeeId is { } linked
                            ? new[] { new Claim("employee_id", linked.ToString()) }
                            : Array.Empty<Claim>()
                    ),
                    "test"
                )
            );
        var member = Principal(candidate.Id, plainRole.RoleCode, candidate.EmployeeId);

        // Ordinary groups: no new rights.
        Assert(
            !await navigation.IsSystemAccountAsync(member)
                && await navigation.GetModuleAccessAsync(member, unconfigured.RouteSlug) == null,
            "normal group gains no access to a module without permission rows"
        );
        var viewOnly = await navigation.GetModuleAccessAsync(member, viewOnlyModule.RouteSlug);
        Assert(
            viewOnly
                is {
                    CanCreate: false,
                    CanEdit: false,
                    CanApprove: false,
                    CanViewSensitive: false,
                    IsSystemAccount: false
                },
            "normal group with a view-only row stays view-only (no escalation)"
        );
        var claimOnly = Principal(candidate.Id, "SUPER_ADMIN", candidate.EmployeeId);
        Assert(
            !await navigation.IsSystemAccountAsync(claimOnly)
                && await navigation.GetModuleAccessAsync(claimOnly, unconfigured.RouteSlug) == null,
            "Super Admin role claim without a current Super Admin membership grants nothing extra"
        );

        // System account through membership (the primary role claim is the plain group).
        db.UserRoles.Add(
            new UserRole
            {
                UserId = candidate.Id,
                RoleId = superAdminRole,
                IsPrimary = false,
                ValidFrom = validFrom,
            }
        );
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var full = await navigation.GetModuleAccessAsync(member, unconfigured.RouteSlug);
        Assert(
            await navigation.IsSystemAccountAsync(member)
                && full
                    is {
                        CanCreate: true,
                        CanEdit: true,
                        CanApprove: true,
                        CanViewSensitive: true,
                        CanDelete: false,
                        CanExport: false,
                        IsSystemAccount: true
                    },
            "system-account membership gets every supported right on a module with no permission rows"
        );
        var definition = await navigation.GetDefinitionAsync(member);
        Assert(
            definition != null
                && definition
                    .Groups.SelectMany(g => g.Items)
                    .Any(i => i.Slug == unconfigured.RouteSlug),
            "system account sees an unconfigured module in the sidebar"
        );
        Assert(
            definition!
                .Groups.SelectMany(g => g.Items)
                .All(i => !i.Slug.StartsWith("module-group-", StringComparison.OrdinalIgnoreCase)),
            "module groups do not generate Overview pages"
        );
        var noEmployee = Principal(candidate.Id, plainRole.RoleCode, null);
        Assert(
            await navigation.IsSystemAccountAsync(noEmployee)
                && (
                    await navigation.GetModuleAccessAsync(noEmployee, unconfigured.RouteSlug)
                )?.CanEdit == true
                && await navigation.GetModuleAccessAsync(noEmployee, "team-employee-list") == null,
            "system account without an employee link still gets no SELF/TEAM pages"
        );
        var addRule = new AddEmployeeAccessService(navigation);
        Assert(
            (await addRule.ResolveAsync(member, ct)) is { Allowed: true, IsSystemAccount: true },
            "add employee: system account by membership allowed"
        );

        // Protection of the system-account groups for non-system actors.
        db.UserRoles.RemoveRange(
            await db
                .UserRoles.Where(r => r.UserId == candidate.Id && r.RoleId == superAdminRole)
                .ToListAsync()
        );
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var actorHttp = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = member },
        };
        var guard = new SystemAccountGuard(db, navigation, actorHttp);
        Assert(
            !await guard.ActorIsSystemAccountAsync(ct),
            "removing the Super Admin membership ends system-account access immediately"
        );

        // Revocation while the cookie still says SUPER_ADMIN / SYSTEM_DEVELOPER: the user's LAST
        // membership is the system group and it is removed (or expires), leaving zero valid rows.
        // The no-membership claim fallback must not revive the system account, its group id or the
        // SYSTEM_DEVELOPER visibility bypass.
        var developerRole = await db
            .Roles.Where(r => r.RoleCode == "SYSTEM_DEVELOPER" && r.IsActive && r.DeletedAt == null)
            .Select(r => (long?)r.Id)
            .FirstOrDefaultAsync();
        var revocations = new List<(string Code, long RoleId, bool Expire)>
        {
            ("SUPER_ADMIN", superAdminRole, false),
            ("SUPER_ADMIN", superAdminRole, true),
        };
        if (developerRole is { } developerId)
            revocations.Add(("SYSTEM_DEVELOPER", developerId, false));
        else
            Console.WriteLine(
                "SKIP System Developer revocation check: no active SYSTEM_DEVELOPER group"
            );
        foreach (var (code, roleId, expire) in revocations)
        {
            var how = expire ? "expired" : "removed";
            db.UserRoles.RemoveRange(
                await db.UserRoles.Where(r => r.UserId == candidate.Id).ToListAsync()
            );
            db.UserRoles.Add(
                new UserRole
                {
                    UserId = candidate.Id,
                    RoleId = roleId,
                    IsPrimary = true,
                    ValidFrom = validFrom,
                }
            );
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var claimed = Principal(candidate.Id, code, candidate.EmployeeId);
            Assert(
                await navigation.IsSystemAccountAsync(claimed),
                $"{code}: sole current membership is a system account"
            );
            if (expire)
            {
                var row = await db.UserRoles.SingleAsync(r =>
                    r.UserId == candidate.Id && r.RoleId == roleId
                );
                row.ValidFrom = validFrom.AddDays(-1);
                row.ValidUntil = validFrom;
                await db.SaveChangesAsync();
            }
            else
                db.UserRoles.RemoveRange(
                    await db.UserRoles.Where(r => r.UserId == candidate.Id).ToListAsync()
                );
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            Assert(
                !await db.UserRoles.AnyAsync(r =>
                    r.UserId == candidate.Id
                    && r.ValidFrom <= today
                    && (r.ValidUntil == null || r.ValidUntil >= today)
                ),
                $"{code} ({how}): the user has no valid membership rows left"
            );
            Assert(
                !await navigation.IsSystemAccountAsync(claimed),
                $"{code} claim after the last system membership is {how}: not a system account"
            );
            Assert(
                await navigation.GetModuleAccessAsync(claimed, unconfigured.RouteSlug) == null
                    && await navigation.GetModuleAccessAsync(claimed, viewOnlyModule.RouteSlug)
                        == null
                    && await navigation.GetModuleAccessAsync(claimed, "employee-list") == null
                    && await navigation.GetModuleAccessAsync(claimed, "user-group-setup") == null,
                $"{code} claim after the last system membership is {how}: no rights on an unconfigured (or any) module, bypass included"
            );
            Assert(
                await navigation.GetEffectiveAccessByModuleIdAsync(claimed) is null or { Count: 0 },
                $"{code} claim after the last system membership is {how}: no effective access by module id"
            );
            Assert(
                (await navigation.GetDefinitionAsync(claimed)) is { Groups.Count: 0 },
                $"{code} claim after the last system membership is {how}: empty sidebar, not the built-in system menu"
            );
            Assert(
                !(await addRule.ResolveAsync(claimed, ct)).Allowed,
                $"{code} claim after the last system membership is {how}: Add Employee denied"
            );
            Assert(
                !await new SystemAccountGuard(
                    db,
                    navigation,
                    new HttpContextAccessor
                    {
                        HttpContext = new DefaultHttpContext { User = claimed },
                    }
                ).ActorIsSystemAccountAsync(ct),
                $"{code} claim after the last system membership is {how}: SystemAccountGuard does not treat the actor as a system account"
            );
        }
        // Ordinary role claims are display metadata only; no current membership means no access.
        db.UserRoles.RemoveRange(
            await db.UserRoles.Where(r => r.UserId == candidate.Id).ToListAsync()
        );
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert(
            !await navigation.IsSystemAccountAsync(member)
                && await navigation.GetModuleAccessAsync(member, viewOnlyModule.RouteSlug) == null,
            "ordinary group claim without current membership grants no access"
        );

        // Per-request memoization of the system-account result (HttpContext.Items, keyed by user id).
        db.UserRoles.Add(
            new UserRole
            {
                UserId = candidate.Id,
                RoleId = superAdminRole,
                IsPrimary = true,
                ValidFrom = validFrom,
            }
        );
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var memoContext = new DefaultHttpContext { User = member };
        var memoRequest = new HttpContextAccessor { HttpContext = memoContext };
        var memoNavigation = new NavigationPermissionService(
            db,
            new RoleDashboardCatalog(),
            navCache,
            new NavigationCacheSignal(),
            Microsoft.Extensions.Options.Options.Create(navOptions),
            Microsoft
                .Extensions
                .Logging
                .Abstractions
                .NullLogger<NavigationPermissionService>
                .Instance,
            memoRequest
        );
        Assert(
            await memoNavigation.IsSystemAccountAsync(member)
                && memoContext.Items.TryGetValue(
                    NavigationPermissionService.SystemAccountItemKeyPrefix + candidate.Id,
                    out var memoized
                )
                && memoized is true,
            "system-account result memoized in HttpContext.Items by user id"
        );
        db.UserRoles.RemoveRange(
            await db.UserRoles.Where(r => r.UserId == candidate.Id).ToListAsync()
        );
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert(
            await memoNavigation.IsSystemAccountAsync(member),
            "system-account result is read once per request (memoized value reused)"
        );
        memoRequest.HttpContext = new DefaultHttpContext { User = member };
        Assert(
            !await memoNavigation.IsSystemAccountAsync(member),
            "next request re-reads membership (revocation visible)"
        );

        // Restore the candidate's plain membership for the checks below.
        db.UserRoles.Add(
            new UserRole
            {
                UserId = candidate.Id,
                RoleId = plainRole.Id,
                IsPrimary = true,
                ValidFrom = validFrom,
            }
        );
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // The seeded platform accounts are system accounts through their membership rows (read only).
        foreach (
            var (email, code) in new[]
            {
                ("system.developer@hrms.local", "SYSTEM_DEVELOPER"),
                ("super.admin@hrms.local", "SUPER_ADMIN"),
            }
        )
        {
            var seeded = await db
                .Users.AsNoTracking()
                .Where(u => u.Email == email && u.IsActive && u.DeletedAt == null)
                .Select(u => new { u.Id, u.EmployeeId })
                .FirstOrDefaultAsync();
            if (seeded == null)
            {
                Console.WriteLine("SKIP seeded system account check: " + email + " not found");
                continue;
            }
            var seededPrincipal = Principal(seeded.Id, code, seeded.EmployeeId);
            Assert(
                await navigation.IsSystemAccountAsync(seededPrincipal)
                    && (
                        await navigation.GetModuleAccessAsync(
                            seededPrincipal,
                            unconfigured.RouteSlug
                        )
                    )
                        is { IsSystemAccount: true, CanEdit: true },
                $"seeded {code} account is a system account through its membership rows"
            );
        }
        var accessGroups = new UserAccessGroupService(
            db,
            new HrmsAuditWriter(db, actorHttp),
            new CurrentCompanyContext(actorHttp),
            guard
        );
        var groupSetup = new UserGroupSetupService(
            db,
            new HrmsAuditWriter(db, actorHttp),
            new CurrentCompanyContext(actorHttp),
            guard
        );
        long? target = null;
        try
        {
            target = (await LinkedTestUser(candidate.Id)).Id;
            db.ChangeTracker.Clear();
        }
        catch (InvalidOperationException)
        {
            db.ChangeTracker.Clear();
        }
        if (target is not { } targetId)
            Console.WriteLine(
                "SKIP system-group assignment checks: no second login or free employee for the test"
            );
        else
        {
            var assign = await accessGroups.SetUserGroupsAsync(
                targetId,
                [superAdminRole],
                superAdminRole,
                candidate.Id,
                true,
                ct
            );
            Assert(
                !assign.Succeeded && assign.Message == SystemAccountGuard.ProtectedGroupMessage,
                "non-system account cannot assign the Super Admin group (User Access Group Setup)"
            );
            var addMember = await groupSetup.AddMembersAsync(
                superAdminRole,
                [targetId],
                MemberAssignMode.Add,
                candidate.Id,
                true,
                ct
            );
            Assert(
                !addMember.Succeeded
                    && addMember.Message == SystemAccountGuard.ProtectedGroupMessage,
                "non-system account cannot add members to the Super Admin group (User Group Setup)"
            );
            var rename = await groupSetup.UpdateAsync(
                new UserGroupSaveInput
                {
                    Id = superAdminRole,
                    GroupCode = "SUPER_ADMIN",
                    GroupName = "Renamed",
                    IsActive = false,
                },
                candidate.Id,
                true,
                ct
            );
            Assert(
                !rename.Succeeded && rename.Message == SystemAccountGuard.ProtectedGroupMessage,
                "non-system account cannot edit or deactivate the Super Admin group"
            );
            db.ChangeTracker.Clear();
            db.UserRoles.Add(
                new UserRole
                {
                    UserId = targetId,
                    RoleId = superAdminRole,
                    IsPrimary = false,
                    ValidFrom = validFrom,
                }
            );
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var editSystemUser = await accessGroups.SetUserGroupsAsync(
                targetId,
                [plainRole.Id],
                plainRole.Id,
                candidate.Id,
                true,
                ct
            );
            Assert(
                !editSystemUser.Succeeded
                    && editSystemUser.Message == SystemAccountGuard.ProtectedAccountMessage,
                "non-system account cannot change a system account's groups"
            );
            var detail = await accessGroups.GetUserAsync(targetId, ct);
            Assert(
                detail is { IsProtectedAccount: true }
                    && detail
                        .Groups.Where(g => systemRoleIds.Contains(g.GroupId))
                        .All(g => g.IsLocked),
                "system groups and system accounts are shown locked to non-system accounts"
            );
            var removeMember = await groupSetup.RemoveMemberAsync(
                plainRole.Id,
                targetId,
                candidate.Id,
                true,
                ct
            );
            Assert(
                !removeMember.Succeeded
                    && removeMember.Message == SystemAccountGuard.ProtectedAccountMessage,
                "non-system account cannot remove a system account from a group"
            );
        }
        // Accounts without an employee link (the platform system accounts) stay out of both setup lists.
        var listed = await accessGroups.GetUsersAsync(null, ct);
        var unlinked = await db
            .Users.Where(u => u.EmployeeId == null)
            .Select(u => u.Id)
            .ToListAsync();
        Assert(
            !listed.Any(u => unlinked.Contains(u.UserId)),
            "accounts without an employee link remain hidden from User Access Group Setup"
        );

        // Add Employee for ordinary groups: Create alone is not enough, Create + View sensitive is.
        var addModule = await db
            .Modules.Where(m =>
                m.RouteSlug == AddEmployeeAccessService.ModuleSlug
                && m.IsActive
                && m.DeletedAt == null
            )
            .Select(m => (long?)m.Id)
            .FirstOrDefaultAsync();
        if (addModule is not { } addId)
            Console.WriteLine(
                "SKIP add employee rule for ordinary groups: add-employee module not installed"
            );
        else
        {
            Assert(
                !(await addRule.ResolveAsync(member, ct)).Allowed,
                "add employee: ordinary group without rights denied"
            );
            var grant = new RoleModulePermission
            {
                CompanyId = companyId,
                RoleId = plainRole.Id,
                ModuleId = addId,
                CanView = true,
                CanCreate = true,
            };
            db.RoleModulePermissions.Add(grant);
            await db.SaveChangesAsync();
            Assert(
                !(await addRule.ResolveAsync(member, ct)).Allowed,
                "add employee: create without view sensitive denied"
            );
            grant.CanViewSensitive = true;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert(
                (await addRule.ResolveAsync(member, ct))
                    is { Allowed: true, IsSystemAccount: false },
                "add employee: create + view sensitive allowed for an ordinary group"
            );
        }
        Assert(
            RetiredModuleSlugs.IsEmployeeProfile("bank-information")
                && RetiredModuleSlugs.IsEmployeeProfile("employment-information")
                && !RetiredModuleSlugs.IsEmployeeProfile("my-bank-information")
                && !RetiredModuleSlugs.IsEmployeeProfile("team-employment-information")
                && !RetiredModuleSlugs.IsEmployeeProfile("employee-list"),
            "retired Employee Profile slugs exclude My Profile, My Team and Employee List"
        );
    }
    finally
    {
        await tx3.RollbackAsync();
        db.ChangeTracker.Clear();
    }
}
Assert(await db.Employees.CountAsync() == before, "test records rolled back");
Console.WriteLine(
    "All integration checks passed. Test transactions were rolled back; SQL sequences may contain normal gaps."
);

sealed class TestEnvironment : IWebHostEnvironment
{
    public string ApplicationName { get; set; } = "HRMS.Login";
    public string EnvironmentName { get; set; } = "Development";
    public string ContentRootPath { get; set; } = "";
    public string WebRootPath { get; set; } = "";
    public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
        new Microsoft.Extensions.FileProviders.NullFileProvider();
    public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } =
        new Microsoft.Extensions.FileProviders.NullFileProvider();
}
