using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using HrmsLogin.Options;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Pages;

/// <summary>
/// Asks for the login email only. If it belongs to an active account, a reset link is emailed
/// to the login email stored on that account; the answer is the same in every other case.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting("password-reset")]
public sealed class ForgotPasswordModel(
    PasswordLinkService links,
    PasswordResetThrottle throttle,
    IOptions<AuthenticationOptions> options,
    ILogger<ForgotPasswordModel> logger) : PageModel
{
    public const string ResponseMessage = "If this account exists, a reset link has been sent to the email address on file.";

    [BindProperty, Required(ErrorMessage = "Email address is required."), EmailAddress(ErrorMessage = "Enter a valid email address."), StringLength(320)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Set after a valid submission, and always to <see cref="ResponseMessage"/>.</summary>
    public string? Message { get; private set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var started = Stopwatch.GetTimestamp();
        var email = Email.Trim();

        // Unknown and throttled addresses take the same path as real ones from here on.
        if (throttle.TryAcquire(email))
        {
            try
            {
                var requestedCulture = HrmsLogin.Services.Localization.AppCultures.Normalize(
                        HttpContext.Items[HrmsLogin.Services.Localization.RequestLanguageMiddleware.ItemKey] as string)
                    ?? HrmsLogin.Services.Localization.AppCultures.Normalize(
                        Request.Cookies[HrmsLogin.Services.Localization.AppCultures.CookieName])
                    ?? HrmsLogin.Services.Localization.AppCultures.Current;
                await links.SendResetLinkAsync(email, HttpContext.Connection.RemoteIpAddress?.ToString(), cancellationToken, requestedCulture);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Forgot password request failed ({ExceptionType}).", ex.GetType().Name);
            }
        }

        // Answer no faster than a fixed minimum, whatever the account state or mail speed.
        var minimum = TimeSpan.FromMilliseconds(Math.Max(0, options.Value.ForgotPasswordMinimumResponseMilliseconds));
        var remaining = minimum - Stopwatch.GetElapsedTime(started);
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining, cancellationToken);
        }

        Message = HrmsLogin.Services.Localization.Loc.T(ResponseMessage);
        Email = string.Empty;
        ModelState.Clear();
        return Page();
    }
}
