using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Services;

public interface IAuthenticationService
{
    Task<AuthenticationResult> AuthenticateAsync(string email, string password, string? ipAddress, CancellationToken cancellationToken);
}

public sealed record AuthenticationResult(
    bool Succeeded,
    UserAccount? User = null,
    string RoleCode = "UNASSIGNED",
    string RoleName = "Unassigned");

public sealed class AuthenticationService(
    HrmsDbContext db,
    IPasswordHasher<UserAccount> passwordHasher,
    IOptions<AuthenticationOptions> options,
    ICompanyTimeService? companyTime = null) : IAuthenticationService
{
    public async Task<AuthenticationResult> AuthenticateAsync(
        string email,
        string password,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = email.Trim();
        var now = DateTimeOffset.UtcNow;

        var user = await db.Users
            .Include(x => x.UserRoles)
                .ThenInclude(x => x.Role)
            .SingleOrDefaultAsync(x => x.Email == normalizedEmail, cancellationToken);

        // All account-state failures deliberately return the same result so callers
        // cannot use the login endpoint to enumerate users or account status.
        if (user is null || user.DeletedAt is not null || !user.IsActive || user.LockedAt is not null)
        {
            return new AuthenticationResult(false);
        }

        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            var maximum = Math.Max(1, options.Value.MaximumFailedAttempts);
            await db.Users.Where(value => value.Id == user.Id && value.LockedAt == null)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(value => value.FailedLoginAttempts, value => value.FailedLoginAttempts + 1)
                    .SetProperty(value => value.LockedAt,
                        value => value.FailedLoginAttempts + 1 >= maximum ? now : value.LockedAt)
                    .SetProperty(value => value.UpdatedAt, now), cancellationToken);
            return new AuthenticationResult(false);
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, password);
        }

        user.FailedLoginAttempts = 0;
        user.LastLoginAt = now;
        user.LastLoginIp = string.IsNullOrWhiteSpace(ipAddress) ? null : ipAddress[..Math.Min(ipAddress.Length, 45)];
        user.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);

        var homeCompanyId = user.EmployeeId.HasValue
            ? await db.Employees.AsNoTracking().Where(value => value.Id == user.EmployeeId.Value && value.DeletedAt == null)
                .Select(value => (long?)value.CompanyId).SingleOrDefaultAsync(cancellationToken)
            : null;
        var today = companyTime is null ? DateOnly.FromDateTime(DateTime.UtcNow)
            : await companyTime.GetTodayForCompanyAsync(homeCompanyId, cancellationToken);
        var assignments = db.CompanyAuthorizationEnabled
            ? await db.UserRoles.IgnoreQueryFilters().Include(x => x.Role)
                .Where(x => x.UserId == user.Id && x.CompanyId == homeCompanyId).ToListAsync(cancellationToken)
            : user.UserRoles.ToList();
        var role = assignments
            .Where(x => x.ValidFrom <= today
                && (x.ValidUntil is null || x.ValidUntil >= today)
                && x.Role.IsActive
                && x.Role.DeletedAt is null)
            .OrderByDescending(x => x.IsPrimary)
            .ThenBy(x => x.Role.RoleName)
            .Select(x => x.Role)
            .FirstOrDefault();

        return new AuthenticationResult(
            true,
            user,
            role?.RoleCode ?? "UNASSIGNED",
            role?.RoleName ?? "Unassigned");
    }
}
