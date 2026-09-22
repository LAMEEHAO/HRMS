using System.ComponentModel.DataAnnotations;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages;

[AllowAnonymous]
public sealed class ForgotPasswordModel(
    HrmsDbContext db,
    IPasswordHasher<UserAccount> passwordHasher) : PageModel
{
    [BindProperty, Required(ErrorMessage = "Email address is required."), EmailAddress(ErrorMessage = "Enter a valid email address.")]
    public string Email { get; set; } = string.Empty;

    [BindProperty, Required(ErrorMessage = "New password is required."), DataType(DataType.Password)]
    [RegularExpression(@"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[^A-Za-z0-9]).{12,}$",
        ErrorMessage = "Use at least 12 characters with uppercase, lowercase, number and symbol.")]
    public string NewPassword { get; set; } = string.Empty;

    [BindProperty, Required(ErrorMessage = "Confirm your new password."), DataType(DataType.Password)]
    [Compare(nameof(NewPassword), ErrorMessage = "The passwords do not match.")]
    public string ConfirmNewPassword { get; set; } = string.Empty;

    public bool PasswordUpdated { get; private set; }
    public string? ErrorMessage { get; private set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var normalizedEmail = Email.Trim().ToUpperInvariant();
        var user = await db.Users.SingleOrDefaultAsync(
            x => x.Email.ToUpper() == normalizedEmail,
            cancellationToken);

        if (user is null || !user.IsActive || user.DeletedAt is not null)
        {
            ErrorMessage = "Unable to update the password for this account.";
            return Page();
        }

        var now = DateTimeOffset.UtcNow;
        user.PasswordHash = passwordHasher.HashPassword(user, NewPassword);
        user.PasswordChangedAt = now;
        user.FailedLoginAttempts = 0;
        user.LockedAt = null;
        user.LockReasonId = null;
        user.MustChangePassword = false;
        user.UpdatedAt = now;

        await db.SaveChangesAsync(cancellationToken);

        PasswordUpdated = true;
        Email = string.Empty;
        NewPassword = string.Empty;
        ConfirmNewPassword = string.Empty;
        ModelState.Clear();
        return Page();
    }
}
