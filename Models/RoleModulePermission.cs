namespace HrmsLogin.Models;

public sealed class RoleModulePermission
{
    public long Id { get; set; }
    public long? CompanyId { get; set; }
    public long RoleId { get; set; }
    public long ModuleId { get; set; }
    public bool CanView { get; set; }
    public bool CanCreate { get; set; }
    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }
    public bool CanApprove { get; set; }
    public bool CanExport { get; set; }
    public bool CanViewSensitive { get; set; }
}
