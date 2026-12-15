namespace HrmsLogin.Models;

// Only the processed, metadata-free image is retained, not the original upload.
public sealed class ProfileImage
{
    public Guid Id { get; set; }
    public long CompanyId { get; set; }
    public long? EmployeeId { get; set; }
    public string Kind { get; set; } = "";
    public byte[] Content { get; set; } = [];
    public int Width { get; set; }
    public int Height { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long CreatedBy { get; set; }
}

public sealed record PictureEditorView(string Kind, long Id, string Version, string? CurrentUrl, string Label, bool Compact = false, bool Overlay = false);
public sealed record ProfilePhotoView(string? Url, string Name, string CssClass, long? EmployeeId);
