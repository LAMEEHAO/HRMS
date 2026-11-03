using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

internal static class ModuleAuditTestSetup
{
    internal sealed record Bundle(ClaimsPrincipal User, long UserId, long RoleId, AuditTrailReadService Reader,
        INavigationPermissionService Navigation, IHttpContextAccessor Http, INavigationCacheSignal Signal);

    internal static async Task<Bundle> CreateAsync(HrmsDbContext db, long company, bool admin = false)
    {
        foreach (var item in AuditTrailCatalog.All)
        {
            var parent = await db.Modules.SingleOrDefaultAsync(m => m.ModuleCode == item.ParentCode);
            if (parent is null)
            {
                parent = new Module { ModuleCode = item.ParentCode, ModuleName = item.Title, ModuleType = "GROUP", IsActive = true };
                db.Add(parent); await db.SaveChangesAsync();
            }
            if (!await db.Modules.AnyAsync(m => m.ModuleCode == item.Code))
                db.Add(new Module { ModuleCode = item.Code, ModuleName = "Audit Trail", ParentModuleId = parent.Id, RouteSlug = item.Slug,
                    ModuleType = "PAGE", WorkspaceScope = "COMPANY", DataScope = "COMPANY", IsActive = true, IsSensitive = true });
        }
        var employee = new Employee { CompanyId = company, EmployeeNo = Guid.NewGuid().ToString("N")[..12], FullName = "Fictional audit reader", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Add(employee); await db.SaveChangesAsync();
        var user = new UserAccount { EmployeeId = employee.Id, Email = Guid.NewGuid() + "@example.invalid", PasswordHash = "fixture-not-a-password", IsActive = true, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        db.Add(user);
        var code = admin ? "SYSTEM_DEVELOPER" : "AUDIT_QA_" + Guid.NewGuid().ToString("N")[..8];
        var role = await db.Roles.SingleOrDefaultAsync(r => r.RoleCode == code) ?? new Role { RoleCode = code, RoleName = "Audit fixture", IsActive = true };
        if (role.Id == 0) db.Add(role);
        await db.SaveChangesAsync();
        db.Add(new UserRole { UserId = user.Id, RoleId = role.Id, ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), IsPrimary = true });
        await db.SaveChangesAsync();
        return Services(db, user.Id, role.Id, code, company);
    }

    internal static Bundle Services(HrmsDbContext db, long user, long role, string code, long company, IHttpContextAccessor? request = null, INavigationCacheSignal? cacheSignal = null)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, user.ToString()), new(ClaimTypes.Role, code), new(CompanyClaims.CompanyId, company.ToString())], "Fixture"));
        var http = request ?? new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };
        var current = new CurrentCompanyContext(http); var time = new CompanyTimeService(db, current);
        var signal = cacheSignal ?? new NavigationCacheSignal();
        var navigation = new NavigationPermissionService(db, new RoleDashboardCatalog(), new MemoryCache(new MemoryCacheOptions()), signal,
            Options.Create(new NavigationOptions { DatabaseDriven = true, CacheSeconds = 0 }), NullLogger<NavigationPermissionService>.Instance, http, time);
        return new(principal, user, role, new AuditTrailReadService(db, navigation, new CompanyContextService(db, time), time), navigation, http, signal);
    }

    internal static async Task Grant(HrmsDbContext db, Bundle b, string slug, long company, bool sensitive = false)
    {
        var module = await db.Modules.SingleAsync(m => m.RouteSlug == slug);
        db.Add(new RoleModulePermission { CompanyId = company, RoleId = b.RoleId, ModuleId = module.Id, CanView = true, CanViewSensitive = sensitive });
        await db.SaveChangesAsync(); b.Signal.Invalidate();
    }
    internal static Company Company() => new() { CompanyCode = Guid.NewGuid().ToString("N")[..10], CompanyName = "Fictional audit company", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
}

public sealed partial class ModuleAuditTrailTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    public static IEnumerable<object[]> Modules => AuditTrailCatalog.All.Where(m => m.Code != "APPRAISAL_AUDIT_TRAIL").Select(m => new object[] { m.Slug });
    private static AuditLog Event(long? company, string type, string? metadata = "{}", long? entity = 42, DateTimeOffset? when = null) => new()
    { CompanyId = company, EntityType = type, EntityId = entity, MetadataJson = metadata, ActionTypeId = 159, CreatedAt = when ?? DateTimeOffset.UtcNow };

    [Theory, MemberData(nameof(Modules))]
    public async Task Every_module_requires_its_own_grant_not_parent_access(string slug)
    {
        await using var db = fixture.NewContext(); var co = ModuleAuditTestSetup.Company(); db.Add(co); await db.SaveChangesAsync();
        var b = await ModuleAuditTestSetup.CreateAsync(db, co.Id); var module = AuditTrailCatalog.Find(slug)!;
        var parent = await db.Modules.SingleAsync(m => m.ModuleCode == module.ParentCode);
        db.Add(new RoleModulePermission { CompanyId = co.Id, RoleId = b.RoleId, ModuleId = parent.Id, CanView = true }); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Reader.ReadAsync(b.User, slug, new()));
        await ModuleAuditTestSetup.Grant(db, b, slug, co.Id);
        var result = await b.Reader.ReadAsync(b.User, slug, new()); Assert.Equal(slug, result.Module.Slug); Assert.False(result.Sensitive);
        var grant = await db.RoleModulePermissions.SingleAsync(p => p.RoleId == b.RoleId && p.ModuleId != parent.Id); grant.CanView = false; await db.SaveChangesAsync(); b.Signal.Invalidate();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Reader.ReadAsync(b.User, slug, new()));
    }

    [Fact]
    public async Task Tenant_provenance_search_counts_and_paging_fail_closed_without_writes()
    {
        await using var db = fixture.NewContext(); var co = ModuleAuditTestSetup.Company(); var other = ModuleAuditTestSetup.Company(); db.AddRange(co, other); await db.SaveChangesAsync();
        var b = await ModuleAuditTestSetup.CreateAsync(db, co.Id); await ModuleAuditTestSetup.Grant(db, b, "asset-audit-trail", co.Id, true);
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < 31; i++) db.Add(Event(co.Id, "Asset", "{}", i + 1, now));
        db.Add(Event(null, "Asset", $$"""{"companyId":{{co.Id}}}""", 99, now));
        db.AddRange(Event(other.Id, "Asset", "{}", 777), Event(co.Id, "Asset", $$"""{"companyId":{{other.Id}}}""", 778),
            Event(null, "Asset", "{}", 779), Event(co.Id, "Asset", $$"""{"companyId":{{co.Id}},"CompanyId":{{other.Id}}}""", 780),
            Event(co.Id, "Asset", "{\"companyId\":\"invalid\"}", 781), Event(co.Id, "Employee", "{}", 782));
        await db.SaveChangesAsync(); var before = await db.AuditLogs.CountAsync();
        var first = await b.Reader.ReadAsync(b.User, "asset-audit-trail", new());
        var second = await b.Reader.ReadAsync(b.User, "asset-audit-trail", new() { PageNumber = 2 });
        Assert.Equal(32, first.Total); Assert.Equal(25, first.Rows.Count); Assert.Equal(7, second.Rows.Count);
        Assert.Empty(first.Rows.Select(r => r.Id).Intersect(second.Rows.Select(r => r.Id)));
        Assert.Equal(first.Rows.OrderByDescending(r => r.Id).Select(r => r.Id), first.Rows.Select(r => r.Id));
        foreach (var id in new[] { "777", "778", "779", "780", "781", "782", "invalid", "password" })
            Assert.Equal(0, (await b.Reader.ReadAsync(b.User, "asset-audit-trail", new() { Search = id })).Total);
        Assert.Equal(before, await db.AuditLogs.CountAsync()); Assert.False(db.ChangeTracker.HasChanges());
        Assert.Equal(2, (await b.Reader.ReadAsync(b.User, "asset-audit-trail", new() { PageNumber = int.MaxValue })).PageNumber);
    }

    [Fact]
    public async Task Salary_details_and_raw_metadata_do_not_leak_through_summaries_or_search()
    {
        await using var db = fixture.NewContext(); var co = ModuleAuditTestSetup.Company(); db.Add(co); await db.SaveChangesAsync();
        var b = await ModuleAuditTestSetup.CreateAsync(db, co.Id); await ModuleAuditTestSetup.Grant(db, b, "payroll-audit", co.Id);
        var logged = Event(co.Id, "PayrollSetup", "{\"changes\":[{\"field\":\"Rate\",\"oldValue\":11,\"newValue\":12}],\"password\":\"do-not-render\",\"reason\":\"private-reason\"}");
        logged.UserId = b.UserId; db.Add(logged); await db.SaveChangesAsync();
        var summary = await b.Reader.ReadAsync(b.User, "payroll-audit", new()); Assert.Empty(Assert.Single(summary.Rows).Changes);
        Assert.Contains("Fictional audit reader", Assert.Single(summary.Rows).Actor);
        Assert.Single((await b.Reader.ReadAsync(b.User, "payroll-audit", new() { Actor = b.UserId })).Rows);
        Assert.Empty((await b.Reader.ReadAsync(b.User, "payroll-audit", new() { Actor = long.MaxValue })).Rows);
        Assert.Equal(0, (await b.Reader.ReadAsync(b.User, "payroll-audit", new() { Search = "private-reason" })).Total);
        var grant = await db.RoleModulePermissions.SingleAsync(p => p.RoleId == b.RoleId); grant.CanViewSensitive = true; await db.SaveChangesAsync(); b.Signal.Invalidate();
        var details = Assert.Single((await b.Reader.ReadAsync(b.User, "payroll-audit", new())).Rows);
        Assert.Equal("12", Assert.Single(details.Changes).After); var json = JsonSerializer.Serialize(details);
        Assert.DoesNotContain("do-not-render", json); Assert.DoesNotContain("private-reason", json); Assert.Equal("Not recorded", details.Outcome);
    }

    [Fact]
    public async Task Company_dates_include_local_midnight_and_exclude_next_midnight()
    {
        await using var db = fixture.NewContext(); var co = ModuleAuditTestSetup.Company(); db.Add(co); await db.SaveChangesAsync();
        var b = await ModuleAuditTestSetup.CreateAsync(db, co.Id); await ModuleAuditTestSetup.Grant(db, b, "asset-audit-trail", co.Id);
        var midnight = new DateTimeOffset(2026, 10, 18, 16, 0, 0, TimeSpan.Zero);
        db.AddRange(Event(co.Id, "Asset", when: midnight.AddTicks(-1)), Event(co.Id, "Asset", when: midnight),
            Event(co.Id, "Asset", when: midnight.AddDays(1).AddTicks(-1)), Event(co.Id, "Asset", when: midnight.AddDays(1))); await db.SaveChangesAsync();
        var rows = await b.Reader.ReadAsync(b.User, "asset-audit-trail", new() { From = new(2026, 10, 19), To = new(2026, 10, 19) });
        Assert.Equal(2, rows.Total); Assert.All(rows.Rows, r => { Assert.Equal(19, r.When.Day); Assert.Equal(TimeSpan.FromHours(8), r.When.Offset); });
        await Assert.ThrowsAsync<ArgumentException>(() => b.Reader.ReadAsync(b.User, "asset-audit-trail", new() { From = new(2026, 10, 20), To = new(2026, 10, 19) }));
    }

    [Fact]
    public async Task Global_scope_requires_current_platform_membership_and_never_means_all_companies()
    {
        await using var db = fixture.NewContext(); var co = ModuleAuditTestSetup.Company(); var other = ModuleAuditTestSetup.Company(); db.AddRange(co, other); await db.SaveChangesAsync();
        var admin = await ModuleAuditTestSetup.CreateAsync(db, co.Id, true); var ordinary = await ModuleAuditTestSetup.CreateAsync(db, co.Id);
        await ModuleAuditTestSetup.Grant(db, ordinary, "system-audit-trail", co.Id);
        db.AddRange(Event(null, "Module"), Event(co.Id, "Module"), Event(other.Id, "Module"), Event(null, "UserGroup", $$"""{"companyId":{{other.Id}}}"""), Event(null, "Employee"), Event(null, "Module", "invalid-json")); await db.SaveChangesAsync();
        Assert.Single((await admin.Reader.ReadAsync(admin.User, "system-audit-trail", new() { Scope = "global", Area = "Module" })).Rows);
        Assert.True((await admin.Reader.ReadAsync(admin.User, "payroll-audit", new())).Sensitive); // Existing admin exception, with no explicit audit grant.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ordinary.Reader.ReadAsync(ordinary.User, "system-audit-trail", new() { Scope = "global" }));
        // A forged role claim is not a platform membership.
        var forged = (ClaimsIdentity)ordinary.User.Identity!; forged.RemoveClaim(forged.FindFirst(ClaimTypes.Role)!); forged.AddClaim(new(ClaimTypes.Role, "SYSTEM_DEVELOPER"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ordinary.Reader.ReadAsync(ordinary.User, "system-audit-trail", new() { Scope = "global" }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => admin.Reader.ReadAsync(admin.User, "asset-audit-trail", new() { Scope = "global" }));
        var user = await db.Users.SingleAsync(u => u.Id == admin.UserId); user.IsActive = false; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => admin.Reader.ReadAsync(admin.User, "system-audit-trail", new()));
    }

    [Fact]
    public async Task Missing_or_revoked_company_and_locked_account_are_denied()
    {
        await using var db = fixture.NewContext(); var co = ModuleAuditTestSetup.Company(); db.Add(co); await db.SaveChangesAsync();
        var b = await ModuleAuditTestSetup.CreateAsync(db, co.Id); await ModuleAuditTestSetup.Grant(db, b, "asset-audit-trail", co.Id);
        var identity = (ClaimsIdentity)b.User.Identity!; var claim = identity.FindFirst(CompanyClaims.CompanyId)!; identity.RemoveClaim(claim);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Reader.ReadAsync(b.User, "asset-audit-trail", new())); identity.AddClaim(claim);
        var account = await db.Users.SingleAsync(u => u.Id == b.UserId); account.LockedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Reader.ReadAsync(b.User, "asset-audit-trail", new()));
        account.LockedAt = null;
        var membership = await db.UserRoles.SingleAsync(r => r.UserId == b.UserId); membership.ValidUntil = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Reader.ReadAsync(b.User, "asset-audit-trail", new()));
        membership.ValidUntil = null; account.EmployeeId = null; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Reader.ReadAsync(b.User, "asset-audit-trail", new()));
    }

    [Fact]
    public async Task Generic_recruitment_and_staff_login_events_require_explicit_mapping()
    {
        await using var db = fixture.NewContext(); var co = ModuleAuditTestSetup.Company(); db.Add(co); await db.SaveChangesAsync();
        var b = await ModuleAuditTestSetup.CreateAsync(db, co.Id); await ModuleAuditTestSetup.Grant(db, b, "recruitment-audit-trail", co.Id);
        await ModuleAuditTestSetup.Grant(db, b, "employee-audit-trail", co.Id);
        db.AddRange(Event(co.Id, "Recruitment", "{\"section\":\"job-offers\"}"), Event(co.Id, "Recruitment", "{\"section\":\"appraisal\"}"),
            Event(co.Id, "Job offer"), Event(co.Id, "Approval task"), Event(co.Id, "UserAccount", "{\"employeeId\":12}"), Event(co.Id, "UserAccount", "{\"userId\":12}")); await db.SaveChangesAsync();
        Assert.Equal(2, (await b.Reader.ReadAsync(b.User, "recruitment-audit-trail", new())).Total);
        Assert.Single((await b.Reader.ReadAsync(b.User, "employee-audit-trail", new())).Rows);
    }

    [Fact]
    public async Task Legacy_payroll_calculation_rows_cannot_be_assigned_by_current_employee_company()
    {
        await using var db = fixture.NewContext(); var co = ModuleAuditTestSetup.Company(); db.Add(co); await db.SaveChangesAsync();
        var b = await ModuleAuditTestSetup.CreateAsync(db, co.Id); await ModuleAuditTestSetup.Grant(db, b, "payroll-audit", co.Id, true);
        db.PayrollAuditLogs.Add(new PayrollAuditLog { EmployeeId = (int)(await db.Users.SingleAsync(u => u.Id == b.UserId)).EmployeeId!, EmployeeName = "Legacy", FieldName = "NetSalary", NewValue = 900, ModifiedBy = "Legacy", ModifiedAt = DateTime.Now });
        await db.SaveChangesAsync(); var result = await b.Reader.ReadAsync(b.User, "payroll-audit", new());
        Assert.Empty(result.Rows); Assert.Contains("excluded", result.Module.Coverage); Assert.True(await db.PayrollAuditLogs.AnyAsync());
    }

    [Fact]
    public async Task Generic_approval_events_require_the_job_offer_process_not_just_matching_numeric_ids()
    {
        await using var db = fixture.NewContext(); var co = ModuleAuditTestSetup.Company(); db.Add(co); await db.SaveChangesAsync();
        var b = await ModuleAuditTestSetup.CreateAsync(db, co.Id); await ModuleAuditTestSetup.Grant(db, b, "recruitment-audit-trail", co.Id);
        foreach (var process in new[] { "JOB_OFFER", "APPRAISAL" })
        {
            var workflow = new ApprovalWorkflowDefinition { CompanyId = co.Id, ProcessCode = process, WorkflowName = "Fictional workflow" };
            var request = new ApprovalRequest { CompanyId = co.Id, ProcessCode = process };
            db.AddRange(workflow, request); await db.SaveChangesAsync();
            var task = new ApprovalTask { ApprovalRequestId = request.Id }; db.Add(task); await db.SaveChangesAsync();
            db.AddRange(Event(co.Id, "Approval workflow definition", entity: workflow.Id), Event(co.Id, "Offer approval request", entity: request.Id), Event(co.Id, "Approval task", entity: task.Id));
        }
        await db.SaveChangesAsync();
        Assert.Equal(3, (await b.Reader.ReadAsync(b.User, "recruitment-audit-trail", new())).Total);
    }

    [Fact]
    public async Task Setup_target_ownership_is_not_inferred_from_the_administrators_working_company()
    {
        await using var db = fixture.NewContext(); var co = ModuleAuditTestSetup.Company(); var other = ModuleAuditTestSetup.Company(); db.AddRange(co, other); await db.SaveChangesAsync();
        var b = await ModuleAuditTestSetup.CreateAsync(db, co.Id, true);
        var own = new SystemSetting { CompanyId = co.Id, SettingKey = Guid.NewGuid().ToString("N") };
        var foreign = new SystemSetting { CompanyId = other.Id, SettingKey = Guid.NewGuid().ToString("N") };
        var global = new SystemSetting { SettingKey = Guid.NewGuid().ToString("N") }; db.AddRange(own, foreign, global); await db.SaveChangesAsync();
        db.AddRange(Event(co.Id, "SystemSetting", entity: own.Id), Event(co.Id, "SystemSetting", entity: foreign.Id),
            Event(co.Id, "SystemSetting", entity: global.Id), Event(null, "SystemSetting", entity: global.Id), Event(null, "SystemSetting", entity: foreign.Id),
            Event(co.Id, "Company", entity: co.Id), Event(co.Id, "Company", entity: other.Id)); await db.SaveChangesAsync();
        Assert.Equal(2, (await b.Reader.ReadAsync(b.User, "system-audit-trail", new())).Total);
        Assert.Single((await b.Reader.ReadAsync(b.User, "system-audit-trail", new() { Scope = "global", Area = "SystemSetting" })).Rows);
    }

    [Fact]
    public void Rendering_is_entity_allowlisted_safe_for_malformed_payloads_and_does_not_invent_identity_or_success()
    {
        var log = Event(1, "LeaveType", "{\"changes\":[{\"field\":\"BasicSalary\",\"newValue\":98765},{\"field\":\"Name\",\"newValue\":\"https://private.invalid/token\"}],\"protectedReason\":\"opaque-blob\"}");
        log.ActionDescription = "<script>secret</script>"; log.RequestId = "raw-token-never-render";
        var row = AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, null, true);
        Assert.Equal("Restricted", Assert.Single(row.Changes).After); Assert.Equal("Not recorded", row.Actor); Assert.Equal("Not recorded", row.Outcome);
        Assert.DoesNotContain("98765", JsonSerializer.Serialize(row)); Assert.DoesNotContain("raw-token", row.RequestGroup); Assert.DoesNotContain("opaque-blob", JsonSerializer.Serialize(row));
        log.MetadataJson = "not-json"; Assert.Contains("invalid", AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, null, true).DetailNote);
        log.MetadataJson = "{\"candidateAction\":true}"; Assert.StartsWith("Candidate", AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, null, true).Actor);
        log.UserId = 999; Assert.Equal("User #999", AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, null, true).Actor);
    }
}
