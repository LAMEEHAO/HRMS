namespace HrmsLogin.Models;

public sealed class RecruitmentRestrictedRole
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long RoleId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
}
