using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

static class CompanyContextChecks
{
    private sealed class FixedCompanyContext(IReadOnlyList<CompanyChoice> choices) : ICompanyContextService
    {
        public Task<IReadOnlyList<CompanyChoice>> GetAllowedAsync(long userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(choices);

        public Task<IReadOnlyList<long>> GetAuthorizedCompanyIdsAsync(long userId, bool includeInactive = false, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<long>>(choices.Select(choice => choice.Id).ToList());
    }

    public static async Task Run()
    {
        var hq = new CompanyChoice(1, "HQ", "HQ Holdings Sdn Bhd", true, false);
        var other = new CompanyChoice(2, "OI", "Original Intelligence Sdn Bhd", false, true);
        await AssertClaimsAsync([hq, other], null, 1, true,
            "missing company session is repaired to HQ without opening the chooser");
        await AssertClaimsAsync([hq, other], 99, 1, true,
            "revoked company session is repaired to an assigned default company");
        await AssertClaimsAsync([hq, other], 2, 2, true,
            "an authorized switched company remains active for a multi-company user");
        await AssertClaimsAsync([other with { IsDefault = true }], 2, 2, false,
            "company session refresh removes switching when only one assignment remains");
    }

    private static async Task AssertClaimsAsync(
        IReadOnlyList<CompanyChoice> choices,
        long? activeCompanyId,
        long expectedCompanyId,
        bool expectedCanSwitch,
        string label)
    {
        using var provider = BuildServices();
        var original = Principal(activeCompanyId, !expectedCanSwitch);
        var issuer = new DefaultHttpContext { RequestServices = provider.CreateScope().ServiceProvider };
        await issuer.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, original);
        var cookie = issuer.Response.Headers.SetCookie.Single()!.Split(';')[0];

        var context = new DefaultHttpContext
        {
            RequestServices = provider.CreateScope().ServiceProvider,
            User = original
        };
        context.Request.Path = "/Dashboard/employee";
        context.Request.Headers.Cookie = cookie;
        var nextCalled = false;
        var middleware = new CompanyContextGuardMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        await middleware.InvokeAsync(context, new FixedCompanyContext(choices));

        var actualCompanyId = context.User.GetCompanyId();
        var actualCanSwitch = string.Equals(
            context.User.FindFirstValue(CompanyClaims.CanSwitch), "true", StringComparison.OrdinalIgnoreCase);
        if (!nextCalled || actualCompanyId != expectedCompanyId || actualCanSwitch != expectedCanSwitch)
            throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }

    private static ClaimsPrincipal Principal(long? companyId, bool staleCanSwitch)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, "700001"),
            new(ClaimTypes.Role, "EMPLOYEE")
        };
        if (companyId.HasValue)
        {
            claims.Add(new Claim(CompanyClaims.CompanyId, companyId.Value.ToString()));
            claims.Add(new Claim(CompanyClaims.CompanyCode, companyId == 1 ? "HQ" : "OLD"));
            claims.Add(new Claim(CompanyClaims.CompanyName, companyId == 1 ? "HQ Holdings Sdn Bhd" : "Old company name"));
        }
        claims.Add(new Claim(CompanyClaims.CanSwitch, staleCanSwitch ? "true" : "false"));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    private static ServiceProvider BuildServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        return services.BuildServiceProvider();
    }
}
