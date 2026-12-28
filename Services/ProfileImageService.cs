using System.Data;
using System.Security.Claims;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record SavedPicture(string Url, string Version, string Kind, long Id);

public sealed class ProfileImageService(HrmsDbContext db, INavigationPermissionService navigation, ICompanyContextService companies,
    IDataProtectionProvider protection, IHttpContextAccessor http, CompanyBrowseAccess? companyDirectory = null, ISettingsCacheSignal? settingsCacheSignal = null)
{
    public static string Url(Guid id) => "/ProfileImages/" + id.ToString("N");
    public static bool IsManaged(string? value) => value != null && Regex.IsMatch(value, "^/ProfileImages/[a-f0-9]{32}$", RegexOptions.CultureInvariant);
    public static string? SafeSource(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 500 || value.Any(char.IsControl)) return null;
        value = value.Trim(); if (IsManaged(value)) return value;
        if (value.StartsWith("/uploads/", StringComparison.Ordinal) && !value.Contains("..") && !value.Contains('%') && !value.Contains('\\')) return value;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0 ? value : null;
    }
    public static async Task<bool> MayEditOwnAsync(INavigationPermissionService nav, ClaimsPrincipal user, CancellationToken ct)
    {
        // Self-service Profile Settings access (display name and password), independent of personal-data editing.
        foreach (var slug in new[] { "my-profile", "my-employment-information", "my-personal-information", "my-contact-information",
            "my-emergency-contacts", "my-bank-information", "my-statutory-information", "my-dependants", "my-documents" })
            if (await nav.GetModuleAccessAsync(user, slug, ct) is not null) return true;
        return false;
    }
    public static async Task<bool> MayManageEmployeePhotoAsync(INavigationPermissionService nav, ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.GetCompanyId() is null) return false;
        if (!nav.IsDatabaseDriven)
            return user.FindFirstValue(ClaimTypes.Role) is "SUPER_ADMIN" or "HR_MANAGER";
        var access = await nav.GetModuleAccessAsync(user, "employee-list", ct);
        return access is { CanEdit: true } && access.DataScope is "COMPANY" or "ORGANIZATION";
    }
    private async Task<UserAccount> Account(ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.Identity?.IsAuthenticated != true || !long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) throw new UnauthorizedAccessException();
        return await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.IsActive && x.DeletedAt == null && x.LockedAt == null, ct) ?? throw new UnauthorizedAccessException();
    }
    private async Task<(UserAccount Actor, Employee? Employee, Company? Company)> Target(ClaimsPrincipal user, string kind, long id, CancellationToken ct)
    {
        var actor = await Account(user, ct);
        if (kind == "employee")
        {
            if (!await MayManageEmployeePhotoAsync(navigation, user, ct)) throw new UnauthorizedAccessException();
            var employee = await db.Employees.SingleOrDefaultAsync(x => x.Id == id && x.IsActive && x.DeletedAt == null && x.CompanyId == user.GetCompanyId(), ct);
            if (employee == null || !(await companies.GetAllowedAsync(actor.Id, ct)).Any(x => x.Id == employee.CompanyId)) throw new UnauthorizedAccessException();
            return (actor, employee, null);
        }
        if (kind != "company" || (await navigation.GetModuleAccessAsync(user, "company", ct))?.CanEdit != true
            || !(await companies.GetAuthorizedCompanyIdsAsync(actor.Id, true, ct)).Contains(id)) throw new UnauthorizedAccessException();
        var company = await db.Companies.SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct) ?? throw new UnauthorizedAccessException();
        return (actor, null, company);
    }
    public async Task<SavedPicture> SaveAsync(ClaimsPrincipal user, string kind, long id, string version, IFormFile file, PictureCrop crop, CancellationToken ct)
    {
        _ = await Target(user, kind, id, ct); // Authenticate + authorize before decoding any image.
        byte[] expected;
        try { expected = Convert.FromBase64String(version); } catch (FormatException) { throw new PictureRuleException("Refresh the page before changing the picture."); }
        if (expected.Length != 8) throw new PictureRuleException("Refresh the page before changing the picture.");
        var processed = await PictureProcessor.ProcessAsync(file, crop, kind == "company", ct);
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear(); await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var target = await Target(user, kind, id, ct); var now = DateTimeOffset.UtcNow;
            var currentVersion = target.Employee?.RowVersion ?? target.Company!.RowVersion;
            if (!expected.SequenceEqual(currentVersion)) throw new PictureRuleException("This record changed. Refresh the page before replacing its picture.");
            var imageId = Guid.NewGuid(); var url = Url(imageId); var companyId = target.Employee?.CompanyId ?? target.Company!.Id;
            var old = target.Employee is { } previousEmployee ? previousEmployee.PhotoUrl : target.Company!.LogoUrl;
            var protector = protection.CreateProtector("HRMS.ProfileImages.v1", imageId.ToString("N"));
            db.Add(new ProfileImage { Id = imageId, CompanyId = companyId, EmployeeId = target.Employee?.Id, Kind = kind.ToUpperInvariant(), Content = protector.Protect(processed.Bytes),
                Width = processed.Width, Height = processed.Height, CreatedAt = now, CreatedBy = target.Actor.Id });
            if (target.Employee is { } employee) { employee.PhotoUrl = url; employee.UpdatedAt = now; employee.UpdatedBy = target.Actor.Id; }
            else { target.Company!.LogoUrl = url; target.Company.UpdatedAt = now; target.Company.UpdatedBy = target.Actor.Id; }
            // Reuse module-owned audit events, scoped to the affected company (not a different active workspace).
            db.Add(new AuditLog { UserId = target.Actor.Id, CompanyId = companyId, EntityType = kind == "employee" ? "Employee" : "Company", EntityId = id,
                ActionTypeId = 159, ActionDescription = kind == "employee" ? "Profile picture updated." : "Company logo updated.", CreatedAt = now,
                RequestId = http.HttpContext?.TraceIdentifier,
                MetadataJson = System.Text.Json.JsonSerializer.Serialize(new { operation = "PictureUpdated", imageId, previousManagedImageId = IsManaged(old) ? old![15..] : null, hadPreviousPicture = !string.IsNullOrEmpty(old), Width = processed.Width, Height = processed.Height }) });
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            if (kind == "company")
            {
                settingsCacheSignal?.Invalidate();
                var careerCache = http.HttpContext?.RequestServices.GetService<Microsoft.AspNetCore.OutputCaching.IOutputCacheStore>();
                if (careerCache is not null)
                    await careerCache.EvictByTagAsync("careers-cache", ct);
            }
            return new SavedPicture(url, Convert.ToBase64String(target.Employee?.RowVersion ?? target.Company!.RowVersion), kind, id);
        });
    }
    public async Task<byte[]?> ReadAsync(ClaimsPrincipal user, Guid key, CancellationToken ct)
    {
        var actor = await Account(user, ct);
        var metadata = await db.Set<ProfileImage>().AsNoTracking().Where(x => x.Id == key).Select(x => new { x.CompanyId, x.EmployeeId, x.Kind }).SingleOrDefaultAsync(ct);
        if (metadata == null) return null;
        var url = Url(key); bool allowed;
        if (metadata.Kind == "COMPANY") allowed = ((await companies.GetAuthorizedCompanyIdsAsync(actor.Id, true, ct)).Contains(metadata.CompanyId)
            || companyDirectory != null && await companyDirectory.CanViewDirectoryAsync(user, ct))
            && await db.Companies.AnyAsync(x => x.Id == metadata.CompanyId && x.DeletedAt == null && x.LogoUrl == url, ct);
        else
        {
            if (!await db.Employees.AnyAsync(x => x.Id == metadata.EmployeeId && x.CompanyId == metadata.CompanyId && x.DeletedAt == null && x.PhotoUrl == url, ct)) return null;
            allowed = actor.EmployeeId == metadata.EmployeeId;
            if (!allowed && user.GetCompanyId() == metadata.CompanyId && (await companies.GetAllowedAsync(actor.Id, ct)).Any(x => x.Id == metadata.CompanyId))
            {
                var directory = await navigation.GetModuleAccessAsync(user, "employee-list", ct);
                allowed = directory?.DataScope is "COMPANY" or "ORGANIZATION";
                if (!allowed && actor.EmployeeId is { } manager && (await navigation.GetModuleAccessAsync(user, "team-employee-list", ct)) is { } team && team.DataScope is "TEAM" or "COMPANY" or "ORGANIZATION")
                {
                    var reporting = await db.Employees.AsNoTracking().Where(x => x.CompanyId == metadata.CompanyId && x.DeletedAt == null).Select(x => new { x.Id, x.SuperiorId }).ToListAsync(ct);
                    var children = reporting.Where(x => x.SuperiorId.HasValue).ToLookup(x => x.SuperiorId!.Value, x => x.Id); var seen = new HashSet<long> { manager }; var queue = new Queue<long>(); queue.Enqueue(manager);
                    while (queue.TryDequeue(out var parent)) foreach (var child in children[parent]) if (seen.Add(child)) queue.Enqueue(child);
                    allowed = metadata.EmployeeId != manager && seen.Contains(metadata.EmployeeId!.Value);
                }
            }
        }
        if (!allowed) return null;
        var content = await db.Set<ProfileImage>().AsNoTracking().Where(x => x.Id == key).Select(x => x.Content).SingleAsync(ct);
        return protection.CreateProtector("HRMS.ProfileImages.v1", key.ToString("N")).Unprotect(content);
    }
}
