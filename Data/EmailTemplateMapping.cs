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
        foreach(var type in new[]{typeof(SystemEmailTemplate),typeof(SystemEmailTemplateVersion)})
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
    }
}
