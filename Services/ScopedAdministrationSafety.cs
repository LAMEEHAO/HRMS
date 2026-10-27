using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>Counts usable, explicitly authorized individuals, not merely configured roles.</summary>
public static class ScopedAdministrationSafety
{
    public static async Task<T> ChangeAsync<T>(HrmsDbContext db, Func<CancellationToken, Task<T>> work,
        Func<T, bool> succeeded, CancellationToken ct)
    {
        if (!db.CompanyAuthorizationEnabled || db.Database.CurrentTransaction != null) return await work(ct);
        var snapshots = db.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => new { Entry = e, e.State, Current = e.CurrentValues.Clone(), Original = e.OriginalValues.Clone(),
                Temporary = e.Properties.Where(p => p.IsTemporary).Select(p => p.Metadata.Name).ToArray() }).ToList();
        var attempt = 0;
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            if (attempt++ > 0)
            {
                db.ChangeTracker.Clear();
                foreach (var saved in snapshots)
                {
                    saved.Entry.State = saved.State; saved.Entry.CurrentValues.SetValues(saved.Current); saved.Entry.OriginalValues.SetValues(saved.Original);
                    foreach (var name in saved.Temporary) saved.Entry.Property(name).IsTemporary = true;
                }
            }
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            await AcquireAsync(db, token);
            var result = await work(token);
            if (succeeded(result)) await transaction.CommitAsync(token);
            else { await transaction.RollbackAsync(token); db.ChangeTracker.Clear(); }
            return result;
        }, ct);
    }
    public sealed record Assignment(long UserId, long RoleId);
    public static async Task<List<Assignment>> AdministratorsAsync(HrmsDbContext db, long? companyId, CancellationToken ct)
    {
        var code = companyId.HasValue ? "COMPANY_ACCESS_RIGHT_SETUP" : "ACCESS_RIGHT_SETUP";
        var module = await db.Modules.AsNoTracking().SingleOrDefaultAsync(m => m.ModuleCode == code, ct);
        if (module == null || !module.IsActive || module.DeletedAt != null) return [];
        var seen = new HashSet<long> { module.Id };
        var parent = module.ParentModuleId;
        while (parent.HasValue)
        {
            if (!seen.Add(parent.Value)) return [];
            var ancestor = await db.Modules.AsNoTracking().SingleOrDefaultAsync(m => m.Id == parent, ct);
            if (ancestor == null || !ancestor.IsActive || ancestor.DeletedAt != null) return [];
            parent = ancestor.ParentModuleId;
        }
        var zone = companyId.HasValue ? await db.Companies.Where(c => c.Id == companyId).Select(c => c.Timezone).SingleOrDefaultAsync(ct) : null;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, CompanyTimeService.Resolve(zone)).DateTime);
        var roles = db.RoleModulePermissions.Where(p => p.ModuleId == module.Id && p.CompanyId == companyId && p.CanView && p.CanEdit)
            .Select(p => p.RoleId);
        if (companyId.HasValue)
        {
            var eligible = db.EligibleCompanyUsers(companyId).Where(u => u.IsActive && u.LockedAt == null).Select(u => u.Id);
            return await db.UserRoles.IgnoreQueryFilters().Where(r => r.CompanyId == companyId && eligible.Contains(r.UserId)
                && r.Role.IsActive && r.Role.DeletedAt == null && roles.Contains(r.RoleId)
                && r.ValidFrom <= today && (r.ValidUntil == null || r.ValidUntil >= today))
                .Select(r => new Assignment(r.UserId, r.RoleId)).ToListAsync(ct);
        }
        var assignments = await db.PlatformUserRoles.Where(r => r.User.IsActive && r.User.LockedAt == null && r.User.DeletedAt == null
            && r.Role.IsActive && r.Role.DeletedAt == null && roles.Contains(r.RoleId)
            && r.ValidFrom <= today && (r.ValidUntil == null || r.ValidUntil >= today))
            .Select(r => new Assignment(r.UserId, r.RoleId)).ToListAsync(ct);
        var companyChoices = Choices(db);
        var usableUsers = new HashSet<long>();
        foreach (var user in assignments.Select(a => a.UserId).Distinct())
            if ((await companyChoices.GetAllowedAsync(user, ct)).Count > 0) usableUsers.Add(user);
        return assignments.Where(a => usableUsers.Contains(a.UserId)).ToList();
    }

    private static CompanyContextService Choices(HrmsDbContext db) => new(db,
        new CompanyTimeService(db, new CurrentCompanyContext(new Microsoft.AspNetCore.Http.HttpContextAccessor())));

    public static async Task<bool> CanDeactivateCompanyAsync(HrmsDbContext db, long companyId, CancellationToken ct)
    {
        var admins = await AdministratorsAsync(db, null, ct);
        if (admins.Count == 0) return true;
        var companyChoices = Choices(db);
        foreach (var user in admins.Select(a => a.UserId).Distinct())
            if ((await companyChoices.GetAllowedAsync(user, ct)).Any(c => c.Id != companyId)) return true;
        return false;
    }

    public static async Task<bool> RemovingRoleLocksAnyScopeAsync(HrmsDbContext db, long roleId, CancellationToken ct)
    {
        var scopes = (await db.UserRoles.IgnoreQueryFilters().Where(r => r.RoleId == roleId).Select(r => (long?)r.CompanyId).Distinct().ToListAsync(ct));
        scopes.Add(null);
        foreach (var scope in scopes)
        {
            var admins = await AdministratorsAsync(db, scope, ct);
            if (admins.Count > 0 && !admins.Any(a => a.RoleId != roleId)) return true;
        }
        return false;
    }

    public static async Task<bool> RemovingUserLocksAnyScopeAsync(HrmsDbContext db, long userId, CancellationToken ct)
    {
        var scopes = await db.UserRoles.IgnoreQueryFilters().Where(r => r.UserId == userId).Select(r => (long?)r.CompanyId).Distinct().ToListAsync(ct);
        scopes.Add(null);
        foreach (var scope in scopes)
        {
            var admins = await AdministratorsAsync(db, scope, ct);
            if (admins.Any(a => a.UserId == userId) && !admins.Any(a => a.UserId != userId)) return true;
        }
        return false;
    }

    public static async Task AcquireAsync(HrmsDbContext db, CancellationToken ct)
    {
        if (!db.CompanyAuthorizationEnabled) return;
        if (db.Database.CurrentTransaction == null) throw new InvalidOperationException("Authorization changes require a transaction.");
        await db.Database.ExecuteSqlRawAsync("""
            DECLARE @result int;
            EXEC @result=sys.sp_getapplock @Resource=N'HRMS:CompanyAuthorization',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=15000;
            IF @result<0 THROW 56100,'Authorization is being updated. Retry the operation.',1;
            """, ct);
    }
}
