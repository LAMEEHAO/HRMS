using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Data;

public sealed class HrmsDbContext(DbContextOptions<HrmsDbContext> options) : DbContext(options)
{
    //Login, Employee, Roles
    public DbSet<UserAccount> Users => Set<UserAccount>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<ReferenceType> ReferenceTypes => Set<ReferenceType>();
    public DbSet<ReferenceValue> ReferenceValues => Set<ReferenceValue>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<BranchSite> BranchSites => Set<BranchSite>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<JobGrade> JobGrades => Set<JobGrade>();
    public DbSet<CompanyJobGrade> CompanyJobGrades => Set<CompanyJobGrade>();
    public DbSet<Module> Modules => Set<Module>();
    public DbSet<RoleModulePermission> RoleModulePermissions => Set<RoleModulePermission>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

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
        builder.HasSequence<long>("seq_branches", "dbo");
        builder.HasSequence<long>("seq_departments", "dbo");
        builder.HasSequence<long>("seq_positions", "dbo");
        builder.HasSequence<long>("seq_job_grades", "dbo");
        builder.HasSequence<long>("seq_company_job_grades", "dbo");
        builder.HasSequence<long>("seq_modules", "dbo");
        builder.HasSequence<long>("seq_role_module_permissions", "dbo");
        builder.HasSequence<long>("seq_audit_logs", "dbo");
        builder.HasSequence<long>("seq_system_settings", "dbo");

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
            entity.Property(x => x.BranchId).HasColumnName("branch_id");
            entity.Property(x => x.DepartmentId).HasColumnName("department_id");
            entity.Property(x => x.PositionId).HasColumnName("position_id");
            entity.Property(x => x.JobGradeId).HasColumnName("job_grade_id");
            entity.Property(x => x.EmployeeNo).HasColumnName("employee_no").HasMaxLength(40);
            entity.Property(x => x.FullName).HasColumnName("full_name").HasMaxLength(200);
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
            entity.Property(x => x.TypeCode).HasColumnName("type_code").HasMaxLength(100);
            entity.Property(x => x.Name).HasColumnName("name").HasMaxLength(200);
            entity.Property(x => x.Description).HasColumnName("description").HasMaxLength(500);
            entity.Property(x => x.IsSystem).HasColumnName("is_system");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasIndex(x => x.TypeCode).IsUnique();
        });

        builder.Entity<ReferenceValue>(entity =>
        {
            entity.ToTable("reference_values", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_reference_values])").ValueGeneratedOnAdd();
            entity.Property(x => x.ReferenceTypeId).HasColumnName("reference_type_id");
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.ValueCode).HasColumnName("value_code").HasMaxLength(100);
            entity.Property(x => x.ValueName).HasColumnName("value_name").HasMaxLength(200);
            entity.Property(x => x.Description).HasColumnName("description").HasMaxLength(1000);
            entity.Property(x => x.SortOrder).HasColumnName("sort_order");
            entity.Property(x => x.Metadata).HasColumnName("metadata");
            entity.Property(x => x.IsSystem).HasColumnName("is_system");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasIndex(x => new { x.ReferenceTypeId, x.ValueCode })
                .IsUnique().HasFilter("[deleted_at] IS NULL");
            entity.HasOne(x => x.ReferenceType).WithMany(x => x.Values).HasForeignKey(x => x.ReferenceTypeId);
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

        builder.Entity<BranchSite>(entity =>
        {
            entity.ToTable("branches", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_branches])").ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.SiteCode).HasColumnName("branch_code").HasMaxLength(50);
            entity.Property(x => x.SiteName).HasColumnName("branch_name").HasMaxLength(200);
            entity.Property(x => x.SiteType).HasColumnName("site_type").HasMaxLength(100);
            entity.Property(x => x.Address).HasColumnName("address").HasMaxLength(500);
            entity.Property(x => x.Country).HasColumnName("country").HasMaxLength(100);
            entity.Property(x => x.State).HasColumnName("state").HasMaxLength(100);
            entity.Property(x => x.City).HasColumnName("city").HasMaxLength(100);
            entity.Property(x => x.Phone).HasColumnName("phone").HasMaxLength(50);
            entity.Property(x => x.Email).HasColumnName("email").HasMaxLength(320);
            entity.Property(x => x.SiteManagerId).HasColumnName("site_manager_id");
            entity.Property(x => x.EffectiveDate).HasColumnName("effective_date");
            entity.Property(x => x.IsHeadOffice).HasColumnName("is_head_office");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasIndex(x => new { x.CompanyId, x.SiteCode }).IsUnique();
            entity.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.SiteManager).WithMany().HasForeignKey(x => x.SiteManagerId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Department>(entity =>
        {
            entity.ToTable("departments", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_departments])").ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.BranchId).HasColumnName("branch_id");
            entity.Property(x => x.DepartmentCode).HasColumnName("department_code").HasMaxLength(50);
            entity.Property(x => x.DepartmentName).HasColumnName("department_name").HasMaxLength(200);
            entity.Property(x => x.ParentDepartmentId).HasColumnName("parent_department_id");
            entity.Property(x => x.DepartmentHeadId).HasColumnName("department_head_id");
            entity.Property(x => x.CostCenterCode).HasColumnName("cost_center_code").HasMaxLength(50);
            entity.Property(x => x.Description).HasColumnName("description").HasMaxLength(1000);
            entity.Property(x => x.EffectiveDate).HasColumnName("effective_date");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasIndex(x => new { x.CompanyId, x.DepartmentCode }).IsUnique();
            entity.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.ParentDepartment).WithMany(x => x.ChildDepartments)
                .HasForeignKey(x => x.ParentDepartmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.DepartmentHead).WithMany().HasForeignKey(x => x.DepartmentHeadId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<JobGrade>(entity =>
        {
            entity.ToTable("job_grades", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_job_grades])").ValueGeneratedOnAdd();
            entity.Property(x => x.GradeCode).HasColumnName("grade_code").HasMaxLength(50);
            entity.Property(x => x.GradeName).HasColumnName("grade_name").HasMaxLength(200);
            entity.Property(x => x.GradeCategoryId).HasColumnName("grade_category_id");
            entity.Property(x => x.GradeLevel).HasColumnName("grade_level");
            entity.Property(x => x.Description).HasColumnName("description").HasMaxLength(2000);
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasIndex(x => x.GradeCode).IsUnique();
        });

        builder.Entity<CompanyJobGrade>(entity =>
        {
            entity.ToTable("company_job_grades", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_company_job_grades])").ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.JobGradeId).HasColumnName("job_grade_id");
            entity.Property(x => x.MinimumSalary).HasColumnName("min_salary").HasPrecision(14, 2);
            entity.Property(x => x.MaximumSalary).HasColumnName("max_salary").HasPrecision(14, 2);
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasIndex(x => new { x.CompanyId, x.JobGradeId }).IsUnique();
            entity.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.JobGrade).WithMany(x => x.CompanyAssignments).HasForeignKey(x => x.JobGradeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Position>(entity =>
        {
            entity.ToTable("positions", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_positions])").ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.DepartmentId).HasColumnName("department_id");
            entity.Property(x => x.JobGradeId).HasColumnName("job_grade_id");
            entity.Property(x => x.PositionCode).HasColumnName("position_code").HasMaxLength(50);
            entity.Property(x => x.PositionTitle).HasColumnName("position_title").HasMaxLength(200);
            entity.Property(x => x.ReportsToPositionId).HasColumnName("reports_to_position_id");
            entity.Property(x => x.EmploymentCategoryId).HasColumnName("employment_category_id");
            entity.Property(x => x.JobDescription).HasColumnName("job_description");
            entity.Property(x => x.MinimumHeadcount).HasColumnName("minimum_headcount");
            entity.Property(x => x.MaximumHeadcount).HasColumnName("headcount_limit");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasIndex(x => new { x.CompanyId, x.PositionCode }).IsUnique();
            entity.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.JobGrade).WithMany().HasForeignKey(x => x.JobGradeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.ReportsToPosition).WithMany(x => x.DirectReports)
                .HasForeignKey(x => x.ReportsToPositionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.EmploymentCategory).WithMany()
                .HasForeignKey(x => x.EmploymentCategoryId).OnDelete(DeleteBehavior.Restrict);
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
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_role_module_permissions])").ValueGeneratedOnAdd();
            entity.Property(x => x.RoleId).HasColumnName("role_id");
            entity.Property(x => x.ModuleId).HasColumnName("module_id");
            entity.Property(x => x.CanView).HasColumnName("can_view");
            entity.Property(x => x.CanCreate).HasColumnName("can_create");
            entity.Property(x => x.CanEdit).HasColumnName("can_edit");
            entity.Property(x => x.CanDelete).HasColumnName("can_delete");
            entity.Property(x => x.CanApprove).HasColumnName("can_approve");
            entity.Property(x => x.CanExport).HasColumnName("can_export");
            entity.Property(x => x.CanViewSensitive).HasColumnName("can_view_sensitive");
            entity.HasIndex(x => new { x.RoleId, x.ModuleId }).IsUnique();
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

        builder.Entity<SystemSetting>(entity =>
        {
            entity.ToTable("system_settings", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_system_settings])").ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.SettingKey).HasColumnName("setting_key").HasMaxLength(150);
            entity.Property(x => x.ValueJson).HasColumnName("value_json");
            entity.Property(x => x.Description).HasColumnName("description").HasMaxLength(500);
            entity.Property(x => x.IsSensitive).HasColumnName("is_sensitive");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        });
    }
}
