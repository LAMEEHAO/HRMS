using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Data;

public static class AssetMapping
{
    public static void ConfigureAssets(this ModelBuilder builder)
    {
        Map<CompanyAsset>(builder, "assets");
        Map<AssetCategory>(builder, "asset_categories");
        Map<AssetAssignment>(builder, "asset_assignments");
        Map<AssetMaintenance>(builder, "asset_maintenance");
        Map<AssetExitClearance>(builder, "asset_exit_clearances");
        Map<AssetExitClearanceItem>(builder, "asset_exit_clearance_items");
        builder.Entity<AssetExitClearance>().Property(a => a.CompletedExitVersion).HasMaxLength(8);
        builder.Entity<AssetExitClearance>().HasIndex(a => a.EmployeeExitId).IsUnique();
        builder
            .Entity<AssetExitClearance>()
            .HasOne<Company>()
            .WithMany()
            .HasForeignKey(a => a.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetExitClearance>()
            .HasOne<EmployeeExit>()
            .WithMany()
            .HasForeignKey(a => a.EmployeeExitId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetExitClearance>()
            .HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(a => a.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetExitClearance>()
            .HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(a => a.CompletedBy)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetExitClearanceItem>()
            .HasIndex(a => new { a.ClearanceId, a.AssignmentId })
            .IsUnique();
        builder
            .Entity<AssetExitClearanceItem>()
            .HasOne<AssetExitClearance>()
            .WithMany()
            .HasForeignKey(a => a.ClearanceId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetExitClearanceItem>()
            .HasOne<AssetAssignment>()
            .WithMany()
            .HasForeignKey(a => a.AssignmentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetExitClearanceItem>()
            .HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(a => a.ReviewedBy)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<CompanyAsset>().Property(a => a.PurchaseCost).HasPrecision(18, 2);
        builder.Entity<AssetMaintenance>().Property(a => a.Cost).HasPrecision(18, 2);
        builder
            .Entity<CompanyAsset>()
            .HasOne<Company>()
            .WithMany()
            .HasForeignKey(a => a.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<CompanyAsset>()
            .HasOne<AssetCategory>()
            .WithMany()
            .HasForeignKey(a => a.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<CompanyAsset>()
            .HasOne<BranchSite>()
            .WithMany()
            .HasForeignKey(a => a.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<CompanyAsset>()
            .HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(a => a.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetCategory>()
            .HasOne<Company>()
            .WithMany()
            .HasForeignKey(a => a.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetAssignment>()
            .HasOne<CompanyAsset>()
            .WithMany()
            .HasForeignKey(a => a.AssetId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetAssignment>()
            .HasOne<Employee>()
            .WithMany()
            .HasForeignKey(a => a.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetAssignment>()
            .HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(a => a.AssignedBy)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetAssignment>()
            .HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(a => a.ReceivedBy)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetMaintenance>()
            .HasOne<CompanyAsset>()
            .WithMany()
            .HasForeignKey(a => a.AssetId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetMaintenance>()
            .HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(a => a.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<AssetMaintenance>()
            .HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(a => a.ClosedBy)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<CompanyAsset>().HasIndex(a => new { a.CompanyId, a.Code }).IsUnique();
        builder
            .Entity<AssetAssignment>()
            .HasIndex(a => a.AssetId)
            .IsUnique()
            .HasFilter("[return_date] IS NULL");
        builder.Entity<ApprovalBackup>(e =>
        {
            e.HasIndex(x => new
            {
                x.CompanyId,
                x.ApproverUserId,
                x.IsActive,
            });
            e.HasIndex(x => new
            {
                x.CompanyId,
                x.BackupUserId,
                x.IsActive,
            });
            e.Property(x => x.Reason).HasMaxLength(200);
        });
    }

    private static void Map<T>(ModelBuilder builder, string table)
        where T : class
    {
        var entity = builder.Entity<T>();
        entity.ToTable(table, "dbo");
        entity.HasKey("Id");
        foreach (var property in typeof(T).GetProperties())
        {
            var name = System
                .Text.RegularExpressions.Regex.Replace(property.Name, "([a-z0-9])([A-Z])", "$1_$2")
                .ToLowerInvariant();
            entity.Property(property.Name).HasColumnName(name);
        }
        entity.Property<long>("Id").UseIdentityColumn();
        entity.Property<byte[]>("RowVersion").IsRowVersion();
    }
}
