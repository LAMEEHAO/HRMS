using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace HRMS.Tests;

public sealed class CompanyEmailSettingsTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static IConfiguration BuildConfig(Dictionary<string, string?>? values = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(values ?? new Dictionary<string, string?>()).Build();

    private static CompanyEmailSettingsService CreateService(
        HrmsDbContext db,
        IDataProtectionProvider? protection = null,
        IConfiguration? config = null,
        long? companyClaimId = null)
    {
        var claims = companyClaimId.HasValue
            ? new[] { new Claim(CompanyClaims.CompanyId, companyClaimId.Value.ToString()) }
            : Array.Empty<Claim>();
        var http = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) }
        };
        var audit = new HrmsAuditWriter(db, http);
        return new CompanyEmailSettingsService(
            db,
            protection ?? new EphemeralDataProtectionProvider(),
            config ?? BuildConfig(),
            audit);
    }

    private static async Task<(long CompanyA, long CompanyB)> CreateTwoCompaniesAsync(HrmsDbContext db)
    {
        var tag = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var a = new Company { CompanyCode = "EMA" + tag, CompanyName = "Email Co A " + tag, IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        var b = new Company { CompanyCode = "EMB" + tag, CompanyName = "Email Co B " + tag, IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Companies.AddRange(a, b);
        await db.SaveChangesAsync();
        return (a.Id, b.Id);
    }

    [Fact]
    public async Task Resolution_precedence_isolates_companies_falls_back_to_global_and_server_and_supports_reset()
    {
        await using var db = fixture.NewContext();
        // Clean any pre-existing global email sender row in the isolated test DB
        var oldGlobal = await db.SystemSettings
            .Where(s => s.CompanyId == null && s.SettingKey == CompanyEmailSettingsService.SettingKey)
            .ToListAsync();
        if (oldGlobal.Count > 0)
        {
            db.SystemSettings.RemoveRange(oldGlobal);
            await db.SaveChangesAsync();
        }

        var (companyA, companyB) = await CreateTwoCompaniesAsync(db);
        var protection = new EphemeralDataProtectionProvider();
        var serverConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["Recruitment:Smtp:Host"] = "smtp.server-fallback.test",
            ["Recruitment:Smtp:Port"] = "587",
            ["Recruitment:Smtp:Username"] = "fallback@server.test",
            ["Recruitment:Smtp:Password"] = "ServerPass!1",
            ["Recruitment:Smtp:From"] = "noreply@server.test",
            ["Recruitment:Smtp:FromName"] = "Server HQ"
        });
        var service = CreateService(db, protection, serverConfig);

        // 1. Server fallback when DB has no rows
        var initialA = await service.ResolveEffectiveAsync(companyA);
        Assert.NotNull(initialA);
        Assert.Equal("noreply@server.test", initialA.FromEmail);
        Assert.Equal("smtp.server-fallback.test", initialA.Host);
        Assert.Equal("ServerConfig", initialA.Source);

        // 2. Global DB default overrides server fallback
        await service.SaveAsync(null, new CompanyEmailSettingsWriteInput(
            FromEmail: "hr@global.test",
            FromName: "Global HR",
            ReplyTo: "help@global.test",
            UseCustomSmtp: true,
            SmtpHost: "mail.global.test",
            SmtpPort: 587,
            EnableSsl: true,
            SmtpUsername: "hr@global.test",
            SmtpPassword: "GlobalSecretPassword!99"), actorUserId: null);

        var globalResolved = await service.ResolveEffectiveAsync(companyA);
        Assert.NotNull(globalResolved);
        Assert.Equal("hr@global.test", globalResolved.FromEmail);
        Assert.Equal("Global HR", globalResolved.FromName);
        Assert.Equal("mail.global.test", globalResolved.Host);
        Assert.Equal("GlobalSecretPassword!99", globalResolved.Password);
        Assert.Equal("GlobalDatabase", globalResolved.Source);

        // 3. Company A overrides sender email only (inherits Global SMTP)
        await service.SaveAsync(companyA, new CompanyEmailSettingsWriteInput(
            FromEmail: "hr@companya.test",
            FromName: "Company A HR",
            ReplyTo: "reply@companya.test",
            UseCustomSmtp: false,
            SmtpHost: null,
            SmtpPort: 587,
            EnableSsl: true,
            SmtpUsername: null,
            SmtpPassword: null), actorUserId: null);

        var resolvedA = await service.ResolveEffectiveAsync(companyA);
        Assert.NotNull(resolvedA);
        Assert.Equal("hr@companya.test", resolvedA.FromEmail);
        Assert.Equal("Company A HR", resolvedA.FromName);
        Assert.Equal("reply@companya.test", resolvedA.ReplyTo);
        Assert.Equal("mail.global.test", resolvedA.Host);
        Assert.Equal("GlobalSecretPassword!99", resolvedA.Password);
        Assert.Equal("CompanySender+GlobalSmtp", resolvedA.Source);

        // 4. Company B overrides BOTH sender email and dedicated SMTP mailbox
        var savedB = await service.SaveAsync(companyB, new CompanyEmailSettingsWriteInput(
            FromEmail: "hr@companyb.test",
            FromName: "Company B HR",
            ReplyTo: null,
            UseCustomSmtp: true,
            SmtpHost: "smtp.companyb.test",
            SmtpPort: 465,
            EnableSsl: true,
            SmtpUsername: "mailer@companyb.test",
            SmtpPassword: "CompanyBSecret!42"), actorUserId: null);

        Assert.True(savedB.HasCompanyOverride);
        Assert.True(savedB.HasSmtpPassword);
        Assert.Equal("Company override", savedB.ScopeLabel);

        var resolvedB = await service.ResolveEffectiveAsync(companyB);
        Assert.NotNull(resolvedB);
        Assert.Equal("hr@companyb.test", resolvedB.FromEmail);
        Assert.Equal("smtp.companyb.test", resolvedB.Host);
        Assert.Equal(465, resolvedB.Port);
        Assert.Equal("mailer@companyb.test", resolvedB.Username);
        Assert.Equal("CompanyBSecret!42", resolvedB.Password);
        Assert.Equal("CompanyOverride", resolvedB.Source);

        // Company A must remain completely unaffected by Company B's override
        var recheckA = await service.ResolveEffectiveAsync(companyA);
        Assert.Equal("hr@companya.test", recheckA!.FromEmail);
        Assert.Equal("mail.global.test", recheckA.Host);

        // 5. Reset Company B to Global wipes custom SMTP override and restores inheritance
        await service.ResetToGlobalAsync(companyB, savedB.RowVersion, actorUserId: null);
        var afterResetB = await service.ResolveEffectiveAsync(companyB);
        Assert.Equal("hr@global.test", afterResetB!.FromEmail);
        Assert.Equal("mail.global.test", afterResetB.Host);

        var viewAfterResetB = await service.GetViewAsync(companyB);
        Assert.False(viewAfterResetB.HasCompanyOverride);
        Assert.True(viewAfterResetB.IsInheritedFromGlobal);
        Assert.Equal("Inherited from Global", viewAfterResetB.ScopeLabel);
    }

    [Fact]
    public async Task Password_is_encrypted_at_rest_preserved_when_blank_redacted_in_audit_and_hidden_from_safe_parameters()
    {
        await using var db = fixture.NewContext();
        var (companyA, _) = await CreateTwoCompaniesAsync(db);
        var protection = new EphemeralDataProtectionProvider();
        var service = CreateService(db, protection, BuildConfig(), companyClaimId: companyA);

        const string secretPass = "SuperSecretMailbox#2026!";
        var saved = await service.SaveAsync(companyA, new CompanyEmailSettingsWriteInput(
            FromEmail: "people@companya.test",
            FromName: "People Ops",
            ReplyTo: null,
            UseCustomSmtp: true,
            SmtpHost: "mail.companya.test",
            SmtpPort: 587,
            EnableSsl: true,
            SmtpUsername: "people@companya.test",
            SmtpPassword: secretPass), actorUserId: null);

        // Raw DB row must be sensitive and must NOT contain plaintext password
        var dbRow = await db.SystemSettings.AsNoTracking()
            .SingleAsync(s => s.CompanyId == companyA && s.SettingKey == CompanyEmailSettingsService.SettingKey);
        Assert.True(dbRow.IsSensitive);
        Assert.DoesNotContain(secretPass, dbRow.ValueJson, StringComparison.Ordinal);

        // Audit logs must NOT contain plaintext password
        var auditRows = await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityType == "SystemSetting" && a.EntityId == dbRow.Id)
            .ToListAsync();
        Assert.NotEmpty(auditRows);
        Assert.All(auditRows, a =>
        {
            Assert.DoesNotContain(secretPass, a.ActionDescription ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain(secretPass, a.MetadataJson ?? string.Empty, StringComparison.Ordinal);
        });

        // Ordinary safe parameter listing must NEVER expose the sensitive email row
        var http = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(CompanyClaims.CompanyId, companyA.ToString())], "test"))
            }
        };
        var paramService = new SystemParameterService(db, new CurrentCompanyContext(http));
        var safeParams = await paramService.GetSafeParametersForScopeAsync(companyA);
        Assert.DoesNotContain(safeParams, p => p.Code == CompanyEmailSettingsService.ParameterCode);

        // Editing FromName while leaving password blank preserves the existing encrypted password
        await service.SaveAsync(companyA, new CompanyEmailSettingsWriteInput(
            FromEmail: "people@companya.test",
            FromName: "People Ops Team",
            ReplyTo: "support@companya.test",
            UseCustomSmtp: true,
            SmtpHost: "mail.companya.test",
            SmtpPort: 587,
            EnableSsl: true,
            SmtpUsername: "people@companya.test",
            SmtpPassword: "",
            RowVersion: saved.RowVersion), actorUserId: null);

        var resolved = await service.ResolveEffectiveAsync(companyA);
        Assert.NotNull(resolved);
        Assert.Equal("People Ops Team", resolved.FromName);
        Assert.Equal("support@companya.test", resolved.ReplyTo);
        Assert.Equal(secretPass, resolved.Password);
    }

    [Fact]
    public async Task Validation_rejects_bad_emails_header_injection_and_invalid_smtp_and_recruitment_settings_reads_db()
    {
        await using var db = fixture.NewContext();
        var (companyA, _) = await CreateTwoCompaniesAsync(db);
        var protection = new EphemeralDataProtectionProvider();
        var emptyConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["Recruitment:PublicBaseUrl"] = "https://hrms.example.test"
        });
        var service = CreateService(db, protection, emptyConfig);

        // Reject invalid inputs
        var badErrors = service.ValidateInput(companyA, new CompanyEmailSettingsWriteInput(
            FromEmail: "bad-email\r\nBcc:evil@x.com",
            FromName: "Bad\nName",
            ReplyTo: "not-an-email",
            UseCustomSmtp: true,
            SmtpHost: "https://mail.bad.test",
            SmtpPort: 70000,
            EnableSsl: true,
            SmtpUsername: "user@bad.test",
            SmtpPassword: ""), hasExistingPassword: false, hasFallbackSmtp: false);

        Assert.Contains(badErrors, e => e.Field == nameof(CompanyEmailSettingsWriteInput.FromEmail));
        Assert.Contains(badErrors, e => e.Field == nameof(CompanyEmailSettingsWriteInput.FromName));
        Assert.Contains(badErrors, e => e.Field == nameof(CompanyEmailSettingsWriteInput.ReplyTo));
        Assert.Contains(badErrors, e => e.Field == nameof(CompanyEmailSettingsWriteInput.SmtpHost));
        Assert.Contains(badErrors, e => e.Field == nameof(CompanyEmailSettingsWriteInput.SmtpPort));
        Assert.Contains(badErrors, e => e.Field == nameof(CompanyEmailSettingsWriteInput.SmtpPassword));

        // RecruitmentSettings.EmailConfigurationIssue sees DB-configured SMTP even with empty appsettings
        await service.SaveAsync(companyA, new CompanyEmailSettingsWriteInput(
            FromEmail: "recruit@companya.test",
            FromName: "Company A Recruiting",
            ReplyTo: null,
            UseCustomSmtp: true,
            SmtpHost: "mail.companya.test",
            SmtpPort: 587,
            EnableSsl: true,
            SmtpUsername: "recruit@companya.test",
            SmtpPassword: "ValidPassword!1"), actorUserId: null);

        var recSettings = new RecruitmentSettings(db, emptyConfig, service);
        Assert.Null(recSettings.EmailConfigurationIssue(companyA));
    }

    [Fact]
    public async Task Accounting_fallback_uses_company_db_override_first_and_falls_back_to_Smtp_section()
    {
        await using var db = fixture.NewContext();
        var oldGlobal = await db.SystemSettings
            .Where(s => s.CompanyId == null && s.SettingKey == CompanyEmailSettingsService.SettingKey)
            .ToListAsync();
        if (oldGlobal.Count > 0)
        {
            db.SystemSettings.RemoveRange(oldGlobal);
            await db.SaveChangesAsync();
        }

        var (companyA, companyB) = await CreateTwoCompaniesAsync(db);
        var accConfig = BuildConfig(new Dictionary<string, string?>
        {
            ["Smtp:Host"] = "smtp.accounting.test",
            ["Smtp:Port"] = "587",
            ["Smtp:EnableSsl"] = "true",
            ["Smtp:User"] = "billing@accounting.test",
            ["Smtp:Password"] = "AccSecret!1",
            ["Smtp:From"] = "billing@accounting.test"
        });
        var service = CreateService(db, new EphemeralDataProtectionProvider(), accConfig);

        // Company B with no DB row falls back to Smtp:*
        var fallbackB = await service.ResolveEffectiveAsync(companyB, preferAccountingFallback: true);
        Assert.NotNull(fallbackB);
        Assert.Equal("billing@accounting.test", fallbackB.FromEmail);
        Assert.Equal("smtp.accounting.test", fallbackB.Host);

        // Company A with DB override uses Company A's sender email
        await service.SaveAsync(companyA, new CompanyEmailSettingsWriteInput(
            FromEmail: "finance@companya.test",
            FromName: "Company A Finance",
            ReplyTo: null,
            UseCustomSmtp: false,
            SmtpHost: null,
            SmtpPort: 587,
            EnableSsl: true,
            SmtpUsername: null,
            SmtpPassword: null), actorUserId: null);

        var overrideA = await service.ResolveEffectiveAsync(companyA, preferAccountingFallback: true);
        Assert.NotNull(overrideA);
        Assert.Equal("finance@companya.test", overrideA.FromEmail);
        Assert.Equal("Company A Finance", overrideA.FromName);
        Assert.Equal("smtp.accounting.test", overrideA.Host);
    }
}
