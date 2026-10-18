using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Leave;

/// <summary>
/// Read-only history of changes made to leave setup (leave types, public holidays and
/// working shifts) for the current company: what changed, who changed it and when.
/// Rows come from the shared audit_logs table written by IHrmsAuditWriter.
/// </summary>
[Authorize]
public class LeaveSetupAuditModel : PageModel
{
    private const int PageSize = 25;

    private static readonly string[] AuditedEntityTypes =
    [
        "LeaveType",
        "PublicHoliday",
        "WorkingShift",
        "DepartmentShift",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _companyContext;

    public LeaveSetupAuditModel(HrmsDbContext context, ICurrentCompanyContext companyContext)
    {
        _context = context;
        _companyContext = companyContext;
    }

    // ---- filters (GET) ----
    [BindProperty(SupportsGet = true)]
    public string? Area { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateTime? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateTime? To { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    public List<AuditRow> Rows { get; private set; } = new();

    public int TotalCount { get; private set; }

    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));

    public static IReadOnlyList<(string Value, string Label)> Areas { get; } =
    [
        ("", "All areas"),
        ("LeaveType", "Leave types"),
        ("PublicHoliday", "Public holidays"),
        ("WorkingShift", "Working shifts"),
        ("DepartmentShift", "Department shifts"),
    ];

    public async Task OnGetAsync()
    {
        var companyId = _companyContext.RequireCompanyId();

        var query = _context
            .AuditLogs.AsNoTracking()
            .Where(a => a.CompanyId == companyId && AuditedEntityTypes.Contains(a.EntityType));

        if (!string.IsNullOrWhiteSpace(Area) && AuditedEntityTypes.Contains(Area))
            query = query.Where(a => a.EntityType == Area);

        if (From.HasValue)
        {
            var from = From.Value.Date;
            var fromOffset = new DateTimeOffset(from, TimeZoneInfo.Local.GetUtcOffset(from));
            query = query.Where(a => a.CreatedAt >= fromOffset);
        }

        if (To.HasValue)
        {
            var toExclusive = To.Value.Date.AddDays(1);
            var toOffset = new DateTimeOffset(
                toExclusive,
                TimeZoneInfo.Local.GetUtcOffset(toExclusive)
            );
            query = query.Where(a => a.CreatedAt < toOffset);
        }

        if (!string.IsNullOrWhiteSpace(Search))
        {
            var term = Search.Trim();
            query = query.Where(a =>
                (a.ActionDescription != null && a.ActionDescription.Contains(term))
                || (a.MetadataJson != null && a.MetadataJson.Contains(term))
            );
        }

        TotalCount = await query.CountAsync();
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);

        var logs = await query
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync();

        // Resolve who made each change (account email + employee name when linked).
        var userIds = logs.Where(l => l.UserId.HasValue)
            .Select(l => l.UserId!.Value)
            .Distinct()
            .ToList();
        var people = await (
            from account in _context.Users.AsNoTracking()
            join emp in _context.Employees.AsNoTracking()
                on account.EmployeeId equals (long?)emp.Id
                into employees
            from employee in employees.DefaultIfEmpty()
            where userIds.Contains(account.Id)
            select new
            {
                account.Id,
                account.Email,
                FullName = employee != null ? employee.FullName : null,
            }
        ).ToDictionaryAsync(x => x.Id);

        Rows = logs.Select(log =>
            {
                people.TryGetValue(log.UserId ?? 0, out var person);
                return new AuditRow
                {
                    When = log.CreatedAt.ToLocalTime(),
                    ChangedBy =
                        person?.FullName
                        ?? person?.Email
                        ?? (log.UserId.HasValue ? $"User #{log.UserId}" : "System"),
                    ChangedByEmail = person?.FullName != null ? person.Email : null,
                    Area = AreaLabel(log.EntityType),
                    Action = ActionLabel(log.ActionTypeId),
                    Description = log.ActionDescription ?? string.Empty,
                    Changes = ParseChanges(log.MetadataJson),
                };
            })
            .ToList();
    }

    private static string AreaLabel(string entityType) =>
        entityType switch
        {
            "LeaveType" => "Leave type",
            "PublicHoliday" => "Public holiday",
            "WorkingShift" => "Working shifts",
            "DepartmentShift" => "Department shifts",
            _ => entityType,
        };

    // Ids written by HrmsAuditWriter: 158 create, 159 update, 160 delete.
    private static string ActionLabel(long? actionTypeId) =>
        actionTypeId switch
        {
            158 => "Created",
            160 => "Deleted",
            _ => "Updated",
        };

    private static List<ChangeRow> ParseChanges(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new();

        try
        {
            var meta = JsonSerializer.Deserialize<Metadata>(json, JsonOptions);
            return meta?.Changes?.Select(c => new ChangeRow(
                        c.Field ?? "",
                        Show(c.OldValue),
                        Show(c.NewValue)
                    ))
                    .ToList()
                ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    private static string Show(JsonElement? value)
    {
        if (value is null || value.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return "—";

        return value.Value.ValueKind switch
        {
            JsonValueKind.String => string.IsNullOrWhiteSpace(value.Value.GetString())
                ? "—"
                : value.Value.GetString()!,
            JsonValueKind.True => "Yes",
            JsonValueKind.False => "No",
            _ => value.Value.GetRawText(),
        };
    }

    private sealed class Metadata
    {
        public List<MetadataChange>? Changes { get; set; }
    }

    private sealed class MetadataChange
    {
        public string? Field { get; set; }
        public JsonElement? OldValue { get; set; }
        public JsonElement? NewValue { get; set; }
    }

    public sealed record ChangeRow(string Field, string Old, string New);

    public sealed class AuditRow
    {
        public DateTimeOffset When { get; set; }
        public string ChangedBy { get; set; } = string.Empty;
        public string? ChangedByEmail { get; set; }
        public string Area { get; set; } = string.Empty;
        public string Action { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public List<ChangeRow> Changes { get; set; } = new();
    }
}
