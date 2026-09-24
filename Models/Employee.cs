namespace HrmsLogin.Models;

public sealed class Employee
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string? EmployeeNo { get; set; }
    public string? FullName { get; set; }
    public string? PreferredName { get; set; }
    public long PositionId { get; set; }
    public long DepartmentId { get; set; }
    public long JobGradeId { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}
