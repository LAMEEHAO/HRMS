namespace HrmsLogin.Models;

public sealed class Position
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long DepartmentId { get; set; }
    public long JobGradeId { get; set; }
    public string PositionCode { get; set; } = string.Empty;
    public string PositionTitle { get; set; } = string.Empty;
    public long? ReportsToPositionId { get; set; }
    public long? EmploymentCategoryId { get; set; }
    public string? JobDescription { get; set; }
    public int MinimumHeadcount { get; set; }
    public int? MaximumHeadcount { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }

    public Company Company { get; set; } = null!;
    public Department Department { get; set; } = null!;
    public JobGrade JobGrade { get; set; } = null!;
    public Position? ReportsToPosition { get; set; }
    public ICollection<Position> DirectReports { get; set; } = [];
    public ReferenceValue? EmploymentCategory { get; set; }

    public static implicit operator string?(Position? v)
    {
        throw new NotImplementedException();
    }
}
