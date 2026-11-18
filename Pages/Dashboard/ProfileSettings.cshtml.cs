using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProfileSettingsModel(HrmsDbContext db, INavigationPermissionService navigation,
    ICompanyContextService companies, ProfileDisplayNameService names, PasswordChangeService passwords) : PageModel
{
    private static readonly (string Key, string Slug)[] Sections = [
        ("employment", "my-employment-information"), ("personal", "my-personal-information"), ("contact", "my-contact-information"),
        ("emergency", "my-emergency-contacts"), ("bank", "my-bank-information"), ("statutory", "my-statutory-information"), ("dependants", "my-dependants"), ("documents", "my-documents"), ("skills", "my-skills")];
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public UserAccount Account { get; private set; } = null!;
    public Employee Employee { get; private set; } = null!;
    public string ProfileSection { get; private set; } = "employment";
    public string ProfileSlug { get; private set; } = "my-profile";
    public string? DisplayNameDraft { get; private set; }
    [TempData] public string? SuccessMessage { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    private async Task<IActionResult?> Prepare(string roleDashboard, string? section, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null || !string.Equals(Definition.Slug, roleDashboard, StringComparison.OrdinalIgnoreCase)
            || !await ProfileImageService.MayEditOwnAsync(navigation, User, ct)
            || !long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Forbid();
        Account = (await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId && u.IsActive && u.LockedAt == null && u.DeletedAt == null, ct))!;
        if (Account?.EmployeeId is not { } employeeId || User.GetCompanyId() is not { } companyId) return Forbid();
        Employee = (await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == employeeId && e.CompanyId == companyId && e.IsActive && e.DeletedAt == null, ct))!;
        if (Employee is null || !(await companies.GetAllowedAsync(userId, ct)).Any(c => c.Id == companyId)) return Forbid();
        var umbrella = await navigation.GetModuleAccessAsync(User, "my-profile", ct);
        var candidates = Sections.OrderByDescending(s => s.Key == section);
        foreach (var item in candidates)
            if (umbrella is not null || await navigation.GetModuleAccessAsync(User, item.Slug, ct) is not null)
            { ProfileSection = item.Key; ProfileSlug = umbrella is not null ? "my-profile" : item.Slug; break; }
        DisplayNameDraft = Account.DisplayName;
        return null;
    }
    public async Task<IActionResult> OnGetAsync(string roleDashboard, string? section, CancellationToken ct) => await Prepare(roleDashboard, section, ct) ?? Page();

    public async Task<IActionResult> OnPostChangeDisplayNameAsync(string roleDashboard, string? section, string? displayName, string? expectedName, CancellationToken ct)
    {
        var denied = await Prepare(roleDashboard, section, ct); if (denied is not null) return denied;
        try
        {
            await names.SaveAsync(User, displayName, expectedName, ct);
            SuccessMessage = HrmsLogin.Services.Localization.Loc.T("Display name updated. Your login email and employee/payroll name are unchanged.");
            return RedirectToPage(new { roleDashboard, section = ProfileSection });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (ProfileNameRuleException e) { DisplayNameDraft = displayName; ModelState.AddModelError("displayName", HrmsLogin.Services.Localization.Loc.T(e.Message)); return Page(); }
    }
    public async Task<IActionResult> OnPostChangePasswordAsync(string roleDashboard, string? section, string? currentPassword, string? newPassword, string? confirmPassword, CancellationToken ct)
    {
        var denied = await Prepare(roleDashboard, section, ct); if (denied is not null) return denied;
        if (string.IsNullOrEmpty(currentPassword)) ModelState.AddModelError("currentPassword", HrmsLogin.Services.Localization.Loc.T("Enter your current password."));
        if (string.IsNullOrEmpty(newPassword)) ModelState.AddModelError("newPassword", HrmsLogin.Services.Localization.Loc.T("Enter a new password."));
        if (string.IsNullOrEmpty(confirmPassword)) ModelState.AddModelError("confirmPassword", HrmsLogin.Services.Localization.Loc.T("Confirm your new password."));
        if (!ModelState.IsValid) return Page();
        // Only the authenticated account ID is used. Never bind a posted account, role or employee ID.
        var result = await passwords.ChangeAsync(Account.Id, currentPassword, newPassword, confirmPassword, ct);
        ModelState.Remove("currentPassword"); ModelState.Remove("newPassword"); ModelState.Remove("confirmPassword");
        if (!result.Succeeded)
        {
            if (result.AccountLocked)
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return LocalRedirect("/Login");
            }
            ModelState.AddModelError("passwordChange", result.Error is null ? HrmsLogin.Services.Localization.Loc.T("Your password could not be changed.") : HrmsLogin.Services.Localization.Loc.T(result.Error)); return Page();
        }
        if (!await PasswordChangeSession.RefreshAsync(HttpContext, db, Account.Id, ct))
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme); return LocalRedirect("/Login");
        }
        SuccessMessage = HrmsLogin.Services.Localization.Loc.T("Password updated. This session stays signed in; other sessions will need to sign in again.");
        return RedirectToPage(new { roleDashboard, section = ProfileSection });
    }
}
