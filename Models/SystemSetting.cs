namespace HrmsLogin.Models;

/// <summary>
/// Existing generic application setting record. System Parameter Setup only
/// reads the explicitly safe, non-sensitive records registered in its catalog.
/// </summary>
public sealed class SystemSetting
{
    public long Id { get; set; }
    public long? CompanyId { get; set; }
    public string SettingKey { get; set; } = string.Empty;
    public string ValueJson { get; set; } = "{}";
    public string? Description { get; set; }
    public bool IsSensitive { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsOverride { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}
