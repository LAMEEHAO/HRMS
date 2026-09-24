namespace HrmsLogin.Models;

public sealed class CompanyJobGrade
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long JobGradeId { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    public JobGrade JobGrade { get; set; } = null!;
}
