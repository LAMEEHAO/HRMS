namespace HrmsLogin.Models;

public sealed class Module
{
    public long Id { get; set; }
    public string ModuleCode { get; set; } = string.Empty;
    public string ModuleName { get; set; } = string.Empty;
    public long? ParentModuleId { get; set; }
    public string? Description { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public string ModuleType { get; set; } = "PAGE";
    public string? RouteSlug { get; set; }
    public string? IconKey { get; set; }
    public bool SupportsCreate { get; set; }
    public bool SupportsEdit { get; set; }
    public bool SupportsDelete { get; set; }
    public bool SupportsApprove { get; set; }
    public bool SupportsExport { get; set; }
    public bool IsSensitive { get; set; }
    public bool IsSystem { get; set; }
    public string WorkspaceScope { get; set; } = "COMPANY";
    public string DataScope { get; set; } = "COMPANY";

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}
