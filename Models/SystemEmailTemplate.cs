using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models;

public sealed class SystemEmailTemplate
{
    public long Id { get; set; }
    public long? CompanyId { get; set; }
    [MaxLength(80)] public string Code { get; set; } = "";
    public long? DraftVersionId { get; set; }
    public long? PublishedVersionId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public long UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

// Immutable snapshots; saving, restoring and rolling back always creates another revision.
public sealed class SystemEmailTemplateVersion
{
    public long Id { get; set; }
    public long TemplateId { get; set; }
    public int VersionNo { get; set; }
    [MaxLength(250)] public string Subject { get; set; } = "";
    [MaxLength(20000)] public string Body { get; set; } = "";
    public bool UsesDefault { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long CreatedBy { get; set; }
}

// Reusable encrypted inline images for Global (CompanyId = null) and Company email templates.
public sealed class SystemEmailTemplateImage
{
    public Guid Id { get; set; }
    public long? CompanyId { get; set; }
    [MaxLength(120)] public string FileName { get; set; } = "";
    [MaxLength(32)] public string ContentType { get; set; } = "";
    public byte[] Content { get; set; } = [];
    public int Width { get; set; }
    public int Height { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long CreatedBy { get; set; }
}
