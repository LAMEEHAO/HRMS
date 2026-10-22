using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace HRMS.Tests;

public sealed class RecruitmentFormConfigTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long _companySeed = 8800000;

    private sealed class TestAuditWriter(HrmsDbContext db) : IHrmsAuditWriter
    {
        public List<(string EntityType, AuditAction Action, long EntityId, string Description, object Metadata)> Records { get; } = [];

        public void Record(string entityType, AuditAction action, long entityId, string description, object metadata)
        {
            Records.Add((entityType, action, entityId, description, metadata));
            db.AuditLogs.Add(new AuditLog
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
            Record(entityType, action, entityId, description, new { section, changes });
        }
    }

    [Fact]
    public void DefaultSchema_HasSectionsAndLockReasons_OnAllForms()
    {
        foreach (var code in RecruitmentFormConfigService.FormCodes)
        {
            var schema = RecruitmentFormConfigService.GetDefaultSchema(code);
            Assert.NotEmpty(schema.Fields);

            foreach (var field in schema.Fields)
            {
                Assert.False(string.IsNullOrWhiteSpace(field.Section), $"Field '{field.Key}' in form '{code}' must have a Section.");

                if (field.LockVisible || field.LockRequired)
                {
                    Assert.False(string.IsNullOrWhiteSpace(field.LockReason), $"Locked field '{field.Key}' in form '{code}' must have a LockReason.");
                }
            }
        }
    }

    [Fact]
    public async Task LockedFields_CannotBeWeakened_ByCraftedPost()
    {
        var companyId = Interlocked.Increment(ref _companySeed);
        await using var db = fixture.NewContext();
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var service = new RecruitmentFormConfigService(db, memoryCache, new TestAuditWriter(db));

        // Submit crafted input where locked fields (FullName, PersonalEmail) are set to invisible & optional
        var craftedInputs = new List<FormFieldDefinition>
        {
            new() { Key = "FullName", CustomLabel = "Hacked Name", IsVisible = false, IsRequired = false },
            new() { Key = "PersonalEmail", CustomLabel = "Hacked Email", IsVisible = false, IsRequired = false }
        };

        await service.SaveFormConfigAsync(companyId, "apply", craftedInputs, actorId: 101);

        // Fetch back and assert locks were enforced by the server
        memoryCache.Clear();
        var effective = await service.GetFormConfigAsync(companyId, "apply");
        var fullName = effective.GetField("FullName");
        var email = effective.GetField("PersonalEmail");

        Assert.NotNull(fullName);
        Assert.True(fullName.IsVisible, "FullName must remain visible because LockVisible is true.");
        Assert.True(fullName.IsRequired, "FullName must remain required because LockRequired is true.");

        Assert.NotNull(email);
        Assert.True(email.IsVisible, "PersonalEmail must remain visible because LockVisible is true.");
        Assert.True(email.IsRequired, "PersonalEmail must remain required because LockRequired is true.");
    }

    [Fact]
    public async Task HiddenAndRequired_Combination_IsRejected()
    {
        var companyId = Interlocked.Increment(ref _companySeed);
        await using var db = fixture.NewContext();
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var service = new RecruitmentFormConfigService(db, memoryCache, new TestAuditWriter(db));

        // ExpectedSalary is not locked. Setting IsVisible = false and IsRequired = true should fail validation.
        var invalidInputs = new List<FormFieldDefinition>
        {
            new() { Key = "ExpectedSalary", CustomLabel = "Target Pay", IsVisible = false, IsRequired = true }
        };

        var ex = await Assert.ThrowsAsync<EmployeeRuleException>(() =>
            service.SaveFormConfigAsync(companyId, "apply", invalidInputs, actorId: 102));

        Assert.Contains("cannot be hidden and mandatory", ex.Message, StringComparison.OrdinalIgnoreCase);

        // Verify setting was NOT created in DB (no partial save)
        var settingKey = "recruitment_form_config_apply";
        var setting = await db.SystemSettings.FirstOrDefaultAsync(s => s.CompanyId == companyId && s.SettingKey == settingKey);
        Assert.Null(setting);
    }

    [Fact]
    public async Task Save_WritesAuditDiff_AndSkipsAuditWhenUnchanged()
    {
        var companyId = Interlocked.Increment(ref _companySeed);
        await using var db = fixture.NewContext();
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var auditWriter = new TestAuditWriter(db);
        var service = new RecruitmentFormConfigService(db, memoryCache, auditWriter);

        // 1. Initial customization
        var inputs = new List<FormFieldDefinition>
        {
            new() { Key = "ExpectedSalary", CustomLabel = "Desired Monthly Pay (RM)", IsVisible = true, IsRequired = true, HelpText = "Gross monthly in RM" }
        };

        await service.SaveFormConfigAsync(companyId, "apply", inputs, actorId: 201);

        // Check version 1
        memoryCache.Clear();
        var config1 = await service.GetFormConfigAsync(companyId, "apply");
        Assert.Equal(1, config1.Version);
        Assert.Equal("Desired Monthly Pay (RM)", config1.Label("ExpectedSalary"));
        Assert.True(config1.IsRequired("ExpectedSalary"));
        Assert.Equal("Gross monthly in RM", config1.Help("ExpectedSalary"));

        var initialAuditsCount = auditWriter.Records.Count;
        Assert.True(initialAuditsCount >= 1, "Audit entry should be written on initial save with changes.");
        Assert.Equal("RecruitmentFormConfig", auditWriter.Records.Last().EntityType);

        // 2. Save with no changes
        await service.SaveFormConfigAsync(companyId, "apply", inputs, actorId: 201);

        Assert.Equal(initialAuditsCount, auditWriter.Records.Count); // No new audit log written
        memoryCache.Clear();
        var config2 = await service.GetFormConfigAsync(companyId, "apply");
        Assert.Equal(1, config2.Version); // Version remains 1
    }

    [Fact]
    public async Task Version_IncrementsOnRealChange_AndResetVersionsAndAudits()
    {
        var companyId = Interlocked.Increment(ref _companySeed);
        await using var db = fixture.NewContext();
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var auditWriter = new TestAuditWriter(db);
        var service = new RecruitmentFormConfigService(db, memoryCache, auditWriter);

        // 1. First save -> version 1
        var inputs1 = new List<FormFieldDefinition>
        {
            new() { Key = "NoticePeriodDays", CustomLabel = "Notice Days", IsVisible = true, IsRequired = true }
        };
        await service.SaveFormConfigAsync(companyId, "apply", inputs1, actorId: 301);

        memoryCache.Clear();
        var configV1 = await service.GetFormConfigAsync(companyId, "apply");
        Assert.Equal(1, configV1.Version);

        // 2. Second save with change -> version 2
        var inputs2 = new List<FormFieldDefinition>
        {
            new() { Key = "NoticePeriodDays", CustomLabel = "Availability (Days)", IsVisible = true, IsRequired = false }
        };
        await service.SaveFormConfigAsync(companyId, "apply", inputs2, actorId: 301);

        memoryCache.Clear();
        var configV2 = await service.GetFormConfigAsync(companyId, "apply");
        Assert.Equal(2, configV2.Version);
        Assert.Equal("Availability (Days)", configV2.Label("NoticePeriodDays"));

        // 3. Reset to defaults -> version 3, setting deactivated, audit written
        var auditCountBeforeReset = auditWriter.Records.Count;
        await service.ResetFormConfigAsync(companyId, "apply", actorId: 301);

        memoryCache.Clear();
        var configV3 = await service.GetFormConfigAsync(companyId, "apply");
        Assert.Equal(3, configV3.Version);
        Assert.Equal("Notice period (days)", configV3.Label("NoticePeriodDays")); // Reverted to default label

        Assert.True(auditWriter.Records.Count > auditCountBeforeReset, "Reset should write an audit record with diff.");
        var resetAudit = auditWriter.Records.Last();
        Assert.Equal("RecruitmentFormConfig", resetAudit.EntityType);
        Assert.Contains("Reset", resetAudit.Description);
    }

    [Fact]
    public async Task JobApplication_FormConfigVersion_NullableForOldSubmissions_AndStoredForNew()
    {
        var companyId = Interlocked.Increment(ref _companySeed);
        await using var db = fixture.NewContext();

        // 1. Old application: has NULL FormConfigVersion
        var oldApp = new JobApplication
        {
            AppliedCompanyId = companyId,
            ApplicationNo = "APP-OLD-" + Guid.NewGuid().ToString("N")[..8],
            ApplicationDate = DateTimeOffset.UtcNow,
            FormConfigVersion = null
        };
        db.Add(oldApp);
        await db.SaveChangesAsync();

        var reloadedOld = await db.Set<JobApplication>().AsNoTracking().SingleAsync(a => a.Id == oldApp.Id);
        Assert.Null(reloadedOld.FormConfigVersion);

        // 2. New application with version 4
        var newApp = new JobApplication
        {
            AppliedCompanyId = companyId,
            ApplicationNo = "APP-NEW-" + Guid.NewGuid().ToString("N")[..8],
            ApplicationDate = DateTimeOffset.UtcNow,
            FormConfigVersion = 4
        };
        db.Add(newApp);
        await db.SaveChangesAsync();

        var reloadedNew = await db.Set<JobApplication>().AsNoTracking().SingleAsync(a => a.Id == newApp.Id);
        Assert.Equal(4, reloadedNew.FormConfigVersion);
    }
}
