namespace HrmsLogin.Models;

public sealed class ReferenceValue
{
    public long Id { get; set; }
    public long ReferenceTypeId { get; set; }
    public string ValueCode { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public ReferenceType ReferenceType { get; set; } = null!;
}
