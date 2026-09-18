using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HQHRMS.Pages;

[AllowAnonymous]
public class LoginModel : PageModel
{
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly UserManager<ApplicationUser> _users;

    public LoginModel(SignInManager<ApplicationUser> signIn, UserManager<ApplicationUser> users)
    {
        _signIn = signIn;
        _users = users;
    }

    public record RoleCard(string Id, string Label);

    public IReadOnlyList<RoleCard> Roles { get; } =
    [
        new("superadmin", "Super Admin"),
        new("hr_manager", "HR Manager"),
        new("building_manager", "Building Manager"),
        new("staff", "Staff / Technician"),
        new("candidate", "Candidate"),
        new("resident", "Resident"),
    ];

    [BindProperty] public string Role { get; set; } = "";
    [BindProperty, EmailAddress] public string Email { get; set; } = "";
    [BindProperty, DataType(DataType.Password)] public string Password { get; set; } = "";
    [BindProperty] public bool RememberMe { get; set; } = true;
    public string? Error { get; set; }

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToPage("/Index");
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (string.IsNullOrWhiteSpace(Role))
        {
            Error = "Select your role to continue.";
            return Page();
        }
        if (string.IsNullOrWhiteSpace(Email))
        {
            Error = "Enter your email address.";
            return Page();
        }

        var user = await _users.FindByEmailAsync(Email.Trim());
        if (user is null || !user.IsActive)
        {
            Error = "This account is inactive or the sign-in details are incorrect.";
            return Page();
        }

        var passwordOk = await _users.CheckPasswordAsync(user, Password);
        var inRole = await _users.IsInRoleAsync(user, Role);
        if (!passwordOk || !inRole)
        {
            Error = "This account isn't assigned to the selected role, or the password is incorrect.";
            return Page();
        }

        var extra = new List<Claim>
        {
            new("FullName", user.FullName),
            new("Initials", user.Initials),
            new(ClaimTypes.Role, Role),
        };
        await _signIn.SignInWithClaimsAsync(user, RememberMe, extra);
        TempData["Toast"] = $"Signed in as {Services.NavCatalog.RoleLabel(Role)}";
        return RedirectToPage("/Index");
    }
}
