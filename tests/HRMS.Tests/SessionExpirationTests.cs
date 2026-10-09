using System.Globalization;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class SessionExpirationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static CookieValidatePrincipalContext CreateContext(
        HttpContext httpContext,
        ClaimsPrincipal principal,
        AuthenticationProperties properties)
    {
        var scheme = new AuthenticationScheme(
            CookieAuthenticationDefaults.AuthenticationScheme,
            displayName: null,
            typeof(CookieAuthenticationHandler));
        var options = new CookieAuthenticationOptions();
        var ticket = new AuthenticationTicket(principal, properties, scheme.Name);
        return new CookieValidatePrincipalContext(httpContext, scheme, options, ticket);
    }

    [Fact]
    public async Task SessionStamp_SlidesWhenPastHalfLifetime_UsingConfiguredTimeoutMinutes()
    {
        var userId = await fixture.AddUserAsync("slide.user." + Guid.NewGuid().ToString("N") + "@example.com");
        var user = await fixture.GetUserAsync(userId);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped(_ => fixture.NewContext());
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        var provider = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext { RequestServices = provider };

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString(CultureInfo.InvariantCulture)),
            SessionStamp.ClaimFor(user.PasswordChangedAt)
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        var now = DateTimeOffset.UtcNow;
        var timeoutMinutes = 30;
        var issuedUtc = now.AddMinutes(-16); // 16 minutes elapsed >= 15 min (half of 30)
        var expiresUtc = now.AddMinutes(14);

        var properties = new AuthenticationProperties
        {
            AllowRefresh = true,
            IssuedUtc = issuedUtc,
            ExpiresUtc = expiresUtc
        };
        properties.Items[SessionStamp.SessionTimeoutItemKey] = timeoutMinutes.ToString(CultureInfo.InvariantCulture);

        var context = CreateContext(httpContext, principal, properties);

        await SessionStamp.ValidateAsync(context);

        Assert.True(context.ShouldRenew);
        Assert.NotNull(context.Properties.ExpiresUtc);
        // Expiration should be renewed to ~now + 30 minutes, not 8 hours (480 minutes)
        var renewedDuration = (context.Properties.ExpiresUtc.Value - now).TotalMinutes;
        Assert.InRange(renewedDuration, 28, 32);
    }

    [Fact]
    public async Task SessionStamp_DoesNotSlide_BeforeHalfLifetime()
    {
        var userId = await fixture.AddUserAsync("noslide.user." + Guid.NewGuid().ToString("N") + "@example.com");
        var user = await fixture.GetUserAsync(userId);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped(_ => fixture.NewContext());
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        var provider = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext { RequestServices = provider };

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString(CultureInfo.InvariantCulture)),
            SessionStamp.ClaimFor(user.PasswordChangedAt)
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        var now = DateTimeOffset.UtcNow;
        var timeoutMinutes = 30;
        var issuedUtc = now.AddMinutes(-5); // only 5 minutes elapsed < 15 min
        var expiresUtc = now.AddMinutes(25);

        var properties = new AuthenticationProperties
        {
            AllowRefresh = true,
            IssuedUtc = issuedUtc,
            ExpiresUtc = expiresUtc
        };
        properties.Items[SessionStamp.SessionTimeoutItemKey] = timeoutMinutes.ToString(CultureInfo.InvariantCulture);

        var context = CreateContext(httpContext, principal, properties);

        await SessionStamp.ValidateAsync(context);

        Assert.False(context.ShouldRenew);
    }

    [Fact]
    public async Task SessionStamp_RejectsSession_WhenExpired()
    {
        var userId = await fixture.AddUserAsync("expired.user." + Guid.NewGuid().ToString("N") + "@example.com");
        var user = await fixture.GetUserAsync(userId);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped(_ => fixture.NewContext());
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        var provider = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext { RequestServices = provider };

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString(CultureInfo.InvariantCulture)),
            SessionStamp.ClaimFor(user.PasswordChangedAt)
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        var now = DateTimeOffset.UtcNow;
        var properties = new AuthenticationProperties
        {
            AllowRefresh = true,
            IssuedUtc = now.AddMinutes(-35),
            ExpiresUtc = now.AddMinutes(-5) // Expired 5 minutes ago
        };
        properties.Items[SessionStamp.SessionTimeoutItemKey] = "30";

        var context = CreateContext(httpContext, principal, properties);

        await SessionStamp.ValidateAsync(context);

        Assert.Null(context.Principal);
    }
}
