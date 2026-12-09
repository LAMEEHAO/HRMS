namespace HrmsLogin.Models;

// Payloads deliberately contain identifiers/state only, never personal or payroll values.
public sealed class NotificationEvent
{
    public long Id { get; set; }
    public Guid OperationId { get; set; }
    public string EntityType { get; set; } = "";
    public long EntityId { get; set; }
    public string State { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public string Status { get; set; } = "PENDING";
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public string? ErrorCode { get; set; }
}

public sealed class NotificationRecipient
{
    public long Id { get; set; }
    public long EventId { get; set; }
    public NotificationEvent? Event { get; set; }
    public long UserId { get; set; }
    public long CompanyId { get; set; }
    public string DeduplicationKey { get; set; } = "";
    public string Category { get; set; } = "";
    public string Kind { get; set; } = "UPDATE";
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public string ModuleSlug { get; set; } = "";
    public string EntityType { get; set; } = "";
    public long EntityId { get; set; }
    public string State { get; set; } = "";
    public bool RequiresAction { get; set; }
    public bool InAppVisible { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    public DateTimeOffset? LastReminderAt { get; set; }
    public int ReminderCount { get; set; }
}

public sealed class NotificationPreference
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public long CompanyId { get; set; }
    public string Category { get; set; } = "";
    public bool InAppEnabled { get; set; } = true;
    public bool EmailEnabled { get; set; } = true;
    public bool RemindersEnabled { get; set; } = true;
}

public sealed class NotificationDelivery
{
    public string? EmailTemplateKey { get; set; }
    public long? EmailTemplateVersionId { get; set; }
    // Unrendered built-in wording only; never contains recipient values or live links.
    public string? EmailTemplateDefaultSubject { get; set; }
    public string? EmailTemplateDefaultBody { get; set; }
    public long Id { get; set; }
    public long RecipientId { get; set; }
    public string Channel { get; set; } = "PUSH";
    public string Status { get; set; } = "PENDING";
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
    public string? ErrorCode { get; set; }
}
