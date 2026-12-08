using System.Linq.Expressions;
using System.Text;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;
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

    private static readonly AuditTrailModule LmsAuditModule = new(
        "learning-audit-trail",
        "LEARNING_AUDIT_TRAIL",
        "LEARNING",
        "Learning & Growth",
        LmsEntityTypes,
        "Comprehensive event log tracking course authoring, syllabus revisions, publishing lifecycle, target audience assignments, enrollments, assessment results, certificate awards, and supervisor nudges."
    );

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
    public bool CanAssignUsers { get; private set; }
    public bool CanExport { get; private set; }
    public bool CanViewSensitive { get; private set; }

    [BindProperty(Name = nameof(Filter), SupportsGet = true)]
    public AuditTrailFilter Filter { get; set; } = new();

    public string? FilterError { get; private set; }
    public LearningAuditTrailView AuditTrailView { get; private set; } = null!;

    // Legacy unprefixed query parameters kept for backwards compatibility with bookmarks and CSV export links.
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
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalFiltered / (double)(Filter.PageSize is 10 or 25 or 50 or 100 ? Filter.PageSize : PageSize)));

    public List<LmsAuditItem> Logs { get; private set; } = new();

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
        Response.Headers.CacheControl = "no-store, private";
        Response.Headers.Pragma = "no-cache";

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
        var today = await timeService.GetTodayAsync(ct);
        var companyName = await db.Companies.AsNoTracking()
            .Where(c => c.Id == companyId.Value && c.DeletedAt == null)
            .Select(c => c.CompanyName)
            .FirstOrDefaultAsync(ct) ?? Loc.T("Working company");

        MergeLegacyQueryIntoFilter();

        var areaOptions = LmsEntityTypes.Select(t => new LearningAuditAreaOption(t, t)).ToArray();

        string? validationError = null;
        if (!ModelState.IsValid || !TryValidateFilter(out validationError))
        {
            FilterError = !ModelState.IsValid
                ? Loc.T("Some filter values are invalid. Clear the filters and try again.")
                : validationError;
            var emptyResult = new AuditTrailResult(
                LmsAuditModule, [], 0, 1, CanViewSensitive, false, companyName, zone.Id, true)
            {
                PageSize = PageSize,
                Today = today,
                ActionCounts = new Dictionary<string, int>(),
                Activity = []
            };
            AuditTrailView = new LearningAuditTrailView(
                emptyResult, Filter, FilterError, "All recorded areas", areaOptions, Link);
            Response.StatusCode = 400;
            return Page();
        }

        // Overall KPIs for LMS in this company (kept for backwards compatibility)
        var baseQuery = db.AuditLogs
            .AsNoTracking()
            .Where(a => LmsEntityTypes.Contains(a.EntityType) && a.CompanyId == companyId.Value);

        var entityCounts = await baseQuery
            .GroupBy(a => a.EntityType)
            .Select(g => new { EntityType = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        TotalLogsCount = entityCounts.Sum(x => x.Count);
        CourseOpsCount = entityCounts.Where(x => x.EntityType == "Course" || x.EntityType == "CourseModule").Sum(x => x.Count);
        EnrollmentsCount = entityCounts.Where(x => x.EntityType == "CourseEnrollment").Sum(x => x.Count);
        AssessmentAndCertCount = entityCounts.Where(x => x.EntityType == "CourseCertificate" || x.EntityType == "CourseQuiz").Sum(x => x.Count);

        // Build filtered query (before action & activity day) for stable action facets
        var query = BuildFacetBaseQuery(companyId.Value, zone);

        var actionGroups = await query
            .GroupBy(a => a.ActionTypeId)
            .Select(g => new { Code = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var actionCounts = AuditTrailReadService.Actions.ToDictionary(
            a => a.Key,
            a => a.Code.HasValue
                ? actionGroups.Where(g => g.Code == a.Code).Sum(g => g.Count)
                : actionGroups.Where(g => g.Code is not (158 or 159 or 160)).Sum(g => g.Count));

        query = ApplyActionFilter(query);

        var total = string.IsNullOrEmpty(Filter.Action)
            ? actionCounts.Values.Sum()
            : (actionCounts.TryGetValue(Filter.Action, out var cCount) ? cCount : await query.CountAsync(ct));

        var activity = await ComputeActivityAsync(query, today, zone, ct);

        if (Filter.ActivityDay is DateOnly activityDay)
        {
            var start = AuditTrailReadService.Boundary(activityDay, zone);
            var end = AuditTrailReadService.Boundary(activityDay.AddDays(1), zone);
            query = query.Where(a => a.CreatedAt >= start && a.CreatedAt < end);
            total = await query.CountAsync(ct);
        }

        var pageSize = Filter.PageSize;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        var page = Math.Clamp(Filter.PageNumber, 1, totalPages);

        TotalFiltered = total;
        PageNumber = page;

        var ordered = Filter.Ascending
            ? query.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            : query.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id);

        var rawLogs = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var actorMap = await ResolveActorsAsync(rawLogs, ct);

        Logs = rawLogs.Select(l => ParseAuditItem(l, zone, actorMap)).ToList();
        var rows = rawLogs
            .Select(l => AuditTrailDisplay.Render(l, zone, actorMap.GetValueOrDefault(l.UserId ?? 0), CanViewSensitive))
            .ToList();

        var isFiltered = Filter.From.HasValue
            || Filter.To.HasValue
            || Filter.ActivityDay.HasValue
            || Filter.Actor.HasValue
            || !string.IsNullOrEmpty(Filter.Area)
            || !string.IsNullOrEmpty(Filter.Action)
            || !string.IsNullOrWhiteSpace(Filter.Search)
            || (!string.IsNullOrWhiteSpace(Action) && !string.Equals(Action, "All", StringComparison.OrdinalIgnoreCase));

        var result = new AuditTrailResult(
            LmsAuditModule,
            rows,
            total,
            page,
            CanViewSensitive,
            false,
            companyName,
            zone.Id,
            isFiltered)
        {
            PageSize = pageSize,
            Today = today,
            ActionCounts = actionCounts,
            Activity = activity
        };

        AuditTrailView = new LearningAuditTrailView(
            result,
            Filter,
            FilterError,
            "All recorded areas",
            areaOptions,
            Link);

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

        MergeLegacyQueryIntoFilter();
        if (!TryValidateFilter(out _)) return BadRequest();

        var query = ApplyActionFilter(BuildFacetBaseQuery(companyId.Value, zone));
        if (Filter.ActivityDay is DateOnly activityDay)
        {
            var start = AuditTrailReadService.Boundary(activityDay, zone);
            var end = AuditTrailReadService.Boundary(activityDay.AddDays(1), zone);
            query = query.Where(a => a.CreatedAt >= start && a.CreatedAt < end);
        }

        var ordered = Filter.Ascending
            ? query.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            : query.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id);

        var rawLogs = await ordered.Take(2000).ToListAsync(ct);
        var actorMap = await ResolveActorsAsync(rawLogs, ct);
        var canViewSensitive = isSystem || auditAccess?.CanViewSensitive == true || coursesAccess?.CanViewSensitive == true;
        var items = rawLogs.Select(l => AuditTrailDisplay.Render(l, zone, actorMap.GetValueOrDefault(l.UserId ?? 0), canViewSensitive)).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("Log ID,Timestamp,Actor,User ID,Entity Type,Action,Target Entity ID,Details");
        foreach (var item in items)
        {
            var details = string.Join("; ", item.Changes.Select(change => $"{change.Field}: {change.Before} → {change.After}"));
            if (string.IsNullOrWhiteSpace(details)) details = item.DetailNote;
            sb.AppendLine(string.Join(",", item.Id.ToString(), EscapeCsv(item.When.ToString("yyyy-MM-dd HH:mm:ss")),
                EscapeCsv(item.Actor), item.UserId?.ToString() ?? "", EscapeCsv(item.EntityType),
                EscapeCsv(item.Action), item.EntityId?.ToString() ?? "", EscapeCsv(details)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv", $"LMS_Audit_Trail_{DateTime.UtcNow:yyyyMMdd_HHmmss}.csv");
    }

    public string Link(int page = 1, bool clear = false, string? remove = null,
        string? action = null, DateOnly? day = null, bool? ascending = null, string? view = null)
    {
        var values = new Dictionary<string, string?>();
        if (!clear)
        {
            values["Filter.From"] = Filter.From?.ToString("yyyy-MM-dd");
            values["Filter.To"] = Filter.To?.ToString("yyyy-MM-dd");
            values["Filter.ActivityDay"] = (day ?? Filter.ActivityDay)?.ToString("yyyy-MM-dd");
            values["Filter.Area"] = Filter.Area;
            values["Filter.Action"] = Filter.Action;
            values["Filter.Actor"] = Filter.Actor?.ToString();
            values["Filter.Search"] = Filter.Search;
            values["Filter.PageNumber"] = page.ToString();
            if (remove is not null)
            {
                if (remove == "Dates") { values.Remove("Filter.From"); values.Remove("Filter.To"); }
                else values.Remove("Filter." + remove);
            }
            if (action is not null) values["Filter.Action"] = action;
        }
        values["Filter.PageSize"] = Filter.PageSize is 10 or 50 or 100 ? Filter.PageSize.ToString() : null;
        values["Filter.View"] = (view ?? Filter.View) == "table" ? "table" : null;
        values["Filter.Ascending"] = (ascending ?? Filter.Ascending) ? "true" : null;
        var basePath = Request?.Path.HasValue == true ? (Request.PathBase + Request.Path).Value! : "/Learning/Audit";
        return QueryHelpers.AddQueryString(basePath, values);
    }

    private void MergeLegacyQueryIntoFilter()
    {
        if (!Filter.From.HasValue && From.HasValue) Filter.From = From;
        if (!Filter.To.HasValue && To.HasValue) Filter.To = To;
        if (string.IsNullOrWhiteSpace(Filter.Area) && !string.IsNullOrWhiteSpace(EntityType) && !string.Equals(EntityType, "All", StringComparison.OrdinalIgnoreCase))
            Filter.Area = EntityType.Trim();
        if (string.IsNullOrWhiteSpace(Filter.Search) && !string.IsNullOrWhiteSpace(Search))
            Filter.Search = Search.Trim();
        if (Filter.PageNumber == 1 && PageNumber > 1)
            Filter.PageNumber = PageNumber;
        if (string.IsNullOrWhiteSpace(Filter.Action) && !string.IsNullOrWhiteSpace(Action) && !string.Equals(Action, "All", StringComparison.OrdinalIgnoreCase))
        {
            var mapped = Action.Trim().ToLowerInvariant() switch
            {
                "create" or "created" => "Created",
                "update" or "updated" => "Updated",
                "delete" or "deleted" => "Deleted",
                _ => null
            };
            if (mapped != null) Filter.Action = mapped;
        }
    }

    private bool TryValidateFilter(out string? error)
    {
        if (Filter.From is { Year: < 1900 or > 9998 }
            || Filter.To is { Year: < 1900 or > 9998 }
            || Filter.ActivityDay is { Year: < 1900 or > 9998 }
            || Filter.From > Filter.To
            || Filter.Actor is <= 0
            || Filter.Search?.Length > 100
            || (!string.IsNullOrEmpty(Filter.Area) && !LmsEntityTypes.Contains(Filter.Area))
            || (!string.IsNullOrEmpty(Filter.Action) && !AuditTrailReadService.Actions.Any(a => a.Key == Filter.Action))
            || Filter.PageSize is not (10 or 25 or 50 or 100)
            || Filter.View is not (null or "" or "timeline" or "table"))
        {
            error = Loc.T("Use a valid date range, area, recorded action, positive user ID and search of up to 100 characters.");
            return false;
        }
        error = null;
        return true;
    }

    private IQueryable<AuditLog> BuildFacetBaseQuery(long companyId, TimeZoneInfo zone)
    {
        var query = db.AuditLogs
            .AsNoTracking()
            .Where(a => LmsEntityTypes.Contains(a.EntityType) && a.CompanyId == companyId);

        if (Filter.From.HasValue)
        {
            var fromUtc = AuditTrailReadService.Boundary(Filter.From.Value, zone);
            query = query.Where(a => a.CreatedAt >= fromUtc);
        }

        if (Filter.To.HasValue)
        {
            var toUtc = AuditTrailReadService.Boundary(Filter.To.Value.AddDays(1), zone);
            query = query.Where(a => a.CreatedAt < toUtc);
        }

        if (!string.IsNullOrWhiteSpace(Filter.Area))
        {
            query = query.Where(a => a.EntityType == Filter.Area);
        }

        if (Filter.Actor.HasValue)
        {
            query = query.Where(a => a.UserId == Filter.Actor.Value);
        }

        if (!string.IsNullOrWhiteSpace(Filter.Search))
        {
            var search = Filter.Search.Trim();
            if (long.TryParse(search, out var searchId))
            {
                query = query.Where(a => a.Id == searchId || a.EntityId == searchId || a.UserId == searchId);
            }
            else
            {
                var actorMatches =
                    from account in db.Users.AsNoTracking()
                    join employee in db.Employees.AsNoTracking() on account.EmployeeId equals employee.Id into empJoin
                    from emp in empJoin.DefaultIfEmpty()
                    where (emp != null && emp.CompanyId == companyId && emp.DeletedAt == null && emp.FullName != null && emp.FullName.Contains(search))
                          || (account.Email != null && account.Email.Contains(search))
                    select account.Id;

                query = query.Where(a =>
                    (a.ActionDescription != null && a.ActionDescription.Contains(search)) ||
                    a.EntityType.Contains(search) ||
                    (a.MetadataJson != null && a.MetadataJson.Contains(search)) ||
                    (a.UserId.HasValue && actorMatches.Contains(a.UserId.Value)));
            }
        }

        return query;
    }

    private IQueryable<AuditLog> ApplyActionFilter(IQueryable<AuditLog> query)
    {
        var selected = AuditTrailReadService.Actions.FirstOrDefault(a => a.Key == Filter.Action);
        if (selected?.Code is long code)
            return query.Where(a => a.ActionTypeId == code);
        if (selected is not null)
            return query.Where(a => a.ActionTypeId == null || (a.ActionTypeId != 158 && a.ActionTypeId != 159 && a.ActionTypeId != 160));

        // Legacy action filter tokens (publish, unpublish, assign, enroll, certificate, nudge)
        if (!string.IsNullOrWhiteSpace(Action) && !string.Equals(Action, "All", StringComparison.OrdinalIgnoreCase))
        {
            switch (Action.Trim().ToLowerInvariant())
            {
                case "publish":
                case "published":
                    return query.Where(a => a.MetadataJson != null && a.MetadataJson.Contains("\"publish\""));
                case "unpublish":
                case "draft":
                    return query.Where(a => a.MetadataJson != null && a.MetadataJson.Contains("\"unpublish\""));
                case "assign":
                    return query.Where(a => a.MetadataJson != null && a.MetadataJson.Contains("\"assign\""));
                case "enroll":
                    return query.Where(a => a.MetadataJson != null && a.MetadataJson.Contains("\"enroll\""));
                case "certificate":
                    return query.Where(a => a.EntityType == "CourseCertificate");
                case "nudge":
                    return query.Where(a => a.EntityType == "LearningNudge");
            }
        }

        return query;
    }

    private static async Task<IReadOnlyList<AuditTrailDay>> ComputeActivityAsync(
        IQueryable<AuditLog> query,
        DateOnly today,
        TimeZoneInfo zone,
        CancellationToken ct)
    {
        const int length = 14;
        var first = today.AddDays(1 - length);
        var start = AuditTrailReadService.Boundary(first, zone);
        var end = AuditTrailReadService.Boundary(today.AddDays(1), zone);

        var log = Expression.Parameter(typeof(AuditLog), "log");
        var timestamp = Expression.Property(log, nameof(AuditLog.CreatedAt));
        Expression bucket = Expression.Constant(length - 1);
        for (var i = length - 2; i >= 0; i--)
        {
            var boundary = Expression.Constant(AuditTrailReadService.Boundary(first.AddDays(i + 1), zone));
            bucket = Expression.Condition(Expression.LessThan(timestamp, boundary), Expression.Constant(i), bucket);
        }
        var key = Expression.Lambda<Func<AuditLog, int>>(bucket, log);
        var totals = await query
            .Where(a => a.CreatedAt >= start && a.CreatedAt < end)
            .GroupBy(key)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);

        return Enumerable.Range(0, length)
            .Select(i => new AuditTrailDay(first.AddDays(i), totals.GetValueOrDefault(i)))
            .ToArray();
    }

    private async Task<Dictionary<long, string>> ResolveActorsAsync(List<AuditLog> rawLogs, CancellationToken ct)
    {
        var actorUserIds = rawLogs.Where(l => l.UserId.HasValue).Select(l => l.UserId!.Value).Distinct().ToList();
        if (actorUserIds.Count == 0) return new Dictionary<long, string>();
        return await (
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
                            case "create": actionName = "Course Created"; badgeClass = "badge-success"; break;
                            case "edit": actionName = "Syllabus Updated"; badgeClass = "badge-blue"; break;
                            case "publish": actionName = "Published"; badgeClass = "badge-emerald"; break;
                            case "unpublish": actionName = "Unpublished to Draft"; badgeClass = "badge-amber"; break;
                            case "assign": actionName = "Audience Assigned"; badgeClass = "badge-cyan"; break;
                            case "enroll": actionName = "Learner Enrolled"; badgeClass = "badge-indigo"; break;
                            case "certificate_issued": actionName = "Certificate Issued"; badgeClass = "badge-purple"; break;
                            case "quiz_failed": actionName = "Quiz Failed"; badgeClass = "badge-rose"; break;
                            case "recertify": actionName = "Recertification Activated"; badgeClass = "badge-orange"; break;
                            case "nudge": actionName = "Reminder Sent"; badgeClass = "badge-sky"; break;
                        }
                    }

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
            }
        }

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
        var trimmed = value.TrimStart();
        if (trimmed.Length > 0 && trimmed[0] is '=' or '+' or '-' or '@') value = "'" + value;
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }
        return value;
    }
}
