using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Data;

public sealed class HrmsDbContext(DbContextOptions<HrmsDbContext> options) : DbContext(options)
{
    public DbSet<UserAccount> Users => Set<UserAccount>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<ReferenceType> ReferenceTypes => Set<ReferenceType>();
    public DbSet<ReferenceValue> ReferenceValues => Set<ReferenceValue>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Module> Modules => Set<Module>();
    public DbSet<RoleModulePermission> RoleModulePermissions => Set<RoleModulePermission>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<JobGrade> JobGrades => Set<JobGrade>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasSequence<long>("seq_users", "dbo");
        builder.HasSequence<long>("seq_employees", "dbo");
        builder.HasSequence<long>("seq_roles", "dbo");
        builder.HasSequence<long>("seq_user_roles", "dbo");
        builder.HasSequence<long>("seq_password_reset_tokens", "dbo");
        builder.HasSequence<long>("seq_reference_types", "dbo");
        builder.HasSequence<long>("seq_reference_values", "dbo");
        builder.HasSequence<long>("seq_companies", "dbo");
        builder.HasSequence<long>("seq_modules", "dbo");
        builder.HasSequence<long>("seq_audit_logs", "dbo");

        builder.Entity<UserAccount>(entity =>
        {
            entity.ToTable("users", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_users])").ValueGeneratedOnAdd();
            entity.Property(x => x.EmployeeId).HasColumnName("employee_id");
            entity.Property(x => x.Email).HasColumnName("email").HasMaxLength(320);
            entity.Property(x => x.PasswordHash).HasColumnName("password_hash");
            entity.Property(x => x.StatusId).HasColumnName("status_id");
            entity.Property(x => x.FailedLoginAttempts).HasColumnName("failed_login_attempts");
            entity.Property(x => x.LockedAt).HasColumnName("locked_at");
            entity.Property(x => x.LockReasonId).HasColumnName("lock_reason_id");
            entity.Property(x => x.LastLoginAt).HasColumnName("last_login_at");
            entity.Property(x => x.LastLoginIp).HasColumnName("last_login_ip").HasMaxLength(45);
            entity.Property(x => x.PasswordChangedAt).HasColumnName("password_changed_at");
            entity.Property(x => x.MustChangePassword).HasColumnName("must_change_password");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        });

        builder.Entity<Employee>(entity =>
        {
            entity.ToTable("employees", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_employees])").ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.EmployeeNo).HasColumnName("employee_no").HasMaxLength(40);
            entity.Property(x => x.FullName).HasColumnName("full_name").HasMaxLength(200);
            entity.Property(x => x.PreferredName).HasColumnName("preferred_name").HasMaxLength(200);
            entity.Property(x => x.PositionId).HasColumnName("position_id");
            entity.Property(x => x.DepartmentId).HasColumnName("department_id");
            entity.Property(x => x.JobGradeId).HasColumnName("job_grade_id");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        });

        builder.Entity<Position>(entity =>
        {
            entity.ToTable("positions", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.DepartmentId).HasColumnName("department_id");
            entity.Property(x => x.JobGradeId).HasColumnName("job_grade_id");
            entity.Property(x => x.PositionCode).HasColumnName("position_code").HasMaxLength(50);
            entity.Property(x => x.PositionTitle).HasColumnName("position_title").HasMaxLength(200);
            entity.Property(x => x.ReportsToPositionId).HasColumnName("reports_to_position_id");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        });

        builder.Entity<Department>(entity =>
        {
            entity.ToTable("departments", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.DepartmentCode).HasColumnName("department_code").HasMaxLength(50);
            entity.Property(x => x.DepartmentName).HasColumnName("department_name").HasMaxLength(200);
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        });

        builder.Entity<JobGrade>(entity =>
        {
            entity.ToTable("job_grades", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.GradeCode).HasColumnName("grade_code").HasMaxLength(50);
            entity.Property(x => x.GradeName).HasColumnName("grade_name").HasMaxLength(200);
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        });

        builder.Entity<Role>(entity =>
        {
            entity.ToTable("roles", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_roles])").ValueGeneratedOnAdd();
            entity.Property(x => x.RoleCode).HasColumnName("role_code").HasMaxLength(100);
            entity.Property(x => x.RoleName).HasColumnName("role_name").HasMaxLength(200);
            entity.Property(x => x.Description).HasColumnName("description").HasMaxLength(500);
            entity.Property(x => x.IsSystemRole).HasColumnName("is_system_role");
            entity.Property(x => x.IsCrossCompany).HasColumnName("is_cross_company");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasIndex(x => x.RoleCode).IsUnique();
        });

        builder.Entity<UserRole>(entity =>
        {
            entity.ToTable("user_roles", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_user_roles])").ValueGeneratedOnAdd();
            entity.Property(x => x.UserId).HasColumnName("user_id");
            entity.Property(x => x.RoleId).HasColumnName("role_id");
            entity.Property(x => x.IsPrimary).HasColumnName("is_primary");
            entity.Property(x => x.ValidFrom).HasColumnName("valid_from");
            entity.Property(x => x.ValidUntil).HasColumnName("valid_until");
            entity.HasOne(x => x.User).WithMany(x => x.UserRoles).HasForeignKey(x => x.UserId);
            entity.HasOne(x => x.Role).WithMany(x => x.UserRoles).HasForeignKey(x => x.RoleId);
        });

        builder.Entity<PasswordResetToken>(entity =>
        {
            entity.ToTable("password_reset_tokens", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_password_reset_tokens])").ValueGeneratedOnAdd();
            entity.Property(x => x.UserId).HasColumnName("user_id");
            entity.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(64);
            entity.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            entity.Property(x => x.UsedAt).HasColumnName("used_at");
            entity.Property(x => x.RequestedIpAddress).HasColumnName("requested_ip_address").HasMaxLength(45);
            entity.Property(x => x.RevokedAt).HasColumnName("revoked_at");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReferenceType>(entity =>
        {
            entity.ToTable("reference_types", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_reference_types])").ValueGeneratedOnAdd();
            entity.Property(x => x.TypeCode).HasColumnName("type_code").HasMaxLength(80);
        });

        builder.Entity<ReferenceValue>(entity =>
        {
            entity.ToTable("reference_values", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_reference_values])").ValueGeneratedOnAdd();
            entity.Property(x => x.ReferenceTypeId).HasColumnName("reference_type_id");
            entity.Property(x => x.ValueCode).HasColumnName("value_code").HasMaxLength(80);
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasOne(x => x.ReferenceType).WithMany().HasForeignKey(x => x.ReferenceTypeId);
        });

        builder.Entity<Company>(entity =>
        {
            entity.ToTable("companies", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_companies])").ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyCode).HasColumnName("company_code").HasMaxLength(50);
            entity.Property(x => x.CompanyName).HasColumnName("company_name").HasMaxLength(200);
            entity.Property(x => x.RegistrationNumber).HasColumnName("registration_no").HasMaxLength(100);
            entity.Property(x => x.CompanyType).HasColumnName("company_type").HasMaxLength(100);
            entity.Property(x => x.Address).HasColumnName("address").HasMaxLength(500);
            entity.Property(x => x.Country).HasColumnName("country").HasMaxLength(100);
            entity.Property(x => x.State).HasColumnName("state").HasMaxLength(100);
            entity.Property(x => x.Phone).HasColumnName("phone").HasMaxLength(50);
            entity.Property(x => x.Email).HasColumnName("email").HasMaxLength(320);
            entity.Property(x => x.Website).HasColumnName("website").HasMaxLength(500);
            entity.Property(x => x.LogoUrl).HasColumnName("logo_url").HasMaxLength(500);
            entity.Property(x => x.DefaultCurrencyCode).HasColumnName("default_currency_code").HasMaxLength(3).IsFixedLength();
            entity.Property(x => x.Timezone).HasColumnName("timezone").HasMaxLength(100);
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasIndex(x => x.CompanyCode).IsUnique();
        });

        builder.Entity<Module>(entity =>
        {
            entity.ToTable("modules", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_modules])").ValueGeneratedOnAdd();
            entity.Property(x => x.ModuleCode).HasColumnName("module_code").HasMaxLength(100);
            entity.Property(x => x.ModuleName).HasColumnName("module_name").HasMaxLength(200);
            entity.Property(x => x.ParentModuleId).HasColumnName("parent_module_id");
            entity.Property(x => x.Description).HasColumnName("description").HasMaxLength(500);
            entity.Property(x => x.SortOrder).HasColumnName("sort_order");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.ModuleType).HasColumnName("module_type").HasMaxLength(10);
            entity.Property(x => x.RouteSlug).HasColumnName("route_slug").HasMaxLength(150);
            entity.Property(x => x.IconKey).HasColumnName("icon_key").HasMaxLength(50);
            entity.Property(x => x.SupportsCreate).HasColumnName("supports_create");
            entity.Property(x => x.SupportsEdit).HasColumnName("supports_edit");
            entity.Property(x => x.SupportsDelete).HasColumnName("supports_delete");
            entity.Property(x => x.SupportsApprove).HasColumnName("supports_approve");
            entity.Property(x => x.SupportsExport).HasColumnName("supports_export");
            entity.Property(x => x.IsSensitive).HasColumnName("is_sensitive");
            entity.Property(x => x.IsSystem).HasColumnName("is_system");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasIndex(x => x.ModuleCode).IsUnique();
        });

        builder.Entity<RoleModulePermission>(entity =>
        {
            entity.ToTable("role_module_permissions", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.RoleId).HasColumnName("role_id");
            entity.Property(x => x.ModuleId).HasColumnName("module_id");
            entity.Property(x => x.CanView).HasColumnName("can_view");
            entity.Property(x => x.CanCreate).HasColumnName("can_create");
            entity.Property(x => x.CanEdit).HasColumnName("can_edit");
            entity.Property(x => x.CanDelete).HasColumnName("can_delete");
            entity.Property(x => x.CanApprove).HasColumnName("can_approve");
            entity.Property(x => x.CanExport).HasColumnName("can_export");
            entity.Property(x => x.CanViewSensitive).HasColumnName("can_view_sensitive");
        });

        builder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("audit_logs", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_audit_logs])").ValueGeneratedOnAdd();
            entity.Property(x => x.UserId).HasColumnName("user_id");
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.ActionTypeId).HasColumnName("action_type_id");
            entity.Property(x => x.EntityType).HasColumnName("entity_type").HasMaxLength(200);
            entity.Property(x => x.EntityId).HasColumnName("entity_id");
            entity.Property(x => x.ActionDescription).HasColumnName("action_description").HasMaxLength(1000);
            entity.Property(x => x.RequestId).HasColumnName("request_id").HasMaxLength(100);
            entity.Property(x => x.IpAddress).HasColumnName("ip_address").HasMaxLength(45);
            entity.Property(x => x.UserAgent).HasColumnName("user_agent").HasMaxLength(1000);
            entity.Property(x => x.MetadataJson).HasColumnName("metadata_json");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
        });
    }
}
