namespace HrmsLogin.Models;

public sealed class LearningAsset
{
    public Guid Id { get; set; }
    public string Url { get; set; } = string.Empty;
    public string Folder { get; set; } = string.Empty;
    public string StoredName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public byte[] Content { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
