namespace HrmsLogin.Models;

public sealed class UserAccount
{
    public long Id { get; set; }
    public long? EmployeeId { get; set; }
    public string Email { get; set; } = string.Empty;
    // Presentation only: never an authentication identifier or an employee/payroll name.
    public string? DisplayName { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public long? StatusId { get; set; }
    public int FailedLoginAttempts { get; set; }
    public DateTimeOffset? LockedAt { get; set; }
    public DateTimeOffset? LoginFailureLockedUntil { get; set; }
    public long? LockReasonId { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public string? LastLoginIp { get; set; }
    public DateTimeOffset? PasswordChangedAt { get; set; }
    public bool MustChangePassword { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    public ICollection<UserRole> UserRoles { get; set; } = [];
}
