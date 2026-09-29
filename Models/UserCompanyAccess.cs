namespace HrmsLogin.Models;

/// <summary>
/// An explicit company grant for one login. The employee's home company is
/// resolved through users.employee_id and is not duplicated in this table.
/// </summary>
public sealed class UserCompanyAccess
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public long CompanyId { get; set; }
    public bool IsDefault { get; set; }
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidUntil { get; set; }

    public UserAccount User { get; set; } = null!;
    public Company Company { get; set; } = null!;
}
