using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class AccountEmailFlowTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private const string OldDefaultPassword = "Welcome@2026!x"; // what every new account used to start with

    private static string Unique(string name) => $"{name}.{Guid.NewGuid():N}@example.com";

    private PasswordResetService ResetService(HrmsDbContext db) =>
        new(db, SqlServerFixture.Hasher, Options.Create(new AuthenticationOptions()));

    private static RecruitmentSettings Settings(HrmsDbContext db) =>
        new(db, new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Recruitment:PublicBaseUrl"] = "https://hrms.example.com" }).Build());

    private PasswordLinkService Links(HrmsDbContext db, RecordingEmailSender sender) =>
        new(db, ResetService(db), sender, Settings(db), NullLogger<PasswordLinkService>.Instance);

    private ForgotPasswordModel ForgotPage(HrmsDbContext db, RecordingEmailSender sender) =>
        new(Links(db, sender), new PasswordResetThrottle(),
            Options.Create(new AuthenticationOptions { ForgotPasswordMinimumResponseMilliseconds = 0 }),
            NullLogger<ForgotPasswordModel>.Instance)
        {
            PageContext = new PageContext(new ActionContext(new DefaultHttpContext(), new RouteData(), new PageActionDescriptor()))
        };

    [Fact]
    public async Task Forgot_password_answers_the_same_and_mails_only_the_valid_account_at_its_stored_email()
    {
        var storedEmail = "Valid.User." + Guid.NewGuid().ToString("N") + "@Example.com"; // stored with mixed case
        await fixture.AddUserAsync(storedEmail);
        var inactive = Unique("inactive");
        await fixture.AddUserAsync(inactive, active: false);
        var sender = new RecordingEmailSender();

        async Task<string?> Ask(string typed)
        {
            await using var db = fixture.NewContext();
            var page = ForgotPage(db, sender);
            page.Email = typed;
            Assert.IsType<PageResult>(await page.OnPostAsync(Ct));
            return page.Message;
        }

        var unknownAnswer = await Ask(Unique("nobody"));
        var inactiveAnswer = await Ask(inactive);
        var validAnswer = await Ask("  " + storedEmail.ToLowerInvariant() + " "); // typed differently from how it is stored

        Assert.Equal(ForgotPasswordModel.ResponseMessage, unknownAnswer);
        Assert.Equal(unknownAnswer, inactiveAnswer);
        Assert.Equal(unknownAnswer, validAnswer);

        var mail = Assert.Single(sender.Resets);
        Assert.Equal(storedEmail, mail.Email); // the address on the user record, not the typed one
        Assert.StartsWith("https://hrms.example.com/ResetPassword?email=" + Uri.EscapeDataString(storedEmail) + "&token=", mail.Url);
        Assert.Empty(sender.Messages);
    }

    [Fact]
    public async Task Reset_token_works_once_even_when_used_concurrently_and_keeps_an_admin_lock()
    {
        var email = Unique("reset");
        var locked = DateTimeOffset.UtcNow.AddHours(-1);
        var id = await fixture.AddUserAsync(email, lockedAt: locked, failedAttempts: 5);
        string token;
        await using (var db = fixture.NewContext())
            token = (await ResetService(db).CreateTokenAsync(email, null, Ct))!;

        var attempts = await Task.WhenAll(Enumerable.Range(0, 8).Select(async n =>
        {
            await using var db = fixture.NewContext(); // one context per parallel request, as in production
            var password = $"New-Passw0rd!{n}x";
            return (Password: password, Succeeded: await ResetService(db).ResetPasswordAsync(email, token, password, Ct));
        }));

        var winner = Assert.Single(attempts, attempt => attempt.Succeeded);
        await using (var db = fixture.NewContext())
            Assert.False(await ResetService(db).ResetPasswordAsync(email, token, "Another-Passw0rd!x", Ct)); // and never again

        var user = await fixture.GetUserAsync(id);
        Assert.Equal(PasswordVerificationResult.Success, SqlServerFixture.Hasher.VerifyHashedPassword(user, user.PasswordHash, winner.Password));
        Assert.NotNull(user.PasswordChangedAt);
        Assert.False(user.MustChangePassword);
        Assert.Equal(locked, user.LockedAt); // a reset never lifts a lock
        Assert.Equal(5, user.FailedLoginAttempts);
    }

    [Fact]
    public async Task Expired_token_and_a_token_for_another_email_fail()
    {
        var owner = Unique("owner");
        var other = Unique("other");
        var expired = Unique("expired");
        var ownerId = await fixture.AddUserAsync(owner);
        await fixture.AddUserAsync(other);
        var expiredId = await fixture.AddUserAsync(expired);

        string ownerToken, expiredToken;
        await using (var db = fixture.NewContext())
        {
            ownerToken = (await ResetService(db).CreateTokenAsync(owner, null, Ct))!;
            expiredToken = (await ResetService(db).CreateTokenAsync(expired, null, Ct))!;
            await db.PasswordResetTokens.Where(t => t.UserId == expiredId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct);
        }

        var beforeExpired = (await fixture.GetUserAsync(expiredId)).PasswordHash;
        await using (var db = fixture.NewContext())
        {
            Assert.False(await ResetService(db).ResetPasswordAsync(expired, expiredToken, "New-Passw0rd!x", Ct));
            Assert.False(await ResetService(db).ResetPasswordAsync(other, ownerToken, "New-Passw0rd!x", Ct)); // someone else's email
        }

        Assert.Equal(beforeExpired, (await fixture.GetUserAsync(expiredId)).PasswordHash);
        await using (var db = fixture.NewContext())
        {
            // The failed attempts did not burn the owner's token.
            Assert.True(await ResetService(db).ResetPasswordAsync(owner, ownerToken, "New-Passw0rd!x", Ct));
        }
        Assert.NotNull((await fixture.GetUserAsync(ownerId)).PasswordChangedAt);
    }

    [Fact]
    public async Task A_new_account_cannot_sign_in_with_the_old_default_password()
    {
        var sender = new RecordingEmailSender();
        var first = Unique("newhire1");
        var second = Unique("newhire2");
        await using (var db = fixture.NewContext())
        {
            var creation = CreationService(db);
            await creation.CreateLoginAsync(new Employee { Id = 1 }, new EmployeeCreationService.LoginPlan(first, 1), new GrantableUserGroup(1, "G", "Group"), Ct);
        }
        await using (var db = fixture.NewContext())
        {
            var creation = CreationService(db);
            await creation.CreateLoginAsync(new Employee { Id = 2 }, new EmployeeCreationService.LoginPlan(second, 1), new GrantableUserGroup(1, "G", "Group"), Ct);
        }

        await using var check = fixture.NewContext();
        var authentication = new AuthenticationService(check, SqlServerFixture.Hasher, Options.Create(new AuthenticationOptions()));
        Assert.False((await authentication.AuthenticateAsync(first, OldDefaultPassword, null, Ct)).Succeeded);
        Assert.False((await authentication.AuthenticateAsync(second, OldDefaultPassword, null, Ct)).Succeeded);

        var a = await check.Users.AsNoTracking().SingleAsync(u => u.Email == first);
        var b = await check.Users.AsNoTracking().SingleAsync(u => u.Email == second);
        Assert.NotEqual(a.PasswordHash, b.PasswordHash); // each account starts with its own random, unknown password
        Assert.True(a.MustChangePassword);
        Assert.Null(a.PasswordChangedAt);

        // The only way in is the setup link, which goes to the stored login email.
        var links = Links(check, sender);
        Assert.Equal(SetupLinkResult.Sent, await links.SendSetupLinkAsync(a.Id, Ct));
        var message = Assert.Single(sender.Messages);
        Assert.Equal(first, message.To);
    }

    [Fact]
    public async Task Add_employee_rejects_a_missing_invalid_or_duplicate_login_email()
    {
        static NewEmployeeLoginAccount Login(string? email, long? group = 1) => new() { CreateLogin = true, LoginEmail = email, UserGroupId = group };

        foreach (var bad in new string?[] { null, "", "   ", "not-an-email", "someone@localhost", "two words@example.com", new string('a', 320) + "@example.com" })
            Assert.Throws<EmployeeRuleException>(() => EmployeeCreationService.ValidateLogin(Login(bad)));
        Assert.Throws<EmployeeRuleException>(() => EmployeeCreationService.ValidateLogin(Login("ok@example.com", group: null)));

        var taken = Unique("taken");
        await fixture.AddUserAsync(taken);
        var plan = EmployeeCreationService.ValidateLogin(Login(taken.ToUpperInvariant()));
        Assert.Equal(taken.ToLowerInvariant(), plan!.Email);

        await using var db = fixture.NewContext();
        var duplicate = await Assert.ThrowsAsync<EmployeeRuleException>(() => CreationService(db).EnsureLoginEmailFreeAsync(plan.Email, Ct));
        Assert.Equal(EmployeeCreationService.DuplicateLoginEmailMessage, duplicate.Message);
        await CreationService(db).EnsureLoginEmailFreeAsync(Unique("free"), Ct); // an unused email passes
    }

    /// <summary>
    /// EmployeeCreationService wired only with what the login steps touch (the other dependencies
    /// belong to the employee-record steps, which these tests do not run).
    /// </summary>
    private static EmployeeCreationService CreationService(HrmsDbContext db)
    {
        var http = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(CompanyClaims.CompanyId, "1")], "test"))
            }
        };
        var audit = new HrmsAuditWriter(db, http);
        var lifecycle = new EmployeeLifecycleService(db, audit, http, new CurrentCompanyContext(http), null!);
        return new EmployeeCreationService(db, lifecycle, audit, null!, null!, SqlServerFixture.Hasher, null!);
    }
}
