namespace HrmsLogin.Models;

public sealed class UserRole
{
    public string Id { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string RoleId { get; set; } = string.Empty;
    public bool IsPrimary { get; set; }
    // The existing SQL Server columns are date (not datetimeoffset).
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidUntil { get; set; }

    public UserAccount User { get; set; } = null!;
    public Role Role { get; set; } = null!;
}
