using HQHRMS.Models;
using HQHRMS.Models.Setup;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Data;

public class HrmsDbContext : IdentityDbContext<ApplicationUser>
{
    public HrmsDbContext(DbContextOptions<HrmsDbContext> options) : base(options) { }

    // Existing DbSets
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<RoleRecord> RolesCatalog => Set<RoleRecord>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<UserAccount> UserAccounts => Set<UserAccount>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<SiteKpiSnapshot> SiteKpiSnapshots => Set<SiteKpiSnapshot>();
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<LeaveBalance> LeaveBalances => Set<LeaveBalance>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<LeaveApplication> LeaveApplications => Set<LeaveApplication>();
    public DbSet<PayrollRun> PayrollRuns => Set<PayrollRun>();
    public DbSet<Payslip> Payslips => Set<Payslip>();
    public DbSet<PayrollItem> PayrollItems => Set<PayrollItem>();
    public DbSet<PayrollSetup> PayrollSetup => Set<PayrollSetup>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<CourseEnrollment> CourseEnrollments => Set<CourseEnrollment>();
    public DbSet<CourseModule> CourseModules => Set<CourseModule>();
    public DbSet<CourseContentBlock> CourseContentBlocks => Set<CourseContentBlock>();
    public DbSet<CourseQuiz> CourseQuizzes => Set<CourseQuiz>();
    public DbSet<QuizQuestion> QuizQuestions => Set<QuizQuestion>();
    public DbSet<QuizOption> QuizOptions => Set<QuizOption>();
    public DbSet<Certificate> Certificates => Set<Certificate>();
    public DbSet<AppraisalCycle> AppraisalCycles => Set<AppraisalCycle>();
    public DbSet<Appraisal> Appraisals => Set<Appraisal>();
    public DbSet<StaffScorecard> StaffScorecards => Set<StaffScorecard>();
    public DbSet<AppraisalReviewer> AppraisalReviewers => Set<AppraisalReviewer>();
    public DbSet<AppraisalReminder> AppraisalReminders => Set<AppraisalReminder>();
    public DbSet<KpiMetric> KpiMetrics => Set<KpiMetric>();
    public DbSet<JobOpening> JobOpenings => Set<JobOpening>();
    public DbSet<Candidate> Candidates => Set<Candidate>();
    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();
    public DbSet<ResidentRequest> ResidentRequests => Set<ResidentRequest>();
    public DbSet<TrainingRecommendation> TrainingRecommendations => Set<TrainingRecommendation>();
    public DbSet<CorporateKpi> CorporateKpis => Set<CorporateKpi>();
    public DbSet<SiteOperationalKpi> SiteOperationalKpis => Set<SiteOperationalKpi>();

    // Setup & Holiday / Leave Policy DbSets
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<PublicHoliday> PublicHolidays => Set<PublicHoliday>();
    public DbSet<LeavePolicyRule> LeavePolicyRules => Set<LeavePolicyRule>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<RoleRecord>().ToTable("Roles");
        builder.Entity<Employee>()
            .HasOne(e => e.Manager)
            .WithMany()
            .HasForeignKey(e => e.ManagerID)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Employee>()
            .HasOne(e => e.Site)
            .WithMany(s => s.Employees)
            .HasForeignKey(e => e.SiteId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Appraisal>()
            .HasOne(a => a.Employee)
            .WithMany(e => e.Appraisals)
            .HasForeignKey(a => a.EmployeeID)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Appraisal>()
            .HasOne(a => a.Cycle)
            .WithMany(c => c.Appraisals)
            .HasForeignKey(a => a.CycleID)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<StaffScorecard>()
            .HasOne(s => s.Employee)
            .WithMany(e => e.Scorecards)
            .HasForeignKey(s => s.EmployeeID)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<StaffScorecard>()
            .HasOne(s => s.Cycle)
            .WithMany(c => c.Scorecards)
            .HasForeignKey(s => s.CycleID)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<AppraisalReviewer>()
            .HasOne(r => r.Appraisal)
            .WithMany(a => a.Reviewers)
            .HasForeignKey(r => r.AppraisalId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<AppraisalReviewer>()
            .HasOne(r => r.Employee)
            .WithMany(e => e.ReviewerAssignments)
            .HasForeignKey(r => r.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<AppraisalReviewer>()
            .HasIndex(r => new { r.AppraisalId, r.EmployeeId, r.ReviewerType })
            .IsUnique();
        builder.Entity<KpiMetric>()
            .HasOne(m => m.Appraisal)
            .WithMany(a => a.Metrics)
            .HasForeignKey(m => m.AppraisalID)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<KpiMetric>()
            .HasOne(m => m.StaffScorecard)
            .WithMany(s => s.Metrics)
            .HasForeignKey(m => m.StaffScorecardID)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<SiteKpiSnapshot>()
            .HasOne(s => s.Site)
            .WithMany(s => s.Snapshots)
            .HasForeignKey(s => s.SiteId);

        builder.Entity<JobOpening>().ToTable("JobOpenings");
        builder.Entity<Candidate>().ToTable("Candidates");
        builder.Entity<WorkOrder>().ToTable("WorkOrders");
        builder.Entity<ResidentRequest>().ToTable("ResidentRequests");
        builder.Entity<TrainingRecommendation>().ToTable("TrainingRecommendations");
        builder.Entity<CorporateKpi>().ToTable("CorporateKpis");
        builder.Entity<SiteOperationalKpi>().ToTable("SiteOperationalKpis");
        builder.Entity<SiteOperationalKpi>()
            .HasOne(k => k.Site)
            .WithMany()
            .HasForeignKey(k => k.SiteId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<LeaveApplication>(entity =>
        {
            entity.HasIndex(x => x.UserId);
            entity.HasIndex(x => x.ApproverUserId);
            entity.Property(x => x.Days).HasPrecision(18, 2);
        });
        builder.Entity<LeaveBalance>(entity =>
        {
            entity.Property(x => x.TotalDays).HasPrecision(18, 2);
            entity.Property(x => x.UsedDays).HasPrecision(18, 2);
        });
        builder.Entity<PayrollRun>(entity =>
        {
            entity.HasMany(x => x.PayrollItems)
                .WithOne()
                .HasForeignKey(x => x.PayrollRunId)
                .HasPrincipalKey(x => x.PayrollRunID)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Course>(entity =>
        {
            entity.Property(c => c.ThumbnailUrl).HasMaxLength(500);
            entity.HasMany(c => c.Modules).WithOne(m => m.Course!)
                .HasForeignKey(m => m.CourseID).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(c => c.Quiz).WithOne(q => q.Course!)
                .HasForeignKey<CourseQuiz>(q => q.CourseID).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<CourseModule>(entity =>
        {
            entity.ToTable("CourseModules");
            entity.HasMany(m => m.Blocks).WithOne(b => b.Module!)
                .HasForeignKey(b => b.ModuleID).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<CourseContentBlock>(entity =>
        {
            entity.ToTable("CourseContentBlocks");
            entity.Property(b => b.Type).HasConversion<string>().HasMaxLength(20);
        });
        builder.Entity<CourseQuiz>(entity =>
        {
            entity.ToTable("CourseQuizzes");
            entity.HasMany(q => q.Questions).WithOne(question => question.Quiz!)
                .HasForeignKey(question => question.QuizID).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<QuizQuestion>(entity =>
        {
            entity.ToTable("QuizQuestions");
            entity.HasMany(q => q.Options).WithOne(option => option.Question!)
                .HasForeignKey(option => option.QuestionID).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<QuizOption>().ToTable("QuizOptions");
        builder.Entity<CourseEnrollment>(entity =>
        {
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.CompletedItemsCsv).HasMaxLength(2000).HasDefaultValue(string.Empty);
            entity.HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<Certificate>(entity =>
        {
            entity.ToTable("Certificates");
            entity.HasIndex(c => c.CertificateCode).IsUnique();
            entity.HasIndex(c => c.EnrollmentID).IsUnique();
            entity.HasOne(c => c.Enrollment).WithMany().HasForeignKey(c => c.EnrollmentID)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Public Holidays Mapping
        builder.Entity<PublicHoliday>(entity =>
        {
            entity.ToTable("PublicHolidays");
            entity.HasOne(p => p.Company)
                .WithMany()
                .HasForeignKey(p => p.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Leave Policy Rules Mapping
        builder.Entity<LeavePolicyRule>(entity =>
        {
            entity.ToTable("LeavePolicyRules");
            entity.Property(r => r.AnnualEntitlementDays).HasPrecision(5, 1);
            entity.Property(r => r.MaxCarryForwardDays).HasPrecision(5, 1);
            entity.HasOne(r => r.Company)
                .WithMany()
                .HasForeignKey(r => r.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}