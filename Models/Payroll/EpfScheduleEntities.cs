using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Models;

/// <summary>
/// One uploaded EPF Third Schedule table (e.g. Part A) that applies from a given date.
/// Global reference data: shared by every company, like the PCB tax tables.
/// </summary>
public class EpfSchedule
{
    public int Id { get; set; }

    /// <summary>The Part of the Third Schedule, e.g. "A".</summary>
    public string PartCode { get; set; } = "A";

    public DateTime EffectiveFrom { get; set; }

    /// <summary>Draft | Verified | Superseded</summary>
    public string Status { get; set; } = "Draft";

    public bool IsVerified { get; set; }

    public string? UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
    public string? VerifiedBy { get; set; }
    public DateTime? VerifiedAt { get; set; }

    public List<EpfScheduleBand> Bands { get; set; } = [];
    public List<EpfScheduleFile> Files { get; set; } = [];
}

public class EpfScheduleBand
{
    public int Id { get; set; }
    public int ScheduleId { get; set; }
    public EpfSchedule? Schedule { get; set; }

    public decimal LowerWage { get; set; }
    public decimal UpperWage { get; set; }
    public decimal EmployerAmount { get; set; }
    public decimal EmployeeAmount { get; set; }
    public decimal TotalAmount { get; set; }
}

/// <summary>A source document (PDF / image) a schedule's bands were extracted from.</summary>
public class EpfScheduleFile
{
    public int Id { get; set; }
    public int ScheduleId { get; set; }
    public EpfSchedule? Schedule { get; set; }

    public string FileName { get; set; } = "";
    public string StoredFileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string? UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

