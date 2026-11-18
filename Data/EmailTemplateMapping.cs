using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Data;

public static class EmailTemplateMapping
{
    public static void ConfigureEmailTemplates(this ModelBuilder b)
    {
        var head=b.Entity<SystemEmailTemplate>();
        head.ToTable("system_email_templates", "dbo",t=>t.UseSqlOutputClause(false));head.HasKey(x=>x.Id);
        var revision=b.Entity<SystemEmailTemplateVersion>();
        revision.ToTable("system_email_template_versions", "dbo",t=>t.UseSqlOutputClause(false));revision.HasKey(x=>x.Id);
        var image=b.Entity<SystemEmailTemplateImage>();
        image.ToTable("system_email_template_images", "dbo",t=>{
            t.HasCheckConstraint("CK_system_email_template_images_type","[content_type] IN ('image/png','image/jpeg','image/webp')");
            t.HasCheckConstraint("CK_system_email_template_images_size","DATALENGTH([content]) BETWEEN 1 AND 2600000 AND [width] BETWEEN 1 AND 2000 AND [height] BETWEEN 1 AND 2000");
        });
        image.HasKey(x=>x.Id);
        image.Property(x=>x.Content).HasColumnType("varbinary(max)");
        foreach(var type in new[]{typeof(SystemEmailTemplate),typeof(SystemEmailTemplateVersion),typeof(SystemEmailTemplateImage)})
            foreach(var p in type.GetProperties())b.Entity(type).Property(p.Name).HasColumnName(System.Text.RegularExpressions.Regex.Replace(p.Name,"([a-z0-9])([A-Z])","$1_$2").ToLowerInvariant());
        head.Property(x=>x.RowVersion).IsRowVersion();
        head.HasIndex(x=>x.Code).IsUnique().HasFilter("[company_id] IS NULL");
        head.HasIndex(x=>new{x.CompanyId,x.Code}).IsUnique().HasFilter("[company_id] IS NOT NULL");
        head.HasOne<Company>().WithMany().HasForeignKey(x=>x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        head.HasOne<UserAccount>().WithMany().HasForeignKey(x=>x.UpdatedBy).OnDelete(DeleteBehavior.Restrict);
        head.HasOne<SystemEmailTemplateVersion>().WithMany().HasForeignKey(x=>x.DraftVersionId).OnDelete(DeleteBehavior.Restrict);
        head.HasOne<SystemEmailTemplateVersion>().WithMany().HasForeignKey(x=>x.PublishedVersionId).OnDelete(DeleteBehavior.Restrict);
        revision.HasIndex(x=>new{x.TemplateId,x.VersionNo}).IsUnique();
        revision.HasOne<SystemEmailTemplate>().WithMany().HasForeignKey(x=>x.TemplateId).OnDelete(DeleteBehavior.Restrict);
        revision.HasOne<UserAccount>().WithMany().HasForeignKey(x=>x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        image.HasIndex(x=>new{x.CompanyId,x.CreatedAt}).HasDatabaseName("IX_system_email_template_images_scope_created");
        image.HasIndex(x=>new{x.CreatedBy,x.CreatedAt}).HasDatabaseName("IX_system_email_template_images_actor_created");
        image.HasOne<Company>().WithMany().HasForeignKey(x=>x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        image.HasOne<UserAccount>().WithMany().HasForeignKey(x=>x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
    }
}
