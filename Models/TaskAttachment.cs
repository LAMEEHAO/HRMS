using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("task_attachments", Schema = "dbo")]
public sealed class TaskAttachment
{
    public long Id { get; set; }
    public long TaskId { get; set; }
    [MaxLength(12)] public string Kind { get; set; } = "";
    public int Version { get; set; }
    public long UploadedBy { get; set; }
    [MaxLength(150)] public string OriginalName { get; set; } = "";
    public Guid StorageKey { get; set; }
    [MaxLength(100)] public string MimeType { get; set; } = "";
    public long SizeBytes { get; set; }
    [MaxLength(64)] public string Checksum { get; set; } = "";
    [MaxLength(20)] public string ScanStatus { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public DateTimeOffset? SupersededAt { get; set; }
    public Guid UploadId { get; set; }
    public int Position { get; set; }
}

[Table("task_attachment_content", Schema = "dbo")]
public sealed class TaskAttachmentContent
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)] public Guid StorageKey { get; set; }
    public byte[] Data { get; set; } = [];
}
