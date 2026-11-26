using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Http;

namespace HrmsLogin.Services;

public enum AuditAction
{
    Create,
    Update,
    Delete
}

public interface IHrmsAuditWriter
{
    void Record(
        string entityType,
        AuditAction action,
        long entityId,
        string description,
        object metadata);

    void Record(
        HrmsDbContext context,
        string entityType,
        AuditAction action,
        long entityId,
        string description,
        object metadata)
    {
        Record(entityType, action, entityId, description, metadata);
    }

    void RecordChanges(
        string entityType,
        AuditAction action,
        long entityId,
        string description,
        string? section,
        IReadOnlyList<AuditChange> changes);
}

public sealed class AuditChange
{
    public string Field { get; init; } = string.Empty;
    public object? OldValue { get; init; }
    public object? NewValue { get; init; }
}

public sealed class HrmsAuditWriter(
    HrmsDbContext db,
    IHttpContextAccessor httpContextAccessor) : IHrmsAuditWriter
{
    private const long ActionCreate = 158;
    private const long ActionUpdate = 159;
    private const long ActionDelete = 160;

    public void Record(
        HrmsDbContext context,
        string entityType,
        AuditAction action,
        long entityId,
        string description,
        object metadata)
    {
        var http = httpContextAccessor?.HttpContext;
        var user = http?.User;

        context.AuditLogs.Add(new AuditLog
        {
            UserId = ParseLong(
                user?.FindFirstValue(ClaimTypes.NameIdentifier)),

            CompanyId = string.Equals(entityType, "SharedCourse", StringComparison.OrdinalIgnoreCase)
                ? null
                : (ParseLong(user?.FindFirstValue("company_id"))
                    ?? TryGetCompanyIdFromMetadata(metadata)),

            ActionTypeId = action switch
            {
                AuditAction.Create => ActionCreate,
                AuditAction.Delete => ActionDelete,
                _ => ActionUpdate
            },

            EntityType = entityType,
            EntityId = entityId,

            ActionDescription =
                Truncate(description, 1000),

            RequestId =
                Truncate(http?.TraceIdentifier, 100),

            IpAddress =
                Truncate(
                    http?.Connection.RemoteIpAddress?.ToString(),
                    45),

            UserAgent =
                Truncate(
                    http?.Request.Headers.UserAgent.ToString(),
                    1000),

            MetadataJson =
                JsonSerializer.Serialize(metadata),

            CreatedAt =
                DateTimeOffset.UtcNow
        });
    }

    public void Record(
        string entityType,
        AuditAction action,
        long entityId,
        string description,
        object metadata) =>
        Record(db, entityType, action, entityId, description, metadata);

    public void RecordChanges(
        string entityType,
        AuditAction action,
        long entityId,
        string description,
        string? section,
        IReadOnlyList<AuditChange> changes)
    {
        if (action == AuditAction.Update && changes.Count == 0)
            return;

        Record(
            entityType,
            action,
            entityId,
            description,
            new
            {
                section,
                changes
            });
    }

    private static long? TryGetCompanyIdFromMetadata(object? metadata)
    {
        if (metadata is null) return null;
        var prop = metadata.GetType().GetProperty("companyId", System.Reflection.BindingFlags.IgnoreCase | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        if (prop?.GetValue(metadata) is long l) return l;
        if (prop?.GetValue(metadata) is int i) return i;
        return null;
    }

    private static long? ParseLong(string? value) =>
        long.TryParse(value, out var parsed)
            ? parsed
            : null;

    private static string? Truncate(
        string? value,
        int max) =>
        string.IsNullOrEmpty(value)
            ? value
            : value.Length <= max
                ? value
                : value[..max];
}
