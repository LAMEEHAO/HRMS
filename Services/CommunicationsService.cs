using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record CommunicationAccess(long CompanyId, long UserId, ModuleAccess Permission)
{
    public bool CanManage => Permission.CanCreate || Permission.CanEdit || Permission.CanApprove || Permission.CanDelete;
}
public sealed record CommunicationCompany(long Id, string Name, int Employees);
public sealed record CommunicationDepartment(long Id, long CompanyId, string Name, int Employees);
public sealed record CommunicationBanner(Guid Id, string Title, string Message, string Category);

public sealed class CommunicationsService(HrmsDbContext db, INavigationPermissionService navigation,
    ICompanyContextService companies, ICompanyTimeService time)
{
    public const string Announcements = "announcements";
    public const string Circulars = "circulars";
    public static readonly string[] Types = ["Info", "Important", "Urgent"];
    public static readonly string[] Categories = ["Policy", "HR", "Finance", "Safety", "General"];

    public async Task<CommunicationAccess?> AccessAsync(ClaimsPrincipal user, string kind, CancellationToken ct)
    {
        if (kind is not (Announcements or Circulars) || user.GetCompanyId() is not { } company ||
            !long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return null;
        var access = await navigation.GetModuleAccessAsync(user, kind, ct);
        return access is not { DataScope: "COMPANY" or "ORGANIZATION" } ? null : new(company, userId, access);
    }

    public IQueryable<CommunicationItem> Visible(CommunicationAccess access, string kind, DateTimeOffset now, bool managing)
    {
        var accounts = ActiveAccounts();
        return db.Set<CommunicationItem>().Where(item => item.Kind == kind &&
            (managing && access.CanManage
                ? item.CompanyId == access.CompanyId
                : item.Phase == "Published" && item.StartsAt <= now &&
                    item.Audience.Any(audience => audience.CompanyId == access.CompanyId &&
                        (!audience.Departments.Any() || accounts.Any(account =>
                            account.Id == access.UserId && account.CompanyId == access.CompanyId &&
                            audience.Departments.Any(department => department.DepartmentId == account.DepartmentId))))));
    }

    public static string Status(CommunicationItem item, DateTimeOffset now)
    {
        if (item.Phase != "Published" || item.Kind == Circulars) return item.Phase;
        if (item.StartsAt > now) return "Scheduled";
        return item.EndsAt <= now ? "Expired" : "Active";
    }

    public async Task<bool> CanManageTemplatesAsync(CommunicationAccess access, CancellationToken ct)
    {
        var today = await time.GetTodayAsync(ct);
        if (db.CompanyAuthorizationEnabled)
            return await db.PlatformUserRoles.AnyAsync(r => r.UserId == access.UserId && r.Role.RoleCode == "SUPER_ADMIN"
                && r.Role.IsActive && r.Role.DeletedAt == null && r.ValidFrom <= today &&
                (r.ValidUntil == null || r.ValidUntil >= today), ct);
        return await db.UserRoles.AnyAsync(r => r.UserId == access.UserId && r.Role.RoleCode == "SUPER_ADMIN"
            && r.Role.IsActive && r.Role.DeletedAt == null && r.ValidFrom <= today &&
            (r.ValidUntil == null || r.ValidUntil >= today), ct);
    }

    public async Task<IReadOnlyList<CommunicationCompany>> AudienceAsync(CommunicationAccess access, CancellationToken ct)
    {
        var allowed = new List<long> { access.CompanyId };
        var candidates = await companies.GetAuthorizedCompanyIdsAsync(access.UserId, cancellationToken: ct);
        if (access.Permission.CanApprove)
        {
            foreach (var candidate in candidates.Where(id => id != access.CompanyId))
            {
                var date = await time.GetTodayForCompanyAsync(candidate, ct);
                if (access.Permission.IsSystemAccount || await (
                    from role in db.UserRoles.IgnoreQueryFilters()
                    join grant in db.RoleModulePermissions on role.RoleId equals grant.RoleId
                    where role.UserId == access.UserId && (!db.CompanyAuthorizationEnabled || role.CompanyId == candidate)
                        && role.ValidFrom <= date && (role.ValidUntil == null || role.ValidUntil >= date)
                        && role.Role.IsActive && role.Role.DeletedAt == null && grant.CompanyId == candidate
                        && grant.ModuleId == access.Permission.ModuleId && grant.CanView && grant.CanApprove
                    select grant.Id).AnyAsync(ct))
                    allowed.Add(candidate);
            }
        }

        return await db.Companies.Where(company => allowed.Contains(company.Id) && company.IsActive && company.DeletedAt == null)
            .OrderBy(company => company.CompanyName)
            .Select(company => new CommunicationCompany(company.Id, company.CompanyName,
                db.Employees.Count(employee => employee.CompanyId == company.Id && employee.IsActive && employee.DeletedAt == null)))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<CommunicationDepartment>> DepartmentsAsync(long[] companyIds, CancellationToken ct) =>
        await db.Departments.Where(d => companyIds.Contains(d.CompanyId) && d.IsActive && d.DeletedAt == null)
            .OrderBy(d => d.DepartmentName)
            .Select(d => new CommunicationDepartment(d.Id, d.CompanyId, d.DepartmentName,
                db.Employees.Count(e => e.CompanyId == d.CompanyId && e.DepartmentId == d.Id && e.IsActive && e.DeletedAt == null)))
            .ToListAsync(ct);

    public IQueryable<Recipient> ActiveAccounts() =>
        from employee in db.Employees
        join user in db.Users on employee.Id equals user.EmployeeId
        join company in db.Companies on employee.CompanyId equals company.Id
        where company.IsActive && company.DeletedAt == null && employee.IsActive && employee.DeletedAt == null
            && user.IsActive && user.DeletedAt == null
        select new Recipient { Id = user.Id, CompanyId = employee.CompanyId, DepartmentId = employee.DepartmentId,
            Email = user.Email, Name = employee.FullName };

    public IQueryable<Recipient> AudienceAccounts(Guid itemId) =>
        ActiveAccounts().Where(account => db.Set<CommunicationAudience>().Any(audience =>
            audience.ItemId == itemId && audience.CompanyId == account.CompanyId &&
            (!audience.Departments.Any() || audience.Departments.Any(d => d.DepartmentId == account.DepartmentId))));

    public IQueryable<Recipient> Recipients(Guid itemId) =>
        AudienceAccounts(itemId).Where(recipient => recipient.Email != "" &&
            !db.Set<CommunicationDelivery>().Any(delivery => delivery.ItemId == itemId && delivery.UserId == recipient.Id));

    public sealed record Recipient
    {
        public long Id { get; init; }
        public long CompanyId { get; init; }
        public long DepartmentId { get; init; }
        public required string Email { get; init; }
        public required string Name { get; init; }
    }

    public async Task<IReadOnlyList<CommunicationBanner>> BannersAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var access = await AccessAsync(user, Announcements, ct);
        if (access is null) return [];
        var now = DateTimeOffset.UtcNow;
        return await Visible(access, Announcements, now, false)
            .Where(item => (item.EndsAt == null || item.EndsAt > now) && !db.Set<CommunicationRead>()
                .Any(read => read.ItemId == item.Id && read.UserId == access.UserId && read.Dismissed))
            .OrderByDescending(item => item.Category == "Urgent").ThenByDescending(item => item.StartsAt)
            .Select(item => new CommunicationBanner(item.Id, item.Title, item.Message, item.Category)).ToListAsync(ct);
    }

    public async Task MarkReadAsync(Guid itemId, long userId, bool dismiss, CancellationToken ct)
    {
        var reads = db.Set<CommunicationRead>();
        if (await reads.AnyAsync(r => r.ItemId == itemId && r.UserId == userId, ct))
        {
            if (dismiss) await reads.Where(r => r.ItemId == itemId && r.UserId == userId)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.Dismissed, true), ct);
            return;
        }
        var read = new CommunicationRead { ItemId = itemId, UserId = userId, Dismissed = dismiss };
        reads.Add(read);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            db.Entry(read).State = EntityState.Detached;
            if (dismiss) await reads.Where(r => r.ItemId == itemId && r.UserId == userId)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.Dismissed, true), ct);
        }
    }

    public static EmailMessage Email(CommunicationItem item, string address, long company, string link, bool test = false) =>
        new(address, (test ? "[Test] " : "") + item.Title,
            string.IsNullOrEmpty(link) ? item.Message : $"{item.Message}\n\nRead more in HRMS\n{link}", CompanyId: company);
}
