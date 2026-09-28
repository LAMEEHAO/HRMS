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
public sealed class LoginModel(
    Services.IAuthenticationService authenticationService,
    IRoleDashboardResolver dashboardResolver,
    ISystemParameterService systemParameters) : PageModel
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

    public IActionResult OnGet()
    {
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
                    message = "Enter a valid email address and password."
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
            ErrorMessage = "Invalid email address or password.";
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

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, result.User.Id.ToString(CultureInfo.InvariantCulture)),
            new(ClaimTypes.Name, result.User.Email),
            new(ClaimTypes.Email, result.User.Email),
            new(ClaimTypes.Role, result.RoleCode),
            new("role_name", result.RoleName)
        };

        if (result.User.EmployeeId.HasValue)
        {
            claims.Add(new Claim("employee_id", result.User.EmployeeId.Value.ToString(CultureInfo.InvariantCulture)));
        }

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var runtimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        var issuedUtc = DateTimeOffset.UtcNow;
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties
            {
                IsPersistent = false,
                AllowRefresh = true,
                IssuedUtc = issuedUtc,
                ExpiresUtc = issuedUtc.AddMinutes(runtimeParameters.SessionTimeoutMinutes)
            });

        RedirectUrl = !string.IsNullOrWhiteSpace(ReturnUrl) && Url.IsLocalUrl(ReturnUrl)
            ? ReturnUrl
            : dashboardResolver.Resolve(result.RoleCode);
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
}
