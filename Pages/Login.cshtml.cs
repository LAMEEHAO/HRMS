using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages;

[AllowAnonymous]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("login")]
public sealed class LoginModel(
    Services.IAuthenticationService authenticationService,
    IRoleDashboardResolver dashboardResolver,
    ISystemParameterService systemParameters,
    ICompanyContextService companyContext,
    HrmsLogin.Data.HrmsDbContext? db = null,
    HrmsLogin.Services.Localization.UserLanguagePreferenceService? languagePreferences = null,
    ICompanyTimeService? companyTime = null) : PageModel
{
    [BindProperty, Required(ErrorMessage = "Email address is required."), EmailAddress(ErrorMessage = "Enter a valid email address.")]
    public string Email { get; set; } = string.Empty;

    [BindProperty, Required(ErrorMessage = "Password is required."), DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string? ErrorMessage { get; private set; }
    public bool SignInSucceeded { get; private set; }
    public string? RedirectUrl { get; private set; }

    public async Task<IActionResult> OnGetAsync(string? reason)
    {
        if (string.Equals(reason, "timeout", StringComparison.OrdinalIgnoreCase))
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            ErrorMessage = HrmsLogin.Services.Localization.Loc.T("Your session has expired due to inactivity. Please sign in again.");
            return Page();
        }

        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToPage("/Dashboard/Index");
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            if (WantsJsonResponse())
            {
                return new JsonResult(new
                {
                    succeeded = false,
                    message = HrmsLogin.Services.Localization.Loc.T("Enter a valid email address and password.")
                }) { StatusCode = StatusCodes.Status400BadRequest };
            }

            return Page();
        }

        var result = await authenticationService.AuthenticateAsync(
            Email,
            Password,
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        if (!result.Succeeded || result.User is null)
        {
            ErrorMessage = HrmsLogin.Services.Localization.Loc.T("Invalid email address or password.");
            if (WantsJsonResponse())
            {
                return new JsonResult(new
                {
                    succeeded = false,
                    message = ErrorMessage
                }) { StatusCode = StatusCodes.Status401Unauthorized };
            }

            return Page();
        }

        var companyChoices = await companyContext.GetAllowedAsync(result.User.Id, cancellationToken);
        var startingCompany = CompanyContextService.SelectDefault(companyChoices);
        if (startingCompany is null)
        {
            // This runs only after a correct password, so the message does not
            // disclose whether an arbitrary email address exists.
            ErrorMessage = HrmsLogin.Services.Localization.Loc.T("Your account is not linked to an active company. Please contact the system administrator.");
            if (WantsJsonResponse())
            {
                return new JsonResult(new { succeeded = false, message = ErrorMessage })
                    { StatusCode = StatusCodes.Status403Forbidden };
            }

            return Page();
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, result.User.Id.ToString(CultureInfo.InvariantCulture)),
            new(ClaimTypes.Name, result.User.Email),
            new(ClaimTypes.Email, result.User.Email),
            new(ClaimTypes.Role, result.RoleCode),
            new("role_name", result.RoleName),
            // Lets a later password reset end this session (see SessionStamp).
            SessionStamp.ClaimFor(result.User.PasswordChangedAt)
        };

        if (result.User.EmployeeId.HasValue)
        {
            claims.Add(new Claim("employee_id", result.User.EmployeeId.Value.ToString(CultureInfo.InvariantCulture)));
        }

        // A new employee login (or an administrator reset) must replace the company
        // default password first. MustChangePasswordMiddleware also re-checks the flag in
        // the database on every request, so this claim is a hint, not the gate.
        if (result.User.MustChangePassword)
        {
            claims.Add(new Claim(MustChangePasswordMiddleware.ClaimType, "true"));
        }

        claims.AddRange(CompanyClaims.Build(startingCompany, companyChoices.Count > 1));

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        if (db != null && companyTime != null)
            await CompanyRoleClaims.RefreshAsync(db, identity, result.User.Id, startingCompany.Id, companyTime, cancellationToken);
        var principal = new ClaimsPrincipal(identity);
        // Resolve runtime settings in the company that will actually become
        // active, even though the authentication cookie has not been written yet.
        HttpContext.User = principal;
        var runtimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        var issuedUtc = DateTimeOffset.UtcNow;
        var authProperties = new AuthenticationProperties
        {
            IsPersistent = false,
            AllowRefresh = true,
            IssuedUtc = issuedUtc,
            ExpiresUtc = issuedUtc.AddMinutes(runtimeParameters.SessionTimeoutMinutes)
        };
        authProperties.Items[SessionStamp.SessionTimeoutItemKey] =
            runtimeParameters.SessionTimeoutMinutes.ToString(CultureInfo.InvariantCulture);

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            authProperties);

        await ApplyLanguagePreferenceAsync(result.User.Id, cancellationToken);

        var dashboardTarget = dashboardResolver.Resolve(identity.FindFirst(ClaimTypes.Role)?.Value ?? result.RoleCode);
        var target = !string.IsNullOrWhiteSpace(ReturnUrl)
                     && Url.IsLocalUrl(ReturnUrl)
                     && !ReturnUrl.StartsWith("/ChooseCompany", StringComparison.OrdinalIgnoreCase)
            ? ReturnUrl
            : dashboardTarget;
        // The employee's home company is signed into the cookie at login.
        // Multi-company users switch to another authorized company explicitly
        // from the company selection page.
        RedirectUrl = target;
        if (result.User.MustChangePassword)
        {
            // Straight to the change form; afterwards it continues to the normal target.
            RedirectUrl = Url.Page("/ChangePassword", new { returnUrl = RedirectUrl }) ?? "/ChangePassword";
        }
        SignInSucceeded = true;

        if (WantsJsonResponse())
        {
            return new JsonResult(new
            {
                succeeded = true,
                redirectUrl = RedirectUrl
            });
        }

        // Render once so the final checkpoint can show a short success effect.
        // This remains as the non-JavaScript fallback. The normal browser flow
        // uses fetch so the success animation begins without a page refresh.
        return Page();
    }

    private bool WantsJsonResponse() =>
        Request.Headers.Accept.Any(value =>
            value?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true);

    /// <summary>
    /// Respect the language selected in the browser cookie (such as on the login page)
    /// and save it as the user's preference; fall back to the user's previously saved
    /// preference when no language cookie is set yet.
    /// </summary>
    internal async Task ApplyLanguagePreferenceAsync(long userId, CancellationToken cancellationToken)
    {
        if (languagePreferences is null) return;
        var chosen = HrmsLogin.Services.Localization.AppCultures.Normalize(
            Request.Cookies[HrmsLogin.Services.Localization.AppCultures.CookieName]);
        if (chosen is not null)
        {
            await languagePreferences.SetAsync(userId, chosen, cancellationToken);
            return;
        }

        var saved = await languagePreferences.GetAsync(userId, cancellationToken);
        if (saved is not null)
            HrmsLogin.Services.Localization.RequestLanguageMiddleware.WriteCookie(Response, saved, Request.IsHttps);
    }
}
