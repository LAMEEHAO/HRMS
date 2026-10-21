using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace HrmsLogin.Services;

/// <summary>Explicit safe fields only; never snapshot whole entities, contact details or free-text reasons.</summary>
public static class HrSetupAudit
{
    private static readonly IReadOnlyDictionary<Type, string[]> Fields = new Dictionary<Type, string[]>
    {
        [typeof(Company)] = ["CompanyCode", "CompanyName", "IsActive", "Country", "State", "DefaultCurrencyCode", "Timezone"],
        [typeof(BranchSite)] = ["CompanyId", "SiteCode", "SiteName", "IsActive", "IsHeadOffice", "SiteType", "EffectiveDate"],
        [typeof(Department)] = ["CompanyId", "BranchId", "DepartmentCode", "DepartmentName", "IsActive", "ParentDepartmentId", "DepartmentHeadId", "EffectiveDate"],
        [typeof(Position)] = ["CompanyId", "DepartmentId", "JobGradeId", "PositionCode", "PositionTitle", "IsActive", "ReportsToPositionId", "EmploymentCategoryId", "MinimumHeadcount", "MaximumHeadcount"],
        [typeof(JobGrade)] = ["GradeCode", "GradeName", "GradeLevel", "IsActive"],
        [typeof(CompanyJobGrade)] = ["CompanyId", "JobGradeId", "IsActive", "MinimumSalary", "MaximumSalary"],
        [typeof(ReferenceValue)] = ["CompanyId", "ReferenceTypeId", "ValueCode", "ValueName", "IsActive", "SortOrder"]
    };

    public static bool Permitted(string entity, string field) => Fields.Any(p => p.Key.Name == entity && p.Value.Contains(field, StringComparer.OrdinalIgnoreCase));

    public static void Record(HrmsDbContext db, IHrmsAuditWriter audit, EntityEntry entry, PropertyValues original, EntityState state, long companyId)
    {
        if (!Fields.TryGetValue(entry.Metadata.ClrType, out var fields)) return;
        var changes = fields.Where(f => entry.Metadata.FindProperty(f) != null)
            .Where(f => state == EntityState.Added || !Equals(original[f], entry.CurrentValues[f]))
            .Select(f => new AuditChange { Field = f, OldValue = state == EntityState.Added ? null : original[f], NewValue = entry.CurrentValues[f] }).ToArray();
        if (state == EntityState.Modified && changes.Length == 0) return;
        long? owner = entry.Entity switch { Company c => c.Id, ReferenceValue r => r.CompanyId, _ => companyId };
        var metadata = new Dictionary<string, object?> { ["changes"] = changes, ["outcome"] = "Succeeded", ["section"] = "HR setup" };
        if (owner.HasValue) metadata["companyId"] = owner.Value;
        var prior = db.ChangeTracker.Entries<AuditLog>().Select(e => e.Entity).ToHashSet();
        audit.Record(entry.Metadata.ClrType.Name, state == EntityState.Added ? AuditAction.Create : AuditAction.Update,
            (long)entry.Property("Id").CurrentValue!, "HR setup record updated.", metadata);
        // Attribute authorized cross-company Company edits to the target, and global references to global.
        foreach (var log in db.ChangeTracker.Entries<AuditLog>().Where(e => e.State == EntityState.Added && !prior.Contains(e.Entity))) log.Entity.CompanyId = owner;
    }
}
