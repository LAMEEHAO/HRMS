using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Data;

public static class AppraisalMapping
{
    public static void ConfigureAppraisals(this ModelBuilder b)
    {
        b.Entity<AppraisalTask>().HasIndex(x => new { x.CompanyId, x.EmployeeId, x.DueDate });
        b.Entity<AppraisalTask>().HasIndex(x => new { x.CompanyId, x.CreatedBy, x.RequestId, x.EmployeeId, x.Occurrence }).IsUnique();
        b.Entity<AppraisalTask>().HasIndex(x => new { x.CycleId, x.EmployeeId });
        b.Entity<AppraisalTask>().HasMany(x => x.Files).WithOne().HasForeignKey(x => x.AppraisalTaskId);
        b.Entity<AppraisalTask>().HasMany(x => x.Comments).WithOne().HasForeignKey(x => x.AppraisalTaskId);
        b.Entity<AppraisalTaskPolicy>();
        var attachments = b.Entity<TaskAttachment>();
        attachments.HasIndex(x => new { x.TaskId, x.Kind, x.Version });
        attachments.HasIndex(x => new { x.TaskId, x.UploadedBy, x.UploadId, x.Position }).IsUnique();
        attachments.HasOne<AppraisalTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
        attachments.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UploadedBy).OnDelete(DeleteBehavior.Restrict);
        attachments.HasOne<TaskAttachmentContent>().WithOne().HasForeignKey<TaskAttachment>(x => x.StorageKey).OnDelete(DeleteBehavior.Restrict);
        Map<FeedbackRound>(b, "feedback_rounds", false);
        Map<FeedbackAssignment>(b, "feedback_assignments", false);
        Map<FeedbackSummary>(b, "feedback_summaries", false);
        b.Entity<FeedbackAssignment>().HasIndex(x => new { x.RoundId, x.EmployeeId, x.ReviewerId }).IsUnique();
        b.Entity<FeedbackSummary>().HasIndex(x => new { x.RoundId, x.EmployeeId }).IsUnique();
        b.Entity<FeedbackRound>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeedbackRound>().HasOne<AppraisalCycle>().WithMany().HasForeignKey(x => x.CycleId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeedbackRound>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeedbackAssignment>().HasOne<FeedbackRound>().WithMany().HasForeignKey(x => x.RoundId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeedbackAssignment>().HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeedbackAssignment>().HasOne<Employee>().WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeedbackAssignment>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.SubmittedBy).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeedbackSummary>().HasOne<FeedbackRound>().WithMany().HasForeignKey(x => x.RoundId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeedbackSummary>().HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeedbackSummary>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.ReleasedBy).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeedbackSummary>().Property(x => x.ReleasedAt).IsRequired();
        b.Entity<FeedbackSummary>().Property(x => x.ReleasedBy).IsRequired();
        Map<AppraisalHrAction>(b, "appraisal_hr_actions", true);
        b.Entity<AppraisalHrAction>().Property(x => x.PreviousSalary).HasPrecision(14, 2);
        b.Entity<AppraisalHrAction>().Property(x => x.NewSalary).HasPrecision(14, 2);
        b.Entity<AppraisalForm>().HasIndex(x => new { x.CompanyId, x.FormCode }).IsUnique();
        Map<AppraisalCycle>(b, "appraisal_cycles", true);
        Map<AppraisalForm>(b, "appraisal_forms", true);
        Map<AppraisalFormVersion>(b, "appraisal_form_versions", true);
        Map<AppraisalCriterion>(b, "appraisal_form_criteria", true);
        Map<Appraisal>(b, "appraisals", true);
        b.Entity<Appraisal>().HasOne<Employee>().WithMany().HasForeignKey(x=>x.AssignedHrEmployeeId).OnDelete(DeleteBehavior.Restrict);
        Map<AppraisalScore>(b, "appraisal_scores", true);
        Map<AppraisalStatusHistory>(b, "appraisal_status_history", true);
        Map<AppraisalFormSection>(b, "appraisal_form_sections", false);
        Map<AppraisalGoal>(b, "appraisal_goals", false);
        Map<AppraisalGoalAgreement>(b, "appraisal_goal_agreements", false);
        Map<AppraisalKpiMeasurement>(b, "appraisal_kpi_measurements", false);
        b.Entity<AppraisalKpiMeasurement>().HasOne<AppraisalGoalVersion>().WithMany().HasForeignKey(x => x.GoalVersionId).OnDelete(DeleteBehavior.Restrict);
        Map<AppraisalGoalVersion>(b, "appraisal_goal_versions", false);
        Map<AppraisalReviewInput>(b, "appraisal_review_inputs", false);
        Map<AppraisalReviewVersion>(b, "appraisal_review_versions", false);
        b.Entity<AppraisalCycle>().HasIndex(x => new { x.CompanyId, x.CycleCode }).IsUnique();
        b.Entity<AppraisalFormVersion>().HasIndex(x => new { x.AppraisalFormId, x.VersionNo }).IsUnique();
        b.Entity<AppraisalCriterion>().HasIndex(x => new { x.FormVersionId, x.CriterionCode }).IsUnique();
        b.Entity<Appraisal>().HasIndex(x => new { x.AppraisalCycleId, x.EmployeeId }).IsUnique();
        b.Entity<AppraisalScore>().HasIndex(x => new { x.AppraisalId, x.CriterionId }).IsUnique();
        b.Entity<AppraisalGoalAgreement>().HasIndex(x => new { x.AppraisalId, x.Revision }).IsUnique();
        b.Entity<AppraisalGoalVersion>().HasIndex(x => new { x.GoalId, x.VersionNo }).IsUnique();
        b.Entity<AppraisalReviewInput>().HasIndex(x => new { x.AppraisalId, x.Revision, x.Phase, x.CriterionId }).IsUnique().HasFilter("[criterion_id] IS NOT NULL");
        b.Entity<AppraisalReviewInput>().HasIndex(x => new { x.AppraisalId, x.Revision, x.Phase, x.GoalVersionId }).IsUnique().HasFilter("[goal_version_id] IS NOT NULL");
        b.Entity<AppraisalReviewVersion>().HasIndex(x => x.OperationId).IsUnique();
        b.Entity<AppraisalReviewVersion>().HasIndex(x => new { x.AppraisalId, x.Revision, x.Kind }).IsUnique();
        b.Entity<AppraisalCriterion>().Property(x => x.WeightPercentage).HasPrecision(5, 2);
        b.Entity<AppraisalCriterion>().Property(x => x.MinScore).HasPrecision(5, 2);
        b.Entity<AppraisalCriterion>().Property(x => x.MaxScore).HasPrecision(5, 2);
        b.Entity<AppraisalScore>().Property(x => x.Score).HasPrecision(5, 2);
        b.Entity<AppraisalScore>().Property(x => x.WeightedScore).HasPrecision(6, 2);
        b.Entity<Appraisal>().Property(x => x.TotalScore).HasPrecision(6, 2);
        b.Entity<AppraisalCycle>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalCycle>().HasOne<AppraisalFormVersion>().WithMany().HasForeignKey(x => x.TemplateVersionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalForm>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalFormVersion>().HasOne<AppraisalForm>().WithMany().HasForeignKey(x => x.AppraisalFormId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalCriterion>().HasOne<AppraisalFormVersion>().WithMany().HasForeignKey(x => x.FormVersionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalCriterion>().HasOne<AppraisalFormSection>().WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Appraisal>().HasOne<AppraisalCycle>().WithMany().HasForeignKey(x => x.AppraisalCycleId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Appraisal>().HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Appraisal>().HasOne<Employee>().WithMany().HasForeignKey(x => x.SupervisorId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Appraisal>().HasOne<AppraisalFormVersion>().WithMany().HasForeignKey(x => x.FormVersionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Appraisal>().HasOne<AppraisalGoalAgreement>().WithMany().HasForeignKey(x => x.GoalAgreementId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalScore>().HasOne<Appraisal>().WithMany().HasForeignKey(x => x.AppraisalId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalScore>().HasOne<AppraisalCriterion>().WithMany().HasForeignKey(x => x.CriterionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalStatusHistory>().HasOne<Appraisal>().WithMany().HasForeignKey(x => x.AppraisalId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalFormSection>().HasOne<AppraisalFormVersion>().WithMany().HasForeignKey(x => x.FormVersionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalGoal>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalGoal>().HasOne<AppraisalCycle>().WithMany().HasForeignKey(x => x.CycleId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalGoal>().HasOne<Employee>().WithMany().HasForeignKey(x => x.OwnerEmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalGoal>().HasOne<BranchSite>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalGoal>().HasOne<Appraisal>().WithMany().HasForeignKey(x => x.AppraisalId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalGoal>().HasOne<AppraisalGoalVersion>().WithMany().HasForeignKey(x => x.CurrentVersionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalGoal>().HasOne<AppraisalGoalVersion>().WithMany().HasForeignKey(x => x.PublishedVersionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalGoalAgreement>().HasOne<Appraisal>().WithMany().HasForeignKey(x => x.AppraisalId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalGoalVersion>().HasOne<AppraisalGoal>().WithMany().HasForeignKey(x => x.GoalId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalGoalVersion>().HasOne<AppraisalGoalAgreement>().WithMany().HasForeignKey(x => x.AgreementId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalGoalVersion>().HasOne<AppraisalFormSection>().WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalGoalVersion>().HasOne<AppraisalGoalVersion>().WithMany().HasForeignKey(x => x.ParentVersionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalReviewInput>().HasOne<Appraisal>().WithMany().HasForeignKey(x => x.AppraisalId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalReviewInput>().HasOne<AppraisalCriterion>().WithMany().HasForeignKey(x => x.CriterionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalReviewInput>().HasOne<AppraisalGoalVersion>().WithMany().HasForeignKey(x => x.GoalVersionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AppraisalReviewVersion>().HasOne<Appraisal>().WithMany().HasForeignKey(x => x.AppraisalId).OnDelete(DeleteBehavior.Restrict);
    }
    private static void Map<T>(ModelBuilder b, string table, bool existing) where T : class
    {
        var e = b.Entity<T>(); e.ToTable(table, "dbo", t => t.UseSqlOutputClause(false)); e.HasKey("Id");
        foreach (var p in typeof(T).GetProperties())
        {
            if (p.IsDefined(typeof(System.ComponentModel.DataAnnotations.Schema.NotMappedAttribute), inherit: true))
                continue;
            var name = System.Text.RegularExpressions.Regex.Replace(p.Name, "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant();
            var property = e.Property(p.Name).HasColumnName(name);
            if (p.PropertyType == typeof(decimal) || p.PropertyType == typeof(decimal?)) property.HasPrecision(18, 6);
        }
        if (existing) e.Property<long>("Id").HasDefaultValueSql($"NEXT VALUE FOR [dbo].[seq_{table}]");
        else e.Property<long>("Id").UseIdentityColumn();
        if (typeof(T).GetProperty("RowVersion") != null) e.Property<byte[]>("RowVersion").IsRowVersion();
    }
}
