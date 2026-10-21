namespace HrmsLogin.Models;

public sealed class CompanyCareerSettings
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string PublicSlug { get; set; } = "";
    public bool IsEnabled { get; set; } = true;
    public string? IntroHeadline { get; set; }
    public string? IntroText { get; set; }
    public string AccentColour { get; set; } = "#0f766e";
    public string? ContactEmail { get; set; }
    public string? PrivacyNoticeUrl { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}
