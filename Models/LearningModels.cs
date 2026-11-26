using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("courses")]
public sealed class Course
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("company_id")]
    public long? CompanyId { get; set; }
    public Company? Company { get; set; }

    [Required]
    [StringLength(200)]
    [Column("title")]
    public string Title { get; set; } = string.Empty;

    [StringLength(100)]
    [Column("category")]
    public string? Category { get; set; }

    [Column("description")]
    public string? Description { get; set; }

    [StringLength(1000)]
    [Column("skills")]
    public string? Skills { get; set; }

    [Column("duration_minutes")]
    public int? DurationMinutes { get; set; }

    [Column("is_mandatory")]
    public bool IsMandatory { get; set; }

    [Required]
    [StringLength(30)]
    [Column("training_type")]
    public string TrainingType { get; set; } = "ONLINE";

    [Required]
    [StringLength(30)]
    [Column("status")]
    public string Status { get; set; } = "Draft";

    [StringLength(500)]
    [Column("thumbnail_url")]
    public string? ThumbnailUrl { get; set; }

    [Column("certificate_validity_months")]
    public int? CertificateValidityMonths { get; set; }

    [Required]
    [StringLength(30)]
    [Column("target_audience_type")]
    public string TargetAudienceType { get; set; } = "ALL"; // ALL, DEPARTMENT, INDIVIDUAL

    [StringLength(30)]
    [Column("enrolment_mode")]
    public string? EnrolmentMode { get; set; } // SELF, REQUIRED, ASSIGNED_ONLY

    [StringLength(30)]
    [Column("audience_scope")]
    public string AudienceScope { get; set; } = "ALL"; // ALL, SELECTED

    [Column("copied_from_course_id")]
    public long? CopiedFromCourseId { get; set; }
    public Course? CopiedFromCourse { get; set; }

    [Column("auto_enroll")]
    public bool AutoEnroll { get; set; } = false;

    [Column("due_days")]
    public int? DueDays { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("created_by")]
    public long? CreatedBy { get; set; }

    [Column("updated_at")]
    public DateTimeOffset? UpdatedAt { get; set; }

    [Column("updated_by")]
    public long? UpdatedBy { get; set; }

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }

    public List<CourseVersion> Versions { get; set; } = new();
    public List<CourseAudienceCompany> AudienceCompanies { get; set; } = new();
    public List<CourseAudienceDepartment> AudienceDepartments { get; set; } = new();
    public List<CourseModule> Modules { get; set; } = new();
    public List<CourseQuiz> Quizzes { get; set; } = new();

    private CourseQuiz? _quiz;
    [NotMapped]
    public CourseQuiz? Quiz
    {
        get => _quiz ?? LatestPublishedVersion?.Quiz ?? LatestVersion?.Quiz ?? Quizzes.FirstOrDefault(q => q.DeletedAt == null);
        set => _quiz = value;
    }

    public List<CourseEnrollment> Enrollments { get; set; } = new();
    public List<CourseTargetDepartment> TargetDepartments { get; set; } = new();
    public List<CourseTargetEmployee> TargetEmployees { get; set; } = new();
    public List<EmployeeSkill> AwardedSkills { get; set; } = new();

    [NotMapped]
    public CourseVersion? LatestPublishedVersion =>
        Versions.Where(v => v.Status == "Published" && v.DeletedAt == null).OrderByDescending(v => v.VersionNo).FirstOrDefault();

    [NotMapped]
    public CourseVersion? LatestVersion =>
        Versions.Where(v => v.DeletedAt == null).OrderByDescending(v => v.VersionNo).FirstOrDefault();
}

[Table("course_versions")]
public sealed class CourseVersion
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("course_id")]
    public long CourseId { get; set; }
    public Course? Course { get; set; }

    [Column("version_no")]
    public int VersionNo { get; set; } = 1;

    [Required]
    [StringLength(30)]
    [Column("status")]
    public string Status { get; set; } = "Draft"; // Draft, PendingApproval, Published, Retired

    [StringLength(500)]
    [Column("change_note")]
    public string? ChangeNote { get; set; }

    [Column("created_by")]
    public long? CreatedBy { get; set; }
    public UserAccount? CreatedByUser { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("submitted_by")]
    public long? SubmittedBy { get; set; }
    public UserAccount? SubmittedByUser { get; set; }

    [Column("submitted_at")]
    public DateTimeOffset? SubmittedAt { get; set; }

    [Column("published_by")]
    public long? PublishedBy { get; set; }
    public UserAccount? PublishedByUser { get; set; }

    [Column("published_at")]
    public DateTimeOffset? PublishedAt { get; set; }

    [Column("retired_by")]
    public long? RetiredBy { get; set; }
    public UserAccount? RetiredByUser { get; set; }

    [Column("retired_at")]
    public DateTimeOffset? RetiredAt { get; set; }

    [Column("updated_at")]
    public DateTimeOffset? UpdatedAt { get; set; }

    [Column("available_from")]
    public DateOnly? AvailableFrom { get; set; }

    [Column("available_until")]
    public DateOnly? AvailableUntil { get; set; }

    [StringLength(200)]
    [Column("title")]
    public string? Title { get; set; }

    [StringLength(100)]
    [Column("category")]
    public string? Category { get; set; }

    [Column("description")]
    public string? Description { get; set; }

    [StringLength(1000)]
    [Column("skills")]
    public string? Skills { get; set; }

    [Column("duration_minutes")]
    public int? DurationMinutes { get; set; }

    [Column("is_mandatory")]
    public bool? IsMandatory { get; set; }

    [StringLength(30)]
    [Column("training_type")]
    public string? TrainingType { get; set; }

    [StringLength(500)]
    [Column("thumbnail_url")]
    public string? ThumbnailUrl { get; set; }

    [Column("certificate_validity_months")]
    public int? CertificateValidityMonths { get; set; }

    [Column("planned_audience_json")]
    public string? PlannedAudienceJson { get; set; }

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }

    [NotMapped]
    public bool HasMetadataSnapshot => !string.IsNullOrWhiteSpace(Title);

    public void CopyMetadataFrom(Course course)
    {
        Title = course.Title;
        Category = course.Category;
        Description = course.Description;
        Skills = course.Skills;
        DurationMinutes = course.DurationMinutes;
        IsMandatory = course.IsMandatory;
        TrainingType = course.TrainingType;
        ThumbnailUrl = course.ThumbnailUrl;
        CertificateValidityMonths = course.CertificateValidityMonths;
    }

    public void CopyMetadataFrom(CourseVersion? source, Course fallbackCourse)
    {
        if (source is not null && source.HasMetadataSnapshot)
        {
            Title = source.Title;
            Category = source.Category;
            Description = source.Description;
            Skills = source.Skills;
            DurationMinutes = source.DurationMinutes;
            IsMandatory = source.IsMandatory;
            TrainingType = source.TrainingType;
            ThumbnailUrl = source.ThumbnailUrl;
            CertificateValidityMonths = source.CertificateValidityMonths;
            return;
        }

        CopyMetadataFrom(fallbackCourse);
    }

    public void ApplyMetadataTo(Course course)
    {
        if (!HasMetadataSnapshot) return;
        course.Title = Title!;
        course.Category = Category;
        course.Description = Description;
        course.Skills = Skills;
        if (DurationMinutes.HasValue)
        {
            course.DurationMinutes = DurationMinutes;
        }
        if (IsMandatory.HasValue)
        {
            course.IsMandatory = IsMandatory.Value;
        }
        if (!string.IsNullOrWhiteSpace(TrainingType))
        {
            course.TrainingType = TrainingType;
        }
        course.ThumbnailUrl = ThumbnailUrl;
        course.CertificateValidityMonths = CertificateValidityMonths;
    }

    public string ResolveTitle(Course? fallback) => HasMetadataSnapshot ? Title! : (fallback?.Title ?? string.Empty);
    public string? ResolveCategory(Course? fallback) => HasMetadataSnapshot ? Category : fallback?.Category;
    public string? ResolveDescription(Course? fallback) => HasMetadataSnapshot ? Description : fallback?.Description;
    public string? ResolveSkills(Course? fallback) => HasMetadataSnapshot ? Skills : fallback?.Skills;
    public int? ResolveDurationMinutes(Course? fallback) => HasMetadataSnapshot ? (DurationMinutes ?? fallback?.DurationMinutes) : fallback?.DurationMinutes;
    public bool ResolveIsMandatory(Course? fallback) => HasMetadataSnapshot ? (IsMandatory ?? fallback?.IsMandatory ?? false) : (fallback?.IsMandatory ?? false);
    public string ResolveTrainingType(Course? fallback) => HasMetadataSnapshot ? (TrainingType ?? fallback?.TrainingType ?? "ONLINE") : (fallback?.TrainingType ?? "ONLINE");
    public string? ResolveThumbnailUrl(Course? fallback) => HasMetadataSnapshot ? ThumbnailUrl : fallback?.ThumbnailUrl;
    public int? ResolveCertificateValidityMonths(Course? fallback) => HasMetadataSnapshot ? CertificateValidityMonths : fallback?.CertificateValidityMonths;

    public List<CourseModule> Modules { get; set; } = new();
    public CourseQuiz? Quiz { get; set; }
    public List<CourseEnrollment> Enrollments { get; set; } = new();
    public List<CourseVersionPreAssignment> PreAssignments { get; set; } = new();
}

[Table("course_audience_companies")]
public sealed class CourseAudienceCompany
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("course_id")]
    public long CourseId { get; set; }
    public Course? Course { get; set; }

    [Column("company_id")]
    public long CompanyId { get; set; }
    public Company? Company { get; set; }

    [Column("all_departments")]
    public bool AllDepartments { get; set; } = true;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }
}

[Table("course_audience_departments")]
public sealed class CourseAudienceDepartment
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("course_id")]
    public long CourseId { get; set; }
    public Course? Course { get; set; }

    [Column("company_id")]
    public long CompanyId { get; set; }
    public Company? Company { get; set; }

    [Column("department_id")]
    public long DepartmentId { get; set; }
    public Department? Department { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }
}

[Table("course_modules")]
public sealed class CourseModule
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("course_id")]
    public long CourseId { get; set; }
    public Course? Course { get; set; }

    [Column("course_version_id")]
    public long? CourseVersionId { get; set; }
    public CourseVersion? Version { get; set; }

    [Required]
    [StringLength(200)]
    [Column("title")]
    public string Title { get; set; } = string.Empty;

    [Column("duration_minutes")]
    public int DurationMinutes { get; set; } = 10;

    [Column("sort_order")]
    public int SortOrder { get; set; } = 1;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset? UpdatedAt { get; set; }

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }

    public List<CourseContentBlock> Blocks { get; set; } = new();
}

public enum ContentBlockType
{
    Text,
    Markdown,
    Video,
    Pdf,
    Ppt,
    Image
}

[Table("course_content_blocks")]
public sealed class CourseContentBlock
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("module_id")]
    public long ModuleId { get; set; }
    public CourseModule? Module { get; set; }

    [Required]
    [StringLength(30)]
    [Column("block_type")]
    public string BlockType { get; set; } = "Text";

    [Required]
    [Column("content")]
    public string Content { get; set; } = string.Empty;

    [Column("sort_order")]
    public int SortOrder { get; set; } = 1;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset? UpdatedAt { get; set; }

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }
}

[Table("course_quizzes")]
public sealed class CourseQuiz
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("course_id")]
    public long CourseId { get; set; }
    public Course? Course { get; set; }

    [Column("course_version_id")]
    public long? CourseVersionId { get; set; }
    public CourseVersion? Version { get; set; }

    [Required]
    [StringLength(200)]
    [Column("title")]
    public string Title { get; set; } = "Final Assessment";

    [Column("passing_score")]
    public int PassingScore { get; set; } = 80;

    [Column("duration_minutes")]
    public int DurationMinutes { get; set; } = 15;

    [Column("max_attempts")]
    public int? MaxAttempts { get; set; }

    [Column("retake_cooldown_minutes")]
    public int? RetakeCooldownMinutes { get; set; }

    [Column("questions_to_draw")]
    public int? QuestionsToDraw { get; set; }

    [Column("shuffle_questions")]
    public bool ShuffleQuestions { get; set; } = true;

    [Column("shuffle_options")]
    public bool ShuffleOptions { get; set; } = true;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset? UpdatedAt { get; set; }

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }

    public List<QuizQuestion> Questions { get; set; } = new();
    public List<QuizAttempt> Attempts { get; set; } = new();
}

[Table("quiz_questions")]
public sealed class QuizQuestion
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("quiz_id")]
    public long QuizId { get; set; }
    public CourseQuiz? Quiz { get; set; }

    [Required]
    [StringLength(1000)]
    [Column("question_text")]
    public string QuestionText { get; set; } = string.Empty;

    [Column("correct_option_index")]
    public int CorrectOptionIndex { get; set; } = 0;

    [Column("sort_order")]
    public int SortOrder { get; set; } = 1;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset? UpdatedAt { get; set; }

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }

    public List<QuizOption> Options { get; set; } = new();
}

[Table("quiz_options")]
public sealed class QuizOption
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("question_id")]
    public long QuestionId { get; set; }
    public QuizQuestion? Question { get; set; }

    [Required]
    [StringLength(500)]
    [Column("option_text")]
    public string OptionText { get; set; } = string.Empty;

    [Column("option_index")]
    public int OptionIndex { get; set; } = 0;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset? UpdatedAt { get; set; }

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }
}

[Table("course_enrollments")]
public sealed class CourseEnrollment
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("company_id")]
    public long CompanyId { get; set; }
    public Company? Company { get; set; }

    [Column("course_id")]
    public long CourseId { get; set; }
    public Course? Course { get; set; }

    [Column("course_version_id")]
    public long? CourseVersionId { get; set; }
    public CourseVersion? Version { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    [Column("user_id")]
    public long? UserId { get; set; }
    public UserAccount? User { get; set; }

    [Required]
    [StringLength(30)]
    [Column("status")]
    public string Status { get; set; } = "In Progress";

    [StringLength(30)]
    [Column("enrol_source")]
    public string? EnrolSource { get; set; } = "SELF"; // SELF, AUTO_REQUIRED, ASSIGNED, COMPANY_AUDIENCE

    [Column("assigned_by_user_id")]
    public long? AssignedByUserId { get; set; }
    public UserAccount? AssignedByUser { get; set; }

    [Column("progress_percentage")]
    public int ProgressPercentage { get; set; } = 0;

    [Column("completed_items_csv")]
    public string CompletedItemsCsv { get; set; } = string.Empty;

    [Column("quiz_score")]
    public int? QuizScore { get; set; }

    [Column("recert_cycle")]
    public int RecertCycle { get; set; } = 1;

    [Column("recert_started_at")]
    public DateTimeOffset? RecertStartedAt { get; set; }

    [Column("enrolled_at")]
    public DateTimeOffset EnrolledAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("completion_date")]
    public DateTimeOffset? CompletionDate { get; set; }

    [Column("due_date")]
    public DateTimeOffset? DueDate { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset? UpdatedAt { get; set; }

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }

    [Column("removed_by_hr")]
    public bool RemovedByHr { get; set; }

    [Column("removal_reason")]
    [StringLength(255)]
    public string? RemovalReason { get; set; }

    public List<CourseCertificate> Certificates { get; set; } = new();

    [NotMapped]
    public CourseCertificate? Certificate => Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);

    public List<CourseEnrollmentProgress> Progress { get; set; } = new();
    public List<QuizAttempt> QuizAttempts { get; set; } = new();
    public List<EmployeeSkill> EarnedSkills { get; set; } = new();
}

[Table("course_certificates")]
public sealed class CourseCertificate
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("enrollment_id")]
    public long EnrollmentId { get; set; }
    public CourseEnrollment? Enrollment { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    [Column("course_id")]
    public long CourseId { get; set; }
    public Course? Course { get; set; }

    [Required]
    [StringLength(50)]
    [Column("certificate_code")]
    public string CertificateCode { get; set; } = string.Empty;

    [Column("issue_date")]
    public DateTimeOffset IssueDate { get; set; } = DateTimeOffset.UtcNow;

    [Column("expiry_date")]
    public DateTimeOffset? ExpiryDate { get; set; }

    [Column("superseded_at")]
    public DateTimeOffset? SupersededAt { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset? UpdatedAt { get; set; }

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }
}

[Table("course_enrollment_progress")]
public sealed class CourseEnrollmentProgress
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("enrollment_id")]
    public long EnrollmentId { get; set; }
    public CourseEnrollment? Enrollment { get; set; }

    [Column("module_id")]
    public long ModuleId { get; set; }
    public CourseModule? Module { get; set; }

    [Column("completed_at")]
    public DateTimeOffset CompletedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

[Table("quiz_attempts")]
public sealed class QuizAttempt
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("enrollment_id")]
    public long EnrollmentId { get; set; }
    public CourseEnrollment? Enrollment { get; set; }

    [Column("quiz_id")]
    public long QuizId { get; set; }
    public CourseQuiz? Quiz { get; set; }

    [Column("cycle")]
    public int Cycle { get; set; } = 1;

    [Column("started_at")]
    public DateTimeOffset StartedAt { get; set; }

    [Column("submitted_at")]
    public DateTimeOffset? SubmittedAt { get; set; }

    [Column("score")]
    public int? Score { get; set; }

    [Column("passed")]
    public bool? Passed { get; set; }

    [Column("answers_json")]
    public string? AnswersJson { get; set; } = "{}";

    [Column("question_paper_json")]
    public string? QuestionPaperJson { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

[Table("course_target_departments")]
public sealed class CourseTargetDepartment
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("course_id")]
    public long CourseId { get; set; }
    public Course? Course { get; set; }

    [Column("department_id")]
    public long DepartmentId { get; set; }
    public Department? Department { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }
}

[Table("course_target_employees")]
public sealed class CourseTargetEmployee
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("course_id")]
    public long CourseId { get; set; }
    public Course? Course { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }
}

[Table("course_version_pre_assignments")]
public sealed class CourseVersionPreAssignment
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("company_id")]
    public long CompanyId { get; set; }
    public Company? Company { get; set; }

    [Column("course_id")]
    public long CourseId { get; set; }
    public Course? Course { get; set; }

    [Column("course_version_id")]
    public long CourseVersionId { get; set; }
    public CourseVersion? Version { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    [Column("due_days_override")]
    public int? DueDaysOverride { get; set; }

    [Column("explicit_due_date")]
    public DateOnly? ExplicitDueDate { get; set; }

    [Column("assigned_by_user_id")]
    public long? AssignedByUserId { get; set; }
    public UserAccount? AssignedByUser { get; set; }

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("updated_at")]
    public DateTimeOffset? UpdatedAt { get; set; }

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }
}


[Table("employee_skills")]
public sealed class EmployeeSkill
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("company_id")]
    public long CompanyId { get; set; }
    public Company? Company { get; set; }

    [Column("employee_id")]
    public long EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    [Required]
    [StringLength(100)]
    [Column("skill_name")]
    public string SkillName { get; set; } = string.Empty;

    [Column("course_id")]
    public long CourseId { get; set; }
    public Course? Course { get; set; }

    [Column("enrollment_id")]
    public long? EnrollmentId { get; set; }
    public CourseEnrollment? Enrollment { get; set; }

    [Column("earned_at")]
    public DateTimeOffset EarnedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("created_at")]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Column("deleted_at")]
    public DateTimeOffset? DeletedAt { get; set; }
}