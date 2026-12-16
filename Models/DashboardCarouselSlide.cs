using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Models;

[Table("dashboard_carousel_slides")]
[Index(nameof(CompanyId), nameof(IsActive), nameof(SortOrder))]
public sealed class DashboardCarouselSlide
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long CompanyId { get; set; }
    [MaxLength(160)] public string? Title { get; set; }
    [MaxLength(400)] public string? Subtitle { get; set; }
    [MaxLength(40)] public string? BadgeText { get; set; }
    [MaxLength(16)] public string Tone { get; set; } = "brand";
    [MaxLength(60)] public string? ActionLabel { get; set; }
    [MaxLength(300)] public string? ActionUrl { get; set; }
    [MaxLength(180)] public string? ImageName { get; set; }
    [MaxLength(64)] public string? ImageContentType { get; set; }
    public int ImageSize { get; set; }
    public byte[]? ImageContent { get; set; }
    [MaxLength(500)] public string? TargetDepartmentIds { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset? EndsAt { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public long? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}
