using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Data;

public static class EmergencyAccessMapping
{
    public static void ConfigureEmergencyAccess(this ModelBuilder b)
    {
        b.Entity<EmergencyAccessGrant>(e =>
        {
            e.ToTable("emergency_access_grants", "dbo"); e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityColumn();
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => new { x.UserId, x.CompanyId }).IsUnique();
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.ApprovedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<EmergencyMfaCredential>(e =>
        {
            e.ToTable("emergency_mfa_credentials", "dbo"); e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).ValueGeneratedNever();
            e.Property(x => x.ProtectedSecret).HasMaxLength(2000);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne<UserAccount>().WithOne().HasForeignKey<EmergencyMfaCredential>(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<EmergencyAccessSession>(e =>
        {
            e.ToTable("emergency_access_sessions", "dbo"); e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.RowVersion).IsRowVersion();
            e.Property(x => x.LoginBindingHash).HasMaxLength(64);
            e.Property(x => x.SecretHash).HasMaxLength(64);
            e.Property(x => x.AuthenticationStamp).HasMaxLength(100);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.State).HasMaxLength(20);
            e.HasIndex(x => new { x.UserId, x.LoginBindingHash, x.State });
            e.HasIndex(x => new { x.UserId, x.LoginBindingHash }).IsUnique().HasFilter("[State] = N'ACTIVE'");
            e.HasIndex(x => new { x.CompanyId, x.RequestedAt });
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.ApproverUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<EmergencyLoginRevocation>(e =>
        {
            e.ToTable("emergency_login_revocations", "dbo"); e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).ValueGeneratedNever();
            e.HasOne<UserAccount>().WithOne().HasForeignKey<EmergencyLoginRevocation>(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
