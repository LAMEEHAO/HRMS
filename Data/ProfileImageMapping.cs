using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Data;

public static class ProfileImageMapping
{
    public static void ConfigureProfileImages(this ModelBuilder b)
    {
        var image = b.Entity<ProfileImage>(); image.ToTable("profile_images", "dbo", t =>
        {
            t.HasCheckConstraint("CK_profile_images_owner", "([kind]='EMPLOYEE' AND [employee_id] IS NOT NULL) OR ([kind]='COMPANY' AND [employee_id] IS NULL)");
            t.HasCheckConstraint("CK_profile_images_size", "DATALENGTH([content]) BETWEEN 1 AND 2200000 AND [width] BETWEEN 32 AND 1024 AND [height] BETWEEN 32 AND 768");
        }); image.HasKey(x => x.Id);
        foreach (var p in typeof(ProfileImage).GetProperties()) image.Property(p.Name).HasColumnName(System.Text.RegularExpressions.Regex.Replace(p.Name, "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant());
        image.Property(x => x.Kind).HasMaxLength(10); image.Property(x => x.Content).HasColumnType("varbinary(max)");
        image.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.CreatedAt }).HasDatabaseName("IX_profile_images_owner_created");
        image.HasIndex(x => new { x.CreatedBy, x.CreatedAt }).HasDatabaseName("IX_profile_images_actor_created");
        image.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_profile_images_company");
        image.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_profile_images_employee");
        image.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_profile_images_actor");
    }
}
