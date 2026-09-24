namespace HrmsLogin.Models;

public sealed class ReferenceValue
{
    public long Id { get; set; }
    public long ReferenceTypeId { get; set; }
    public string ValueCode { get; set; } = string.Empty;
    public string ValueName { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public ReferenceType ReferenceType { get; set; } = null!;
}
