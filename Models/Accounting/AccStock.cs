using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("AccItems")]
public class AccItem
{
    [Key]
    public long Id { get; set; }
    public long CompanyId { get; set; }

    [Required, MaxLength(40)]
    public string Code { get; set; } = "";

    [Required, MaxLength(200)]
    public string Name { get; set; } = "";

    [MaxLength(500)]
    public string? Description { get; set; }

    [MaxLength(20)]
    public string? Unit { get; set; }

    [Column(TypeName = "decimal(18,4)")]
    public decimal DefaultCost { get; set; }

    [Column(TypeName = "decimal(18,4)")]
    public decimal DefaultPrice { get; set; }
    public bool TracksStock { get; set; } = true;
    public bool TracksSerial { get; set; }

    [Column(TypeName = "decimal(18,4)")]
    public decimal? ReorderLevel { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [MaxLength(100)]
    public string? UpdatedBy { get; set; }
}

[Table("AccStockMovements")]
public class AccStockMovement
{
    [Key]
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ItemId { get; set; }

    [Column(TypeName = "date")]
    public DateTime MovementDate { get; set; }

    [Column(TypeName = "decimal(18,4)")]
    public decimal Quantity { get; set; } // + in, - out

    [Required, MaxLength(20)]
    public string MovementType { get; set; } = ""; // Purchase, Sale, Return, Adjustment

    [Column(TypeName = "decimal(18,4)")]
    public decimal? UnitCost { get; set; }

    [MaxLength(10)]
    public string? SourceType { get; set; } // DO, GRN, ADJ
    public long? SourceId { get; set; }

    [MaxLength(300)]
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string? CreatedBy { get; set; }
}

[Table("AccStockDocuments")]
public class AccStockDocument
{
    [Key]
    public long Id { get; set; }
    public long CompanyId { get; set; }

    [Required, MaxLength(5)]
    public string Kind { get; set; } = "DO";

    [Required, MaxLength(40)]
    public string DocNo { get; set; } = "";
    public long ContactId { get; set; }
    public AccContact? Contact { get; set; }
    public long SourceDocumentId { get; set; }

    [Column(TypeName = "date")]
    public DateTime DocDate { get; set; } = DateTime.Today;

    [MaxLength(500)]
    public string? DeliveryAddress { get; set; }

    [Required, MaxLength(20)]
    public string Status { get; set; } = "Draft";

    [MaxLength(1000)]
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [MaxLength(100)]
    public string? UpdatedBy { get; set; }
    public DateTime? PostedAt { get; set; }

    [MaxLength(100)]
    public string? PostedBy { get; set; }
    public DateTime? CancelledAt { get; set; }

    [MaxLength(100)]
    public string? CancelledBy { get; set; }

    [MaxLength(300)]
    public string? CancelReason { get; set; }

    [Timestamp]
    public byte[]? RowVersion { get; set; }

    [ForeignKey(nameof(AccStockDocumentLine.StockDocumentId))]
    public List<AccStockDocumentLine> Lines { get; set; } = new();
}

[Table("AccStockDocumentLines")]
public class AccStockDocumentLine
{
    [Key]
    public long Id { get; set; }
    public long StockDocumentId { get; set; }
    public AccStockDocument? StockDocument { get; set; }
    public int LineNumber { get; set; }
    public long ItemId { get; set; }
    public long? SourceLineId { get; set; }

    [Required, MaxLength(500)]
    public string Description { get; set; } = "";

    [Column(TypeName = "decimal(18,4)")]
    public decimal Quantity { get; set; }

    [MaxLength(20)]
    public string? Unit { get; set; }
    public string? SerialText { get; set; }
}

[Table("AccSerials")]
public class AccSerial
{
    [Key]
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ItemId { get; set; }

    [Required, MaxLength(100)]
    public string SerialNo { get; set; } = "";

    [Required, MaxLength(10)]
    public string Status { get; set; } = "InStock";

    [Column(TypeName = "date")]
    public DateTime? ReceivedAt { get; set; }
    public long? ReceivedLineId { get; set; }
    public long? DeliveredLineId { get; set; }

    [Column(TypeName = "date")]
    public DateTime? SoldAt { get; set; }
    public long? CustomerId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
