using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("ClaimApplications")]
public class ClaimApplication
{
    public int Id { get; set; }
    public long EmployeeId { get; set; }
    public long UserId { get; set; }

    [Required, MaxLength(50)]
    public string ClaimType { get; set; } = "";
    public DateTime ClaimDate { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [Required, MaxLength(1000)]
    public string Description { get; set; } = "";

    [MaxLength(500)]
    public string? ReceiptPath { get; set; }

    [MaxLength(200)]
    public string? ReceiptFileName { get; set; }

    [MaxLength(20)]
    public string Status { get; set; } = "Pending";
    public DateTime SubmittedAt { get; set; } = DateTime.Now;
    public DateTime? DecidedAt { get; set; }
    public long? DecidedBy { get; set; }

    [MaxLength(1000)]
    public string? ApproverComment { get; set; }
}
