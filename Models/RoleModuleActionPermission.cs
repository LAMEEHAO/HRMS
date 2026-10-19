namespace HrmsLogin.Models;

public sealed class RoleModuleActionPermission
{
    public long Id { get; set; }
    public long? CompanyId { get; set; }
    public long RoleId { get; set; }
    public long ModuleActionId { get; set; }
    public bool IsAllowed { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
