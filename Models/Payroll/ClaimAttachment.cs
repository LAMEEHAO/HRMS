using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("ClaimAttachments")]
public class ClaimAttachment
{
    public long Id { get; set; }

    public int ClaimApplicationId { get; set; }

    [Required, MaxLength(200)]
    public string FileName { get; set; } = "";

    [Required, MaxLength(100)]
    public string ContentType { get; set; } = "application/octet-stream";

    [Required, MaxLength(20)]
    public string FileExtension { get; set; } = "";

    [Required]
    public byte[] FileData { get; set; } = [];

    public DateTime UploadedAt { get; set; } = DateTime.Now;

    [ForeignKey(nameof(ClaimApplicationId))]
    public ClaimApplication? ClaimApplication { get; set; }
}
