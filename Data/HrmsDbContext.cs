using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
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

    // e-Leave
    public DbSet<LeaveApplication> LeaveApplications => Set<LeaveApplication>();
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<LeaveBalance> LeaveBalances => Set<LeaveBalance>();
    public DbSet<PublicHoliday> PublicHolidays => Set<PublicHoliday>();

    // Payroll
    public DbSet<PayrollRun> PayrollRuns => Set<PayrollRun>();
    public DbSet<PayrollItem> PayrollItems => Set<PayrollItem>();
    public DbSet<Payslip> Payslips => Set<Payslip>();
    public DbSet<PayrollSetup> PayrollSetup => Set<PayrollSetup>();
    public DbSet<PcbTaxBracket> PcbTaxBrackets { get; set; }
    public DbSet<PayrollAuditLog> PayrollAuditLogs => Set<PayrollAuditLog>();
    public DbSet<EmployeeSalary> EmployeeSalaries { get; set; }
    public DbSet<EmployeeAllowance> EmployeeAllowance { get; set; }
    public DbSet<EmployeeDeduction> EmployeeDeduction { get; set; }
    public DbSet<EmployeeOvertimePay> EmployeeOvertimes => Set<EmployeeOvertimePay>();
    public DbSet<EmployeeStatutoryProfile> EmployeeStatutoryProfiles { get; set; }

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

        builder.Entity<UserAccount>(entity =>
        {
            entity.ToTable("users", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_users])")
                .ValueGeneratedOnAdd();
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
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_employees])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.BranchId).HasColumnName("branch_id");
            entity.Property(x => x.EmployeeNo).HasColumnName("employee_no").HasMaxLength(40);
            entity.Property(x => x.FullName).HasColumnName("full_name").HasMaxLength(200);
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        });

        builder.Entity<Role>(entity =>
        {
            entity.ToTable("roles", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_roles])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.RoleCode).HasColumnName("role_code").HasMaxLength(60);
            entity.Property(x => x.RoleName).HasColumnName("role_name").HasMaxLength(120);
            entity.Property(x => x.Description).HasColumnName("description").HasMaxLength(500);
            entity.Property(x => x.IsSystemRole).HasColumnName("is_system_role");
            entity.Property(x => x.IsCrossCompany).HasColumnName("is_cross_company");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        });

        builder.Entity<UserRole>(entity =>
        {
            entity.ToTable("user_roles", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_user_roles])")
                .ValueGeneratedOnAdd();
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
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_password_reset_tokens])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.UserId).HasColumnName("user_id");
            entity.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(64);
            entity.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            entity.Property(x => x.UsedAt).HasColumnName("used_at");
            entity
                .Property(x => x.RequestedIpAddress)
                .HasColumnName("requested_ip_address")
                .HasMaxLength(45);
            entity.Property(x => x.RevokedAt).HasColumnName("revoked_at");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity
                .HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReferenceType>(entity =>
        {
            entity.ToTable("reference_types", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_reference_types])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.TypeCode).HasColumnName("type_code").HasMaxLength(80);
        });

        builder.Entity<ReferenceValue>(entity =>
        {
            entity.ToTable("reference_values", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_reference_values])")
                .ValueGeneratedOnAdd();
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
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_companies])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyCode).HasColumnName("company_code").HasMaxLength(50);
            entity.Property(x => x.CompanyName).HasColumnName("company_name").HasMaxLength(200);
            entity
                .Property(x => x.RegistrationNumber)
                .HasColumnName("registration_no")
                .HasMaxLength(100);
            entity.Property(x => x.CompanyType).HasColumnName("company_type").HasMaxLength(100);
            entity.Property(x => x.Address).HasColumnName("address").HasMaxLength(500);
            entity.Property(x => x.Country).HasColumnName("country").HasMaxLength(100);
            entity.Property(x => x.State).HasColumnName("state").HasMaxLength(100);
            entity.Property(x => x.Phone).HasColumnName("phone").HasMaxLength(50);
            entity.Property(x => x.Email).HasColumnName("email").HasMaxLength(320);
            entity.Property(x => x.Website).HasColumnName("website").HasMaxLength(500);
            entity.Property(x => x.LogoUrl).HasColumnName("logo_url").HasMaxLength(500);
            entity
                .Property(x => x.DefaultCurrencyCode)
                .HasColumnName("default_currency_code")
                .HasMaxLength(3)
                .IsFixedLength();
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
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_branches])")
                .ValueGeneratedOnAdd();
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
            entity
                .HasOne(x => x.Company)
                .WithMany()
                .HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.SiteManager)
                .WithMany()
                .HasForeignKey(x => x.SiteManagerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder
            .Entity<LeaveApplication>()
            .Property(e => e.SubmittedAt)
            .HasDefaultValueSql("GETDATE()");

        builder.Entity<EmployeeOvertimePay>(entity =>
        {
            entity.ToTable("EmployeeOvertimePay", "dbo");

            entity.HasKey(x => x.EmployeeOvertimeID);

            entity
                .Property(x => x.EmployeeOvertimeID)
                .HasColumnName("employee_overtime_id")
                .ValueGeneratedOnAdd();

            entity.Property(x => x.EmployeeID).HasColumnName("employee_id").IsRequired();

            entity.Property(x => x.PayrollRunID).HasColumnName("payroll_run_id");

            entity.Property(x => x.OvertimeDate).HasColumnName("overtime_date").IsRequired();

            entity
                .Property(x => x.OvertimeType)
                .HasColumnName("overtime_type")
                .HasMaxLength(30)
                .IsRequired();

            entity.Property(x => x.Hours).HasColumnName("hours").HasPrecision(10, 2).IsRequired();

            entity
                .Property(x => x.RateMultiplier)
                .HasColumnName("rate_multiplier")
                .HasPrecision(5, 2)
                .IsRequired();

            entity
                .Property(x => x.HourlyRate)
                .HasColumnName("hourly_rate")
                .HasPrecision(18, 2)
                .IsRequired();

            entity.Property(x => x.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();

            entity.Property(x => x.Status).HasColumnName("status").HasMaxLength(30).IsRequired();

            entity.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(500);

            entity.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();

            entity.Property(x => x.CreatedBy).HasColumnName("created_by").HasMaxLength(200);

            entity.Property(x => x.ApprovedAt).HasColumnName("approved_at");

            entity.Property(x => x.ApprovedBy).HasColumnName("approved_by").HasMaxLength(200);

            // Employee → Overtime Claims
            entity
                .HasOne(x => x.Employee)
                .WithMany()
                .HasForeignKey(x => x.EmployeeID)
                .OnDelete(DeleteBehavior.Restrict);

            // PayrollRun → Overtime Claims
            entity
                .HasOne(x => x.PayrollRun)
                .WithMany()
                .HasForeignKey(x => x.PayrollRunID)
                .OnDelete(DeleteBehavior.SetNull);

            // Useful indexes
            entity.HasIndex(x => new { x.EmployeeID, x.OvertimeDate });

            entity.HasIndex(x => x.PayrollRunID);

            entity.HasIndex(x => x.Status);
        });
    }
}
