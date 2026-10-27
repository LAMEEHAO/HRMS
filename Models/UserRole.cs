namespace HrmsLogin.Models;

public sealed class UserRole
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public long RoleId { get; set; }
    public long CompanyId { get; set; }
    public long? LegacyUserRoleId { get; set; }
    public bool IsPrimary { get; set; }
    // The existing SQL Server columns are date (not datetimeoffset).
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidUntil { get; set; }

    public UserAccount User { get; set; } = null!;
    public Role Role { get; set; } = null!;
}
