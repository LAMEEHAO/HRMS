using System.Security.Claims;
using System.Text;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class AuditModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    ICompanyTimeService timeService) : PageModel
{
    public const int PageSize = 25;

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
    public bool CanAssignUsers { get; private set; }
    public bool CanExport { get; private set; }
    public bool CanViewSensitive { get; private set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? EntityType { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Action { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    public int TotalLogsCount { get; private set; }
    public int CourseOpsCount { get; private set; }
    public int EnrollmentsCount { get; private set; }
    public int AssessmentAndCertCount { get; private set; }

    public int TotalFiltered { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalFiltered / (double)PageSize));

    public List<LmsAuditItem> Logs { get; private set; } = new();

    public static readonly string[] LmsEntityTypes =
    [
        "Course",
        "CourseModule",
        "CourseQuiz",
        "QuizAttempt",
        "CourseEnrollment",
        "CourseCertificate",
        "LearningNudge"
    ];

    public sealed record LmsAuditItem(
        long Id,
        DateTimeOffset CreatedAt,
        string FormattedTime,
        string EntityType,
        long? EntityId,
        string ActionName,
        string ActionBadgeClass,
        long? UserId,
        string ActorName,
        string? IpAddress,
        string Description,
        Dictionary<string, string> Properties,
        string? RawJson
    );

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var auditAccess = await navigation.GetModuleAccessAsync(User, "learning-audit-trail", ct);
        var coursesAccess = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        var isSystem = await navigation.IsSystemAccountAsync(User, ct);

        var canView = auditAccess is not null || coursesAccess is not null || isSystem;
        if (!canView) return Forbid();

        CanManage = (coursesAccess is not null && (coursesAccess.CanCreate || coursesAccess.CanEdit)) || isSystem;
        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        CanAssignUsers = assignAccess is not null || isSystem;
        CanExport = (auditAccess?.CanExport == true) || (coursesAccess?.CanExport == true) || isSystem;
        CanViewSensitive = (auditAccess?.CanViewSensitive == true) || (coursesAccess?.CanViewSensitive == true) || isSystem;

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();
        var zone = await timeService.GetTimeZoneAsync(ct);

        // Overall KPIs for LMS in this company
        var baseQuery = db.AuditLogs
            .AsNoTracking()
            .Where(a => LmsEntityTypes.Contains(a.EntityType)
                && (companyId == null || a.CompanyId == companyId.Value));

        var entityCounts = await baseQuery
            .GroupBy(a => a.EntityType)
            .Select(g => new { EntityType = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        TotalLogsCount = entityCounts.Sum(x => x.Count);
        CourseOpsCount = entityCounts.Where(x => x.EntityType == "Course" || x.EntityType == "CourseModule").Sum(x => x.Count);
        EnrollmentsCount = entityCounts.Where(x => x.EntityType == "CourseEnrollment").Sum(x => x.Count);
        AssessmentAndCertCount = entityCounts.Where(x => x.EntityType == "CourseCertificate" || x.EntityType == "CourseQuiz").Sum(x => x.Count);

        // Filtered query
        var query = BuildFilteredQuery(companyId, zone);

        TotalFiltered = await query.CountAsync(ct);
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);

        var rawLogs = await query
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(ct);

        // Lookup actors
        var actorUserIds = rawLogs.Where(l => l.UserId.HasValue).Select(l => l.UserId!.Value).Distinct().ToList();
        var actorMap = await (
            from u in db.Users.AsNoTracking()
            join e in db.Employees.AsNoTracking() on u.EmployeeId equals e.Id into empJoin
            from emp in empJoin.DefaultIfEmpty()
            where actorUserIds.Contains(u.Id)
            select new
            {
                u.Id,
                Name = emp != null && !string.IsNullOrWhiteSpace(emp.FullName) ? emp.FullName : (u.Email ?? $"User #{u.Id}")
            }
        ).ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        Logs = rawLogs.Select(l => ParseAuditItem(l, zone, actorMap)).ToList();

        return Page();
    }

    public async Task<IActionResult> OnGetExportCsvAsync(string? roleDashboard, CancellationToken ct)
    {
        var auditAccess = await navigation.GetModuleAccessAsync(User, "learning-audit-trail", ct);
        var coursesAccess = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        var isSystem = await navigation.IsSystemAccountAsync(User, ct);

        var canExport = (auditAccess?.CanExport == true) || (coursesAccess?.CanExport == true) || isSystem;
        if (!canExport) return Forbid();

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();
        var zone = await timeService.GetTimeZoneAsync(ct);

        var query = BuildFilteredQuery(companyId, zone);

        var rawLogs = await query
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Take(2000)
            .ToListAsync(ct);

        var actorUserIds = rawLogs.Where(l => l.UserId.HasValue).Select(l => l.UserId!.Value).Distinct().ToList();
        var actorMap = await (
            from u in db.Users.AsNoTracking()
            join e in db.Employees.AsNoTracking() on u.EmployeeId equals e.Id into empJoin
            from emp in empJoin.DefaultIfEmpty()
            where actorUserIds.Contains(u.Id)
            select new
            {
                u.Id,
                Name = emp != null && !string.IsNullOrWhiteSpace(emp.FullName) ? emp.FullName : (u.Email ?? $"User #{u.Id}")
            }
        ).ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        var items = rawLogs.Select(l => ParseAuditItem(l, zone, actorMap)).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("Log ID,Timestamp,Actor,User ID,IP Address,Entity Type,Action,Target Entity ID,Description,Details");

        foreach (var item in items)
        {
            var id = item.Id.ToString();
            var time = EscapeCsv(item.FormattedTime);
            var actor = EscapeCsv(item.ActorName);
            var uid = item.UserId?.ToString() ?? "";
            var ip = EscapeCsv(item.IpAddress ?? "");
            var entType = EscapeCsv(item.EntityType);
            var act = EscapeCsv(item.ActionName);
            var entId = item.EntityId?.ToString() ?? "";
            var desc = EscapeCsv(item.Description);
            var details = EscapeCsv(string.Join("; ", item.Properties.Select(kv => $"{kv.Key}: {kv.Value}")));

            sb.AppendLine($"{id},{time},{actor},{uid},{ip},{entType},{act},{entId},{desc},{details}");
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv", $"LMS_Audit_Trail_{DateTime.UtcNow:yyyyMMdd_HHmmss}.csv");
    }

    private IQueryable<AuditLog> BuildFilteredQuery(long? companyId, TimeZoneInfo zone)
    {
        var query = db.AuditLogs
            .AsNoTracking()
            .Where(a => LmsEntityTypes.Contains(a.EntityType)
                && (companyId == null || a.CompanyId == companyId.Value));

        if (From.HasValue)
        {
            var fromUtc = new DateTimeOffset(From.Value.ToDateTime(TimeOnly.MinValue), zone.BaseUtcOffset).ToUniversalTime();
            query = query.Where(a => a.CreatedAt >= fromUtc);
        }

        if (To.HasValue)
        {
            var toUtc = new DateTimeOffset(To.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), zone.BaseUtcOffset).ToUniversalTime();
            query = query.Where(a => a.CreatedAt < toUtc);
        }

        if (!string.IsNullOrWhiteSpace(EntityType) && EntityType != "All")
        {
            query = query.Where(a => a.EntityType == EntityType);
        }

        if (!string.IsNullOrWhiteSpace(Action) && Action != "All")
        {
            switch (Action.ToLowerInvariant())
            {
                case "create":
                case "created":
                    query = query.Where(a => a.ActionTypeId == 158);
                    break;
                case "update":
                case "updated":
                    query = query.Where(a => a.ActionTypeId == 159);
                    break;
                case "delete":
                case "deleted":
                    query = query.Where(a => a.ActionTypeId == 160);
                    break;
                case "publish":
                case "published":
                    query = query.Where(a => a.MetadataJson != null && a.MetadataJson.Contains("\"publish\""));
                    break;
                case "unpublish":
                case "draft":
                    query = query.Where(a => a.MetadataJson != null && a.MetadataJson.Contains("\"unpublish\""));
                    break;
                case "assign":
                    query = query.Where(a => a.MetadataJson != null && a.MetadataJson.Contains("\"assign\""));
                    break;
                case "enroll":
                    query = query.Where(a => a.MetadataJson != null && a.MetadataJson.Contains("\"enroll\""));
                    break;
                case "certificate":
                    query = query.Where(a => a.EntityType == "CourseCertificate");
                    break;
                case "nudge":
                    query = query.Where(a => a.EntityType == "LearningNudge");
                    break;
            }
        }

        if (!string.IsNullOrWhiteSpace(Search))
        {
            var search = Search.Trim();
            if (long.TryParse(search, out var searchId))
            {
                query = query.Where(a => a.Id == searchId || a.EntityId == searchId || a.UserId == searchId);
            }
            else
            {
                query = query.Where(a =>
                    (a.ActionDescription != null && a.ActionDescription.Contains(search)) ||
                    a.EntityType.Contains(search) ||
                    (a.MetadataJson != null && a.MetadataJson.Contains(search)));
            }
        }

        return query;
    }

    private static LmsAuditItem ParseAuditItem(AuditLog log, TimeZoneInfo zone, Dictionary<long, string> actorMap)
    {
        var localTime = TimeZoneInfo.ConvertTime(log.CreatedAt, zone);
        var formattedTime = localTime.ToString("yyyy-MM-dd HH:mm:ss");

        var actorName = log.UserId.HasValue && actorMap.TryGetValue(log.UserId.Value, out var name)
            ? name
            : (log.UserId.HasValue ? $"User #{log.UserId.Value}" : "System / Automated");

        var actionName = log.ActionTypeId switch
        {
            158 => "Created",
            159 => "Updated",
            160 => "Deleted",
            _ => "Recorded"
        };
        var badgeClass = "badge-secondary";

        var properties = new Dictionary<string, string>();

        if (!string.IsNullOrWhiteSpace(log.MetadataJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(log.MetadataJson);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("action", out var actElem) && actElem.ValueKind == JsonValueKind.String)
                    {
                        var actStr = actElem.GetString();
                        switch (actStr)
                        {
                            case "create":
                                actionName = "Course Created";
                                badgeClass = "badge-success";
                                break;
                            case "edit":
                                actionName = "Syllabus Updated";
                                badgeClass = "badge-blue";
                                break;
                            case "publish":
                                actionName = "Published";
                                badgeClass = "badge-emerald";
                                break;
                            case "unpublish":
                                actionName = "Unpublished to Draft";
                                badgeClass = "badge-amber";
                                break;
                            case "assign":
                                actionName = "Audience Assigned";
                                badgeClass = "badge-cyan";
                                break;
                            case "enroll":
                                actionName = "Learner Enrolled";
                                badgeClass = "badge-indigo";
                                break;
                            case "certificate_issued":
                                actionName = "Certificate Issued";
                                badgeClass = "badge-purple";
                                break;
                            case "quiz_failed":
                                actionName = "Quiz Failed";
                                badgeClass = "badge-rose";
                                break;
                            case "recertify":
                                actionName = "Recertification Activated";
                                badgeClass = "badge-orange";
                                break;
                            case "nudge":
                                actionName = "Reminder Sent";
                                badgeClass = "badge-sky";
                                break;
                        }
                    }

                    // Extract key human-friendly properties
                    foreach (var prop in root.EnumerateObject())
                    {
                        var key = prop.Name;
                        if (key is "action" or "operation" or "companyId") continue;

                        var valStr = prop.Value.ValueKind switch
                        {
                            JsonValueKind.True => "Yes",
                            JsonValueKind.False => "No",
                            JsonValueKind.Null => "—",
                            _ => prop.Value.ToString()
                        };

                        if (!string.IsNullOrWhiteSpace(valStr))
                        {
                            var friendlyKey = key switch
                            {
                                "title" or "courseTitle" => "Course",
                                "category" => "Category",
                                "audience" or "targetAudience" => "Target Audience",
                                "isMandatory" => "Mandatory",
                                "isPublished" => "Published",
                                "autoEnroll" => "Auto-Enroll",
                                "dueDays" => "Due (Days)",
                                "modulesCount" => "Modules",
                                "hasQuiz" => "Has Quiz",
                                "score" => "Score (%)",
                                "passed" => "Passed",
                                "passingScore" => "Pass Requirement (%)",
                                "certificateNumber" => "Certificate No",
                                "enrolledCount" => "Enrolled Count",
                                "recipientName" => "Recipient",
                                "recipientEmployeeId" => "Recipient ID",
                                _ => key
                            };
                            properties[friendlyKey] = valStr;
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Fallback to basic presentation if JSON parse fails
            }
        }

        // Refine badgeClass if still default
        if (badgeClass == "badge-secondary")
        {
            badgeClass = log.ActionTypeId switch
            {
                158 => "badge-success",
                159 => "badge-blue",
                160 => "badge-rose",
                _ => "badge-secondary"
            };
        }

        return new LmsAuditItem(
            log.Id,
            log.CreatedAt,
            formattedTime,
            log.EntityType,
            log.EntityId,
            actionName,
            badgeClass,
            log.UserId,
            actorName,
            log.IpAddress,
            log.ActionDescription ?? string.Empty,
            properties,
            log.MetadataJson
        );
    }

    private static string EscapeCsv(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }
        return value;
    }
}
