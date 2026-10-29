using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Data;

public static class EmployeeImportModelConfiguration
{
    public static void ConfigureEmployeeImports(this ModelBuilder builder)
    {
        var b = builder.Entity<EmployeeImportBatch>();
        b.ToTable("employee_import_batches");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.CompanyId).HasColumnName("company_id");
        b.Property(x => x.RequestedBy).HasColumnName("requested_by");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(16);
        b.Property(x => x.RowCount).HasColumnName("row_count");
        b.Property(x => x.ProtectedPayload).HasColumnName("protected_payload");
        b.Property(x => x.ResultsJson).HasColumnName("results_json");
        b.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
        b.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.RequestedBy).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.CompanyId, x.RequestedBy, x.CreatedAt }).HasDatabaseName("IX_employee_import_batches_owner");
        b.HasIndex(x => x.ExpiresAt).HasDatabaseName("IX_employee_import_batches_expiry");
    }
}
