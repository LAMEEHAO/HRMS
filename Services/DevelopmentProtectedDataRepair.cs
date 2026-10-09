using System.Data;
using System.Globalization;
using System.Text;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>
/// The original development seed put literal TEST-* bytes in encrypted columns.
/// Upgrade only the exact, known seed values. Never decode arbitrary bytes as plaintext
/// on a reveal request, and never replace an unreadable real encrypted value.
/// </summary>
public sealed class DevelopmentProtectedDataRepair(
    HrmsDbContext db, PersonalDataProtector protector, IWebHostEnvironment environment)
{
    public async Task<int> RepairAsync(CancellationToken ct = default)
    {
        if (!environment.IsDevelopment()) return 0;
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var changedFields = 0;
            var now = DateTimeOffset.UtcNow;
            foreach (var profile in await db.EmployeePersonalProfiles.Where(p => p.Id >= 1 && p.Id <= 9 && p.EmployeeId == p.Id && p.DeletedAt == null).ToListAsync(ct))
            {
                var expected = "TEST-NRIC-" + profile.Id.ToString("D3", CultureInfo.InvariantCulture);
                if (!Matches(profile.EncryptedNricOrPassport, expected)) continue;
                profile.EncryptedNricOrPassport = Protect(expected);
                // Preserve unknown indexes; replace only the matching seed placeholder.
                if (Matches(profile.NricOrPassportBlindIndex, "BLIND-" + profile.Id.ToString("D3", CultureInfo.InvariantCulture)))
                    profile.NricOrPassportBlindIndex = protector.BlindIndex(expected);
                profile.UpdatedAt = now;
                changedFields++;
                Record(profile.EmployeeId, "identity", 1, now);
            }
            foreach (var account in await db.EmployeeBankAccounts.Where(b => b.Id >= 1 && b.Id <= 9 && b.EmployeeId == b.Id && b.DeletedAt == null).ToListAsync(ct))
            {
                var expected = "TEST-BANK-" + account.Id.ToString("D4", CultureInfo.InvariantCulture);
                if (!Matches(account.EncryptedAccountNumber, expected)) continue;
                account.EncryptedAccountNumber = Protect(expected);
                account.UpdatedAt = now;
                changedFields++;
                Record(account.EmployeeId, "bank", 1, now);
            }
            foreach (var statutory in await db.EmployeeStatutoryProfiles.Where(s => s.Id >= 1 && s.Id <= 9 && s.EmployeeId == s.Id && s.DeletedAt == null).ToListAsync(ct))
            {
                var suffix = statutory.Id.ToString("D3", CultureInfo.InvariantCulture);
                var count = 0;
                if (Matches(statutory.EncryptedEpfNumber, "TEST-EPF-" + suffix)) { statutory.EncryptedEpfNumber = Protect("TEST-EPF-" + suffix); count++; }
                if (Matches(statutory.EncryptedSocsoNumber, "TEST-SOCSO-" + suffix)) { statutory.EncryptedSocsoNumber = Protect("TEST-SOCSO-" + suffix); count++; }
                if (Matches(statutory.EncryptedEisNumber, "TEST-EIS-" + suffix)) { statutory.EncryptedEisNumber = Protect("TEST-EIS-" + suffix); count++; }
                if (Matches(statutory.EncryptedIncomeTaxNumber, "TEST-TAX-" + suffix)) { statutory.EncryptedIncomeTaxNumber = Protect("TEST-TAX-" + suffix); count++; }
                if (count == 0) continue;
                statutory.UpdatedAt = now;
                changedFields += count;
                Record(statutory.EmployeeId, "statutory", count, now);
            }
            long[] dependentEmployees = [1, 3, 3, 5, 6];
            foreach (var dependent in await db.EmployeeDependents.Where(d => d.Id >= 1 && d.Id <= 5 && d.DeletedAt == null).ToListAsync(ct))
            {
                var expected = "TEST-DEPENDENT-" + dependent.Id.ToString("D3", CultureInfo.InvariantCulture);
                if (dependent.EmployeeId != dependentEmployees[(int)dependent.Id - 1] || !Matches(dependent.EncryptedIcOrPassport, expected)) continue;
                dependent.EncryptedIcOrPassport = Protect(expected);
                dependent.UpdatedAt = now;
                changedFields++;
                Record(dependent.EmployeeId, "dependant", 1, now);
            }
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return changedFields;
        });
    }

    private static bool Matches(byte[]? stored, string expected) => stored is not null && stored.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(expected));
    private byte[] Protect(string value)
    {
        var encrypted = protector.Encrypt(value)!;
        if (protector.DecryptForAuthorizedView(encrypted) != value)
            throw new InvalidOperationException("Development data protection verification failed; changes were not saved.");
        return encrypted;
    }
    private void Record(long employeeId, string section, int count, DateTimeOffset now) => db.AuditLogs.Add(new AuditLog
    {
        EntityType = "DevelopmentSeedProtection", EntityId = employeeId, ActionTypeId = 159,
        ActionDescription = "Encrypted exact known development-seed placeholders; sample values unchanged.",
        MetadataJson = System.Text.Json.JsonSerializer.Serialize(new { Event = "SeedProtectionRepair", EmployeeId = employeeId, Section = section, FieldCount = count }),
        CreatedAt = now
    });
}

/// <summary>Development-only, non-blocking and idempotent maintenance for the original seed.</summary>
public sealed class DevelopmentProtectedDataInitializer(
    IServiceScopeFactory scopes, IWebHostEnvironment environment, ILogger<DevelopmentProtectedDataInitializer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!environment.IsDevelopment()) return;
        await Task.Yield();
        try
        {
            using var scope = scopes.CreateScope();
            var count = await scope.ServiceProvider.GetRequiredService<DevelopmentProtectedDataRepair>().RepairAsync(stoppingToken);
            if (count > 0) logger.LogInformation("Encrypted {FieldCount} known development-seed placeholder fields. These remain sample data.", count);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception)
        {
            // Do not log ciphertext, parameters or cryptographic error details.
            logger.LogWarning("Development seed protection repair did not complete. No partial repair was committed; retry on next startup.");
        }
    }
}
