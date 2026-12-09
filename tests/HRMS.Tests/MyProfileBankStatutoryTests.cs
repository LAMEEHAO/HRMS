using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class MyProfileBankStatutoryTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static PersonalDataProtector Protector(IDataProtectionProvider? provider = null) =>
        PersonalDataProtector.CreateForStandaloneVerifier(
            provider ?? new EphemeralDataProtectionProvider(),
            new TestEnvironment());

    [Fact]
    public async Task SaveBank_ExistingAccount_KeepsBlankNumberAndReplacesProvidedNumberWithAudit()
    {
        await using var db = fixture.NewContext();
        var seed = await SeedAsync(db);
        var provider = new EphemeralDataProtectionProvider();
        var protector = Protector(provider);

        var existing = new EmployeeBankAccount
        {
            EmployeeId = seed.Employee.Id,
            BankNameId = seed.CimbBank.Id,
            AccountHolderName = "Old Holder",
            EncryptedAccountNumber = protector.Encrypt("111122223333"),
            AccountNumberLast4 = "3333",
            IsPrimary = true,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.EmployeeBankAccounts.Add(existing);
        await db.SaveChangesAsync();

        var nav = new TestNavigation(canEdit: true);
        var model1 = Profile(db, nav, seed, protector);
        var keepResult = await model1.OnPostSaveBankAsync(
            "employee",
            new MyProfileModel.BankForm
            {
                Id = existing.Id,
                BankNameId = seed.Maybank.Id,
                AccountHolderName = "  Updated Holder  ",
                AccountNumber = "   ",
                ValidFrom = new DateOnly(2026, 1, 1)
            },
            default);

        var redirect1 = Assert.IsType<RedirectToPageResult>(keepResult);
        Assert.Equal("bank", redirect1.RouteValues?["section"]);

        var afterKeep = await db.EmployeeBankAccounts.AsNoTracking().SingleAsync(b => b.Id == existing.Id);
        Assert.Equal(seed.Maybank.Id, afterKeep.BankNameId);
        Assert.Equal("UPDATED HOLDER", afterKeep.AccountHolderName);
        Assert.Equal("3333", afterKeep.AccountNumberLast4);
        Assert.Equal("111122223333", protector.DecryptForAuthorizedView(afterKeep.EncryptedAccountNumber));

        var model2 = Profile(db, nav, seed, protector);
        var replaceResult = await model2.OnPostSaveBankAsync(
            "employee",
            new MyProfileModel.BankForm
            {
                Id = existing.Id,
                BankNameId = seed.Maybank.Id,
                AccountHolderName = "Updated Holder",
                AccountNumber = "9988-7766-5544"
            },
            default);

        Assert.IsType<RedirectToPageResult>(replaceResult);

        var afterReplace = await db.EmployeeBankAccounts.AsNoTracking().SingleAsync(b => b.Id == existing.Id);
        Assert.Equal("5544", afterReplace.AccountNumberLast4);
        Assert.Equal("998877665544", protector.DecryptForAuthorizedView(afterReplace.EncryptedAccountNumber));

        var logs = await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityType == "EmployeeBankAccount" && a.EntityId == existing.Id)
            .OrderBy(a => a.Id)
            .ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.DoesNotContain("111122223333", logs[0].MetadataJson!);
        Assert.DoesNotContain("998877665544", logs[1].MetadataJson!);
        Assert.DoesNotContain("5544", logs[1].MetadataJson!);
        Assert.Contains("\"accountNumberChanged\":true", logs[1].MetadataJson!);

        var getModel = Profile(db, nav, seed, protector);
        Assert.IsType<PageResult>(await getModel.OnGetAsync("employee", "bank", default));
        Assert.Null(getModel.Bank.AccountNumber);
        Assert.Equal("UPDATED HOLDER", getModel.Bank.AccountHolderName);
    }

    [Fact]
    public async Task SaveBank_NoActiveAccount_RequiresNumberAndCreatesPrimaryReplacingSoftDeletedPrimary()
    {
        await using var db = fixture.NewContext();
        var seed = await SeedAsync(db);
        var protector = Protector();

        // Seed a soft-deleted primary row to verify UX_employee_bank_primary handling.
        db.EmployeeBankAccounts.Add(new EmployeeBankAccount
        {
            EmployeeId = seed.Employee.Id,
            BankNameId = seed.CimbBank.Id,
            AccountHolderName = "Archived Holder",
            EncryptedAccountNumber = protector.Encrypt("00001111"),
            AccountNumberLast4 = "1111",
            IsPrimary = true,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-10),
            DeletedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await db.SaveChangesAsync();

        var nav = new TestNavigation(canEdit: true);

        var missingNumberModel = Profile(db, nav, seed, protector);
        var missingResult = await missingNumberModel.OnPostSaveBankAsync(
            "employee",
            new MyProfileModel.BankForm
            {
                BankNameId = seed.Maybank.Id,
                AccountHolderName = "New Self Holder",
                AccountNumber = null
            },
            default);
        Assert.IsType<PageResult>(missingResult);
        Assert.False(missingNumberModel.ModelState.IsValid);
        Assert.Equal(0, await db.EmployeeBankAccounts.CountAsync(b => b.EmployeeId == seed.Employee.Id && b.DeletedAt == null));

        var createModel = Profile(db, nav, seed, protector);
        var createResult = await createModel.OnPostSaveBankAsync(
            "employee",
            new MyProfileModel.BankForm
            {
                BankNameId = seed.Maybank.Id,
                AccountHolderName = "New Self Holder",
                AccountNumber = "4455 6677 8899"
            },
            default);
        Assert.IsType<RedirectToPageResult>(createResult);

        var created = await db.EmployeeBankAccounts.AsNoTracking()
            .SingleAsync(b => b.EmployeeId == seed.Employee.Id && b.DeletedAt == null);
        Assert.True(created.IsPrimary);
        Assert.Equal("8899", created.AccountNumberLast4);
        Assert.Equal("445566778899", protector.DecryptForAuthorizedView(created.EncryptedAccountNumber));

        var log = await db.AuditLogs.AsNoTracking()
            .SingleAsync(a => a.EntityType == "EmployeeBankAccount" && a.EntityId == created.Id);
        Assert.Equal("Employee added their own bank account.", log.ActionDescription);
        Assert.DoesNotContain("445566778899", log.MetadataJson!);
    }

    [Fact]
    public async Task SaveBank_ValidationAndPermissions_AreEnforced()
    {
        await using var db = fixture.NewContext();
        var seed = await SeedAsync(db);
        var other = await SeedAsync(db);
        var protector = Protector();

        var otherBank = new EmployeeBankAccount
        {
            EmployeeId = other.Employee.Id,
            BankNameId = other.Maybank.Id,
            AccountHolderName = "Other Employee",
            EncryptedAccountNumber = protector.Encrypt("12345678"),
            AccountNumberLast4 = "5678",
            IsPrimary = true,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.EmployeeBankAccounts.Add(otherBank);
        await db.SaveChangesAsync();

        // Permission check
        var readOnlyModel = Profile(db, new TestNavigation(canEdit: false), seed, protector);
        Assert.IsType<ForbidResult>(await readOnlyModel.OnPostSaveBankAsync(
            "employee",
            new MyProfileModel.BankForm { AccountHolderName = "Test", AccountNumber = "12345678" },
            default));

        var editableNav = new TestNavigation(canEdit: true);

        // Cannot edit another employee's bank id
        var foreignModel = Profile(db, editableNav, seed, protector);
        Assert.IsType<NotFoundResult>(await foreignModel.OnPostSaveBankAsync(
            "employee",
            new MyProfileModel.BankForm { Id = otherBank.Id, AccountHolderName = "Hijack", AccountNumber = "99998888" },
            default));

        // Reject invalid characters / too few digits / empty holder without echoing AccountNumber
        var invalidModel = Profile(db, editableNav, seed, protector);
        var invalidResult = await invalidModel.OnPostSaveBankAsync(
            "employee",
            new MyProfileModel.BankForm { AccountHolderName = " ", AccountNumber = "12A" },
            default);
        Assert.IsType<PageResult>(invalidResult);
        Assert.False(invalidModel.ModelState.IsValid);
        Assert.Null(invalidModel.Bank.AccountNumber);
        Assert.False(await db.EmployeeBankAccounts.AnyAsync(b => b.EmployeeId == seed.Employee.Id));
    }

    [Fact]
    public async Task SaveStatutory_CreatesUpdatesAndRevivesWithoutPrefillingSecretsOrLoggingPlaintext()
    {
        await using var db = fixture.NewContext();
        var seed = await SeedAsync(db);
        var protector = Protector();
        var nav = new TestNavigation(canEdit: true);

        var createModel = Profile(db, nav, seed, protector);
        var createResult = await createModel.OnPostSaveStatutoryAsync(
            "employee",
            new MyProfileModel.StatutoryForm
            {
                EpfNumber = "12345678",
                SocsoNumber = "FW90123456",
                IncomeTaxNumber = "SG 1020304050",
                TaxResidencyId = seed.Resident.Id
            },
            default);

        var redirect = Assert.IsType<RedirectToPageResult>(createResult);
        Assert.Equal("statutory", redirect.RouteValues?["section"]);

        var created = await db.EmployeeStatutoryProfiles.AsNoTracking()
            .SingleAsync(s => s.EmployeeId == seed.Employee.Id && s.DeletedAt == null);
        Assert.Equal("12345678", protector.DecryptForAuthorizedView(created.EncryptedEpfNumber));
        Assert.Equal("FW90123456", protector.DecryptForAuthorizedView(created.EncryptedSocsoNumber));
        Assert.Equal("SG1020304050", protector.DecryptForAuthorizedView(created.EncryptedIncomeTaxNumber));
        Assert.Equal(seed.Resident.Id, created.TaxResidencyId);

        var createAudit = await db.AuditLogs.AsNoTracking()
            .SingleAsync(a => a.EntityType == "EmployeeStatutoryProfile" && a.EntityId == created.Id);
        Assert.Equal("Employee created their own statutory information.", createAudit.ActionDescription);
        Assert.DoesNotContain("12345678", createAudit.MetadataJson!);
        Assert.DoesNotContain("FW90123456", createAudit.MetadataJson!);
        Assert.DoesNotContain("SG1020304050", createAudit.MetadataJson!);

        // GET never prefills sensitive numbers
        var getModel = Profile(db, nav, seed, protector);
        Assert.IsType<PageResult>(await getModel.OnGetAsync("employee", "statutory", default));
        Assert.Equal(seed.Resident.Id, getModel.Statutory.TaxResidencyId);
        Assert.Null(getModel.Statutory.EpfNumber);
        Assert.Null(getModel.Statutory.SocsoNumber);
        Assert.Null(getModel.Statutory.IncomeTaxNumber);

        // Partial update keeps existing numbers when fields are blank
        var partialModel = Profile(db, nav, seed, protector);
        Assert.IsType<RedirectToPageResult>(await partialModel.OnPostSaveStatutoryAsync(
            "employee",
            new MyProfileModel.StatutoryForm
            {
                TaxResidencyId = seed.NonResident.Id
            },
            default));

        var updated = await db.EmployeeStatutoryProfiles.AsNoTracking()
            .SingleAsync(s => s.Id == created.Id);
        Assert.Equal("12345678", protector.DecryptForAuthorizedView(updated.EncryptedEpfNumber));
        Assert.Equal("FW90123456", protector.DecryptForAuthorizedView(updated.EncryptedSocsoNumber));
        Assert.Equal("SG1020304050", protector.DecryptForAuthorizedView(updated.EncryptedIncomeTaxNumber));
        Assert.Equal(seed.NonResident.Id, updated.TaxResidencyId);

        // Soft-deleted record revival avoids UQ_employee_statutory_employee conflict and clears stale numbers
        await db.EmployeeStatutoryProfiles.Where(s => s.Id == created.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.DeletedAt, DateTimeOffset.UtcNow));
        db.ChangeTracker.Clear();

        await using var reviveDb = fixture.NewContext();
        var reviveModel = Profile(reviveDb, nav, seed, protector);
        Assert.IsType<RedirectToPageResult>(await reviveModel.OnPostSaveStatutoryAsync(
            "employee",
            new MyProfileModel.StatutoryForm
            {
                EpfNumber = "87654321",
                TaxResidencyId = seed.Resident.Id
            },
            default));

        var revived = await db.EmployeeStatutoryProfiles.AsNoTracking()
            .SingleAsync(s => s.EmployeeId == seed.Employee.Id && s.DeletedAt == null);
        Assert.Equal("87654321", protector.DecryptForAuthorizedView(revived.EncryptedEpfNumber));
        Assert.Null(revived.EncryptedSocsoNumber);
        Assert.Null(revived.EncryptedIncomeTaxNumber);
        Assert.Equal(seed.Resident.Id, revived.TaxResidencyId);
    }

    [Fact]
    public async Task SaveStatutory_ValidationAndPermissions_AreEnforced()
    {
        await using var db = fixture.NewContext();
        var seed = await SeedAsync(db);
        var protector = Protector();

        var forbiddenModel = Profile(db, new TestNavigation(canEdit: false), seed, protector);
        Assert.IsType<ForbidResult>(await forbiddenModel.OnPostSaveStatutoryAsync(
            "employee",
            new MyProfileModel.StatutoryForm { EpfNumber = "EPF-123" },
            default));

        var invalidModel = Profile(db, new TestNavigation(canEdit: true), seed, protector);
        var invalidResult = await invalidModel.OnPostSaveStatutoryAsync(
            "employee",
            new MyProfileModel.StatutoryForm
            {
                EpfNumber = "BAD@VALUE!",
                TaxResidencyId = 999999999L
            },
            default);
        Assert.IsType<PageResult>(invalidResult);
        Assert.False(invalidModel.ModelState.IsValid);
        Assert.Null(invalidModel.Statutory.EpfNumber);
        Assert.False(await db.EmployeeStatutoryProfiles.AnyAsync(s => s.EmployeeId == seed.Employee.Id));
    }

    [Fact]
    public async Task Sql_migration_214_and_215_enable_self_edit_idempotently_and_preserve_revocations()
    {
        var isolated = new SqlServerFixture();
        await isolated.InitializeAsync();
        try
        {
            await using var db = isolated.NewContext();
            await db.Database.ExecuteSqlRawAsync(
                "IF OBJECT_ID('dbo.hrms_setup_versions','U') IS NULL CREATE TABLE dbo.hrms_setup_versions(version_key varchar(150) PRIMARY KEY, applied_at datetimeoffset DEFAULT SYSDATETIMEOFFSET());");

            var statutory = new Module
            {
                ModuleCode = "MY_STATUTORY_INFORMATION",
                ModuleName = "Statutory Information",
                ModuleType = "PAGE",
                RouteSlug = "my-statutory-information",
                WorkspaceScope = "COMPANY",
                DataScope = "SELF",
                IsSensitive = true,
                SupportsEdit = false,
                IsActive = true
            };
            var employeeRole = new Role { RoleCode = "EMPLOYEE", RoleName = "Employee", IsActive = true };
            var hiddenRole = new Role { RoleCode = "HIDDEN_GROUP", RoleName = "Hidden Group", IsActive = true };
            db.AddRange(statutory, employeeRole, hiddenRole);
            await db.SaveChangesAsync();

            db.AddRange(
                new RoleModulePermission { RoleId = employeeRole.Id, ModuleId = statutory.Id, CompanyId = null, CanView = true, CanEdit = false, CanViewSensitive = true },
                new RoleModulePermission { RoleId = hiddenRole.Id, ModuleId = statutory.Id, CompanyId = null, CanView = false, CanEdit = false });
            await db.SaveChangesAsync();

            var root = ModuleAuditNavigationMigrationTests.Root();
            var migrationSql = await File.ReadAllTextAsync(Path.Combine(root, "Database/214_EnableMyStatutorySelfEdit.sql"));
            var verifySql = await File.ReadAllTextAsync(Path.Combine(root, "Database/215_VerifyMyStatutorySelfEdit.sql"));

            await db.Database.ExecuteSqlRawAsync(migrationSql);
            await db.Database.ExecuteSqlRawAsync(migrationSql);
            await db.Database.ExecuteSqlRawAsync(verifySql);

            var updatedModule = await db.Modules.AsNoTracking().SingleAsync(m => m.Id == statutory.Id);
            Assert.True(updatedModule.SupportsEdit);

            var employeeGrant = await db.RoleModulePermissions.AsNoTracking()
                .SingleAsync(p => p.RoleId == employeeRole.Id && p.ModuleId == statutory.Id);
            Assert.True(employeeGrant.CanEdit);

            var hiddenGrant = await db.RoleModulePermissions.AsNoTracking()
                .SingleAsync(p => p.RoleId == hiddenRole.Id && p.ModuleId == statutory.Id);
            Assert.False(hiddenGrant.CanEdit);

            // Revoke explicitly and re-run 214 -> version key prevents overriding admin revocation.
            await db.RoleModulePermissions
                .Where(p => p.RoleId == employeeRole.Id && p.ModuleId == statutory.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.CanEdit, false));

            await db.Database.ExecuteSqlRawAsync(migrationSql);

            var afterRevoke = await db.RoleModulePermissions.AsNoTracking()
                .SingleAsync(p => p.RoleId == employeeRole.Id && p.ModuleId == statutory.Id);
            Assert.False(afterRevoke.CanEdit);
        }
        finally
        {
            await isolated.DisposeAsync();
        }
    }

    [Fact]
    public async Task Sql_migration_219_and_220_backfill_socso_and_remove_eis_column_idempotently()
    {
        var isolated = new SqlServerFixture();
        await isolated.InitializeAsync();
        try
        {
            await using var db = isolated.NewContext();
            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE dbo.employee_statutory_profiles ADD encrypted_eis_no varbinary(max) NULL;
                ALTER TABLE dbo.applicant_statutory_info ADD encrypted_eis_no varbinary(max) NULL;
                """);
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO dbo.employee_statutory_profiles (id, employee_id, encrypted_socso_no, encrypted_eis_no, created_at)
                VALUES
                    (1, 101, NULL, 0x45495331, SYSDATETIMEOFFSET()),
                    (2, 102, 0x534F4332, 0x45495332, SYSDATETIMEOFFSET()),
                    (3, 103, NULL, NULL, SYSDATETIMEOFFSET());

                INSERT INTO dbo.applicant_statutory_info (application_id, encrypted_socso_no, encrypted_eis_no, created_at)
                VALUES
                    (201, NULL, 0x45495331, SYSDATETIMEOFFSET()),
                    (202, 0x534F4332, 0x45495332, SYSDATETIMEOFFSET()),
                    (203, NULL, NULL, SYSDATETIMEOFFSET());
                """);

            static async Task ExecuteScriptBatchesAsync(HrmsDbContext context, string sql)
            {
                var batches = System.Text.RegularExpressions.Regex.Split(
                    sql,
                    @"^\s*GO\s*(?:--.*)?$",
                    System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                foreach (var batch in batches.Where(b => !string.IsNullOrWhiteSpace(b)))
                {
#pragma warning disable EF1002
                    await context.Database.ExecuteSqlRawAsync(batch);
#pragma warning restore EF1002
                }
            }

            var root = ModuleAuditNavigationMigrationTests.Root();
            var migrationSql = await File.ReadAllTextAsync(Path.Combine(root, "Database/219_RemoveEisRegistrationNumber.sql"));
            var verifySql = await File.ReadAllTextAsync(Path.Combine(root, "Database/220_VerifyRemoveEisRegistrationNumber.sql"));

            await ExecuteScriptBatchesAsync(db, migrationSql);
            await ExecuteScriptBatchesAsync(db, verifySql);
            // Re-run to verify idempotency once encrypted_eis_no no longer exists.
            await ExecuteScriptBatchesAsync(db, migrationSql);
            await ExecuteScriptBatchesAsync(db, verifySql);

            var empRows = await db.EmployeeStatutoryProfiles.AsNoTracking()
                .OrderBy(e => e.EmployeeId)
                .ToListAsync();
            Assert.Collection(
                empRows,
                r => { Assert.Equal(101, r.EmployeeId); Assert.Equal(new byte[] { 0x45, 0x49, 0x53, 0x31 }, r.EncryptedSocsoNumber); },
                r => { Assert.Equal(102, r.EmployeeId); Assert.Equal(new byte[] { 0x53, 0x4F, 0x43, 0x32 }, r.EncryptedSocsoNumber); },
                r => { Assert.Equal(103, r.EmployeeId); Assert.Null(r.EncryptedSocsoNumber); });

            var appRows = await db.Set<ApplicantStatutoryInfo>().AsNoTracking()
                .OrderBy(a => a.ApplicationId)
                .ToListAsync();
            Assert.Collection(
                appRows,
                r => { Assert.Equal(201, r.ApplicationId); Assert.Equal(new byte[] { 0x45, 0x49, 0x53, 0x31 }, r.EncryptedSocsoNo); },
                r => { Assert.Equal(202, r.ApplicationId); Assert.Equal(new byte[] { 0x53, 0x4F, 0x43, 0x32 }, r.EncryptedSocsoNo); },
                r => { Assert.Equal(203, r.ApplicationId); Assert.Null(r.EncryptedSocsoNo); });
        }
        finally
        {
            await isolated.DisposeAsync();
        }
    }

    [Fact]
    public async Task Localization_shell_bundles_parse_cleanly_with_new_bank_and_statutory_keys()
    {
        var root = ModuleAuditNavigationMigrationTests.Root();
        foreach (var culture in new[] { "ms", "zh-CN" })
        {
            var json = await File.ReadAllTextAsync(Path.Combine(root, "Resources", "i18n", culture, "shell.json"));
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            Assert.NotNull(map);
            Assert.True(map.ContainsKey("Bank information saved."));
            Assert.True(map.ContainsKey("Statutory information saved."));
            Assert.True(map.ContainsKey("Edit statutory information"));
            Assert.True(map.ContainsKey("Add bank account"));
        }
    }

    private sealed record Seed(
        Company Company,
        Employee Employee,
        UserAccount User,
        ReferenceValue Maybank,
        ReferenceValue CimbBank,
        ReferenceValue Resident,
        ReferenceValue NonResident);

    private static async Task<Seed> SeedAsync(HrmsDbContext db)
    {
        var code = Guid.NewGuid().ToString("N")[..10];
        var now = DateTimeOffset.UtcNow;
        var company = new Company { CompanyCode = code, CompanyName = "Test company", IsActive = true, CreatedAt = now };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var branch = new BranchSite { CompanyId = company.Id, SiteCode = code, SiteName = "Test site", CreatedAt = now };
        var dept = new Department { CompanyId = company.Id, DepartmentCode = code, DepartmentName = "Test department", CreatedAt = now };
        var grade = new JobGrade { GradeCode = code, GradeName = "Test grade", CreatedAt = now };
        db.AddRange(branch, dept, grade);
        await db.SaveChangesAsync();

        var position = new Position { CompanyId = company.Id, DepartmentId = dept.Id, PositionCode = code, PositionTitle = "Test position", CreatedAt = now };
        db.Positions.Add(position);
        await db.SaveChangesAsync();

        var employee = new Employee
        {
            CompanyId = company.Id,
            BranchId = branch.Id,
            DepartmentId = dept.Id,
            PositionId = position.Id,
            JobGradeId = grade.Id,
            EmployeeNo = code,
            FullName = "Self Service Employee",
            IsActive = true,
            DateOfJoining = DateOnly.FromDateTime(DateTime.UtcNow),
            CreatedAt = now
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var user = new UserAccount
        {
            Email = code + "@test.local",
            PasswordHash = "unused-test-hash",
            EmployeeId = employee.Id,
            IsActive = true,
            CreatedAt = now
        };
        db.Users.Add(user);

        var bankType = await db.ReferenceTypes.FirstOrDefaultAsync(t => t.TypeCode == "BANK")
            ?? db.ReferenceTypes.Add(new ReferenceType { TypeCode = "BANK", Name = "Bank", IsActive = true, CreatedAt = now }).Entity;
        var taxType = await db.ReferenceTypes.FirstOrDefaultAsync(t => t.TypeCode == "TAX_RESIDENCY")
            ?? db.ReferenceTypes.Add(new ReferenceType { TypeCode = "TAX_RESIDENCY", Name = "Tax Residency", IsActive = true, CreatedAt = now }).Entity;
        await db.SaveChangesAsync();

        var maybank = new ReferenceValue
        {
            ReferenceTypeId = bankType.Id,
            CompanyId = company.Id,
            ValueCode = "MAYBANK_" + code,
            ValueName = "Maybank",
            SortOrder = 1,
            IsActive = true,
            CreatedAt = now
        };
        var cimb = new ReferenceValue
        {
            ReferenceTypeId = bankType.Id,
            CompanyId = company.Id,
            ValueCode = "CIMB_" + code,
            ValueName = "CIMB Bank",
            SortOrder = 2,
            IsActive = true,
            CreatedAt = now
        };
        var resident = new ReferenceValue
        {
            ReferenceTypeId = taxType.Id,
            CompanyId = company.Id,
            ValueCode = "RESIDENT_" + code,
            ValueName = "Resident",
            SortOrder = 1,
            IsActive = true,
            CreatedAt = now
        };
        var nonResident = new ReferenceValue
        {
            ReferenceTypeId = taxType.Id,
            CompanyId = company.Id,
            ValueCode = "NON_RESIDENT_" + code,
            ValueName = "Non-Resident",
            SortOrder = 2,
            IsActive = true,
            CreatedAt = now
        };
        db.ReferenceValues.AddRange(maybank, cimb, resident, nonResident);
        await db.SaveChangesAsync();

        return new(company, employee, user, maybank, cimb, resident, nonResident);
    }

    private static FixedContext Context(Seed seed) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, seed.User.Id.ToString()),
                new Claim(ClaimTypes.Role, "EMPLOYEE"),
                new Claim(CompanyClaims.CompanyId, seed.Company.Id.ToString()),
                new Claim("employee_id", seed.Employee.Id.ToString())
            }, "test"))
        }
    };

    private static MyProfileModel Profile(HrmsDbContext db, TestNavigation nav, Seed seed, PersonalDataProtector protector)
    {
        var http = Context(seed);
        var company = new CurrentCompanyContext(http);
        return new(
            db,
            nav,
            new RoleDashboardResolver(new RoleDashboardCatalog()),
            new HrmsAuditWriter(db, http),
            new SystemParameterService(db, company),
            new TestEnvironment(),
            company,
            new CompanyTimeService(db, company),
            protector)
        {
            PageContext = new PageContext { HttpContext = http.HttpContext! }
        };
    }

    private sealed class FixedContext : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class TestNavigation(bool canEdit, bool canViewSensitive = true) : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? roleCode) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) =>
            Task.FromResult(new RoleDashboardCatalog().FindByRoleCode("EMPLOYEE"));

        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken cancellationToken = default) =>
            Task.FromResult<ModuleAccess?>(
                slug is "my-bank-information" or "my-statutory-information"
                    ? new ModuleAccess(1, "TEST", "Test", slug!, "Test", false, canEdit, false, false, false, canViewSensitive, "SELF")
                    : null);

        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }
}
