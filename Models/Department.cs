namespace HrmsLogin.Models;

public sealed class Department
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long? BranchId { get; set; }
    public string DepartmentCode { get; set; } = string.Empty;
    public string DepartmentName { get; set; } = string.Empty;
    public long? ParentDepartmentId { get; set; }
    public long? DepartmentHeadId { get; set; }
    public string? CostCenterCode { get; set; }
    public string? Description { get; set; }
    public DateOnly? EffectiveDate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }

    public Company Company { get; set; } = null!;
    public BranchSite? Branch { get; set; }
    public Department? ParentDepartment { get; set; }
    public ICollection<Department> ChildDepartments { get; set; } = [];
    public Employee? DepartmentHead { get; set; }
}
