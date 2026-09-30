namespace HrmsLogin.Models;

public sealed class Employee
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long BranchId { get; set; }
    public long DepartmentId { get; set; }
    public long PositionId { get; set; }
    public long JobGradeId { get; set; }
    public string? EmployeeNo { get; set; }
    public string? FullName { get; set; }
    public string? PreferredName { get; set; }
    public DateOnly DateOfJoining { get; set; }
    public DateOnly? ConfirmationDate { get; set; }
    public DateOnly? ProbationEndDate { get; set; }
    public DateOnly? ServiceContinuityDate { get; set; }
    public long? EmploymentTypeId { get; set; }
    public long? StatusId { get; set; }
    public long? SuperiorId { get; set; }
    public string? PhotoUrl { get; set; }
    public DateOnly? ResignationDate { get; set; }
    public DateOnly? LastWorkingDate { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }

    public Company Company { get; set; } = null!;
    public BranchSite Branch { get; set; } = null!;
    public Department Department { get; set; } = null!;
    public Position Position { get; set; } = null!;
    public JobGrade JobGrade { get; set; } = null!;
    public ReferenceValue? EmploymentType { get; set; }
    public ReferenceValue? EmploymentStatus { get; set; }
}
