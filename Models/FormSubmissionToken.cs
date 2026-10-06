namespace HrmsLogin.Models;

public sealed class FormSubmissionToken
{
    public long Id { get; set; }
    public byte[] TokenHash { get; set; } = [];
    public long UserId { get; set; }
    public long CompanyId { get; set; }
    public string Purpose { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
