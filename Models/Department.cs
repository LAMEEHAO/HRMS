namespace HrmsLogin.Models;

public sealed class Department
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string DepartmentCode { get; set; } = string.Empty;
    public string DepartmentName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}
