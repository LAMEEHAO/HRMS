using System.ComponentModel.DataAnnotations.Schema;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static HrmsLogin.Models.AccDocumentHistory;

namespace HrmsLogin.Data;

public sealed partial class HrmsDbContext(
    DbContextOptions<HrmsDbContext> options,
    Microsoft.Extensions.Options.IOptions<HrmsLogin.Options.NotificationOptions>? notificationOptions =
        null,
    Microsoft.Extensions.Options.IOptions<HrmsLogin.Options.CompanyAuthorizationOptions>? companyAuthorization =
        null,
    Microsoft.AspNetCore.Http.IHttpContextAccessor? httpContextAccessor = null,
    HrmsLogin.Services.PayslipAmountEncryption? payslipEncryption = null
) : DbContext(options)
{
    public DbSet<NotificationEvent> NotificationEvents => Set<NotificationEvent>();
    public DbSet<NotificationRecipient> NotificationRecipients => Set<NotificationRecipient>();
    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();
    public DbSet<NotificationDelivery> NotificationDeliveries => Set<NotificationDelivery>();

    //Login, Employee, Roles
    public DbSet<UserAccount> Users => Set<UserAccount>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeePersonalProfile> EmployeePersonalProfiles =>
        Set<EmployeePersonalProfile>();
    public DbSet<EmployeeContactDetail> EmployeeContactDetails => Set<EmployeeContactDetail>();
    public DbSet<EmployeeEmergencyContact> EmployeeEmergencyContacts =>
        Set<EmployeeEmergencyContact>();
    public DbSet<EmployeeDependent> EmployeeDependents => Set<EmployeeDependent>();
    public DbSet<EmployeeBankAccount> EmployeeBankAccounts => Set<EmployeeBankAccount>();
    public DbSet<EmployeeStatutoryProfile> EmployeeStatutoryProfiles =>
        Set<EmployeeStatutoryProfile>();
    public DbSet<EmployeeDocument> EmployeeDocuments => Set<EmployeeDocument>();
    public DbSet<EmployeeLanguage> EmployeeLanguages => Set<EmployeeLanguage>();
    public DbSet<EmployeeProfessionalMembership> EmployeeProfessionalMemberships =>
        Set<EmployeeProfessionalMembership>();
    public DbSet<EmployeeConflictOfInterest> EmployeeConflictsOfInterest =>
        Set<EmployeeConflictOfInterest>();
    public DbSet<ScheduledEmployeeAssignment> ScheduledEmployeeAssignments =>
        Set<ScheduledEmployeeAssignment>();

    public DbSet<EmployeeAssignmentHistory> EmployeeAssignmentHistories =>
        Set<EmployeeAssignmentHistory>();
    public DbSet<EmployeeChangeHistory> EmployeeChangeHistories => Set<EmployeeChangeHistory>();
    public DbSet<EmployeeExit> EmployeeExits => Set<EmployeeExit>();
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
    public DbSet<ModuleAction> ModuleActions => Set<ModuleAction>();
    public DbSet<RoleModuleActionPermission> RoleModuleActionPermissions =>
        Set<RoleModuleActionPermission>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<UserCompanyAccess> UserCompanyAccesses => Set<UserCompanyAccess>();
    public DbSet<FormSubmissionToken> FormSubmissionTokens => Set<FormSubmissionToken>();
    public DbSet<CompanyCareerSettings> CompanyCareerSettings => Set<CompanyCareerSettings>();
    public DbSet<InterviewApprovalRule> InterviewApprovalRules => Set<InterviewApprovalRule>();
    public DbSet<RecruitmentRestrictedRole> RecruitmentRestrictedRoles =>
        Set<RecruitmentRestrictedRole>();

    // e-Leave
    public DbSet<LeaveApplication> LeaveApplications => Set<LeaveApplication>();
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<LeaveBalance> LeaveBalances => Set<LeaveBalance>();
    public DbSet<PublicHoliday> PublicHolidays => Set<PublicHoliday>();
    public DbSet<CompanyWorkingDay> CompanyWorkingDays => Set<CompanyWorkingDay>();
    public DbSet<LeaveEntitlementRule> LeaveEntitlementRules => Set<LeaveEntitlementRule>();
    public DbSet<LeaveApprovalBalanceSnapshot> LeaveApprovalBalanceSnapshots => Set<LeaveApprovalBalanceSnapshot>();

    //Payroll
    public DbSet<PayrollRun> PayrollRuns => Set<PayrollRun>();
    public DbSet<PayrollItem> PayrollItems => Set<PayrollItem>();
    public DbSet<Payslip> Payslips => Set<Payslip>();
    public DbSet<PayrollSetup> PayrollSetup => Set<PayrollSetup>();
    public DbSet<PcbTaxBracket> PcbTaxBrackets { get; set; }
    public DbSet<EmployeePcbProfile> EmployeePcbProfiles { get; set; }
    public DbSet<EmployeePcbHistory> EmployeePcbHistories { get; set; }
    public DbSet<PcbTaxRelief> PcbTaxReliefs { get; set; }
    public DbSet<EmployeePcbReliefClaim> EmployeePcbReliefClaims { get; set; } = null!;
    public DbSet<PayrollAuditLog> PayrollAuditLogs => Set<PayrollAuditLog>();
    public DbSet<EmployeeAllowance> EmployeeAllowance { get; set; }
    public DbSet<EmployeeDeduction> EmployeeDeduction { get; set; }
    public DbSet<EmployeeOvertimePay> EmployeeOvertimePay => Set<EmployeeOvertimePay>();
    public DbSet<InterviewerAvailability> InterviewerAvailabilities =>
        Set<InterviewerAvailability>();
    public DbSet<EmployeeBonus> EmployeeBonuses => Set<EmployeeBonus>();
    public DbSet<PayrollErrorReport> PayrollErrorReports { get; set; } = null!;
    public DbSet<PayrollCarryOverItem> PayrollCarryOverItems { get; set; } = null!;
    public DbSet<ClaimApplication> ClaimApplications { get; set; } = null!;
    public DbSet<ClaimAttachment> ClaimAttachments => Set<ClaimAttachment>();
    public DbSet<CompanyShift> CompanyShifts { get; set; } = null!;
    public DbSet<DepartmentShift> DepartmentShifts => Set<DepartmentShift>();
    public DbSet<DepartmentShiftDay> DepartmentShiftDays => Set<DepartmentShiftDay>();
    public DbSet<DepartmentShiftDepartment> DepartmentShiftDepartments =>
        Set<DepartmentShiftDepartment>();
    public DbSet<DepartmentShiftEmployee> DepartmentShiftEmployees =>
        Set<DepartmentShiftEmployee>();
    public DbSet<EmployeeEpfSetting> EmployeeEpfSettings { get; set; } = null!;
    public DbSet<EmployeeTabungHajiSetting> EmployeeTabungHajiSettings { get; set; } = null!;
    public DbSet<ApprovalFlow> ApprovalFlows => Set<ApprovalFlow>();
    public DbSet<ApprovalFlowLevel> ApprovalFlowLevels => Set<ApprovalFlowLevel>();
    public DbSet<ApprovalFlowRequest> ApprovalFlowRequests => Set<ApprovalFlowRequest>();
    public DbSet<ApprovalFlowRequestStep> ApprovalFlowRequestSteps =>
        Set<ApprovalFlowRequestStep>();
    public DbSet<GeneralPayrollItem> GeneralPayrollItems { get; set; } = null!;
    public DbSet<ContributionSchedule> ContributionSchedules => Set<ContributionSchedule>();
    public DbSet<ContributionScheduleBand> ContributionScheduleBands =>
        Set<ContributionScheduleBand>();
    public DbSet<ContributionScheduleFile> ContributionScheduleFiles =>
        Set<ContributionScheduleFile>();

    //Accounting
    public DbSet<AccContact> AccContacts { get; set; } = null!;
    public DbSet<AccDocument> AccDocuments { get; set; } = null!;
    public DbSet<AccDocumentLine> AccDocumentLines { get; set; } = null!;
    public DbSet<AccPayment> AccPayments { get; set; } = null!;
    public DbSet<AccDocumentHistory> AccDocumentHistory { get; set; } = null!;
    public DbSet<AccDocumentFile> AccDocumentFiles => Set<AccDocumentFile>();
    public DbSet<AccItem> AccItems => Set<AccItem>();
    public DbSet<AccStockMovement> AccStockMovements => Set<AccStockMovement>();
    public DbSet<AccStockDocument> AccStockDocuments => Set<AccStockDocument>();
    public DbSet<AccStockDocumentLine> AccStockDocumentLines => Set<AccStockDocumentLine>();
    public DbSet<AccSerial> AccSerials => Set<AccSerial>();

    // Learning (LMS)
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<CourseVersion> CourseVersions => Set<CourseVersion>();
    public DbSet<CourseAudienceCompany> CourseAudienceCompanies => Set<CourseAudienceCompany>();
    public DbSet<CourseAudienceDepartment> CourseAudienceDepartments =>
        Set<CourseAudienceDepartment>();
    public DbSet<CourseModule> CourseModules => Set<CourseModule>();
    public DbSet<CourseContentBlock> CourseContentBlocks => Set<CourseContentBlock>();
    public DbSet<CourseQuiz> CourseQuizzes => Set<CourseQuiz>();
    public DbSet<QuizQuestion> QuizQuestions => Set<QuizQuestion>();
    public DbSet<QuizOption> QuizOptions => Set<QuizOption>();
    public DbSet<CourseEnrollment> CourseEnrollments => Set<CourseEnrollment>();
    public DbSet<CourseCertificate> CourseCertificates => Set<CourseCertificate>();
    public DbSet<CourseTargetDepartment> CourseTargetDepartments => Set<CourseTargetDepartment>();
    public DbSet<CourseTargetEmployee> CourseTargetEmployees => Set<CourseTargetEmployee>();
    public DbSet<CourseVersionPreAssignment> CourseVersionPreAssignments =>
        Set<CourseVersionPreAssignment>();
    public DbSet<CourseEnrollmentProgress> CourseEnrollmentProgress =>
        Set<CourseEnrollmentProgress>();
    public DbSet<QuizAttempt> QuizAttempts => Set<QuizAttempt>();
    public DbSet<EmployeeSkill> EmployeeSkills => Set<EmployeeSkill>();
    public DbSet<LearningAsset> LearningAssets => Set<LearningAsset>();

    public DbSet<FiscalYearSetting> FiscalYearSettings => Set<FiscalYearSetting>();
    public DbSet<LeaveCarryForwardElection> LeaveCarryForwardElections =>
        Set<LeaveCarryForwardElection>();
    public DbSet<PcbTaxYear> PcbTaxYears { get; set; } = null!;
    public DbSet<ApprovalBackup> ApprovalBackups => Set<ApprovalBackup>();
    public DbSet<EpfSchedule> EpfSchedules => Set<EpfSchedule>();
    public DbSet<EpfScheduleBand> EpfScheduleBands => Set<EpfScheduleBand>();
    public DbSet<EpfScheduleFile> EpfScheduleFiles => Set<EpfScheduleFile>();
    public DbSet<EaStatement> EaStatements => Set<EaStatement>();
    public DbSet<EaStatementAudit> EaStatementAudits => Set<EaStatementAudit>();
    public DbSet<EaEmployerSettings> EaEmployerSettings => Set<EaEmployerSettings>();
    public DbSet<DashboardCarouselSlide> DashboardCarouselSlides => Set<DashboardCarouselSlide>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        payslipEncryption?.Configure(builder);
        builder.ConfigureAppraisals();
        builder.Entity<CommunicationTemplate>();
        builder
            .Entity<CommunicationAudience>()
            .HasMany(a => a.Departments)
            .WithOne()
            .HasForeignKey(d => new { d.ItemId, d.CompanyId })
            .OnDelete(DeleteBehavior.Cascade);
        builder
            .Entity<CommunicationItem>()
            .HasMany(i => i.IndividualRecipients)
            .WithOne()
            .HasForeignKey(r => r.ItemId)
            .OnDelete(DeleteBehavior.Cascade);
        builder
            .Entity<CommunicationItem>()
            .HasOne<CommunicationItem>()
            .WithMany()
            .HasForeignKey(i => i.CircularId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<CommunicationFile>()
            .HasOne<CommunicationItem>()
            .WithMany()
            .HasForeignKey(f => f.ItemId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<CommunicationRead>()
            .HasOne<CommunicationItem>()
            .WithMany()
            .HasForeignKey(r => r.ItemId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<CommunicationHistory>()
            .HasOne<CommunicationItem>()
            .WithMany()
            .HasForeignKey(h => h.ItemId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<CommunicationDelivery>()
            .HasOne<CommunicationItem>()
            .WithMany()
            .HasForeignKey(d => d.ItemId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<PayrollSetup>()
            .HasIndex(x => x.SettingsCompanyId)
            .IsUnique()
            .HasFilter(null);
        builder
            .Entity<PayrollSetup>()
            .HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.SettingsCompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<CompensationReview>()
            .HasIndex(x => new
            {
                x.CompanyId,
                x.EmployeeId,
                x.AppraisalId,
            })
            .IsUnique()
            .HasFilter("[ActiveEvidence]=1 AND [AppraisalId] IS NOT NULL");
        builder
            .Entity<CompensationReview>()
            .HasIndex(x => new
            {
                x.CompanyId,
                x.EmployeeId,
                x.CertificateId,
            })
            .IsUnique()
            .HasFilter("[ActiveEvidence]=1 AND [CertificateId] IS NOT NULL");
        builder.ConfigureEmployeeImports();
        builder.ConfigureAssets();
        builder.ConfigureEmailTemplates();
        builder.ConfigureProfileImages();
        builder.ConfigureNotifications();
        MapLifecycleEntity<RecruitmentStatusHistory>(builder, "application_status_history");
        MapLifecycleEntity<JobRequisition>(builder, "job_requisitions");
        MapLifecycleEntity<JobRequisitionApproval>(builder, "job_requisition_approvals");
        MapLifecycleEntity<RequisitionHrRule>(builder, "requisition_hr_rules");
        MapLifecycleEntity<RequisitionHrRoute>(builder, "requisition_hr_routes");
        MapLifecycleEntity<RequisitionHrEvent>(builder, "requisition_hr_events");
        MapLifecycleEntity<InterviewApprovalRule>(builder, "interview_approval_rules");
        builder.Entity<EpfSchedule>(e =>
        {
            e.ToTable("EpfSchedules");
            e.Property(x => x.PartCode).HasMaxLength(10).IsRequired();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.Property(x => x.UploadedBy).HasMaxLength(256);
            e.Property(x => x.VerifiedBy).HasMaxLength(256);
            e.HasIndex(x => new { x.PartCode, x.EffectiveFrom });
            e.HasMany(x => x.Bands)
                .WithOne(x => x.Schedule)
                .HasForeignKey(x => x.ScheduleId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Files)
                .WithOne(x => x.Schedule)
                .HasForeignKey(x => x.ScheduleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EpfScheduleBand>(e =>
        {
            e.ToTable("EpfScheduleBands");
            e.Property(x => x.LowerWage).HasColumnType("decimal(18,2)");
            e.Property(x => x.UpperWage).HasColumnType("decimal(18,2)");
            e.Property(x => x.EmployerAmount).HasColumnType("decimal(18,2)");
            e.Property(x => x.EmployeeAmount).HasColumnType("decimal(18,2)");
            e.Property(x => x.TotalAmount).HasColumnType("decimal(18,2)");
            e.HasIndex(x => new { x.ScheduleId, x.LowerWage });
        });

        builder.Entity<EpfScheduleFile>(e =>
        {
            e.ToTable("EpfScheduleFiles");
            e.Property(x => x.FileName).HasMaxLength(260);
            e.Property(x => x.StoredFileName).HasMaxLength(100);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.UploadedBy).HasMaxLength(256);
        });
        builder
            .Entity<InterviewApprovalRule>()
            .HasIndex(x => new { x.CompanyId, x.DepartmentId })
            .IsUnique()
            .HasFilter("[department_id] IS NOT NULL");
        builder
            .Entity<InterviewApprovalRule>()
            .HasIndex(x => x.CompanyId)
            .IsUnique()
            .HasFilter("[department_id] IS NULL");
        builder
            .Entity<InterviewApprovalRule>()
            .Property(x => x.IsActive)
            .HasColumnName("is_active");
        builder
            .Entity<InterviewApprovalRule>()
            .HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<InterviewApprovalRule>()
            .HasOne<Department>()
            .WithMany()
            .HasForeignKey(x => x.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<InterviewApprovalRule>()
            .HasOne<Role>()
            .WithMany()
            .HasForeignKey(x => x.RoleId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<InterviewApprovalRule>()
            .HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(x => x.ApproverUserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<InterviewApprovalRule>()
            .HasOne<UserAccount>()
            .WithMany()
            .HasForeignKey(x => x.AlternateUserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<RequisitionHrRule>()
            .HasIndex(x => new { x.CompanyId, x.DepartmentId })
            .IsUnique()
            .HasFilter("[department_id] IS NOT NULL");
        builder
            .Entity<RequisitionHrRule>()
            .HasIndex(x => x.CompanyId)
            .IsUnique()
            .HasFilter("[department_id] IS NULL");
        builder.Entity<RequisitionHrRoute>().HasIndex(x => x.RequisitionId).IsUnique();
        builder.Entity<RequisitionHrRule>().Property(x => x.IsActive).HasColumnName("is_active");
        builder
            .Entity<RequisitionHrRule>()
            .HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<RequisitionHrRule>()
            .HasOne<Department>()
            .WithMany()
            .HasForeignKey(x => x.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<RequisitionHrRule>()
            .HasOne<Role>()
            .WithMany()
            .HasForeignKey(x => x.Step1RoleId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<RequisitionHrRule>()
            .HasOne<Role>()
            .WithMany()
            .HasForeignKey(x => x.Step2RoleId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<RequisitionHrRoute>()
            .HasOne<JobRequisition>()
            .WithOne()
            .HasForeignKey<RequisitionHrRoute>(x => x.RequisitionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<RequisitionHrRoute>()
            .HasOne<Role>()
            .WithMany()
            .HasForeignKey(x => x.Step1RoleId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<RequisitionHrRoute>()
            .HasOne<Role>()
            .WithMany()
            .HasForeignKey(x => x.Step2RoleId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .Entity<RequisitionHrEvent>()
            .HasOne<JobRequisition>()
            .WithMany()
            .HasForeignKey(x => x.RequisitionId)
            .OnDelete(DeleteBehavior.Restrict);
        // Multi-level approval flows.
        builder.Entity<ApprovalFlow>(entity =>
        {
            entity
                .HasMany(x => x.Levels)
                .WithOne()
                .HasForeignKey(x => x.FlowId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasIndex(x => new
                {
                    x.CompanyId,
                    x.ProcessCode,
                    x.Name,
                })
                .IsUnique();
        });
        builder
            .Entity<ApprovalFlowLevel>()
            .HasIndex(x => new { x.FlowId, x.LevelOrder })
            .IsUnique();
        builder.Entity<ApprovalFlowRequest>(entity =>
        {
            entity
                .HasMany(x => x.Steps)
                .WithOne()
                .HasForeignKey(x => x.RequestId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasIndex(x => new
                {
                    x.CompanyId,
                    x.ProcessCode,
                    x.EntityId,
                })
                .IsUnique();
            entity.HasIndex(x => new { x.CompanyId, x.Status });
        });
        builder
            .Entity<LeaveBalance>()
            .HasIndex(b => new
            {
                b.EmployeeID,
                b.LeaveTypeID,
                b.Year,
            })
            .IsUnique();
        builder.Entity<LeaveApplication>().Property(x => x.Status).IsConcurrencyToken();
        builder.Entity<LeaveBalance>().Property(x => x.UsedDays).IsConcurrencyToken();
        builder.Entity<LeaveBalance>().Property(x => x.TotalDays).IsConcurrencyToken();
        builder.Entity<ClaimApplication>().Property(x => x.Status).IsConcurrencyToken();
        builder
            .Entity<PayrollCarryOverItem>()
            .HasIndex(x => x.ClaimId)
            .IsUnique()
            .HasFilter("[ClaimId] IS NOT NULL")
            .HasDatabaseName("UX_PayrollCarryOverItems_ClaimId");
        builder.Entity<ApprovalFlowRequestStep>().Property(x => x.Status).IsConcurrencyToken();
        builder.Entity<ApprovalFlowRequestStep>(entity =>
        {
            entity.HasIndex(x => new { x.RequestId, x.LevelOrder }).IsUnique();
            entity.HasIndex(x => new { x.AssignedUserId, x.Status });
        });
        builder.Entity<RequisitionVacancyDraft>(b =>
        {
            b.ToTable("requisition_vacancy_drafts", "dbo");
            b.HasKey(x => x.RequisitionId);
            b.Property(x => x.RequisitionId).HasColumnName("requisition_id").ValueGeneratedNever();
            b.Property(x => x.CompanyId).HasColumnName("company_id");
            b.Property(x => x.CreatedBy).HasColumnName("created_by");
            b.Property(x => x.CreationKey).HasColumnName("creation_key");
            b.Property(x => x.DetailsCiphertext).HasColumnName("details_ciphertext");
            b.Property(x => x.SalaryCompletedBy).HasColumnName("salary_completed_by");
            b.Property(x => x.SalaryCompletedAt).HasColumnName("salary_completed_at");
            b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            b.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            b.HasIndex(x => new
                {
                    x.CompanyId,
                    x.CreatedBy,
                    x.CreationKey,
                })
                .IsUnique()
                .HasDatabaseName("UX_requisition_vacancy_creation");
            b.HasOne<JobRequisition>()
                .WithOne()
                .HasForeignKey<RequisitionVacancyDraft>(x => x.RequisitionId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        MapLifecycleEntity<JobPosting>(builder, "job_postings");
        MapLifecycleEntity<InterviewFeedback>(builder, "interview_feedback");
        MapLifecycleEntity<ApplicationDecision>(builder, "application_decisions");
        MapLifecycleEntity<ApplicationInvitation>(builder, "application_invitations");
        MapLifecycleEntity<RecruitmentEmail>(builder, "email_outbox");
        MapLifecycleEntity<ApplicationInterviewer>(builder, "application_interviewers");
        builder.Entity<ApplicationInterviewer>().HasQueryFilter(p => p.DeletedAt == null);
        MapLifecycleEntity<ApplicantDocument>(builder, "applicant_documents");
        MapLifecycleEntity<JobVacancy>(builder, "job_vacancies");
        builder
            .Entity<JobVacancy>()
            .HasIndex(x => new { x.CompanyId, x.PublicSlug })
            .IsUnique()
            .HasFilter("[deleted_at] IS NULL AND [public_slug] IS NOT NULL");
        MapLifecycleEntity<CompanyCareerSettings>(builder, "company_career_settings");
        builder
            .Entity<CompanyCareerSettings>()
            .HasIndex(x => x.CompanyId)
            .IsUnique()
            .HasFilter("[deleted_at] IS NULL");
        builder
            .Entity<CompanyCareerSettings>()
            .HasIndex(x => x.PublicSlug)
            .IsUnique()
            .HasFilter("[deleted_at] IS NULL");
        builder
            .Entity<CompanyCareerSettings>()
            .HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        MapLifecycleEntity<JobApplication>(builder, "job_applications");
        MapLifecycleEntity<ApplicationScreeningAssessment>(
            builder,
            "application_screening_assessments"
        );
        MapLifecycleEntity<ApplicantFillUpForm>(builder, "applicant_fill_up_forms");
        MapLifecycleEntity<ApplicantFillUpSubmission>(builder, "applicant_fill_up_submissions");
        MapLifecycleEntity<ApplicantEmergencyContact>(builder, "applicant_emergency_contacts");
        MapLifecycleEntity<ApplicantDependent>(builder, "applicant_dependents");
        MapLifecycleEntity<JobOffer>(builder, "job_offers");
        builder
            .Entity<JobOffer>()
            .Property(x => x.OfferPdfChecksum)
            .HasMaxLength(64)
            .IsUnicode(false);
        builder
            .Entity<JobOffer>()
            .Property(x => x.SignedOfferPdfChecksum)
            .HasMaxLength(64)
            .IsUnicode(false);
        MapLifecycleEntity<ApprovalWorkflowDefinition>(builder, "approval_workflow_definitions");
        builder.Entity<ApprovalWorkflowDefinition>().Property(x => x.ProcessCode).HasMaxLength(60);
        MapLifecycleEntity<ApprovalWorkflowStep>(builder, "approval_workflow_steps");
        MapLifecycleEntity<ApprovalRequest>(builder, "approval_requests");
        MapLifecycleEntity<ApprovalTask>(builder, "approval_tasks");
        MapLifecycleEntity<JobOfferDocumentVersion>(builder, "job_offer_document_versions");
        builder
            .Entity<JobOfferDocumentVersion>()
            .Property(x => x.OfferPdfChecksum)
            .HasMaxLength(64)
            .IsUnicode(false);
        builder
            .Entity<JobOfferDocumentVersion>()
            .Property(x => x.SignedOfferPdfChecksum)
            .HasMaxLength(64)
            .IsUnicode(false);
        MapLifecycleEntity<CompanyOfferLetterTemplate>(builder, "company_offer_letter_templates");
        builder.Entity<CompanyOfferLetterTemplate>(b =>
        {
            b.Property(x => x.Title).HasMaxLength(200);
            b.Property(x => x.EmploymentTypeLabel).HasMaxLength(100);
            b.Property(x => x.Description).HasMaxLength(1000);
            b.Property(x => x.VersionLabel).HasMaxLength(50);
            b.Property(x => x.FileObjectKey).HasMaxLength(100);
            b.Property(x => x.FileName).HasMaxLength(255);
            b.Property(x => x.ContentType).HasMaxLength(100);
            b.Property(x => x.Checksum).HasMaxLength(64).IsUnicode(false);
            b.HasIndex(x => new
                {
                    x.CompanyId,
                    x.IsActive,
                    x.DeletedAt,
                })
                .HasDatabaseName("IX_company_offer_letter_templates_company");
        });
        MapLifecycleEntity<ApplicantPersonalDetail>(builder, "applicant_personal_details");
        builder.Entity<ApplicantPersonalDetail>(entity =>
        {
            entity.Property(x => x.NricOrPassportBlindIndex).HasMaxLength(64);
            entity.Property(x => x.PassportNoBlindIndex).HasMaxLength(64);
        });
        MapLifecycleEntity<ApplicantStatutoryInfo>(builder, "applicant_statutory_info");
        MapLifecycleEntity<ApplicantDeclaration>(builder, "applicant_declarations");
        MapLifecycleEntity<ApplicantEducation>(builder, "applicant_education");
        MapLifecycleEntity<ApplicantEmploymentHistory>(builder, "applicant_employment_history");
        MapLifecycleEntity<ApplicantReference>(builder, "applicant_references");
        MapLifecycleEntity<ApplicationInterview>(builder, "application_interviews");
        MapLifecycleEntity<InterviewScorecardTemplate>(builder, "interview_scorecard_templates");
        MapLifecycleEntity<InterviewFeedbackRevision>(builder, "interview_feedback_revisions");
        MapLifecycleEntity<InterviewEvent>(builder, "interview_events");
        MapLifecycleEntity<InterviewerAvailability>(builder, "interviewer_availabilities");
        builder.ConfigureInterviews();
        builder.ConfigureRecruitmentArchive();
        MapLifecycleEntity<EmployeeEducation>(builder, "employee_education");
        MapLifecycleEntity<EmployeeEmploymentHistory>(builder, "employee_employment_history");
        MapLifecycleEntity<EmployeeLanguage>(builder, "employee_languages");
        MapLifecycleEntity<EmployeeProfessionalMembership>(
            builder,
            "employee_professional_memberships"
        );
        MapLifecycleEntity<EmployeeConflictOfInterest>(builder, "employee_conflicts_of_interest");
        MapLifecycleEntity<EmployeeSalaryHistory>(builder, "employee_salary_history");
        MapLifecycleEntity<EmployeeChangeHistory>(builder, "employee_change_history");
        MapLifecycleEntity<EmployeeExit>(builder, "employee_exits");

        MapLifecycleEntity<Course>(builder, "courses");
        MapLifecycleEntity<CourseVersion>(builder, "course_versions");
        MapLifecycleEntity<CourseAudienceCompany>(builder, "course_audience_companies");
        MapLifecycleEntity<CourseAudienceDepartment>(builder, "course_audience_departments");
        MapLifecycleEntity<CourseModule>(builder, "course_modules");
        MapLifecycleEntity<CourseContentBlock>(builder, "course_content_blocks");
        MapLifecycleEntity<CourseQuiz>(builder, "course_quizzes");
        MapLifecycleEntity<QuizQuestion>(builder, "quiz_questions");
        MapLifecycleEntity<QuizOption>(builder, "quiz_options");
        MapLifecycleEntity<CourseEnrollment>(builder, "course_enrollments");
        MapLifecycleEntity<CourseCertificate>(builder, "course_certificates");
        MapLifecycleEntity<CourseTargetDepartment>(builder, "course_target_departments");
        MapLifecycleEntity<CourseTargetEmployee>(builder, "course_target_employees");
        MapLifecycleEntity<CourseVersionPreAssignment>(builder, "course_version_pre_assignments");
        MapLifecycleEntity<CourseEnrollmentProgress>(builder, "course_enrollment_progress");
        MapLifecycleEntity<QuizAttempt>(builder, "quiz_attempts");
        MapLifecycleEntity<EmployeeSkill>(builder, "employee_skills");

        builder.Entity<LearningAsset>(entity =>
        {
            entity.ToTable(
                "learning_assets",
                "dbo",
                t =>
                {
                    t.HasCheckConstraint(
                        "CK_learning_assets_folder",
                        "[folder] IN (N'images', N'thumbnails', N'pdf', N'slides')"
                    );
                    t.HasCheckConstraint(
                        "CK_learning_assets_size",
                        "[size_bytes] BETWEEN 1 AND 26214400 AND DATALENGTH([content]) = [size_bytes]"
                    );
                }
            );
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Id).HasColumnName("id");
            entity.Property(a => a.Url).HasColumnName("url").HasMaxLength(500).IsRequired();
            entity.Property(a => a.Folder).HasColumnName("folder").HasMaxLength(30).IsRequired();
            entity
                .Property(a => a.StoredName)
                .HasColumnName("stored_name")
                .HasMaxLength(260)
                .IsRequired();
            entity
                .Property(a => a.ContentType)
                .HasColumnName("content_type")
                .HasMaxLength(100)
                .IsRequired();
            entity.Property(a => a.SizeBytes).HasColumnName("size_bytes").IsRequired();
            entity
                .Property(a => a.Content)
                .HasColumnName("content")
                .HasColumnType("varbinary(max)")
                .IsRequired();
            entity.Property(a => a.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.HasIndex(a => a.Url).IsUnique().HasDatabaseName("UQ_learning_assets_url");
            entity
                .HasIndex(a => new { a.Folder, a.CreatedAt })
                .HasDatabaseName("IX_learning_assets_folder_created");
        });

        builder.Entity<EmployeeSkill>(entity =>
        {
            entity
                .HasOne(s => s.Company)
                .WithMany()
                .HasForeignKey(s => s.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(s => s.Employee)
                .WithMany()
                .HasForeignKey(s => s.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(s => s.Course)
                .WithMany(c => c.AwardedSkills)
                .HasForeignKey(s => s.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(s => s.Enrollment)
                .WithMany(e => e.EarnedSkills)
                .HasForeignKey(s => s.EnrollmentId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasIndex(s => new
            {
                s.EmployeeId,
                s.CourseId,
                s.SkillName,
            });
        });

        builder.Entity<Course>(entity =>
        {
            entity
                .HasMany(c => c.Versions)
                .WithOne(v => v.Course)
                .HasForeignKey(v => v.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasMany(c => c.AudienceCompanies)
                .WithOne(ac => ac.Course)
                .HasForeignKey(ac => ac.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasMany(c => c.AudienceDepartments)
                .WithOne(ad => ad.Course)
                .HasForeignKey(ad => ad.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(c => c.CopiedFromCourse)
                .WithMany()
                .HasForeignKey(c => c.CopiedFromCourseId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasMany(c => c.Modules)
                .WithOne(m => m.Course)
                .HasForeignKey(m => m.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasMany(c => c.Quizzes)
                .WithOne(q => q.Course)
                .HasForeignKey(q => q.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasMany(c => c.Enrollments)
                .WithOne(e => e.Course)
                .HasForeignKey(e => e.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasMany(c => c.TargetDepartments)
                .WithOne(td => td.Course)
                .HasForeignKey(td => td.CourseId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasMany(c => c.TargetEmployees)
                .WithOne(te => te.Course)
                .HasForeignKey(te => te.CourseId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasOne(c => c.Company)
                .WithMany()
                .HasForeignKey(c => c.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<CourseVersion>(entity =>
        {
            entity
                .HasMany(v => v.Modules)
                .WithOne(m => m.Version)
                .HasForeignKey(m => m.CourseVersionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(v => v.Quiz)
                .WithOne(q => q.Version)
                .HasForeignKey<CourseQuiz>(q => q.CourseVersionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasMany(v => v.Enrollments)
                .WithOne(e => e.Version)
                .HasForeignKey(e => e.CourseVersionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(v => v.CreatedByUser)
                .WithMany()
                .HasForeignKey(v => v.CreatedBy)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(v => v.SubmittedByUser)
                .WithMany()
                .HasForeignKey(v => v.SubmittedBy)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(v => v.PublishedByUser)
                .WithMany()
                .HasForeignKey(v => v.PublishedBy)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(v => v.RetiredByUser)
                .WithMany()
                .HasForeignKey(v => v.RetiredBy)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<CourseAudienceCompany>(entity =>
        {
            entity
                .HasOne(ac => ac.Company)
                .WithMany()
                .HasForeignKey(ac => ac.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<CourseAudienceDepartment>(entity =>
        {
            entity
                .HasOne(ad => ad.Company)
                .WithMany()
                .HasForeignKey(ad => ad.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(ad => ad.Department)
                .WithMany()
                .HasForeignKey(ad => ad.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<CourseModule>(entity =>
        {
            entity
                .HasMany(m => m.Blocks)
                .WithOne(b => b.Module)
                .HasForeignKey(b => b.ModuleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<CourseQuiz>(entity =>
        {
            entity
                .HasOne(q => q.Course)
                .WithMany(c => c.Quizzes)
                .HasForeignKey(q => q.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(q => q.Version)
                .WithOne(v => v.Quiz)
                .HasForeignKey<CourseQuiz>(q => q.CourseVersionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasMany(q => q.Questions)
                .WithOne(x => x.Quiz)
                .HasForeignKey(x => x.QuizId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasMany(q => q.Attempts)
                .WithOne(a => a.Quiz)
                .HasForeignKey(a => a.QuizId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasIndex(q => q.CourseVersionId)
                .IsUnique()
                .HasFilter("[course_version_id] IS NOT NULL AND [deleted_at] IS NULL");
            entity
                .HasIndex(q => q.CourseId)
                .IsUnique()
                .HasFilter("[course_version_id] IS NULL AND [deleted_at] IS NULL");
        });

        builder.Entity<QuizQuestion>(entity =>
        {
            entity
                .HasMany(q => q.Options)
                .WithOne(o => o.Question)
                .HasForeignKey(o => o.QuestionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<CourseEnrollment>(entity =>
        {
            entity
                .HasMany(e => e.Certificates)
                .WithOne(c => c.Enrollment)
                .HasForeignKey(c => c.EnrollmentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasMany(e => e.Progress)
                .WithOne(p => p.Enrollment)
                .HasForeignKey(p => p.EnrollmentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasMany(e => e.QuizAttempts)
                .WithOne(a => a.Enrollment)
                .HasForeignKey(a => a.EnrollmentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasOne(e => e.Employee)
                .WithMany()
                .HasForeignKey(e => e.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(e => e.Company)
                .WithMany()
                .HasForeignKey(e => e.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(e => e.AssignedByUser)
                .WithMany()
                .HasForeignKey(e => e.AssignedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasIndex(e => new
                {
                    e.EmployeeId,
                    e.CourseId,
                    e.CourseVersionId,
                })
                .IsUnique()
                .HasDatabaseName("UQ_course_enrollments_employee_course_version")
                .HasFilter("[course_version_id] IS NOT NULL AND [deleted_at] IS NULL");
            entity
                .HasIndex(e => new { e.EmployeeId, e.CourseId })
                .IsUnique()
                .HasDatabaseName("UQ_course_enrollments_employee_course_legacy")
                .HasFilter("[course_version_id] IS NULL AND [deleted_at] IS NULL");
        });

        builder.Entity<CourseCertificate>(entity =>
        {
            entity
                .HasOne(c => c.Employee)
                .WithMany()
                .HasForeignKey(c => c.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(c => c.Course)
                .WithMany()
                .HasForeignKey(c => c.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<CourseEnrollmentProgress>(entity =>
        {
            entity
                .HasOne(p => p.Module)
                .WithMany()
                .HasForeignKey(p => p.ModuleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<CourseVersionPreAssignment>(entity =>
        {
            entity
                .HasOne(p => p.Company)
                .WithMany()
                .HasForeignKey(p => p.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(p => p.Course)
                .WithMany()
                .HasForeignKey(p => p.CourseId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(p => p.Version)
                .WithMany(v => v.PreAssignments)
                .HasForeignKey(p => p.CourseVersionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(p => p.Employee)
                .WithMany()
                .HasForeignKey(p => p.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(p => p.AssignedByUser)
                .WithMany()
                .HasForeignKey(p => p.AssignedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasIndex(p => new { p.CourseVersionId, p.EmployeeId })
                .IsUnique()
                .HasDatabaseName("UQ_course_version_pre_assignments_version_emp")
                .HasFilter("[deleted_at] IS NULL");
            entity
                .HasIndex(p => new
                {
                    p.CourseId,
                    p.CourseVersionId,
                    p.CompanyId,
                })
                .HasDatabaseName("IX_course_version_pre_assignments_course_version_company")
                .HasFilter("[deleted_at] IS NULL");
        });

        builder.Entity<EmployeeBonus>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.Property(x => x.Amount).HasPrecision(18, 2);

            entity.Property(x => x.PayPeriod).HasMaxLength(7).IsRequired();

            entity.HasIndex(x => new
            {
                x.CompanyId,
                x.EmployeeId,
                x.PayPeriod,
            });

            // Prevent accidental reuse of a bonus across payroll runs.
            entity.HasIndex(x => new { x.Id, x.PayrollRunID });
        });

        builder.Entity<RecruitmentStoredFile>(b =>
        {
            b.ToTable("recruitment_stored_files", "dbo");
            b.HasKey(x => x.FileKey);
            b.Property(x => x.FileKey).HasColumnName("file_key").HasMaxLength(100);
            b.Property(x => x.FileData).HasColumnName("file_data").IsRequired();
            b.Property(x => x.ContentType).HasColumnName("content_type").HasMaxLength(100);
            b.Property(x => x.FileName).HasColumnName("file_name").HasMaxLength(255);
            b.Property(x => x.Checksum).HasColumnName("checksum").HasMaxLength(64).IsUnicode(false);
            b.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        builder.HasSequence<long>("seq_users", "dbo");
        builder.HasSequence<long>("seq_employees", "dbo");
        builder.HasSequence<long>("seq_employee_personal_profiles", "dbo");
        builder.HasSequence<long>("seq_employee_contact_details", "dbo");
        builder.HasSequence<long>("seq_employee_emergency_contacts", "dbo");
        builder.HasSequence<long>("seq_employee_dependents", "dbo");
        builder.HasSequence<long>("seq_employee_bank_accounts", "dbo");
        builder.HasSequence<long>("seq_employee_statutory_profiles", "dbo");
        builder.HasSequence<long>("seq_employee_documents", "dbo");
        builder.HasSequence<long>("seq_employee_assignment_history", "dbo");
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
        builder.HasSequence<long>("seq_user_company_access", "dbo");
        builder.HasSequence<long>("seq_interviewer_availabilities", "dbo");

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
            entity.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(60);
            entity.Property(x => x.PasswordHash).HasColumnName("password_hash");
            entity.Property(x => x.StatusId).HasColumnName("status_id");
            entity.Property(x => x.FailedLoginAttempts).HasColumnName("failed_login_attempts");
            entity.Property(x => x.LockedAt).HasColumnName("locked_at");
            entity
                .Property(x => x.LoginFailureLockedUntil)
                .HasColumnName("login_failure_locked_until");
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

        builder.Entity<UserCompanyAccess>(entity =>
        {
            entity.ToTable("user_company_access", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_user_company_access])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.UserId).HasColumnName("user_id");
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.IsDefault).HasColumnName("is_default");
            entity.Property(x => x.ValidFrom).HasColumnName("valid_from");
            entity.Property(x => x.ValidUntil).HasColumnName("valid_until");
            entity.HasIndex(x => new { x.UserId, x.CompanyId }).IsUnique();
            entity.HasIndex(x => x.CompanyId);
            entity
                .HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.Company)
                .WithMany()
                .HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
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
            entity.Property(x => x.DepartmentId).HasColumnName("department_id");
            entity.Property(x => x.PositionId).HasColumnName("position_id");
            entity.Property(x => x.JobGradeId).HasColumnName("job_grade_id");
            entity.Property(x => x.EmployeeNo).HasColumnName("employee_no").HasMaxLength(50);
            entity.Property(x => x.FullName).HasColumnName("full_name").HasMaxLength(200);
            entity.Property(x => x.PreferredName).HasColumnName("preferred_name").HasMaxLength(200);
            entity.Property(x => x.DateOfJoining).HasColumnName("date_of_joining");
            entity.Property(x => x.ConfirmationDate).HasColumnName("confirmation_date");
            entity.Property(x => x.ProbationEndDate).HasColumnName("probation_end_date");
            entity.Property(x => x.ServiceContinuityDate).HasColumnName("service_continuity_date");
            entity.Property(x => x.EmploymentTypeId).HasColumnName("employment_type_id");
            entity.Property(x => x.StatusId).HasColumnName("status_id");
            entity.Property(x => x.SuperiorId).HasColumnName("superior_id");
            entity.Property(x => x.PhotoUrl).HasColumnName("photo_url").HasMaxLength(500);
            entity.Property(x => x.ResignationDate).HasColumnName("resignation_date");
            entity.Property(x => x.LastWorkingDate).HasColumnName("last_working_date");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity
                .HasOne(x => x.Company)
                .WithMany()
                .HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.Branch)
                .WithMany()
                .HasForeignKey(x => x.BranchId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.Department)
                .WithMany()
                .HasForeignKey(x => x.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.Position)
                .WithMany()
                .HasForeignKey(x => x.PositionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.JobGrade)
                .WithMany()
                .HasForeignKey(x => x.JobGradeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.EmploymentType)
                .WithMany()
                .HasForeignKey(x => x.EmploymentTypeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.EmploymentStatus)
                .WithMany()
                .HasForeignKey(x => x.StatusId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ScheduledEmployeeAssignment>(entity =>
        {
            entity.ToTable("scheduled_employee_assignments", "dbo");
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.EmployeeId).HasColumnName("employee_id");
            entity.Property(x => x.BranchId).HasColumnName("branch_id");
            entity.Property(x => x.PositionId).HasColumnName("position_id");
            entity.Property(x => x.SuperiorId).HasColumnName("superior_id");
            entity.Property(x => x.ReasonId).HasColumnName("reason_id");
            entity.Property(x => x.EffectiveDate).HasColumnName("effective_date");
            entity.Property(x => x.Remarks).HasColumnName("remarks").HasMaxLength(1000);
            entity.Property(x => x.AcknowledgeWarning).HasColumnName("acknowledge_warning");
            entity
                .Property(x => x.AssignmentVersion)
                .HasColumnName("assignment_version")
                .HasColumnType("binary(8)");
            entity.Property(x => x.RequestedBy).HasColumnName("requested_by");
            entity.Property(x => x.RequestedAt).HasColumnName("requested_at");
            entity.Property(x => x.CompletedAt).HasColumnName("completed_at");
            entity.Property(x => x.Failure).HasColumnName("failure").HasMaxLength(1000);
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity
                .HasIndex(x => new { x.CompanyId, x.EmployeeId })
                .IsUnique()
                .HasFilter("[completed_at] IS NULL");
            entity.HasIndex(x => x.EffectiveDate).HasFilter("[completed_at] IS NULL");
        });

        builder.Entity<EmployeeAssignmentHistory>(entity =>
        {
            entity.ToTable("employee_assignment_history", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_employee_assignment_history])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.EmployeeId).HasColumnName("employee_id");
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.BranchId).HasColumnName("branch_id");
            entity.Property(x => x.DepartmentId).HasColumnName("department_id");
            entity.Property(x => x.PositionId).HasColumnName("position_id");
            entity.Property(x => x.JobGradeId).HasColumnName("job_grade_id");
            entity.Property(x => x.SuperiorId).HasColumnName("superior_id");
            entity.Property(x => x.EffectiveFrom).HasColumnName("effective_from");
            entity.Property(x => x.EffectiveTo).HasColumnName("effective_to");
            entity.Property(x => x.ChangeReasonId).HasColumnName("change_reason_id");
            entity.Property(x => x.ApprovedBy).HasColumnName("approved_by");
            entity.Property(x => x.Remarks).HasColumnName("remarks").HasMaxLength(1000);
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.HasIndex(x => x.EmployeeId);
            entity.HasIndex(x => x.CompanyId);
        });

        builder.Entity<EmployeePersonalProfile>(entity =>
        {
            entity.ToTable("employee_personal_profiles", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_employee_personal_profiles])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.EmployeeId).HasColumnName("employee_id");
            entity
                .Property(x => x.EncryptedNricOrPassport)
                .HasColumnName("encrypted_nric_or_passport");
            entity
                .Property(x => x.NricOrPassportBlindIndex)
                .HasColumnName("nric_or_passport_blind_index")
                .HasMaxLength(64);
            entity.Property(x => x.EncryptedPassportNo).HasColumnName("encrypted_passport_no");
            entity
                .Property(x => x.PassportNoBlindIndex)
                .HasColumnName("passport_no_blind_index")
                .HasMaxLength(64);
            entity.Property(x => x.PassportExpiryDate).HasColumnName("passport_expiry_date");
            entity.Property(x => x.WorkPassType).HasColumnName("work_pass_type").HasMaxLength(100);
            entity.Property(x => x.WorkPassExpiryDate).HasColumnName("work_pass_expiry_date");
            entity.Property(x => x.DateOfBirth).HasColumnName("date_of_birth");
            entity.Property(x => x.PlaceOfBirth).HasColumnName("place_of_birth").HasMaxLength(100);
            entity
                .Property(x => x.AcademicHonors)
                .HasColumnName("academic_honors")
                .HasMaxLength(2000);
            entity.Property(x => x.GenderId).HasColumnName("gender_id");
            entity.Property(x => x.RaceId).HasColumnName("race_id");
            entity.Property(x => x.ReligionId).HasColumnName("religion_id");
            entity.Property(x => x.NationalityId).HasColumnName("nationality_id");
            entity.Property(x => x.MaritalStatusId).HasColumnName("marital_status_id");
            entity.Property(x => x.DependentsCount).HasColumnName("dependents_count");
            entity.Property(x => x.DisabilityStatus).HasColumnName("disability_status");
            entity
                .Property(x => x.OkuRegistrationNumber)
                .HasColumnName("oku_registration_no")
                .HasMaxLength(100);
            MapEmployeeDetailAudit(entity);
            entity.HasIndex(x => x.EmployeeId).IsUnique();
            entity
                .HasOne<Employee>()
                .WithOne()
                .HasForeignKey<EmployeePersonalProfile>(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne<ReferenceValue>()
                .WithMany()
                .HasForeignKey(x => x.GenderId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne<ReferenceValue>()
                .WithMany()
                .HasForeignKey(x => x.RaceId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne<ReferenceValue>()
                .WithMany()
                .HasForeignKey(x => x.ReligionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne<ReferenceValue>()
                .WithMany()
                .HasForeignKey(x => x.NationalityId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne<ReferenceValue>()
                .WithMany()
                .HasForeignKey(x => x.MaritalStatusId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<EmployeeContactDetail>(entity =>
        {
            entity.ToTable("employee_contact_details", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_employee_contact_details])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.EmployeeId).HasColumnName("employee_id");
            entity.Property(x => x.PersonalEmail).HasColumnName("personal_email").HasMaxLength(320);
            entity.Property(x => x.MobileNumber).HasColumnName("mobile_no").HasMaxLength(50);
            entity.Property(x => x.HomePhone).HasColumnName("home_phone").HasMaxLength(50);
            entity
                .Property(x => x.CurrentAddress)
                .HasColumnName("current_address")
                .HasMaxLength(500);
            entity
                .Property(x => x.PermanentAddress)
                .HasColumnName("permanent_address")
                .HasMaxLength(500);
            MapEmployeeDetailAudit(entity);
            entity.HasIndex(x => x.EmployeeId).IsUnique();
            entity
                .HasOne<Employee>()
                .WithOne()
                .HasForeignKey<EmployeeContactDetail>(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<EmployeeEmergencyContact>(entity =>
        {
            entity.ToTable("employee_emergency_contacts", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_employee_emergency_contacts])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.EmployeeId).HasColumnName("employee_id");
            entity.Property(x => x.ContactName).HasColumnName("contact_name").HasMaxLength(200);
            entity.Property(x => x.RelationshipId).HasColumnName("relationship_id");
            entity.Property(x => x.ContactNumber).HasColumnName("contact_no").HasMaxLength(50);
            entity.Property(x => x.Email).HasColumnName("email").HasMaxLength(320);
            entity.Property(x => x.IsPrimary).HasColumnName("is_primary");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity
                .HasOne<Employee>()
                .WithMany()
                .HasForeignKey(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne<ReferenceValue>()
                .WithMany()
                .HasForeignKey(x => x.RelationshipId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<EmployeeDependent>(entity =>
        {
            entity.ToTable("employee_dependents", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_employee_dependents])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.EmployeeId).HasColumnName("employee_id");
            entity.Property(x => x.FullName).HasColumnName("full_name").HasMaxLength(200);
            entity.Property(x => x.RelationshipId).HasColumnName("relationship_id");
            entity.Property(x => x.DateOfBirth).HasColumnName("date_of_birth");
            entity.Property(x => x.EncryptedIcOrPassport).HasColumnName("encrypted_ic_or_passport");
            entity.Property(x => x.IsNominee).HasColumnName("is_nominee");
            entity
                .Property(x => x.NominationPercentage)
                .HasColumnName("nomination_percentage")
                .HasPrecision(5, 2);
            MapEmployeeDetailAudit(entity);
            entity
                .HasOne<Employee>()
                .WithMany()
                .HasForeignKey(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne<ReferenceValue>()
                .WithMany()
                .HasForeignKey(x => x.RelationshipId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<EmployeeBankAccount>(entity =>
        {
            entity.ToTable("employee_bank_accounts", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_employee_bank_accounts])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.EmployeeId).HasColumnName("employee_id");
            entity.Property(x => x.BankNameId).HasColumnName("bank_name_id");
            entity
                .Property(x => x.AccountHolderName)
                .HasColumnName("account_holder_name")
                .HasMaxLength(200);
            entity.Property(x => x.EncryptedAccountNumber).HasColumnName("encrypted_account_no");
            entity
                .Property(x => x.AccountNumberLast4)
                .HasColumnName("account_no_last4")
                .HasMaxLength(4)
                .IsFixedLength();
            entity.Property(x => x.IsPrimary).HasColumnName("is_primary");
            entity.Property(x => x.ValidFrom).HasColumnName("valid_from");
            entity.Property(x => x.ValidUntil).HasColumnName("valid_until");
            MapEmployeeDetailAudit(entity);
            entity
                .HasOne<Employee>()
                .WithMany()
                .HasForeignKey(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne<ReferenceValue>()
                .WithMany()
                .HasForeignKey(x => x.BankNameId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<EmployeeStatutoryProfile>(entity =>
        {
            entity.ToTable("employee_statutory_profiles", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_employee_statutory_profiles])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.EmployeeId).HasColumnName("employee_id");
            entity.Property(x => x.EncryptedEpfNumber).HasColumnName("encrypted_epf_no");
            entity.Property(x => x.EncryptedSocsoNumber).HasColumnName("encrypted_socso_no");
            entity
                .Property(x => x.EncryptedIncomeTaxNumber)
                .HasColumnName("encrypted_income_tax_no");
            entity.Property(x => x.TaxResidencyId).HasColumnName("tax_residency_id");
            MapEmployeeDetailAudit(entity);
            entity.HasIndex(x => x.EmployeeId).IsUnique();
            entity
                .HasOne<Employee>()
                .WithOne()
                .HasForeignKey<EmployeeStatutoryProfile>(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne<ReferenceValue>()
                .WithMany()
                .HasForeignKey(x => x.TaxResidencyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<EmployeeDocument>(entity =>
        {
            entity.ToTable("employee_documents", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_employee_documents])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.EmployeeId).HasColumnName("employee_id");
            entity.Property(x => x.DocumentTypeId).HasColumnName("document_type_id");
            entity
                .Property(x => x.FileObjectKey)
                .HasColumnName("file_object_key")
                .HasMaxLength(500);
            entity.Property(x => x.Metadata).HasColumnName("metadata");
            entity.Property(x => x.Checksum).HasColumnName("checksum").HasMaxLength(255);
            entity.Property(x => x.IssueDate).HasColumnName("issue_date");
            entity.Property(x => x.ExpiryDate).HasColumnName("expiry_date");
            entity.Property(x => x.VerificationStatusId).HasColumnName("verification_status_id");
            MapEmployeeDetailAudit(entity);
            entity.HasIndex(x => x.FileObjectKey).IsUnique();
            entity
                .HasOne<Employee>()
                .WithMany()
                .HasForeignKey(x => x.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne<ReferenceValue>()
                .WithMany()
                .HasForeignKey(x => x.DocumentTypeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne<ReferenceValue>()
                .WithMany()
                .HasForeignKey(x => x.VerificationStatusId)
                .OnDelete(DeleteBehavior.Restrict);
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
            entity.Property(x => x.RoleCode).HasColumnName("role_code").HasMaxLength(100);
            entity.Property(x => x.RoleName).HasColumnName("role_name").HasMaxLength(200);
            entity.Property(x => x.Description).HasColumnName("description").HasMaxLength(500);
            entity.Property(x => x.IsSystemRole).HasColumnName("is_system_role");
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

        MapCompanyAuthorization(builder);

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
            entity
                .Property(x => x.TokenHash)
                .HasColumnName("token_hash")
                .HasMaxLength(64)
                .HasConversion(
                    value => Convert.FromHexString(value),
                    value => Convert.ToHexString(value)
                );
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
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_reference_values])")
                .ValueGeneratedOnAdd();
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
            entity
                .HasIndex(x => new { x.ReferenceTypeId, x.ValueCode })
                .IsUnique()
                .HasFilter("[deleted_at] IS NULL");
            entity
                .HasOne(x => x.ReferenceType)
                .WithMany(x => x.Values)
                .HasForeignKey(x => x.ReferenceTypeId);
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

        builder.Entity<Department>(entity =>
        {
            entity.ToTable("departments", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_departments])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.BranchId).HasColumnName("branch_id");
            entity
                .Property(x => x.DepartmentCode)
                .HasColumnName("department_code")
                .HasMaxLength(50);
            entity
                .Property(x => x.DepartmentName)
                .HasColumnName("department_name")
                .HasMaxLength(200);
            entity.Property(x => x.ParentDepartmentId).HasColumnName("parent_department_id");
            entity.Property(x => x.DepartmentHeadId).HasColumnName("department_head_id");
            entity
                .Property(x => x.CostCenterCode)
                .HasColumnName("cost_center_code")
                .HasMaxLength(50);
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
            entity
                .HasOne(x => x.Company)
                .WithMany()
                .HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.Branch)
                .WithMany()
                .HasForeignKey(x => x.BranchId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.ParentDepartment)
                .WithMany(x => x.ChildDepartments)
                .HasForeignKey(x => x.ParentDepartmentId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.DepartmentHead)
                .WithMany()
                .HasForeignKey(x => x.DepartmentHeadId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<JobGrade>(entity =>
        {
            entity.ToTable("job_grades", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_job_grades])")
                .ValueGeneratedOnAdd();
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
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_company_job_grades])")
                .ValueGeneratedOnAdd();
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
            entity
                .HasOne(x => x.Company)
                .WithMany()
                .HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.JobGrade)
                .WithMany(x => x.CompanyAssignments)
                .HasForeignKey(x => x.JobGradeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Position>(entity =>
        {
            entity.ToTable("positions", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_positions])")
                .ValueGeneratedOnAdd();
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
            entity
                .HasOne(x => x.Company)
                .WithMany()
                .HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.Department)
                .WithMany()
                .HasForeignKey(x => x.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.JobGrade)
                .WithMany()
                .HasForeignKey(x => x.JobGradeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.ReportsToPosition)
                .WithMany(x => x.DirectReports)
                .HasForeignKey(x => x.ReportsToPositionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne(x => x.EmploymentCategory)
                .WithMany()
                .HasForeignKey(x => x.EmploymentCategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Module>(entity =>
        {
            entity.ToTable("modules", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_modules])")
                .ValueGeneratedOnAdd();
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
            entity
                .Property(x => x.WorkspaceScope)
                .HasColumnName("workspace_scope")
                .HasMaxLength(20);
            entity.Property(x => x.DataScope).HasColumnName("data_scope").HasMaxLength(20);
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
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_role_module_permissions])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.RoleId).HasColumnName("role_id");
            entity.Property(x => x.ModuleId).HasColumnName("module_id");
            entity.Property(x => x.CanView).HasColumnName("can_view");
            entity.Property(x => x.CanCreate).HasColumnName("can_create");
            entity.Property(x => x.CanEdit).HasColumnName("can_edit");
            entity.Property(x => x.CanDelete).HasColumnName("can_delete");
            entity.Property(x => x.CanApprove).HasColumnName("can_approve");
            entity.Property(x => x.CanExport).HasColumnName("can_export");
            entity.Property(x => x.CanViewSensitive).HasColumnName("can_view_sensitive");
            entity
                .HasIndex(x => new
                {
                    x.CompanyId,
                    x.RoleId,
                    x.ModuleId,
                })
                .IsUnique();
        });

        builder.Entity<ModuleAction>(entity =>
        {
            entity.ToTable("module_actions", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_module_actions])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.ModuleId).HasColumnName("module_id");
            entity.Property(x => x.ActionCode).HasColumnName("action_code");
            entity.Property(x => x.Label).HasColumnName("label");
            entity.Property(x => x.Description).HasColumnName("description");
            entity.Property(x => x.SortOrder).HasColumnName("sort_order");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
        });

        builder.Entity<RoleModuleActionPermission>(entity =>
        {
            entity.ToTable("role_module_action_permissions", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_role_module_action_permissions])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.RoleId).HasColumnName("role_id");
            entity.Property(x => x.ModuleActionId).HasColumnName("module_action_id");
            entity.Property(x => x.IsAllowed).HasColumnName("is_allowed");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
        });

        builder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("audit_logs", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_audit_logs])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.UserId).HasColumnName("user_id");
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.ActionTypeId).HasColumnName("action_type_id");
            entity.Property(x => x.EntityType).HasColumnName("entity_type").HasMaxLength(200);
            entity.Property(x => x.EntityId).HasColumnName("entity_id");
            entity
                .Property(x => x.ActionDescription)
                .HasColumnName("action_description")
                .HasMaxLength(1000);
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
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_system_settings])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.SettingKey).HasColumnName("setting_key").HasMaxLength(150);
            entity.Property(x => x.ValueJson).HasColumnName("value_json");
            entity.Property(x => x.Description).HasColumnName("description").HasMaxLength(500);
            entity.Property(x => x.IsSensitive).HasColumnName("is_sensitive");
            entity.Property(x => x.IsActive).HasColumnName("is_active");
            entity.Property(x => x.IsOverride).HasColumnName("is_override");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
            entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        });

        builder.Entity<LeaveType>().HasIndex(x => new { x.CompanyId, x.Name });
        builder.Entity<LeavePeriod>().HasIndex(p => new { p.CompanyId, p.Label }).IsUnique();
        builder.Entity<LeaveYearSetting>().HasIndex(s => s.CompanyId).IsUnique();
        builder.Entity<LeaveYearSetting>(entity =>
        {
            entity.Property(e => e.StartMonth).HasColumnType("tinyint").HasConversion<byte>();

            entity.Property(e => e.StartDay).HasColumnType("tinyint").HasConversion<byte>();
        });
        builder.Entity<FiscalYearSetting>().HasIndex(x => x.CompanyId).IsUnique();

        builder.Entity<LeaveCarryForwardElection>(e =>
        {
            e.HasIndex(x => new
                {
                    x.EmployeeId,
                    x.LeaveTypeId,
                    x.FromYear,
                })
                .IsUnique();
            e.Property(x => x.UnusedDays).HasPrecision(18, 2);
            e.Property(x => x.Choice).HasMaxLength(10);
        });
        builder.Entity<DepartmentShift>(entity =>
        {
            entity
                .HasMany(x => x.Days)
                .WithOne()
                .HasForeignKey(x => x.ShiftId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasMany(x => x.Departments)
                .WithOne()
                .HasForeignKey(x => x.ShiftId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasMany(x => x.Employees)
                .WithOne()
                .HasForeignKey(x => x.ShiftId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(x => new { x.CompanyId, x.Name });
        });
        builder
            .Entity<DepartmentShiftDay>()
            .HasIndex(x => new { x.ShiftId, x.DayOfWeek })
            .IsUnique();
        builder
            .Entity<DepartmentShiftDepartment>()
            .HasIndex(x => new { x.CompanyId, x.DepartmentId })
            .IsUnique();
        builder
            .Entity<DepartmentShiftEmployee>()
            .HasIndex(x => new { x.CompanyId, x.EmployeeId })
            .IsUnique();

        builder.Entity<FormSubmissionToken>(entity =>
        {
            entity.ToTable("form_submission_tokens", "dbo");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").UseIdentityColumn();
            entity.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(32);
            entity.Property(x => x.UserId).HasColumnName("user_id");
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.Purpose).HasColumnName("purpose").HasMaxLength(100);
            entity.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            entity.Property(x => x.ConsumedAt).HasColumnName("consumed_at");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => new
            {
                x.UserId,
                x.CompanyId,
                x.Purpose,
                x.ExpiresAt,
            });
        });

        builder.Entity<RecruitmentRestrictedRole>(entity =>
        {
            entity.ToTable("recruitment_restricted_roles", "dbo");
            entity.HasKey(x => x.Id);
            entity
                .Property(x => x.Id)
                .HasColumnName("id")
                .HasDefaultValueSql("(NEXT VALUE FOR [dbo].[seq_recruitment_restricted_roles])")
                .ValueGeneratedOnAdd();
            entity.Property(x => x.CompanyId).HasColumnName("company_id");
            entity.Property(x => x.RoleId).HasColumnName("role_id");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.HasIndex(x => new { x.CompanyId, x.RoleId }).IsUnique();
            entity
                .HasOne<Company>()
                .WithMany()
                .HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity
                .HasOne<Role>()
                .WithMany()
                .HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PayrollRun>().HasIndex(x => new { x.CompanyId, x.PayPeriod }).IsUnique();

        builder.Entity<PcbTaxRelief>().HasIndex(r => new { r.TaxYear, r.Code }).IsUnique();
        builder
            .Entity<EmployeePcbProfile>()
            .HasIndex(p => new { p.EmployeeId, p.TaxYear })
            .IsUnique();
        builder
            .Entity<EmployeePcbHistory>()
            .HasIndex(h => new
            {
                h.EmployeeId,
                h.TaxYear,
                h.TaxMonth,
            })
            .IsUnique();
        builder
            .Entity<EmployeePcbHistory>()
            .HasOne<PayrollRun>()
            .WithMany()
            .HasForeignKey(h => h.PayrollRunId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ClaimAttachment>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity
                .HasOne(x => x.ClaimApplication)
                .WithMany()
                .HasForeignKey(x => x.ClaimApplicationId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => x.ClaimApplicationId).IsUnique();
        });
        builder.Entity<EmployeePcbReliefClaim>().ToTable("EmployeePcbReliefClaims");

        builder.Entity<EmployeePcbReliefClaim>().HasKey(x => x.Id);
        builder.ApplyConfiguration(new EaStatementConfiguration());
        builder.ApplyConfiguration(new EaStatementAuditConfiguration());
        builder.ApplyConfiguration(new EaEmployerSettingsConfiguration());

        builder
            .Entity<EmployeePcbReliefClaim>()
            .HasIndex(x => new
            {
                x.EmployeeId,
                x.TaxYear,
                x.TaxMonth,
            });
    }

    private static bool IsScalarPropertyType(Type type)
    {
        var unwrapped = Nullable.GetUnderlyingType(type) ?? type;
        return unwrapped.IsPrimitive
            || unwrapped.IsEnum
            || unwrapped == typeof(string)
            || unwrapped == typeof(decimal)
            || unwrapped == typeof(DateTime)
            || unwrapped == typeof(DateTimeOffset)
            || unwrapped == typeof(DateOnly)
            || unwrapped == typeof(TimeOnly)
            || unwrapped == typeof(TimeSpan)
            || unwrapped == typeof(Guid)
            || unwrapped == typeof(byte[]);
    }

    private static void MapLifecycleEntity<TEntity>(ModelBuilder builder, string table)
        where TEntity : class
    {
        var entity = builder.Entity<TEntity>();
        entity.ToTable(table, "dbo");
        entity.HasKey("Id");
        foreach (var property in typeof(TEntity).GetProperties())
        {
            if (property.GetCustomAttributes(typeof(NotMappedAttribute), true).Length > 0)
                continue;

            if (!IsScalarPropertyType(property.PropertyType))
                continue;
            var name = System
                .Text.RegularExpressions.Regex.Replace(property.Name, "([a-z0-9])([A-Z])", "$1_$2")
                .ToLowerInvariant();
            entity.Property(property.Name).HasColumnName(name);
            if (
                property.PropertyType == typeof(decimal)
                || property.PropertyType == typeof(decimal?)
            )
                entity.Property(property.Name).HasPrecision(14, 2);
        }
        entity
            .Property<long>("Id")
            .HasDefaultValueSql($"(NEXT VALUE FOR [dbo].[seq_{table}])")
            .ValueGeneratedOnAdd();
        if (typeof(TEntity).GetProperty("RowVersion") is not null)
            entity.Property<byte[]>("RowVersion").IsRowVersion();
    }

    private static void MapEmployeeDetailAudit<TEntity>(EntityTypeBuilder<TEntity> entity)
        where TEntity : class, IEmployeeDetailAudit
    {
        entity.Property(x => x.CreatedAt).HasColumnName("created_at");
        entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        entity.Property(x => x.CreatedBy).HasColumnName("created_by");
        entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        entity.Property(x => x.RowVersion).HasColumnName("row_version").IsRowVersion();
        entity.Property(x => x.DeletedAt).HasColumnName("deleted_at");
    }
}
