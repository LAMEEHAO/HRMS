using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Models;

[Table("communication_items")]
[Index(nameof(CompanyId), nameof(Kind), nameof(Phase))]
public sealed class CommunicationItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long CompanyId { get; set; }
    [MaxLength(16)] public string Kind { get; set; } = "";
    [MaxLength(16)] public string Phase { get; set; } = "Draft";
    [MaxLength(180)] public string Title { get; set; } = "";
    [MaxLength(12000)] public string Message { get; set; } = "";
    [MaxLength(16)] public string Category { get; set; } = "";
    [MaxLength(80)] public string? Reference { get; set; }
    public DateOnly? EffectiveDate { get; set; }
    public Guid? CircularId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public DateTimeOffset? StartsAt { get; set; }
    public DateTimeOffset? EndsAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public ICollection<CommunicationAudience> Audience { get; set; } = [];
    public ICollection<CommunicationAudienceRecipient> IndividualRecipients { get; set; } = [];
    [Timestamp] public byte[] Version { get; set; } = [];
}

[Table("communication_audience")]
[PrimaryKey(nameof(ItemId), nameof(CompanyId))]
[Index(nameof(CompanyId))]
public sealed class CommunicationAudience
{
    public Guid ItemId { get; set; }
    public long CompanyId { get; set; }
    public CommunicationItem Item { get; set; } = null!;
    public ICollection<CommunicationAudienceDepartment> Departments { get; set; } = [];
}

[Table("communication_audience_department")]
[PrimaryKey(nameof(ItemId), nameof(CompanyId), nameof(DepartmentId))]
public sealed class CommunicationAudienceDepartment
{
    public Guid ItemId { get; set; }
    public long CompanyId { get; set; }
    public long DepartmentId { get; set; }
}

[Table("communication_file")]
[Index(nameof(ItemId))]
public sealed class CommunicationFile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ItemId { get; set; }
    [MaxLength(180)] public string Name { get; set; } = "";
    public bool Main { get; set; }
    public int Size { get; set; }
    public byte[] Content { get; set; } = [];
}

[Table("communication_audience_recipient")]
[PrimaryKey(nameof(ItemId), nameof(CompanyId), nameof(UserId))]
public sealed class CommunicationAudienceRecipient
{
    public Guid ItemId { get; set; }
    public long CompanyId { get; set; }
    public long UserId { get; set; }
}

[Table("communication_read")]
[PrimaryKey(nameof(ItemId), nameof(UserId))]
public sealed class CommunicationRead
{
    public Guid ItemId { get; set; }
    public long UserId { get; set; }
    public bool Dismissed { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
}

[Table("communication_history")]
[Index(nameof(ItemId), nameof(At))]
public sealed class CommunicationHistory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ItemId { get; set; }
    public long UserId { get; set; }
    [MaxLength(60)] public string Action { get; set; } = "";
    public DateTimeOffset At { get; set; }
    public int? Count { get; set; }
}

[Table("communication_templates")]
public sealed class CommunicationTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(180)] public string Title { get; set; } = "";
    [MaxLength(12000)] public string Message { get; set; } = "";
    [MaxLength(16)] public string Category { get; set; } = "Info";
    public bool Disabled { get; set; }
}

[Table("communication_delivery")]
[Index(nameof(ItemId), nameof(UserId), IsUnique = true)]
[Index(nameof(State))]
public sealed class CommunicationDelivery
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ItemId { get; set; }
    public long UserId { get; set; }
    public long CompanyId { get; set; }
    [MaxLength(320)] public string Address { get; set; } = "";
    [MaxLength(500)] public string Link { get; set; } = "";
    [MaxLength(16)] public string State { get; set; } = "Queued";
    public DateTimeOffset? AttemptedAt { get; set; }
}
