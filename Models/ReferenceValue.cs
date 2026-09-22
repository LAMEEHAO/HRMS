namespace HrmsLogin.Models;

public sealed class ReferenceValue
{
    public string Id { get; set; } = string.Empty;
    public string ReferenceTypeId { get; set; } = string.Empty;
    public string ValueCode { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public ReferenceType ReferenceType { get; set; } = null!;
}
