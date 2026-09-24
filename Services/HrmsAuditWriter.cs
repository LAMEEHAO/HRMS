using System.Security.Claims;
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
    /// <summary>
    /// Adds an audit_logs row to the current DbContext change tracker. The caller
    /// is responsible for SaveChanges so the audit row and the business change
    /// commit inside the same transaction.
    /// </summary>
    void Record(string entityType, AuditAction action, long entityId, string description, object metadata);
}

public sealed class HrmsAuditWriter(HrmsDbContext db, IHttpContextAccessor httpContextAccessor) : IHrmsAuditWriter
{
    // reference_values ids for reference_type AUDIT_ACTION_TYPE.
    private const long ActionCreate = 158;
    private const long ActionUpdate = 159;
    private const long ActionDelete = 160;

    public void Record(string entityType, AuditAction action, long entityId, string description, object metadata)
    {
        var http = httpContextAccessor.HttpContext;
        var user = http?.User;

        db.AuditLogs.Add(new AuditLog
        {
            UserId = ParseLong(user?.FindFirstValue(ClaimTypes.NameIdentifier)),
            CompanyId = ParseLong(user?.FindFirstValue("company_id")),
            ActionTypeId = action switch
            {
                AuditAction.Create => ActionCreate,
                AuditAction.Delete => ActionDelete,
                _ => ActionUpdate
            },
            EntityType = entityType,
            EntityId = entityId,
            ActionDescription = Truncate(description, 1000),
            RequestId = Truncate(http?.TraceIdentifier, 100),
            IpAddress = Truncate(http?.Connection.RemoteIpAddress?.ToString(), 45),
            UserAgent = Truncate(http?.Request.Headers.UserAgent.ToString(), 1000),
            MetadataJson = System.Text.Json.JsonSerializer.Serialize(metadata),
            CreatedAt = DateTimeOffset.UtcNow
        });
    }

    private static long? ParseLong(string? value) =>
        long.TryParse(value, out var parsed) ? parsed : null;

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrEmpty(value) ? value : value.Length <= max ? value : value[..max];
}
