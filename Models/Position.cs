namespace HrmsLogin.Models;

/// <summary>
/// A job slot in the organisation chart. Distinct from a Role: a position says
/// where someone sits in the company, a role says what they may do in the system.
/// </summary>
public sealed class Position
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long DepartmentId { get; set; }
    public long JobGradeId { get; set; }
    public string PositionCode { get; set; } = string.Empty;
    public string PositionTitle { get; set; } = string.Empty;
    public long? ReportsToPositionId { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}
