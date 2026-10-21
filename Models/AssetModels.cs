using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models;

public sealed class AssetCategory
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class CompanyAsset
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long CategoryId { get; set; }
    public long? BranchId { get; set; }
    [MaxLength(40)] public string Code { get; set; } = "";
    [MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(100)] public string? Brand { get; set; }
    [MaxLength(100)] public string? Model { get; set; }
    [MaxLength(150)] public string? SerialNumber { get; set; }
    [MaxLength(40)] public string? PlateNumber { get; set; }
    public DateOnly? PurchaseDate { get; set; }
    public decimal? PurchaseCost { get; set; }
    public DateOnly? WarrantyExpiryDate { get; set; }
    [MaxLength(30)] public string Status { get; set; } = "AVAILABLE";
    [MaxLength(2000)] public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long CreatedBy { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class AssetAssignment
{
    public long Id { get; set; }
    public long AssetId { get; set; }
    public long EmployeeId { get; set; }
    public DateOnly AssignedDate { get; set; }
    public DateOnly? ExpectedReturnDate { get; set; }
    [MaxLength(500)] public string IssueCondition { get; set; } = "";
    public long AssignedBy { get; set; }
    [MaxLength(2000)] public string? Remarks { get; set; }
    public DateOnly? ReturnDate { get; set; }
    [MaxLength(500)] public string? ReturnCondition { get; set; }
    public long? ReceivedBy { get; set; }
    [MaxLength(2000)] public string? ReturnRemarks { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class AssetMaintenance
{
    public long Id { get; set; }
    public long AssetId { get; set; }
    [MaxLength(100)] public string Type { get; set; } = "Repair";
    [MaxLength(2000)] public string Description { get; set; } = "";
    public DateOnly ReportedDate { get; set; }
    public DateOnly? ServiceDate { get; set; }
    [MaxLength(200)] public string? Provider { get; set; }
    public decimal? Cost { get; set; }
    public DateOnly? CompletionDate { get; set; }
    [MaxLength(30)] public string Status { get; set; } = "SCHEDULED";
    [MaxLength(30)] public string PreviousAssetStatus { get; set; } = "AVAILABLE";
    [MaxLength(2000)] public string? Remarks { get; set; }
    public long CreatedBy { get; set; }
    public long? ClosedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

// Separate from EmployeeExit.CompletedAt, which finalizes employment, not asset custody.
public sealed class AssetExitClearance
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long EmployeeExitId { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "OPEN";
    public DateTimeOffset CreatedAt { get; set; }
    public long CreatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public long? CompletedBy { get; set; }
    [MaxLength(2000)] public string? CompletionNote { get; set; }
    public byte[]? CompletedExitVersion { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class AssetExitClearanceItem
{
    public long Id { get; set; }
    public long ClearanceId { get; set; }
    public long AssignmentId { get; set; }
    [MaxLength(20)] public string Resolution { get; set; } = "PENDING";
    [MaxLength(2000)] public string? Notes { get; set; }
    public long? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
