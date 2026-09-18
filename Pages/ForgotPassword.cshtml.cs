using System.ComponentModel.DataAnnotations;
using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HQHRMS.Pages;

[AllowAnonymous]
public class ForgotPasswordModel : PageModel
{
    private readonly UserManager<ApplicationUser> _users;

    public ForgotPasswordModel(UserManager<ApplicationUser> users)
    {
        _users = users;
    }

    [BindProperty, EmailAddress]
    public string Email { get; set; } = "";

    [BindProperty, DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [BindProperty, DataType(DataType.Password)]
    public string ConfirmPassword { get; set; } = "";

    public string? Message { get; set; }
    public string? Error { get; set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (string.IsNullOrWhiteSpace(Email))
        {
            Error = "Enter your email address.";
            return Page();
        }

        if (string.IsNullOrWhiteSpace(Password) || Password.Length < 8)
        {
            Error = "Use a password with at least 8 characters.";
            return Page();
        }

        if (Password != ConfirmPassword)
        {
            Error = "The password and confirmation password do not match.";
            return Page();
        }

        var user = await _users.FindByEmailAsync(Email.Trim());
        if (user is null)
        {
            Message = "If that email is registered, your password can be reset.";
            return Page();
        }

        var token = await _users.GeneratePasswordResetTokenAsync(user);
        var resetResult = await _users.ResetPasswordAsync(user, token, Password);

        if (!resetResult.Succeeded)
        {
            Error = string.Join(" ", resetResult.Errors.Select(e => e.Description));
            return Page();
        }

        Message = "Your password has been reset successfully. You can sign in with your new password.";
        return Page();
    }
}
