using System.Data;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class ProfileNameRuleException(string message) : Exception(message);
public sealed class ProfileDisplayNameService(HrmsDbContext db, INavigationPermissionService navigation, ICompanyContextService companies, IHttpContextAccessor http)
{
    public static string? Validate(string? value)
    {
        if (value is null || value.Length == 0) return null; // Explicit blank resets the presentation fallback.
        if (value.Length > 120) throw new ProfileNameRuleException("Use a display name of 2–60 characters, or leave it blank to use your employee name.");
        string normalized;
        try { normalized = value.Normalize(NormalizationForm.FormC); }
        catch (ArgumentException) { throw new ProfileNameRuleException("Enter a valid display name."); }
        foreach (var rune in normalized.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (!(Rune.IsLetterOrDigit(rune) || category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
                || rune.Value is 32 or 39 or 45 or 46 or 95 or 40 or 41 or 0x2019 or 0x2010 or 0x2011))
                throw new ProfileNameRuleException("Use letters, numbers, spaces, apostrophes, dots, hyphens, underscores or parentheses. Control characters and markup are not allowed.");
        }
        normalized = string.Join(' ', normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (normalized.Length == 0) return null;
        if (normalized.Length is < 2 or > 60 || !normalized.EnumerateRunes().Any(Rune.IsLetterOrDigit))
            throw new ProfileNameRuleException("Use a display name of 2–60 characters containing a letter or number.");
        return normalized;
    }
    private async Task<(UserAccount Account, long Company, long Employee)> Owner(ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.Identity?.IsAuthenticated != true || !long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            || !await ProfileImageService.MayEditOwnAsync(navigation, user, ct)) throw new UnauthorizedAccessException();
        var account = await db.Users.SingleOrDefaultAsync(x => x.Id == userId && x.IsActive && x.LockedAt == null && x.DeletedAt == null, ct) ?? throw new UnauthorizedAccessException();
        var company = user.GetCompanyId();
        if (company == null || account.EmployeeId == null || !await db.Employees.AnyAsync(e => e.Id == account.EmployeeId && e.CompanyId == company && e.IsActive && e.DeletedAt == null, ct)
            || !(await companies.GetAllowedAsync(userId, ct)).Any(c => c.Id == company)) throw new UnauthorizedAccessException();
        return (account, company.Value, account.EmployeeId.Value);
    }
    public async Task SaveAsync(ClaimsPrincipal user, string? name, string? expectedName, CancellationToken ct)
    {
        _ = await Owner(user, ct); var normalized = Validate(name);
        if (expectedName?.Length > 60) throw new ProfileNameRuleException("Refresh the page before changing your display name.");
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear(); await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var owner = await Owner(user, ct); var old = owner.Account.DisplayName;
            if (!string.Equals(old ?? "", expectedName ?? "", StringComparison.Ordinal)) throw new ProfileNameRuleException("Your display name changed in another session. Refresh the page and try again.");
            if (old == normalized) { await tx.CommitAsync(ct); return; }
            var now = DateTimeOffset.UtcNow; owner.Account.DisplayName = normalized; owner.Account.UpdatedAt = now; owner.Account.UpdatedBy = owner.Account.Id;
            db.AuditLogs.Add(new AuditLog { UserId = owner.Account.Id, CompanyId = owner.Company, EntityType = "UserAccount", EntityId = owner.Account.Id,
                ActionTypeId = 159, ActionDescription = "Own display name updated.", CreatedAt = now, RequestId = http.HttpContext?.TraceIdentifier,
                MetadataJson = System.Text.Json.JsonSerializer.Serialize(new { operation = "DisplayNameUpdated", employeeId = owner.Employee,
                    changes = new[] { new { field = "DisplayName", oldValue = old, newValue = normalized } } }) });
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        });
    }
}
