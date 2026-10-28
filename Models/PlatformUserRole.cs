namespace HrmsLogin.Models;

/// <summary>Explicit membership for global saved permissions; never a company-entry grant.</summary>
public sealed class PlatformUserRole
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public long RoleId { get; set; }
    public bool IsPrimary { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public long? LegacyUserRoleId { get; set; }
    public UserAccount User { get; set; } = null!;
    public Role Role { get; set; } = null!;
}
