using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Data;

public static class NotificationMapping
{
    public static void ConfigureNotifications(this ModelBuilder b)
    {
        b.Entity<NotificationEvent>(e =>
        {
            e.ToTable("notification_events");
            e.HasKey(x => x.Id);
            e.Property(x => x.EntityType).HasMaxLength(40);
            e.Property(x => x.State).HasMaxLength(100);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.ErrorCode).HasMaxLength(60);
            e.HasIndex(x => new
                {
                    x.OperationId,
                    x.EntityType,
                    x.EntityId,
                })
                .IsUnique();
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
        });
        b.Entity<NotificationRecipient>(e =>
        {
            e.ToTable("notification_recipients");
            e.HasKey(x => x.Id);
            e.Property(x => x.DeduplicationKey).HasMaxLength(200);
            e.Property(x => x.Category).HasMaxLength(30);
            e.Property(x => x.Kind).HasMaxLength(30);
            e.Property(x => x.Title).HasMaxLength(160);
            e.Property(x => x.Summary).HasMaxLength(300);
            e.Property(x => x.ModuleSlug).HasMaxLength(80);
            e.Property(x => x.EntityType).HasMaxLength(40);
            e.Property(x => x.State).HasMaxLength(100);
            e.HasIndex(x => x.DeduplicationKey).IsUnique();
            e.HasIndex(x => new
            {
                x.UserId,
                x.CompanyId,
                x.CreatedAt,
            });
            e.HasOne<NotificationEvent>()
                .WithMany()
                .HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<UserAccount>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Company>()
                .WithMany()
                .HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<NotificationPreference>(e =>
        {
            e.ToTable("notification_preferences");
            e.HasKey(x => x.Id);
            e.Property(x => x.Category).HasMaxLength(30);
            e.HasIndex(x => new
                {
                    x.UserId,
                    x.CompanyId,
                    x.Category,
                })
                .IsUnique();
            e.HasOne<UserAccount>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Company>()
                .WithMany()
                .HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<NotificationDelivery>(e =>
        {
            e.Property(x=>x.EmailTemplateKey).HasMaxLength(80);
            e.Property(x=>x.EmailTemplateDefaultSubject).HasMaxLength(250);
            e.Property(x=>x.EmailTemplateDefaultBody).HasMaxLength(20000);
            e.HasOne<SystemEmailTemplateVersion>().WithMany().HasForeignKey(x=>x.EmailTemplateVersionId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("notification_delivery_outbox");
            e.HasKey(x => x.Id);
            e.Property(x => x.Channel).HasMaxLength(20);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.ErrorCode).HasMaxLength(60);
            e.HasIndex(x => new { x.RecipientId, x.Channel }).IsUnique();
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasOne<NotificationRecipient>()
                .WithMany()
                .HasForeignKey(x => x.RecipientId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
