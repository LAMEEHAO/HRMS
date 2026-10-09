using System.Text;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

internal static class SeedProtectionChecks
{
    public static async Task ReportAsync(HrmsDbContext db, IConfiguration config, string root)
    {
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName("HQHRMS").AddKeyManagementOptions(o =>
            o.XmlRepository = new SqlDataProtectionKeyRepository(config.GetConnectionString("HRMS")!, Path.Combine(root, ".data-protection")));
        using var provider = services.BuildServiceProvider();
        var protector = PersonalDataProtector.CreateForStandaloneVerifier(provider.GetRequiredService<IDataProtectionProvider>(), new ReportEnvironment { ContentRootPath = root });
        var values = new List<byte[]?>();
        var personal = await db.EmployeePersonalProfiles.AsNoTracking().Where(p => p.Id == 1 && p.EmployeeId == 1 && p.DeletedAt == null).SingleOrDefaultAsync();
        var bank = await db.EmployeeBankAccounts.AsNoTracking().Where(b => b.Id == 1 && b.EmployeeId == 1 && b.DeletedAt == null).SingleOrDefaultAsync();
        var statutory = await db.EmployeeStatutoryProfiles.AsNoTracking().Where(s => s.Id == 1 && s.EmployeeId == 1 && s.DeletedAt == null).SingleOrDefaultAsync();
        values.Add(personal?.EncryptedNricOrPassport); values.Add(bank?.EncryptedAccountNumber);
        values.AddRange([statutory?.EncryptedEpfNumber, statutory?.EncryptedSocsoNumber, statutory?.EncryptedEisNumber, statutory?.EncryptedIncomeTaxNumber]);
        string[] expected = ["TEST-NRIC-001", "TEST-BANK-0001", "TEST-EPF-001", "TEST-SOCSO-001", "TEST-EIS-001", "TEST-TAX-001"];
        var raw = 0; var decryptedSeed = 0; var unavailable = 0;
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is not { Length: > 0 }) continue;
            if (values[i]!.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(expected[i]))) raw++;
            var value = protector.DecryptForAuthorizedView(values[i]);
            if (value == expected[i]) decryptedSeed++;
            if (value.Contains("unavailable", StringComparison.Ordinal)) unavailable++;
        }
        // Only aggregate diagnostics; never print personal values, ciphertext or keys.
        Console.WriteLine($"Seed employee 1: known raw placeholders={raw}; decryptable expected seed fields={decryptedSeed}; unavailable fields={unavailable}; fields checked={values.Count}.");
        Console.WriteLine($"Development seed repair audit entries: {await db.AuditLogs.CountAsync(a => a.EntityType == "DevelopmentSeedProtection")}.");
    }
    private sealed class ReportEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HQHRMS";
        public string ContentRootPath { get; set; } = "";
        public string WebRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
