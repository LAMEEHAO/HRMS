using HrmsLogin.Pages;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Configuration;
using Xunit;
namespace HRMS.Tests;
public sealed class LanguageSwitchTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("zh-CN")]
    [InlineData("ms")]
    public async Task Switching_language_sets_only_language_cookie(string culture)
    {
        var context=new DefaultHttpContext();context.Request.Headers.Accept="application/json";
        var model=new LanguageModel(null!){PageContext=new PageContext{HttpContext=context}};
        var result=await model.OnPostAsync(culture,"/Dashboard",default);
        Assert.IsType<JsonResult>(result);
        var cookies=context.Response.Headers.SetCookie.ToArray();
        Assert.Single(cookies);Assert.StartsWith(AppCultures.CookieName+"="+culture,cookies[0]);
        Assert.Equal(culture,RequestLanguageMiddleware.Resolve(new DefaultHttpContext{Request={Headers={Cookie=AppCultures.CookieName+"="+culture}}}));
    }
    [Fact]
    public async Task Unsupported_language_does_not_write_cookies()
    {
        var context=new DefaultHttpContext();var model=new LanguageModel(null!){PageContext=new PageContext{HttpContext=context}};
        Assert.IsType<BadRequestResult>(await model.OnPostAsync("invalid","/",default));
        Assert.False(context.Response.Headers.ContainsKey("Set-Cookie"));
    }
}

public sealed class LoginLanguagePreferenceTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static async Task EnsurePreferencesTableAsync(HrmsLogin.Data.HrmsDbContext db)
    {
        var sql = await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/189_UserLanguagePreference.sql"));
        foreach (var batch in System.Text.RegularExpressions.Regex.Split(sql, @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(batch))
                await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlRawAsync(db.Database, batch);
        }
    }

    [Fact]
    public async Task Login_keeps_language_chosen_on_login_page_and_updates_saved_preference()
    {
        await using var db = fixture.NewContext();
        await EnsurePreferencesTableAsync(db);
        var company = ModuleAuditTestSetup.Company(); db.Add(company); await db.SaveChangesAsync();
        var seeded = await ModuleAuditTestSetup.CreateAsync(db, company.Id, admin: false);
        var prefs = new UserLanguagePreferenceService(db, Microsoft.Extensions.Logging.Abstractions.NullLogger<UserLanguagePreferenceService>.Instance);
        await prefs.SetAsync(seeded.UserId, AppCultures.English);

        var context = new DefaultHttpContext();
        context.Request.Headers.Cookie = $"{AppCultures.CookieName}=zh-CN";
        var model = new LoginModel(null!, null!, null!, null!, db, prefs)
        {
            PageContext = new PageContext { HttpContext = context }
        };

        await model.ApplyLanguagePreferenceAsync(seeded.UserId, default);

        Assert.False(context.Response.Headers.ContainsKey("Set-Cookie"));
        Assert.Equal("zh-CN", await prefs.GetAsync(seeded.UserId));
    }

    [Fact]
    public async Task Login_restores_saved_preference_when_no_language_cookie_is_set()
    {
        await using var db = fixture.NewContext();
        await EnsurePreferencesTableAsync(db);
        var company = ModuleAuditTestSetup.Company(); db.Add(company); await db.SaveChangesAsync();
        var seeded = await ModuleAuditTestSetup.CreateAsync(db, company.Id, admin: false);
        var prefs = new UserLanguagePreferenceService(db, Microsoft.Extensions.Logging.Abstractions.NullLogger<UserLanguagePreferenceService>.Instance);
        await prefs.SetAsync(seeded.UserId, "ms");

        var context = new DefaultHttpContext();
        var model = new LoginModel(null!, null!, null!, null!, db, prefs)
        {
            PageContext = new PageContext { HttpContext = context }
        };

        await model.ApplyLanguagePreferenceAsync(seeded.UserId, default);

        var cookies = context.Response.Headers.SetCookie.ToArray();
        Assert.Single(cookies);
        Assert.StartsWith($"{AppCultures.CookieName}=ms", cookies[0]);
    }

    [Fact]
    public async Task Forgot_password_email_uses_active_login_page_language_over_saved_account_preference()
    {
        await using var db = fixture.NewContext();
        await EnsurePreferencesTableAsync(db);
        var company = ModuleAuditTestSetup.Company(); db.Add(company); await db.SaveChangesAsync();
        var seeded = await ModuleAuditTestSetup.CreateAsync(db, company.Id, admin: false);
        var account = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
            db.Users, u => u.Id == seeded.UserId);
        var prefs = new UserLanguagePreferenceService(db, Microsoft.Extensions.Logging.Abstractions.NullLogger<UserLanguagePreferenceService>.Instance);
        await prefs.SetAsync(seeded.UserId, AppCultures.English);

        var template = new HrmsLogin.Models.SystemEmailTemplate
        {
            Code = "PASSWORD_RESET:ms",
            CompanyId = null,
            UpdatedBy = seeded.UserId,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Add(template);
        await db.SaveChangesAsync();
        var version = new HrmsLogin.Models.SystemEmailTemplateVersion
        {
            TemplateId = template.Id,
            VersionNo = 1,
            Subject = "Tetapkan semula kata laluan HRMS anda",
            Body = "Gunakan pautan ini:\n{{ActionLink}}",
            CreatedBy = seeded.UserId,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(version);
        await db.SaveChangesAsync();
        template.PublishedVersionId = version.Id;
        await db.SaveChangesAsync();

        var sender = new RecordingEmailSender();
        var resets = new HrmsLogin.Services.PasswordResetService(
            db,
            SqlServerFixture.Hasher,
            Microsoft.Extensions.Options.Options.Create(new HrmsLogin.Options.AuthenticationOptions()));
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { { "Recruitment:PublicBaseUrl", "https://hrms.example.invalid" } })
            .Build();
        var settings = new HrmsLogin.Services.RecruitmentSettings(db, config);
        var renderer = new HrmsLogin.Services.EmailTemplateRenderer(
            db,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<HrmsLogin.Services.EmailTemplateRenderer>.Instance);
        var links = new HrmsLogin.Services.PasswordLinkService(
            db,
            resets,
            sender,
            settings,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<HrmsLogin.Services.PasswordLinkService>.Instance,
            renderer);

        using var throttle = new HrmsLogin.Services.PasswordResetThrottle();
        var context = new DefaultHttpContext();
        context.Request.Headers.Cookie = $"{AppCultures.CookieName}=ms";
        var forgot = new ForgotPasswordModel(
            links,
            throttle,
            Microsoft.Extensions.Options.Options.Create(new HrmsLogin.Options.AuthenticationOptions { ForgotPasswordMinimumResponseMilliseconds = 0 }),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ForgotPasswordModel>.Instance)
        {
            Email = account.Email,
            PageContext = new PageContext { HttpContext = context }
        };

        await forgot.OnPostAsync(default);

        var pageMail = Assert.Single(sender.Messages);
        Assert.Equal("Tetapkan semula kata laluan HRMS anda", pageMail.Subject);

        await links.SendResetLinkAsync(account.Email, null, default);
        Assert.Equal(2, sender.Messages.Count);
        Assert.Equal(HrmsLogin.Services.EmailTemplateCatalog.Find("PASSWORD_RESET").Subject, sender.Messages[1].Subject);
    }
}
