namespace HrmsLogin.Models;

public sealed class JobGrade
{
    public long Id { get; set; }
    public string GradeCode { get; set; } = string.Empty;
    public string GradeName { get; set; } = string.Empty;
    public long? GradeCategoryId { get; set; }
    public int GradeLevel { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}
