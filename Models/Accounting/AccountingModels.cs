using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using static HrmsLogin.Models.AccDocumentHistory;

namespace HrmsLogin.Models;

/// <summary>A supplier and/or customer of the company.</summary>
[Table("AccContacts")]
public class AccContact
{
    [Key]
    public long Id { get; set; }

    public long CompanyId { get; set; }

    [MaxLength(30)]
    public string? Code { get; set; }

    [Required]
    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(150)]
    public string? ContactPerson { get; set; }

    [MaxLength(200)]
    public string? Email { get; set; }

    [MaxLength(50)]
    public string? Phone { get; set; }

    [MaxLength(500)]
    public string? Address { get; set; }

    [MaxLength(50)]
    public string? TaxNo { get; set; }

    /// <summary>Days between the invoice date and its due date.</summary>
    public int PaymentTermsDays { get; set; } = 30;

    public bool IsSupplier { get; set; }
    public bool IsCustomer { get; set; }
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string? CreatedBy { get; set; }

    public DateTime? UpdatedAt { get; set; }

    [MaxLength(100)]
    public string? UpdatedBy { get; set; }
}

/// <summary>
/// One accounting document. DocType says which: RFQ, PO and VBILL on the purchase side,
/// SQUOTE, SORDER and SINV on the sales side (see <see cref="HrmsLogin.Services.AccDocTypes"/>).
/// </summary>
[Table("AccDocuments")]
public class AccDocument
{
    [Key]
    public long Id { get; set; }

    public long CompanyId { get; set; }

    [Required]
    [MaxLength(10)]
    public string DocType { get; set; } = string.Empty;

    [Required]
    [MaxLength(40)]
    public string DocNo { get; set; } = string.Empty;

    public long ContactId { get; set; }
    public AccContact? Contact { get; set; }

    [Column(TypeName = "date")]
    public DateTime IssueDate { get; set; } = DateTime.Today;

    /// <summary>Valid until (quotations), expected delivery (purchase orders) or payment due date.</summary>
    [Column(TypeName = "date")]
    public DateTime? DueDate { get; set; }

    /// <summary>The other party's number: supplier quote, customer PO or supplier invoice number.</summary>
    [MaxLength(100)]
    public string? ReferenceNo { get; set; }

    [Required]
    [MaxLength(3)]
    public string Currency { get; set; } = "MYR";

    [Required]
    [MaxLength(20)]
    public string Status { get; set; } = "Draft";

    /// <summary>The document this one was created from (for example the PO behind a vendor bill).</summary>
    public long? SourceDocumentId { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }

    [MaxLength(1000)]
    public string? Terms { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Subtotal { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal DiscountTotal { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TaxTotal { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Total { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal AmountPaid { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string? CreatedBy { get; set; }

    public DateTime? UpdatedAt { get; set; }

    [MaxLength(100)]
    public string? UpdatedBy { get; set; }

    [Timestamp]
    public byte[]? RowVersion { get; set; }

    [ForeignKey(nameof(AccDocumentLine.DocumentId))]
    public List<AccDocumentLine> Lines { get; set; } = new();

    [ForeignKey(nameof(AccPayment.DocumentId))]
    public List<AccPayment> Payments { get; set; } = new();

    [ForeignKey(nameof(AccDocumentHistory.DocumentId))]
    public List<AccDocumentHistory> History { get; set; } = new();

    [ForeignKey(nameof(AccDocumentFile.DocumentId))]
    public List<AccDocumentFile> Files { get; set; } = new();

    [NotMapped]
    public decimal Balance => Total - AmountPaid;
}

[Table("AccDocumentLines")]
public class AccDocumentLine
{
    [Key]
    public long Id { get; set; }
    public long? ItemId { get; set; }
    public long DocumentId { get; set; }

    public int LineNumber { get; set; }

    [Required]
    [MaxLength(500)]
    public string Description { get; set; } = string.Empty;

    [Column(TypeName = "decimal(18,4)")]
    public decimal Quantity { get; set; } = 1;
    public long? SourceLineId { get; set; }

    [MaxLength(20)]
    public string? Unit { get; set; }

    [Column(TypeName = "decimal(18,4)")]
    public decimal UnitPrice { get; set; }

    [Column(TypeName = "decimal(5,2)")]
    public decimal DiscountPercent { get; set; }

    [Column(TypeName = "decimal(5,2)")]
    public decimal TaxPercent { get; set; }

    /// <summary>Quantity x unit price.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal LineSubtotal { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal LineDiscount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal LineTax { get; set; }

    /// <summary>Subtotal minus discount plus tax.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal LineTotal { get; set; }
}

[Table("AccPayments")]
public class AccPayment
{
    [Key]
    public long Id { get; set; }

    public long CompanyId { get; set; }
    public long DocumentId { get; set; }

    [Column(TypeName = "date")]
    public DateTime PaymentDate { get; set; } = DateTime.Today;

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [Required]
    [MaxLength(30)]
    public string Method { get; set; } = "Bank transfer";

    [MaxLength(100)]
    public string? Reference { get; set; }

    [MaxLength(300)]
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string? CreatedBy { get; set; }
}

[Table("AccDocumentHistory")]
public class AccDocumentHistory
{
    [Key]
    public long Id { get; set; }

    public long DocumentId { get; set; }

    public DateTime ActionAt { get; set; } = DateTime.UtcNow;

    [MaxLength(100)]
    public string? ActionBy { get; set; }

    [Required]
    [MaxLength(60)]
    public string Action { get; set; } = string.Empty;

    [MaxLength(20)]
    public string? FromStatus { get; set; }

    [MaxLength(20)]
    public string? ToStatus { get; set; }

    [MaxLength(500)]
    public string? Note { get; set; }

    [Table("AccDocumentFiles")]
    public class AccDocumentFile
    {
        [Key]
        public long Id { get; set; }
        public long CompanyId { get; set; }
        public long DocumentId { get; set; }

        [Required, MaxLength(260)]
        public string FileName { get; set; } = "";

        [Required, MaxLength(100)]
        public string StoredName { get; set; } = "";

        [MaxLength(100)]
        public string ContentType { get; set; } = "application/pdf";
        public long SizeBytes { get; set; }
        public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

        [MaxLength(100)]
        public string? UploadedBy { get; set; }
    }
}
