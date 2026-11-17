using System.ComponentModel.DataAnnotations;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace HrmsLogin.Pages;

[AllowAnonymous]
[EnableRateLimiting("password-reset")]
public sealed class ResetPasswordModel(IPasswordResetService passwordResetService) : PageModel
{
    [BindProperty(SupportsGet = true), Required, EmailAddress]
    public string Email { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true), Required]
    public string Token { get; set; } = string.Empty;

    [BindProperty, Required(ErrorMessage = "New password is required."), DataType(DataType.Password)]
    [RegularExpression(PasswordPolicy.Pattern, ErrorMessage = PasswordPolicy.Message)]
    public string NewPassword { get; set; } = string.Empty;

    [BindProperty, Required(ErrorMessage = "Confirm your new password."), DataType(DataType.Password)]
    [Compare(nameof(NewPassword), ErrorMessage = "The passwords do not match.")]
    public string ConfirmPassword { get; set; } = string.Empty;

    public string? ErrorMessage { get; private set; }

    public IActionResult OnGet()
    {
        if (string.IsNullOrWhiteSpace(Email) || string.IsNullOrWhiteSpace(Token))
        {
            return RedirectToPage("/ForgotPassword");
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var reset = await passwordResetService.ResetPasswordAsync(
            Email,
            Token,
            NewPassword,
            cancellationToken);

        if (!reset)
        {
            ErrorMessage = HrmsLogin.Services.Localization.Loc.T("This password reset link is invalid or has expired. Request a new link and try again.");
            return Page();
        }

        TempData["StatusMessage"] = HrmsLogin.Services.Localization.Loc.T("Your password has been reset. You can now sign in.");
        return RedirectToPage("/Login");
    }
}
