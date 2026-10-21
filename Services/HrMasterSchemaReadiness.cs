using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HrmsLogin.Services;

/// <summary>Read-only deployment preflight. Never installs columns, backfills data or restarts sequences.</summary>
public static class HrMasterSchemaReadiness
{
    public static async Task CheckAsync(HrmsDbContext db, string deploymentScript, CancellationToken ct, params Type[] records)
    {
        foreach (var type in records)
        {
            var entity = db.Model.FindEntityType(type) ?? throw new InvalidOperationException("Unknown HR master type.");
            var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
            var qualified = (table.Schema ?? "dbo") + "." + table.Name;
            var columns = await db.Database.SqlQuery<string>($"SELECT name AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID({qualified})").ToListAsync(ct);
            var found = columns.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = entity.GetProperties().Select(p => p.GetColumnName(table)).Where(n => n != null && !found.Contains(n)).ToArray();
            if (columns.Count == 0 || missing.Length > 0)
                throw new InvalidOperationException($"HR master schema is not ready ({qualified}). Ask an administrator to review {deploymentScript} before deployment. No database changes were applied.");
        }
    }
}
