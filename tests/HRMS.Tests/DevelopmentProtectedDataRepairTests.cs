using System.Text;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace HRMS.Tests;

public sealed class DevelopmentProtectedDataRepairTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task ExactSeedPlaceholdersAreEncryptedIdempotentlyWhileRealAndUnknownValuesArePreserved()
    {
        await using var db = fixture.NewContext();
        var env = new TestEnvironment();
        var provider = new EphemeralDataProtectionProvider();
        var protector = new PersonalDataProtector(provider, new IdentityBlindIndexKeyProvider(db.Database.GetConnectionString()!, provider, env.ContentRootPath));
        var now = DateTimeOffset.UtcNow;
        var real = protector.Encrypt("Actual authorized value")!;
        var unknown = new byte[] { 1, 2, 3, 4 };
        var personal = new EmployeePersonalProfile { Id = 1, EmployeeId = 1, EncryptedNricOrPassport = Bytes("TEST-NRIC-001"), NricOrPassportBlindIndex = Bytes("BLIND-001"), CreatedAt = now };
        var bank = new EmployeeBankAccount { Id = 1, EmployeeId = 1, AccountHolderName = "Synthetic Alice", EncryptedAccountNumber = Bytes("TEST-BANK-0001"), AccountNumberLast4 = "0001", CreatedAt = now };
        var statutory = new EmployeeStatutoryProfile { Id = 1, EmployeeId = 1, EncryptedEpfNumber = Bytes("TEST-EPF-001"), EncryptedSocsoNumber = Bytes("TEST-SOCSO-001"), EncryptedEisNumber = Bytes("TEST-EIS-001"), EncryptedIncomeTaxNumber = Bytes("TEST-TAX-001"), CreatedAt = now };
        var dependent = new EmployeeDependent { Id = 1, EmployeeId = 1, FullName = "Synthetic dependant", EncryptedIcOrPassport = Bytes("TEST-DEPENDENT-001"), CreatedAt = now };
        var realRecord = new EmployeeStatutoryProfile { Id = 2, EmployeeId = 2, EncryptedEpfNumber = real, EncryptedSocsoNumber = unknown, CreatedAt = now };
        var wrongOwner = new EmployeeBankAccount { Id = 2, EmployeeId = 500, AccountHolderName = "Not original seed", EncryptedAccountNumber = Bytes("TEST-BANK-0002"), CreatedAt = now };
        var wrongSeed = new EmployeeStatutoryProfile { Id = 3, EmployeeId = 3, EncryptedEpfNumber = Bytes("TEST-EPF-999"), CreatedAt = now };
        var outside = new EmployeeStatutoryProfile { Id = 999, EmployeeId = 999, EncryptedEpfNumber = Bytes("TEST-EPF-001"), CreatedAt = now };
        db.AddRange(personal, bank, statutory, dependent, realRecord, wrongOwner, wrongSeed, outside);
        await db.SaveChangesAsync();
        env.EnvironmentName = "Production";
        Assert.Equal(0, await new DevelopmentProtectedDataRepair(db, protector, env).RepairAsync());
        Assert.Empty(await db.AuditLogs.ToListAsync());
        Assert.Equal(Bytes("TEST-EPF-001"), (await db.EmployeeStatutoryProfiles.AsNoTracking().SingleAsync(s => s.Id == 1)).EncryptedEpfNumber);
        env.EnvironmentName = "Development";
        var service = new DevelopmentProtectedDataRepair(db, protector, env);
        Assert.Equal(7, await service.RepairAsync());
        var s = await db.EmployeeStatutoryProfiles.AsNoTracking().SingleAsync(s => s.Id == 1);
        Assert.Equal("TEST-EPF-001", protector.DecryptForAuthorizedView(s.EncryptedEpfNumber));
        Assert.Equal("TEST-SOCSO-001", protector.DecryptForAuthorizedView(s.EncryptedSocsoNumber));
        Assert.Equal("TEST-EIS-001", protector.DecryptForAuthorizedView(s.EncryptedEisNumber));
        Assert.Equal("TEST-TAX-001", protector.DecryptForAuthorizedView(s.EncryptedIncomeTaxNumber));
        Assert.NotEqual(Bytes("TEST-EPF-001"), s.EncryptedEpfNumber);
        var p = await db.EmployeePersonalProfiles.AsNoTracking().SingleAsync(p => p.Id == 1);
        Assert.Equal("TEST-NRIC-001", protector.DecryptForAuthorizedView(p.EncryptedNricOrPassport));
        Assert.Equal(protector.BlindIndex("TEST-NRIC-001"), p.NricOrPassportBlindIndex);
        var b = await db.EmployeeBankAccounts.AsNoTracking().SingleAsync(b => b.Id == 1);
        Assert.Equal("TEST-BANK-0001", protector.DecryptForAuthorizedView(b.EncryptedAccountNumber));
        Assert.Equal("0001", b.AccountNumberLast4); Assert.Equal("Synthetic Alice", b.AccountHolderName);
        Assert.Equal("TEST-DEPENDENT-001", protector.DecryptForAuthorizedView((await db.EmployeeDependents.AsNoTracking().SingleAsync(d => d.Id == 1)).EncryptedIcOrPassport));
        var unchanged = await db.EmployeeStatutoryProfiles.AsNoTracking().SingleAsync(s => s.Id == 2);
        Assert.Equal(real, unchanged.EncryptedEpfNumber); Assert.Equal(unknown, unchanged.EncryptedSocsoNumber);
        Assert.Equal(Bytes("TEST-BANK-0002"), (await db.EmployeeBankAccounts.AsNoTracking().SingleAsync(b => b.Id == 2)).EncryptedAccountNumber);
        Assert.Equal(Bytes("TEST-EPF-999"), (await db.EmployeeStatutoryProfiles.AsNoTracking().SingleAsync(s => s.Id == 3)).EncryptedEpfNumber);
        Assert.Equal(Bytes("TEST-EPF-001"), (await db.EmployeeStatutoryProfiles.AsNoTracking().SingleAsync(s => s.Id == 999)).EncryptedEpfNumber);
        var audit = await db.AuditLogs.AsNoTracking().ToListAsync();
        Assert.Equal(4, audit.Count);
        Assert.All(audit, a => { Assert.DoesNotContain("TEST-EPF", a.MetadataJson!); Assert.DoesNotContain("TEST-NRIC", a.MetadataJson!); });
        Assert.Equal(0, await service.RepairAsync());
        Assert.Equal(s.EncryptedEpfNumber, (await db.EmployeeStatutoryProfiles.AsNoTracking().SingleAsync(s => s.Id == 1)).EncryptedEpfNumber);
        Assert.Equal(4, await db.AuditLogs.CountAsync());
    }
    private static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);
    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "hrms-no-legacy-protection-" + Guid.NewGuid().ToString("N"));
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
