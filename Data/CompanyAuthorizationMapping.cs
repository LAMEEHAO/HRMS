using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace HrmsLogin.Data;

public sealed class CompanyAuthorizationModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) => context is HrmsDbContext db
        ? (context.GetType(), db.CompanyAuthorizationEnabled, designTime)
        : (object)(context.GetType(), designTime);
}

public sealed partial class HrmsDbContext
{
    private long? _authorizationCompanyId;
    public bool CompanyAuthorizationEnabled => companyAuthorization?.Value.Enabled == true;
    public long? AuthorizationCompanyId
    {
        get => _authorizationCompanyId ?? httpContextAccessor?.HttpContext?.User.GetCompanyId();
        set => _authorizationCompanyId = value;
    }
    /// <summary>Set only after the page has checked the separate platform permission.</summary>
    public bool PlatformPermissionEditor { get; set; }
    public DateOnly AuthorizationDate { get; set; } = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, CompanyTimeService.Resolve(null)).DateTime);
    public DbSet<PlatformUserRole> PlatformUserRoles => Set<PlatformUserRole>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.ReplaceService<IModelCacheKeyFactory, CompanyAuthorizationModelCacheKeyFactory>();
    }

    private void MapCompanyAuthorization(ModelBuilder builder)
    {
        if (!CompanyAuthorizationEnabled)
        {
            builder.Entity<UserRole>().Ignore(x => x.CompanyId).Ignore(x => x.LegacyUserRoleId);
            builder.Ignore<PlatformUserRole>();
            return;
        }
        builder.HasSequence<long>("seq_user_company_roles", "dbo");
        builder.HasSequence<long>("seq_user_platform_roles", "dbo");
        var member = builder.Entity<UserRole>();
        member.ToTable("user_company_roles", "dbo");
        member.Property(x => x.Id).HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_user_company_roles])");
        member.Property(x => x.CompanyId).HasColumnName("company_id");
        member.Property(x => x.LegacyUserRoleId).HasColumnName("legacy_user_role_id");
        member.HasIndex(x => new { x.UserId, x.RoleId, x.CompanyId }).IsUnique();
        member.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        member.HasQueryFilter(x => x.CompanyId == AuthorizationCompanyId
            && (Employees.Any(e => e.Id == x.User.EmployeeId && e.CompanyId == x.CompanyId && e.DeletedAt == null)
                || UserCompanyAccesses.Any(g => g.UserId == x.UserId && g.CompanyId == x.CompanyId
                    && (g.ValidFrom == null || g.ValidFrom <= AuthorizationDate)
                    && (g.ValidUntil == null || g.ValidUntil >= AuthorizationDate))));

        var platform = builder.Entity<PlatformUserRole>();
        platform.ToTable("user_platform_roles", "dbo");
        platform.HasKey(x => x.Id);
        platform.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_user_platform_roles])");
        platform.Property(x => x.UserId).HasColumnName("user_id");
        platform.Property(x => x.RoleId).HasColumnName("role_id");
        platform.Property(x => x.IsPrimary).HasColumnName("is_primary");
        platform.Property(x => x.ValidFrom).HasColumnName("valid_from");
        platform.Property(x => x.ValidUntil).HasColumnName("valid_until");
        platform.Property(x => x.LegacyUserRoleId).HasColumnName("legacy_user_role_id");
        platform.HasIndex(x => new { x.UserId, x.RoleId }).IsUnique();
        platform.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        platform.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
    }

    private void ValidateCompanyMembershipWrites()
    {
        if (!CompanyAuthorizationEnabled) return;
        foreach (var entry in ChangeTracker.Entries<UserRole>().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            if (entry.State == EntityState.Added && entry.Entity.CompanyId == 0 && AuthorizationCompanyId.HasValue)
                entry.Entity.CompanyId = AuthorizationCompanyId.Value;
            if (entry.Entity.CompanyId <= 0 || (AuthorizationCompanyId.HasValue && entry.Entity.CompanyId != AuthorizationCompanyId.Value))
                throw new InvalidOperationException("A company membership write must belong to the validated active company.");
        }
    }
}
