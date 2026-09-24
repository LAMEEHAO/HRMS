namespace HrmsLogin.Models;

public sealed class CompanyJobGrade
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long JobGradeId { get; set; }
    public decimal MinimumSalary { get; set; }
    public decimal MaximumSalary { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }

    public Company Company { get; set; } = null!;
    public JobGrade JobGrade { get; set; } = null!;
}
