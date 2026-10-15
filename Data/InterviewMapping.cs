using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Data;

public static class InterviewMapping
{
    public static void ConfigureInterviews(this ModelBuilder b)
    {
        b.Entity<InterviewScorecardTemplate>().Property(x => x.Name).HasMaxLength(150);
        b.Entity<InterviewScorecardTemplate>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InterviewScorecardTemplate>().HasOne<Position>().WithMany().HasForeignKey(x => x.PositionId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InterviewScorecardTemplate>().HasOne<JobVacancy>().WithMany().HasForeignKey(x => x.VacancyId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InterviewScorecardTemplate>().HasIndex(x => new { x.CompanyId, x.Name }).IsUnique().HasFilter("[deleted_at] IS NULL");
        b.Entity<ApplicationInterview>().HasOne<InterviewScorecardTemplate>().WithMany().HasForeignKey(x => x.ScorecardTemplateId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ApplicationInterview>().HasOne<UserAccount>().WithMany().HasForeignKey(x=>x.EvaluationsReleasedBy).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ApplicationInterviewer>().HasOne<UserAccount>().WithMany().HasForeignKey(x=>x.WaivedBy).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InterviewFeedbackRevision>().HasOne<UserAccount>().WithMany().HasForeignKey(x=>x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InterviewEvent>().HasOne<UserAccount>().WithMany().HasForeignKey(x=>x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ApplicationInterview>().Property(x => x.InterviewMode).HasMaxLength(20);
        b.Entity<ApplicationInterview>().Property(x => x.SchedulingNotes).HasMaxLength(2000);
        b.Entity<ApplicationInterview>().HasIndex(x => new { x.ApplicationId, x.RoundNo }).IsUnique().HasFilter("[deleted_at] IS NULL AND [cancelled_at] IS NULL");
        b.Entity<ApplicationInterviewer>().Property(x => x.WaiverReason).HasMaxLength(2000);
        b.Entity<ApplicationInterviewer>().HasIndex(x => new { x.InterviewId, x.InterviewerEmployeeId }).IsUnique().HasFilter("[deleted_at] IS NULL AND [interviewer_employee_id] IS NOT NULL");
        b.Entity<InterviewFeedback>().Property(x => x.WeightedScore).HasPrecision(5, 3);
        b.Entity<InterviewFeedback>().HasIndex(x => new { x.InterviewId, x.InterviewerEmployeeId }).IsUnique().HasFilter("[deleted_at] IS NULL");
        b.Entity<InterviewFeedbackRevision>().HasOne<InterviewFeedback>().WithMany().HasForeignKey(x => x.FeedbackId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InterviewFeedbackRevision>().HasIndex(x => new { x.FeedbackId, x.Revision }).IsUnique();
        b.Entity<InterviewFeedbackRevision>().Property(x => x.Reason).HasMaxLength(2000);
        b.Entity<InterviewEvent>().HasOne<ApplicationInterview>().WithMany().HasForeignKey(x => x.InterviewId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InterviewEvent>().Property(x => x.Action).HasMaxLength(50);
        b.Entity<InterviewEvent>().Property(x => x.Reason).HasMaxLength(2000);
        b.Entity<InterviewEvent>().HasIndex(x => new { x.InterviewId, x.CreatedAt });
        b.Entity<ApplicationInterview>().HasOne<Employee>().WithMany().HasForeignKey(x => x.InterviewerEmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ApplicationInterview>().Property(x => x.CandidateIpAddress).HasMaxLength(64);
        b.Entity<InterviewerAvailability>().HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InterviewerAvailability>().HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InterviewerAvailability>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InterviewerAvailability>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InterviewerAvailability>().HasOne<UserAccount>().WithMany().HasForeignKey(x => x.UpdatedBy).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InterviewerAvailability>().HasIndex(x => new { x.CompanyId, x.EmployeeId, x.Date }).HasFilter("[deleted_at] IS NULL");
    }
}

