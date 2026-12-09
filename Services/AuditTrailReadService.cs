using System.Security.Claims;
using System.Linq.Expressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class AuditTrailFilter
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public DateOnly? ActivityDay { get; set; }
    public string? Area { get; set; }
    public string? Action { get; set; }
    public long? Actor { get; set; }
    public string? Search { get; set; }
    public string Scope { get; set; } = "company";
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = AuditTrailResult.DefaultPageSize;
    public bool Ascending { get; set; }
    public string? View { get; set; }
}

public sealed record AuditTrailAction(string Key, long? Code, string Icon, string Verb);
public sealed record AuditTrailDay(DateOnly Date, int Count);

public sealed record AuditTrailResult(AuditTrailModule Module, IReadOnlyList<AuditTrailRow> Rows,
    int Total, int PageNumber, bool Sensitive, bool CanViewGlobal, string Company, string TimeZone, bool Filtered)
{
    public const int DefaultPageSize = 25;
    public int PageSize { get; init; } = DefaultPageSize;
    public DateOnly Today { get; init; }
    public IReadOnlyDictionary<string, int> ActionCounts { get; init; } = new Dictionary<string, int>();
    public IReadOnlyList<AuditTrailDay> Activity { get; init; } = [];
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
}

/// <summary>Read-only, scoped before counting/paging. No business tables or audit rows are written.</summary>
public sealed class AuditTrailReadService(HrmsDbContext db, INavigationPermissionService navigation,
    ICompanyContextService companies, ICompanyTimeService time)
{
    public static IReadOnlyList<AuditTrailAction> Actions { get; } =
    [
        new("Created", 158L, "plus", "created"),
        new("Updated", 159L, "draft", "updated"),
        new("Deleted", 160L, "trash", "deleted"),
        new("Other", null, "circle", "")
    ];

    public async Task<AuditTrailResult> ReadAsync(ClaimsPrincipal user, string slug, AuditTrailFilter filter, CancellationToken ct = default)
    {
        var module = AuditTrailCatalog.Find(slug) ?? throw new ArgumentException(HrmsLogin.Services.Localization.Loc.T("Unknown audit module."));
        var company = user.GetCompanyId();
        if (user.Identity?.IsAuthenticated != true || !long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            || company is null || !await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.IsActive && u.DeletedAt == null && u.LockedAt == null, ct))
            throw new UnauthorizedAccessException();
        var allowedCompany = (await companies.GetAllowedAsync(userId, ct)).SingleOrDefault(c => c.Id == company);
        if (allowedCompany is null) throw new UnauthorizedAccessException();
        var access = await navigation.GetModuleAccessAsync(user, slug, ct);
        if (access is null || access.ModuleCode != module.Code || !string.Equals(access.DataScope, "COMPANY", StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException();
        if (module.Code == "APPRAISAL_AUDIT_TRAIL")
        {
            if (!db.CompanyAuthorizationEnabled || !access.CanViewSensitive) throw new UnauthorizedAccessException();
            // Recheck live company grants: a cached sidebar or legacy system role never grants appraisal audit access.
            var today = await time.GetTodayAsync(ct);
            var permitted = await (from p in db.RoleModulePermissions
                join membership in db.UserRoles on p.RoleId equals membership.RoleId
                join role in db.Roles on membership.RoleId equals role.Id
                join menu in db.Modules on p.ModuleId equals menu.Id
                where p.CompanyId==company && membership.CompanyId==company && membership.UserId==userId
                    && membership.ValidFrom<=today && (membership.ValidUntil==null||membership.ValidUntil>=today)
                    && role.IsActive && role.DeletedAt==null && p.CanView && p.CanViewSensitive
                    && menu.ModuleCode==module.Code && menu.RouteSlug==slug && menu.WorkspaceScope=="COMPANY" && menu.DataScope=="COMPANY"
                    && menu.IsSensitive && menu.IsActive && menu.DeletedAt==null
                    && (menu.ParentModuleId==null || db.Modules.Any(parent=>parent.Id==menu.ParentModuleId&&parent.IsActive&&parent.DeletedAt==null))
                select p.Id).AnyAsync(ct);
            if (!permitted) throw new UnauthorizedAccessException();
        }
        var globalAllowed = module.Code == "SYSTEM_AUDIT_TRAIL" && await navigation.IsSystemAccountAsync(user, ct);
        if (filter.Scope is not ("company" or "global") || (filter.Scope == "global" && !globalAllowed)) throw new UnauthorizedAccessException();
        Validate(module, filter);
        var zone = await time.GetTimeZoneAsync(ct);
        var query = Scoped(module, company.Value, filter.Scope == "global").AsNoTracking();
        if (filter.From.HasValue) { var start = Boundary(filter.From.Value, zone); query = query.Where(a => a.CreatedAt >= start); }
        if (filter.To.HasValue) { var end = Boundary(filter.To.Value.AddDays(1), zone); query = query.Where(a => a.CreatedAt < end); }
        if (!string.IsNullOrEmpty(filter.Area)) query = query.Where(a => a.EntityType == filter.Area);
        if (filter.Actor.HasValue) query = query.Where(a => a.UserId == filter.Actor);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = filter.Search.Trim();
            if (long.TryParse(search, out var id)) query = query.Where(a => a.Id == id || a.EntityId == id || a.UserId == id);
            else
            {
                var actorMatches = from account in db.Users.AsNoTracking()
                                   join employee in db.Employees.AsNoTracking() on account.EmployeeId equals employee.Id
                                   where employee.CompanyId == company && employee.DeletedAt == null
                                       && employee.FullName != null && employee.FullName.Contains(search)
                                   select account.Id;
                query = query.Where(a => a.EntityType.Contains(search) || (a.UserId.HasValue && actorMatches.Contains(a.UserId.Value)));
            }
        }

        // Keep the action facets and activity chart stable when a chart day narrows the event list.
        var actionGroups = await query.GroupBy(a => a.ActionTypeId)
            .Select(g => new { Code = g.Key, Count = g.Count() }).ToListAsync(ct);
        var counts = Actions.ToDictionary(a => a.Key, a => a.Code.HasValue
            ? actionGroups.Where(g => g.Code == a.Code).Sum(g => g.Count)
            : actionGroups.Where(g => g.Code is not (158 or 159 or 160)).Sum(g => g.Count));
        var selected = Actions.FirstOrDefault(a => a.Key == filter.Action);
        if (selected?.Code is long code) query = query.Where(a => a.ActionTypeId == code);
        else if (selected is not null) query = query.Where(a => a.ActionTypeId == null || (a.ActionTypeId != 158 && a.ActionTypeId != 159 && a.ActionTypeId != 160));
        var total = selected is null ? counts.Values.Sum() : counts[selected.Key];

        var now = await time.GetTodayAsync(ct);
        var days = await ActivityAsync(query, now, zone, ct);
        if (filter.ActivityDay is DateOnly activityDay)
        {
            var start = Boundary(activityDay, zone);
            var end = Boundary(activityDay.AddDays(1), zone);
            query = query.Where(a => a.CreatedAt >= start && a.CreatedAt < end);
            total = days.FirstOrDefault(day => day.Date == activityDay)?.Count
                ?? await query.CountAsync(ct);
        }
        var pageSize = filter.PageSize;
        var last = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        var page = Math.Clamp(filter.PageNumber, 1, last);
        var ordered = filter.Ascending
            ? query.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            : query.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id);
        var logs = await ordered.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        // Labels are current lookups, not historical identity snapshots. No global actor directory is exposed.
        var ids = logs.Where(a => a.UserId.HasValue).Select(a => a.UserId!.Value).Distinct().ToArray();
        var names = await (from account in db.Users.AsNoTracking()
                           join employee in db.Employees.AsNoTracking() on account.EmployeeId equals employee.Id
                           where ids.Contains(account.Id) && employee.CompanyId == company && employee.DeletedAt == null
                           select new { account.Id, employee.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var rows = logs.Select(a => AuditTrailDisplay.Render(a, zone, names.GetValueOrDefault(a.UserId ?? 0), access.CanViewSensitive)).ToList();
        return new(module, rows, total, page, access.CanViewSensitive, globalAllowed, allowedCompany.Name, zone.Id,
            filter.From.HasValue || filter.To.HasValue || filter.ActivityDay.HasValue || filter.Actor.HasValue || !string.IsNullOrEmpty(filter.Area) || !string.IsNullOrEmpty(filter.Action) || !string.IsNullOrWhiteSpace(filter.Search))
        {
            PageSize = pageSize, Today = now, ActionCounts = counts, Activity = days
        };
    }

    private static async Task<IReadOnlyList<AuditTrailDay>> ActivityAsync(IQueryable<AuditLog> query, DateOnly today, TimeZoneInfo zone, CancellationToken ct)
    {
        const int length = 14;
        var first = today.AddDays(1 - length);
        var start = Boundary(first, zone);
        var end = Boundary(today.AddDays(1), zone);
        // Bucket by the company's UTC boundaries in SQL, including days with offset changes.
        var log = Expression.Parameter(typeof(AuditLog), "log");
        var timestamp = Expression.Property(log, nameof(AuditLog.CreatedAt));
        Expression bucket = Expression.Constant(length - 1);
        for (var i = length - 2; i >= 0; i--)
        {
            var boundary = Expression.Constant(Boundary(first.AddDays(i + 1), zone));
            bucket = Expression.Condition(Expression.LessThan(timestamp, boundary), Expression.Constant(i), bucket);
        }
        var key = Expression.Lambda<Func<AuditLog, int>>(bucket, log);
        var totals = await query.Where(a => a.CreatedAt >= start && a.CreatedAt < end)
            .GroupBy(key).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        return Enumerable.Range(0, length).Select(i => new AuditTrailDay(first.AddDays(i), totals.GetValueOrDefault(i))).ToArray();
    }

    private IQueryable<AuditLog> Scoped(AuditTrailModule module, long company, bool global)
    {
        // All interpolated SQL fragments below come from this closed catalog, never request input.
        // JSON company keys must be unique, numeric, positive and agree with the recorded tenant.
        var types = (global ? AuditTrailCatalog.GlobalTypes : module.EntityTypes).Select(t => "N'" + t.Replace("'", "''") + "'");
        var source = "a.entity_type IN (" + string.Join(",", types) + ")"
            + (global ? " AND a.company_id IS NULL" : " AND (a.company_id=@tenant OR a.company_id IS NULL)");
        if (module.Code == "SYSTEM_AUDIT_TRAIL")
        {
            // A setup actor can administer another scope. Never assign a target-company setting to the actor's tenant.
            source += " AND (a.entity_type <> N'Company' OR a.entity_id=@tenant)";
            source += global
                ? " AND (a.entity_type <> N'SystemSetting' OR EXISTS (SELECT 1 FROM dbo.system_settings s WHERE s.id=a.entity_id AND s.company_id IS NULL))"
                : " AND (a.entity_type <> N'SystemSetting' OR EXISTS (SELECT 1 FROM dbo.system_settings s WHERE s.id=a.entity_id AND s.company_id=@tenant))";
        }
        if (module.Code == "EMPLOYEE_AUDIT_TRAIL")
            source += " AND (a.entity_type <> N'UserAccount' OR EXISTS (SELECT 1 FROM OPENJSON(j.payload) p WHERE LOWER(p.[key])='employeeid' AND p.type=2 AND TRY_CONVERT(bigint,p.value)>0))";
        if (module.Code == "RECRUITMENT_AUDIT_TRAIL")
            source += """
                 AND (a.entity_type <> N'Recruitment' OR JSON_VALUE(j.payload,'$.section') IN ('job-vacancies','candidates-applicants','interviews','job-offers')
                    OR TRY_CONVERT(bigint,JSON_VALUE(j.payload,'$.applicationId')) > 0)
                 AND (a.entity_type <> N'Approval workflow definition' OR EXISTS
                    (SELECT 1 FROM dbo.approval_workflow_definitions w WHERE w.id=a.entity_id AND w.process_code='JOB_OFFER' AND w.company_id=@tenant))
                 AND (a.entity_type <> N'Offer approval request' OR EXISTS
                    (SELECT 1 FROM dbo.approval_requests r WHERE r.id=a.entity_id AND r.process_code='JOB_OFFER' AND r.company_id=@tenant))
                 AND (a.entity_type <> N'Approval task' OR EXISTS
                    (SELECT 1 FROM dbo.approval_tasks t JOIN dbo.approval_requests r ON t.approval_request_id=r.id
                     WHERE t.id=a.entity_id AND r.process_code='JOB_OFFER' AND r.company_id=@tenant))
                """;
        var tenant = global ? "a.company_id IS NULL AND c.keycount=0 AND (a.metadata_json IS NULL OR (ISJSON(a.metadata_json)=1 AND LEFT(LTRIM(a.metadata_json),1)=NCHAR(123)))" : """
            ((a.company_id=@tenant AND (c.keycount=0 OR (c.keycount=1 AND c.validcount=1 AND c.company=@tenant)))
              OR (a.company_id IS NULL AND c.keycount=1 AND c.validcount=1 AND c.company=@tenant))
            """;
        var sql = $$"""
            SELECT a.* FROM dbo.audit_logs a
            CROSS APPLY (SELECT CASE WHEN ISJSON(a.metadata_json)=1 THEN a.metadata_json ELSE NCHAR(123)+NCHAR(125) END AS payload) j
            OUTER APPLY (SELECT COUNT(*) AS keycount,
                SUM(CASE WHEN p.type=2 AND TRY_CONVERT(bigint,p.value)>0 THEN 1 ELSE 0 END) AS validcount,
                MAX(TRY_CONVERT(bigint,p.value)) AS company
                FROM OPENJSON(j.payload) p WHERE LOWER(p.[key])='companyid') c
            WHERE {{source}} AND {{tenant}}
            """;
#pragma warning disable EF1002 // closed catalog SQL; the tenant remains parameterized
        return db.AuditLogs.FromSqlRaw(sql, new SqlParameter("@tenant", company));
#pragma warning restore EF1002
    }

    public static void Validate(AuditTrailModule module, AuditTrailFilter filter)
    {
        if (filter.From is { Year: < 1900 or > 9998 } || filter.To is { Year: < 1900 or > 9998 }
            || filter.ActivityDay is { Year: < 1900 or > 9998 }
            || filter.From > filter.To || filter.Actor is <= 0 || filter.Search?.Length > 100
            || (!string.IsNullOrEmpty(filter.Area) && !module.EntityTypes.Contains(filter.Area))
            || (!string.IsNullOrEmpty(filter.Action) && !Actions.Any(a => a.Key == filter.Action))
            || filter.PageSize is not (10 or 25 or 50 or 100)
            || filter.View is not (null or "" or "timeline" or "table"))
            throw new ArgumentException(HrmsLogin.Services.Localization.Loc.T("Use a valid date range, area, recorded action, positive user ID and search of up to 100 characters."));
    }

    public static DateTimeOffset Boundary(DateOnly date, TimeZoneInfo zone)
    {
        var midnight = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        // A few zones move at midnight: use the first valid instant of that local day.
        while (zone.IsInvalidTime(midnight)) midnight = midnight.AddMinutes(1);
        if (zone.IsAmbiguousTime(midnight)) return new DateTimeOffset(midnight, zone.GetAmbiguousTimeOffsets(midnight).Max()).ToUniversalTime();
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(midnight, zone), TimeSpan.Zero);
    }
}
