using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.DataProtection;
using AuthenticationOptions = HrmsLogin.Options.AuthenticationOptions;
using HrmsAuthenticationService = HrmsLogin.Services.AuthenticationService;

/// <summary>
/// Part B checks: login account on Add Employee, the user-group grant rule, the onboarding
/// default password, forced password change and the must-change middleware. Runs inside the
/// caller's rolled-back transaction; every row written here disappears with it. The test
/// default password is random per run and never printed.
/// </summary>
static class PartB
{
    static void Assert(bool ok, string message) { if (!ok) throw new Exception(message); Console.WriteLine("PASS " + message); }

    static async Task RejectWith(Func<Task> action, string? expected, string message)
    {
        try { await action(); }
        catch (EmployeeRuleException ex)
        {
            if (expected != null && ex.Message != expected) throw new Exception($"Wrong rejection for '{message}': {ex.Message}");
            Console.WriteLine("PASS " + message);
            return;
        }
        throw new Exception("Expected rejection: " + message);
    }

    public static async Task Run(HrmsDbContext db, IHttpContextAccessor http, ISystemParameterService parameters, PersonalDataProtector protection,
        EmployeeCreationService creation, IOnboardingPasswordProvider onboarding, IPasswordHasher<UserAccount> hasher, string testDefault,
        Func<string, EmployeeCreationInput> newInput, Func<string> newIdentity, long companyId, CancellationToken ct)
    {
        var suffix = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var now = DateTimeOffset.UtcNow;
        var today = EmployeeLifecycleService.Today;
        string NewEmail() => $"RB.Login.{Guid.NewGuid():N}@Example.Invalid";
        EmployeeCreationInput WithLogin(string email, long groupId)
        {
            var input = newInput(newIdentity());
            input.LoginAccount = new() { CreateLogin = true, LoginEmail = email, UserGroupId = groupId };
            return input;
        }
        async Task<long[]> Counts() => [await db.Employees.CountAsync(), await db.EmployeePersonalProfiles.CountAsync(), await db.EmployeeContactDetails.CountAsync(),
            await db.Users.CountAsync(), await db.UserRoles.CountAsync(), await db.AuditLogs.CountAsync()];
        const string countsLabel = "employee, profile, contact, users, user_roles and audit counts unchanged";

        var navOptions = new NavigationOptions { DatabaseDriven = true, CacheSeconds = 0 };
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var navigation = new NavigationPermissionService(db, new RoleDashboardCatalog(), cache, new NavigationCacheSignal(),
            Options.Create(navOptions), NullLogger<NavigationPermissionService>.Instance);
        var systemCodes = navOptions.EffectiveSystemAccountRoleCodes.ToArray();
        var systemRoleIds = await db.Roles.Where(r => systemCodes.Contains(r.RoleCode)).Select(r => r.Id).ToListAsync(ct);
        var superAdminRole = await db.Roles.Where(r => r.RoleCode == "SUPER_ADMIN" && r.IsActive && r.DeletedAt == null).Select(r => r.Id).FirstAsync(ct);
        var developerRole = await db.Roles.Where(r => r.RoleCode == "SYSTEM_DEVELOPER" && r.IsActive && r.DeletedAt == null).Select(r => (long?)r.Id).FirstOrDefaultAsync(ct);

        // Test groups and a test module (rollback only). openRole has no permission rows, so anyone may give it.
        var employeeGroup = await db.Modules.Where(m => m.ModuleCode == "EMPLOYEE" && m.ModuleType == "GROUP" && m.ParentModuleId == null && m.IsActive && m.DeletedAt == null).Select(m => m.Id).FirstAsync(ct);
        var module = new Module
        {
            ModuleCode = $"RB_GRANT_{suffix}", ModuleName = "Rollback grant test", ParentModuleId = employeeGroup, ModuleType = "PAGE",
            RouteSlug = $"rb-grant-{suffix.ToLowerInvariant()}", SortOrder = 999, IsActive = true, SupportsCreate = true, SupportsEdit = true,
            SupportsDelete = false, IsSensitive = true, WorkspaceScope = "COMPANY", DataScope = "COMPANY", CreatedAt = now
        };
        db.Modules.Add(module);
        Role NewRole(string code) => new() { RoleCode = $"RB_{code}_{suffix}", RoleName = $"Rollback {code.ToLowerInvariant()} group {suffix}", IsActive = true, CreatedAt = now };
        var openRole = NewRole("OPEN"); var actorRole = NewRole("ACTOR"); var viewRole = NewRole("VIEW"); var richRole = NewRole("RICH"); var sensitiveRole = NewRole("SENSITIVE");
        db.Roles.AddRange(openRole, actorRole, viewRole, richRole, sensitiveRole);
        await db.SaveChangesAsync(ct);
        db.RoleModulePermissions.AddRange(
            // The actor: view only on the test module.
            new RoleModulePermission { CompanyId = companyId, RoleId = actorRole.Id, ModuleId = module.Id, CanView = true },
            // Grantable: view on the module, plus can_delete which the module does not support (so it grants nothing),
            // plus view on the EMPLOYEE group, covered because the actor sees a page below it.
            new RoleModulePermission { CompanyId = companyId, RoleId = viewRole.Id, ModuleId = module.Id, CanView = true, CanDelete = true },
            new RoleModulePermission { CompanyId = companyId, RoleId = viewRole.Id, ModuleId = employeeGroup, CanView = true },
            // Not grantable: create / view sensitive the actor does not hold.
            new RoleModulePermission { CompanyId = companyId, RoleId = richRole.Id, ModuleId = module.Id, CanView = true, CanCreate = true },
            new RoleModulePermission { CompanyId = companyId, RoleId = sensitiveRole.Id, ModuleId = module.Id, CanView = true, CanViewSensitive = true });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        // (a) Full create with a login account and one group.
        var email = NewEmail();
        var fullInput = WithLogin(email, openRole.Id);
        var created = await creation.CreateAsync(fullInput, ct);
        db.ChangeTracker.Clear();
        var account = await db.Users.AsNoTracking().SingleAsync(u => u.EmployeeId == created.EmployeeId, ct);
        Assert(account.Email == email.ToLowerInvariant() && created.LoginEmail == account.Email && created.UserId == account.Id && created.UserGroupName == openRole.RoleName,
            "login account linked to the new employee with the email stored lower-case");
        Assert(account.PasswordHash != testDefault && hasher.VerifyHashedPassword(account, account.PasswordHash, testDefault) != PasswordVerificationResult.Failed,
            "login password is the hashed onboarding default");
        Assert(account.MustChangePassword && account.IsActive && account.FailedLoginAttempts == 0 && account.PasswordChangedAt == null && account.LockedAt == null && account.DeletedAt == null,
            "new login is active and must change the password (never changed yet)");
        var memberships = await db.UserRoles.AsNoTracking().Where(r => r.UserId == account.Id).ToListAsync(ct);
        Assert(memberships.Count == 1 && memberships[0].IsPrimary && memberships[0].RoleId == openRole.Id && memberships[0].ValidFrom == today && memberships[0].ValidUntil == null,
            "exactly one primary user_roles row valid from today");
        Assert(!await db.UserCompanyAccesses.AnyAsync(a => a.UserId == account.Id, ct), "no user_company_access row is written for the new login");
        var choices = await new CompanyContextService(db).GetAllowedAsync(account.Id, ct);
        Assert(choices.Count == 1 && choices[0].Id == companyId && choices[0].IsDefault && choices[0].IsHomeCompany,
            "employee-linked login without user_company_access resolves exactly its home company (Login + company guard)");
        var signIn = await new HrmsAuthenticationService(db, hasher, Options.Create(new AuthenticationOptions())).AuthenticateAsync(account.Email, testDefault, "127.0.0.1", ct);
        Assert(signIn.Succeeded && signIn.User?.MustChangePassword == true && signIn.RoleCode == openRole.RoleCode,
            "new login signs in with the default password, flagged must-change, in its group");
        var mixedCase = await new HrmsAuthenticationService(db, hasher, Options.Create(new AuthenticationOptions())).AuthenticateAsync(email, testDefault, "127.0.0.1", ct);
        Assert(mixedCase.Succeeded, "sign-in accepts the login email typed in a different case");
        db.ChangeTracker.Clear();
        var audits = await db.AuditLogs.AsNoTracking()
            .Where(a => (a.EntityType == "Employee" && a.EntityId == created.EmployeeId) || (a.EntityType == "UserAccount" && a.EntityId == account.Id)).ToListAsync(ct);
        Assert(audits.Count(a => a.EntityType == "Employee") == 1 && audits.Count(a => a.EntityType == "UserAccount") == 1, "two audit entries: Employee Create and UserAccount Create");
        var accountAudit = audits.Single(a => a.EntityType == "UserAccount").MetadataJson ?? "";
        var forbidden = new[] { testDefault, account.PasswordHash, fullInput.Personal.IdentityNumber!, "EPF-RB-1", "SOCSO-RB-1", "1234567890", "1234-5678-90", "RB-DEP-01" };
        Assert(accountAudit.Contains("\"mustChangePassword\":true") && accountAudit.Contains($"\"roleId\":{openRole.Id}") && accountAudit.Contains($"\"employeeId\":{created.EmployeeId}")
            && !audits.Any(a => forbidden.Any((a.MetadataJson ?? "").Contains)) && !audits.Any(a => (a.ActionDescription ?? "").Contains(testDefault)),
            "UserAccount audit holds ids and flags only: no password, hash, identity, statutory or bank numbers");

        // Administrator login controls use current database membership and remain company-scoped.
        var currentCompany = new CurrentCompanyContext(http);
        var accountAdministration = new AccountAdministrationService(db, navigation, currentCompany,
            new CompanyTimeService(db, currentCompany), new HrmsAuditWriter(db, http));
        await accountAdministration.SetEnabledAsync(created.EmployeeId, false, http.HttpContext!.User, ct);
        db.ChangeTracker.Clear();
        Assert(!(await new HrmsAuthenticationService(db, hasher, Options.Create(new AuthenticationOptions()))
                .AuthenticateAsync(account.Email, testDefault, "127.0.0.1", ct)).Succeeded,
            "administrator disable blocks login immediately");
        await accountAdministration.SetEnabledAsync(created.EmployeeId, true, http.HttpContext!.User, ct);
        await db.Users.Where(u => u.Id == account.Id).ExecuteUpdateAsync(update => update
            .SetProperty(u => u.FailedLoginAttempts, 4)
            .SetProperty(u => u.LockedAt, now), ct);
        db.ChangeTracker.Clear(); // Simulate the next administrator HTTP request/scope.
        await accountAdministration.UnlockAsync(created.EmployeeId, http.HttpContext!.User, ct);
        db.ChangeTracker.Clear();
        var unlocked = await db.Users.AsNoTracking().SingleAsync(u => u.Id == account.Id, ct);
        Assert(unlocked.IsActive && unlocked.LockedAt == null && unlocked.FailedLoginAttempts == 0,
            "administrator enable and unlock restore an active login");

        // (b) Duplicate login email (different case, then a soft-deleted holder) saves nothing.
        var before = await Counts();
        await RejectWith(() => creation.CreateAsync(WithLogin(email.ToUpperInvariant(), openRole.Id), ct), EmployeeCreationService.DuplicateLoginEmailMessage,
            "duplicate login email in a different case rejected");
        db.ChangeTracker.Clear();
        Assert((await Counts()).SequenceEqual(before), "duplicate login email: " + countsLabel);
        await db.Users.Where(u => u.Id == account.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DeletedAt, now), ct);
        await RejectWith(() => creation.CreateAsync(WithLogin(email, openRole.Id), ct), EmployeeCreationService.DuplicateLoginEmailMessage,
            "email of a soft-deleted account still rejected (UX_users_email is not filtered)");
        await db.Users.Where(u => u.Id == account.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DeletedAt, (DateTimeOffset?)null), ct);
        db.ChangeTracker.Clear();
        Assert((await Counts()).SequenceEqual(before), "soft-deleted duplicate: " + countsLabel);
        await RejectWith(() => creation.CreateAsync(WithLogin("not-an-email", openRole.Id), ct), null, "invalid login email format rejected");
        await RejectWith(() => creation.CreateAsync(WithLogin(new string('a', 310) + "@example.invalid", openRole.Id), ct), null, "login email longer than 320 characters rejected");
        var noGroup = WithLogin(NewEmail(), openRole.Id); noGroup.LoginAccount!.UserGroupId = null;
        await RejectWith(() => creation.CreateAsync(noGroup, ct), UserGroupGrantService.SelectGroupMessage, "login without a user group rejected");
        await RejectWith(() => creation.CreateAsync(WithLogin(NewEmail(), long.MaxValue - 7), ct), UserGroupGrantService.SelectGroupMessage, "unknown user group id rejected");

        // (c) The grant rule. A non-system actor (rollback-only account) holds view on the test module only.
        var actorUser = new UserAccount { Email = $"rb.actor.{suffix.ToLowerInvariant()}@example.invalid", PasswordHash = "x", IsActive = true, CreatedAt = now, UpdatedAt = now };
        db.Users.Add(actorUser); await db.SaveChangesAsync(ct);
        db.UserRoles.Add(new UserRole { UserId = actorUser.Id, RoleId = actorRole.Id, IsPrimary = true, ValidFrom = today.AddDays(-1) });
        await db.SaveChangesAsync(ct); db.ChangeTracker.Clear();
        ClaimsPrincipal Principal(long userId, string roleCode) => new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, roleCode), new Claim("company_id", companyId.ToString())
        }, "test"));
        (EmployeeCreationService Creation, UserGroupGrantService Groups) For(ClaimsPrincipal principal, IOnboardingPasswordProvider? passwordProvider = null)
        {
            var actorHttp = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };
            var actorLifecycle = new EmployeeLifecycleService(db, new HrmsAuditWriter(db, actorHttp), actorHttp, new CurrentCompanyContext(actorHttp), parameters);
            var groups = new UserGroupGrantService(db, navigation, actorHttp);
            return (new EmployeeCreationService(db, actorLifecycle, new HrmsAuditWriter(db, actorHttp), protection, parameters, hasher, passwordProvider ?? onboarding, groups), groups);
        }
        var plain = For(Principal(actorUser.Id, actorRole.RoleCode));
        Assert(!await navigation.IsSystemAccountAsync(Principal(actorUser.Id, actorRole.RoleCode), ct), "grant test actor is an ordinary (non-system) account");
        var grantable = (await plain.Groups.GetGrantableAsync(ct)).Select(g => g.Id).ToHashSet();
        Assert(grantable.Contains(viewRole.Id) && grantable.Contains(openRole.Id) && !grantable.Contains(richRole.Id) && !grantable.Contains(sensitiveRole.Id)
            && !grantable.Overlaps(systemRoleIds), "group dropdown lists only groups whose every right the actor holds (system groups never listed)");
        before = await Counts();
        await RejectWith(() => plain.Creation.CreateAsync(WithLogin(NewEmail(), richRole.Id), ct), UserGroupGrantService.ForbiddenGroupMessage,
            "group with Create the actor lacks rejected for a non-system actor");
        await RejectWith(() => plain.Creation.CreateAsync(WithLogin(NewEmail(), sensitiveRole.Id), ct), UserGroupGrantService.ForbiddenGroupMessage,
            "group with View sensitive the actor lacks rejected for a non-system actor");
        await RejectWith(() => plain.Creation.CreateAsync(WithLogin(NewEmail(), superAdminRole), ct), UserGroupGrantService.SystemGroupMessage,
            "Super Admin group rejected for a non-system actor");
        db.ChangeTracker.Clear();
        Assert((await Counts()).SequenceEqual(before), "forbidden group: " + countsLabel);
        var viewEmail = NewEmail();
        var granted = await plain.Creation.CreateAsync(WithLogin(viewEmail, viewRole.Id), ct);
        db.ChangeTracker.Clear();
        Assert(granted.UserId is { } grantedUser && await db.UserRoles.AnyAsync(r => r.UserId == grantedUser && r.RoleId == viewRole.Id && r.IsPrimary, ct),
            "grantable group accepted for a non-system actor (unsupported rights ignored; GROUP view row covered by a visible child page)");

        // System accounts: any non-system group, but never System Developer / Super Admin.
        db.UserRoles.Add(new UserRole { UserId = actorUser.Id, RoleId = superAdminRole, IsPrimary = false, ValidFrom = today.AddDays(-1) });
        await db.SaveChangesAsync(ct); db.ChangeTracker.Clear();
        var system = For(Principal(actorUser.Id, actorRole.RoleCode));
        Assert(await navigation.IsSystemAccountAsync(Principal(actorUser.Id, actorRole.RoleCode), ct), "grant test actor is a system account after joining Super Admin");
        var systemGrantable = (await system.Groups.GetGrantableAsync(ct)).Select(g => g.Id).ToHashSet();
        Assert(systemGrantable.Contains(richRole.Id) && systemGrantable.Contains(sensitiveRole.Id) && !systemGrantable.Overlaps(systemRoleIds),
            "system account may give any group except the system-account groups");
        await RejectWith(() => system.Creation.CreateAsync(WithLogin(NewEmail(), superAdminRole), ct), UserGroupGrantService.SystemGroupMessage,
            "Super Admin group rejected even for a system account");
        if (developerRole is { } sd)
            await RejectWith(() => system.Creation.CreateAsync(WithLogin(NewEmail(), sd), ct), UserGroupGrantService.SystemGroupMessage,
                "System Developer group rejected even for a system account");
        var richCreated = await system.Creation.CreateAsync(WithLogin(NewEmail(), richRole.Id), ct);
        db.ChangeTracker.Clear();
        Assert(richCreated.UserId.HasValue, "system account can give a group with rights it holds through the system-account rule");

        // (d) A cross-company reference is still rejected with the login card ticked, and no login is left behind.
        var otherBranch = await db.BranchSites.Where(b => b.CompanyId != companyId && b.DeletedAt == null).Select(b => (long?)b.Id).FirstOrDefaultAsync(ct);
        if (otherBranch is not { } foreignBranch) Console.WriteLine("SKIP cross-company check with login: no branch in another company");
        else
        {
            var foreignEmail = NewEmail();
            var foreign = WithLogin(foreignEmail, openRole.Id); foreign.Employment.BranchId = foreignBranch;
            before = await Counts();
            await RejectWith(() => creation.CreateAsync(foreign, ct), null, "cross-company branch rejected with a login account requested");
            db.ChangeTracker.Clear();
            Assert((await Counts()).SequenceEqual(before) && !await db.Users.AnyAsync(u => u.Email == foreignEmail.ToLowerInvariant(), ct), "cross-company rejection: " + countsLabel);
        }

        // (e) Missing / weak onboarding default password blocks a requested login; an unticked card does not.
        var missing = new OnboardingPasswordProvider(new ConfigurationBuilder().Build());
        var weak = new OnboardingPasswordProvider(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [OnboardingPasswordProvider.ConfigurationKey] = "short1A!" }).Build());
        Assert(!missing.IsConfigured && !weak.IsConfigured && onboarding.IsConfigured && PasswordPolicy.IsStrong(testDefault) && !PasswordPolicy.IsStrong("alllowercase-123"),
            "password rule and onboarding default detection");
        var topPrincipal = http.HttpContext!.User;
        before = await Counts();
        await RejectWith(() => For(topPrincipal, missing).Creation.CreateAsync(WithLogin(NewEmail(), openRole.Id), ct), OnboardingPasswordProvider.NotConfiguredMessage,
            "missing onboarding default password blocks login creation");
        await RejectWith(() => For(topPrincipal, weak).Creation.CreateAsync(WithLogin(NewEmail(), openRole.Id), ct), OnboardingPasswordProvider.NotConfiguredMessage,
            "weak onboarding default password blocks login creation");
        db.ChangeTracker.Clear();
        Assert((await Counts()).SequenceEqual(before), "missing/weak default password: " + countsLabel);
        var unticked = newInput(newIdentity());
        unticked.LoginAccount = new() { CreateLogin = false, LoginEmail = "junk", UserGroupId = -1 };
        var withoutLogin = await For(topPrincipal, missing).Creation.CreateAsync(unticked, ct);
        db.ChangeTracker.Clear();
        Assert(withoutLogin.LoginEmail == null && withoutLogin.UserId == null && await db.Employees.AnyAsync(e => e.Id == withoutLogin.EmployeeId, ct)
            && !await db.Users.AnyAsync(u => u.EmployeeId == withoutLogin.EmployeeId, ct),
            "unticked login card creates the employee without a login (even without a default password)");

        // (g) Must-change middleware (unit level, against the in-transaction flag of the new login).
        await MiddlewareChecks(db, account.Id);

        // (f) Forced password change at service level.
        var authOptions = Options.Create(new AuthenticationOptions { MaximumFailedAttempts = 50 });
        var changer = new PasswordChangeService(db, hasher, onboarding, new HrmsAuditWriter(db, http), authOptions);
        var first = "Rb-First-" + Guid.NewGuid().ToString("N")[..8] + "aA1!";
        var second = "Rb-Second-" + Guid.NewGuid().ToString("N")[..8] + "aA1!";
        Assert((await changer.ChangeAsync(account.Id, testDefault, "weakpass", "weakpass", ct)).Error == PasswordPolicy.Message, "forced change rejects a weak new password");
        Assert((await changer.ChangeAsync(account.Id, testDefault, first, second, ct)).Error == PasswordChangeService.MismatchMessage, "forced change rejects a mismatched confirmation");
        Assert((await changer.ChangeAsync(account.Id, testDefault, testDefault, testDefault, ct)).Error == PasswordChangeService.SameAsCurrentMessage, "forced change rejects the current password");
        var wrong = await changer.ChangeAsync(account.Id, "Wrong-Password-123!", first, first, ct);
        db.ChangeTracker.Clear();
        Assert(wrong.Error == PasswordChangeService.WrongCurrentMessage && (await db.Users.AsNoTracking().SingleAsync(u => u.Id == account.Id, ct)).FailedLoginAttempts == 1,
            "forced change rejects a wrong current password and counts the failed attempt");
        var changed = await changer.ChangeAsync(account.Id, testDefault, first, first, ct);
        db.ChangeTracker.Clear();
        var afterChange = await db.Users.AsNoTracking().SingleAsync(u => u.Id == account.Id, ct);
        Assert(changed.Succeeded && !afterChange.MustChangePassword && afterChange.PasswordChangedAt != null && afterChange.FailedLoginAttempts == 0
            && hasher.VerifyHashedPassword(afterChange, afterChange.PasswordHash, first) != PasswordVerificationResult.Failed
            && hasher.VerifyHashedPassword(afterChange, afterChange.PasswordHash, testDefault) == PasswordVerificationResult.Failed,
            "forced change succeeds: new hash, flag cleared, password_changed_at set");
        var changeAudit = await db.AuditLogs.AsNoTracking().Where(a => a.EntityType == "UserAccount" && a.EntityId == account.Id && a.ActionDescription == "Password changed by the account holder.").ToListAsync(ct);
        Assert(changeAudit.Count == 1 && changeAudit[0].MetadataJson == $"{{\"userId\":{account.Id}}}", "password change audit holds {userId} only");
        Assert((await changer.ChangeAsync(account.Id, first, testDefault, testDefault, ct)).Error == PasswordChangeService.SameAsDefaultMessage, "password change rejects the Global default password");
        Assert((await changer.ChangeAsync(account.Id, first, first, first, ct)).Error == PasswordChangeService.SameAsCurrentMessage, "password change rejects reusing the current password");
        await MiddlewareStaleClaimCheck(db, account.Id);
        var locking = new PasswordChangeService(db, hasher, onboarding, new HrmsAuditWriter(db, http), Options.Create(new AuthenticationOptions { MaximumFailedAttempts = 1 }));
        var locked = await locking.ChangeAsync(account.Id, "Wrong-Password-123!", second, second, ct);
        db.ChangeTracker.Clear();
        Assert(locked.AccountLocked && (await db.Users.AsNoTracking().SingleAsync(u => u.Id == account.Id, ct)).LockedAt != null, "repeated wrong current passwords lock the account like sign-in");
    }

    static ServiceProvider AuthServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        return services.BuildServiceProvider();
    }

    static async Task<(bool NextCalled, HttpContext Context)> Invoke(HrmsDbContext db, IServiceProvider services, ClaimsPrincipal user, string method, string path,
        string? query = null, Action<HttpRequest>? configure = null)
    {
        // One scope per request: authentication handlers are cached per scope and bound to their HttpContext.
        var context = new DefaultHttpContext { RequestServices = services.CreateScope().ServiceProvider, User = user };
        context.Request.Method = method;
        context.Request.Path = path;
        if (query != null) context.Request.QueryString = new QueryString(query);
        configure?.Invoke(context.Request);
        var called = false;
        var middleware = new MustChangePasswordMiddleware(_ => { called = true; return Task.CompletedTask; }, NullLogger<MustChangePasswordMiddleware>.Instance);
        await middleware.InvokeAsync(context, db);
        return (called, context);
    }

    static ClaimsPrincipal CookiePrincipal(long userId, bool withClaim) => new(new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, "EMPLOYEE"), new Claim("company_id", "1"), new Claim("employee_id", "1")
    }.Concat(withClaim ? [new Claim(MustChangePasswordMiddleware.ClaimType, "true")] : Array.Empty<Claim>()), CookieAuthenticationDefaults.AuthenticationScheme));

    static async Task MiddlewareChecks(HrmsDbContext db, long userId)
    {
        using var services = AuthServices();
        foreach (var withClaim in new[] { true, false })
        {
            var user = CookiePrincipal(userId, withClaim);
            var label = withClaim ? "(claim + database flag)" : "(database flag, no claim)";
            foreach (var path in new[] { "/Dashboard/employee", "/Dashboard/hr-manager/add-employee", "/Dashboard/hr-manager/employee-directory/company", "/ChooseCompany", "/Dashboard/Index", "/Login" })
            {
                var (next, context) = await Invoke(db, services, user, "GET", path, "?mode=details&id=1");
                var location = context.Response.Headers.Location.ToString();
                Assert(!next && context.Response.StatusCode == 302 && location.StartsWith("/ChangePassword?returnUrl=" + Uri.EscapeDataString(path)),
                    $"must-change GET {path} redirected to /ChangePassword {label}");
            }
            var (postNext, post) = await Invoke(db, services, user, "POST", "/Dashboard/hr-manager/add-employee");
            Assert(!postNext && post.Response.StatusCode == 403, $"must-change POST to a dashboard page handler gets 403 {label}");
            var (switchNext, switching) = await Invoke(db, services, user, "POST", "/ChooseCompany", "?handler=Switch");
            Assert(!switchNext && switching.Response.StatusCode == 403, $"must-change company switch POST gets 403 {label}");
            var (ajaxNext, ajax) = await Invoke(db, services, user, "GET", "/Dashboard/hr-manager/employee-directory/company", null, r => r.Headers["X-Requested-With"] = "XMLHttpRequest");
            Assert(!ajaxNext && ajax.Response.StatusCode == 403, $"must-change AJAX GET gets 403 {label}");
            foreach (var (method, path) in new[] { ("GET", "/ChangePassword"), ("POST", "/ChangePassword"), ("GET", "/Logout"), ("POST", "/Logout"), ("GET", "/css/auth.css"), ("GET", "/js/auth.js") })
            {
                var (next, _) = await Invoke(db, services, user, method, path);
                Assert(next, $"must-change {method} {path} allowed {label}");
            }
        }
    }

    static async Task MiddlewareStaleClaimCheck(HrmsDbContext db, long userId)
    {
        using var services = AuthServices();
        // A real cookie carrying the stale claim, so the middleware can re-issue it.
        var issuer = new DefaultHttpContext { RequestServices = services.CreateScope().ServiceProvider };
        await issuer.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, CookiePrincipal(userId, true));
        var cookies = string.Join("; ", issuer.Response.Headers.SetCookie.Select(header => header!.Split(';')[0]));
        var (next, context) = await Invoke(db, services, CookiePrincipal(userId, true), "GET", "/Dashboard/employee", null, r => r.Headers.Cookie = cookies);
        var cleared = !context.User.HasClaim(c => c.Type == MustChangePasswordMiddleware.ClaimType);
        var kept = context.User.HasClaim(c => c.Type == "company_id");
        var reissued = context.Response.Headers.SetCookie.Count > 0;
        if (!(next && cleared && kept && reissued)) throw new Exception($"Stale claim check failed [next={next}, cleared={cleared}, kept={kept}, reissued={reissued}]");
        Assert(true, "after the change a stale must-change claim is removed from the cookie (other claims kept) and the request continues");
        var (freshNext, fresh) = await Invoke(db, services, CookiePrincipal(userId, false), "GET", "/Dashboard/employee");
        Assert(freshNext && fresh.Response.StatusCode == 200, "after the change dashboard requests pass the must-change gate");
    }
}
