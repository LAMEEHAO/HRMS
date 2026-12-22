using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class CourseEditModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    IHrmsAuditWriter audit,
    ICourseContentService? courseContent = null,
    ICourseVersionService? versionService = null,
    ICompanyTimeService? companyTime = null,
    ILearningFileStore? fileStore = null) : PageModel
{
    private readonly ICourseContentService _courseContent = courseContent ?? new CourseContentService(db);
    private readonly ICourseVersionService _versionService = versionService
        ?? new CourseVersionService(db, navigation, companyContext, audit, courseContent ?? new CourseContentService(db));
    private readonly ICompanyTimeService _companyTime = companyTime ?? new CompanyTimeService(db, companyContext);
    private readonly ILearningFileStore _fileStore = fileStore ?? new LearningFileStore(Path.Combine(Directory.GetCurrentDirectory(), "App_Data"), db);

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool IsNew => CourseId == null || CourseId == 0;

    [BindProperty]
    public long? CourseId { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? VersionId { get; set; }

    [BindProperty]
    public string? SubmitAction { get; set; }

    [BindProperty]
    public CourseInputForm Input { get; set; } = new();

    public List<CourseVersionSummary> Versions { get; private set; } = new();
    public CourseVersionSummary? CurrentVersion { get; private set; }
    public bool IsReadOnlyContent { get; private set; }
    public bool IsRetiredVersion => string.Equals(CurrentVersion?.Status, "Retired", StringComparison.OrdinalIgnoreCase);
    public bool IsPublishedVersion => string.Equals(CurrentVersion?.Status, "Published", StringComparison.OrdinalIgnoreCase);
    public bool HasDraftVersion { get; private set; }
    public long? DraftVersionId { get; private set; }
    public int? DraftVersionNo { get; private set; }
    public int CurrentVersionPreAssignedCount { get; private set; }
    public bool CanAssignUsers { get; private set; }

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed class CourseInputForm
    {
        [Required(ErrorMessage = "Course title is required.")]
        [StringLength(200)]
        public string Title { get; set; } = string.Empty;

        [StringLength(100)]
        public string? Category { get; set; }

        public string? Description { get; set; }

        [StringLength(1000)]
        public string? Skills { get; set; }

        [Range(0, 100000)]
        public int DurationMinutes { get; set; } = 10;

        public bool IsMandatory { get; set; }

        public string TrainingType { get; set; } = "ONLINE";

        public string Status { get; set; } = "Draft";

        public string? ThumbnailUrl { get; set; }

        [Range(1, 120)]
        public int? CertificateValidityMonths { get; set; }

        public DateOnly? AvailableFrom { get; set; }

        public DateOnly? AvailableUntil { get; set; }

        [StringLength(500)]
        public string? ChangeNote { get; set; }

        // Default new courses to Assigned Only (audience & user assignments managed on /Learning/AssignUsers)
        public string TargetAudienceType { get; set; } = "ASSIGNED_ONLY";

        public bool AutoEnroll { get; set; } = false;

        [Range(1, 365)]
        public int? DueDays { get; set; }

        // Modules
        public List<ModuleInput> Modules { get; set; } = new();

        // Quiz
        public bool EnableQuiz { get; set; } = false;
        public string QuizTitle { get; set; } = "Final Assessment";
        public int QuizPassingScore { get; set; } = 80;
        public int QuizDurationMinutes { get; set; } = 15;
        public int? QuizMaxAttempts { get; set; }
        public int? QuizRetakeCooldownMinutes { get; set; }
        public int? QuizQuestionsToDraw { get; set; }
        public bool QuizShuffleQuestions { get; set; } = true;
        public bool QuizShuffleOptions { get; set; } = true;
        public List<QuestionInput> QuizQuestions { get; set; } = new();
    }

    public sealed class BlockInput
    {
        public long? Id { get; set; }
        public string BlockType { get; set; } = "Text";
        public string Content { get; set; } = string.Empty;
    }

    public sealed class ModuleInput
    {
        public long? Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public int DurationMinutes { get; set; } = 10;
        public string BlockType { get; set; } = "Text";
        public string Content { get; set; } = string.Empty;
        public List<BlockInput> Blocks { get; set; } = new();
    }

    public sealed class QuestionInput
    {
        public long? Id { get; set; }
        public string QuestionText { get; set; } = string.Empty;
        public int CorrectOptionIndex { get; set; } = 0;
        public string Option0 { get; set; } = string.Empty;
        public string Option1 { get; set; } = string.Empty;
        public string Option2 { get; set; } = string.Empty;
        public string Option3 { get; set; } = string.Empty;
    }

    private async Task<bool> AuthorizeAccessAsync(bool isCreating, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null) return false;

        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        CanAssignUsers = assignAccess is not null;

        return isCreating ? access.CanCreate : (access.CanEdit || access.CanCreate);
    }

    private async Task<(Course? Course, CourseVersion? SelectedVersion)> LoadVersionStateAsync(
        long courseId,
        long companyId,
        long? requestedVersionId,
        CancellationToken ct)
    {
        await _versionService.EnsureDefaultVersionAsync(courseId, ct);

        var course = await db.Courses
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.Versions.Where(v => v.DeletedAt == null))
                .ThenInclude(v => v.Modules.Where(m => m.DeletedAt == null))
            .Include(c => c.Versions.Where(v => v.DeletedAt == null))
                .ThenInclude(v => v.Quiz)
                    .ThenInclude(q => q!.Questions.Where(qn => qn.DeletedAt == null))
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null || course.CompanyId != companyId)
        {
            return (course, null);
        }

        var enrollmentCounts = await db.CourseEnrollments
            .AsNoTracking()
            .Where(e => e.CourseId == courseId && e.DeletedAt == null && !e.RemovedByHr)
            .GroupBy(e => new { e.CourseVersionId, IsCompleted = e.Status == "Completed" })
            .Select(g => new { g.Key.CourseVersionId, g.Key.IsCompleted, Count = g.Count() })
            .ToListAsync(ct);

        var today = await _companyTime.GetTodayForCompanyAsync(companyId, ct);

        Versions = course.Versions
            .Where(v => v.DeletedAt == null)
            .OrderByDescending(v => v.VersionNo)
            .Select(v =>
            {
                var activeCount = enrollmentCounts
                    .Where(ec => ec.CourseVersionId == v.Id && !ec.IsCompleted)
                    .Sum(ec => ec.Count);
                var completedCount = enrollmentCounts
                    .Where(ec => ec.CourseVersionId == v.Id && ec.IsCompleted)
                    .Sum(ec => ec.Count);
                var quizActive = v.Quiz != null && v.Quiz.DeletedAt == null;
                var bankCount = quizActive ? v.Quiz!.Questions.Count(q => q.DeletedAt == null) : 0;

                return new CourseVersionSummary(
                    v.Id,
                    v.VersionNo,
                    v.Status,
                    v.ChangeNote,
                    v.AvailableFrom,
                    v.AvailableUntil,
                    _versionService.GetAvailabilityState(v, today),
                    v.CreatedAt,
                    v.PublishedAt,
                    v.RetiredAt,
                    v.Modules.Count(m => m.DeletedAt == null),
                    quizActive,
                    quizActive ? v.Quiz!.QuestionsToDraw : null,
                    bankCount,
                    activeCount,
                    completedCount
                );
            })
            .ToList();

        var draftSummary = Versions.FirstOrDefault(v =>
            string.Equals(v.Status, "Draft", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(v.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase));
        HasDraftVersion = draftSummary is not null;
        DraftVersionId = draftSummary?.Id;
        DraftVersionNo = draftSummary?.VersionNo;

        var selectedVersion = (requestedVersionId.HasValue
            ? course.Versions.FirstOrDefault(v => v.Id == requestedVersionId.Value && v.DeletedAt == null)
            : null)
            ?? course.Versions
                .Where(v => v.DeletedAt == null && (v.Status == "Draft" || v.Status == "PendingApproval"))
                .OrderByDescending(v => v.VersionNo)
                .FirstOrDefault()
            ?? course.Versions
                .Where(v => v.DeletedAt == null && v.Status == "Published")
                .OrderByDescending(v => v.VersionNo)
                .FirstOrDefault()
            ?? course.Versions
                .Where(v => v.DeletedAt == null)
                .OrderByDescending(v => v.VersionNo)
                .FirstOrDefault();

        if (selectedVersion is not null)
        {
            VersionId = selectedVersion.Id;
            CurrentVersion = Versions.FirstOrDefault(v => v.Id == selectedVersion.Id);
            IsReadOnlyContent = !string.Equals(selectedVersion.Status, "Draft", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(selectedVersion.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase);

            if (!IsReadOnlyContent)
            {
                CurrentVersionPreAssignedCount = await db.CourseVersionPreAssignments
                    .AsNoTracking()
                    .CountAsync(p => p.CourseVersionId == selectedVersion.Id
                        && p.CompanyId == companyId
                        && p.DeletedAt == null
                        && p.Employee != null
                        && p.Employee.DeletedAt == null
                        && p.Employee.IsActive, ct);
            }
            else
            {
                CurrentVersionPreAssignedCount = 0;
            }
        }

        return (course, selectedVersion);
    }

    public async Task<IActionResult> OnGetAsync(
        long? id,
        string? roleDashboard,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        if (!await AuthorizeAccessAsync(id == null || id == 0, ct)) return Forbid();

        CourseId = id;

        if (id.HasValue && id.Value > 0)
        {
            var (course, selectedVersion) = await LoadVersionStateAsync(id.Value, companyId.Value, VersionId, ct);
            if (course is null) return NotFound();
            if (course.CompanyId != companyId.Value) return Forbid();
            if (selectedVersion is null) return NotFound();

            var (loadedModules, loadedQuiz) = await _courseContent.LoadVersionContentAsync(course.Id, selectedVersion.Id, ct);
            var modulesTotal = loadedModules.Sum(m => Math.Max(0, m.DurationMinutes));

            Input = new CourseInputForm
            {
                Title = selectedVersion.ResolveTitle(course),
                Category = selectedVersion.ResolveCategory(course),
                Description = selectedVersion.ResolveDescription(course),
                Skills = selectedVersion.ResolveSkills(course),
                DurationMinutes = modulesTotal > 0 ? modulesTotal : (selectedVersion.ResolveDurationMinutes(course) ?? 0),
                IsMandatory = selectedVersion.ResolveIsMandatory(course),
                TrainingType = selectedVersion.ResolveTrainingType(course),
                Status = selectedVersion.Status,
                ThumbnailUrl = selectedVersion.ResolveThumbnailUrl(course),
                CertificateValidityMonths = selectedVersion.ResolveCertificateValidityMonths(course),
                AvailableFrom = selectedVersion.AvailableFrom,
                AvailableUntil = selectedVersion.AvailableUntil,
                ChangeNote = selectedVersion.ChangeNote,
                TargetAudienceType = course.TargetAudienceType ?? "ASSIGNED_ONLY",
                AutoEnroll = course.AutoEnroll,
                DueDays = course.DueDays,
                Modules = loadedModules.Select(m => new ModuleInput
                {
                    Id = m.Id,
                    Title = m.Title,
                    DurationMinutes = m.DurationMinutes,
                    BlockType = m.BlockType,
                    Content = m.Content,
                    Blocks = m.Blocks.Select(b => new BlockInput
                    {
                        Id = b.Id,
                        BlockType = b.BlockType,
                        Content = b.Content
                    }).ToList()
                }).ToList(),
                EnableQuiz = loadedQuiz.EnableQuiz,
                QuizTitle = loadedQuiz.QuizTitle,
                QuizPassingScore = loadedQuiz.QuizPassingScore,
                QuizDurationMinutes = loadedQuiz.QuizDurationMinutes,
                QuizMaxAttempts = loadedQuiz.QuizMaxAttempts,
                QuizRetakeCooldownMinutes = loadedQuiz.QuizRetakeCooldownMinutes,
                QuizQuestionsToDraw = loadedQuiz.QuestionsToDraw,
                QuizShuffleQuestions = loadedQuiz.ShuffleQuestions,
                QuizShuffleOptions = loadedQuiz.ShuffleOptions,
                QuizQuestions = loadedQuiz.Questions.Select(q => new QuestionInput
                {
                    Id = q.Id,
                    QuestionText = q.QuestionText,
                    CorrectOptionIndex = q.CorrectOptionIndex,
                    Option0 = q.Option0,
                    Option1 = q.Option1,
                    Option2 = q.Option2,
                    Option3 = q.Option3
                }).ToList()
            };
        }
        else
        {
            // Seed defaults for new course: Draft, Assigned Only, Quiz disabled by default
            Input = new CourseInputForm
            {
                Title = "",
                Category = "Technical",
                DurationMinutes = 10,
                Status = "Draft",
                TargetAudienceType = "ASSIGNED_ONLY",
                AutoEnroll = false,
                Modules = new List<ModuleInput>
                {
                    new() { Title = "Module 1: Introduction", DurationMinutes = 10, BlockType = "Text", Content = string.Empty, Blocks = new List<BlockInput>() }
                },
                EnableQuiz = false,
                QuizTitle = "Final Assessment",
                QuizPassingScore = 80,
                QuizDurationMinutes = 10,
                QuizQuestionsToDraw = null,
                QuizShuffleQuestions = true,
                QuizShuffleOptions = true,
                QuizQuestions = new List<QuestionInput>()
            };
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? roleDashboard, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var isCreating = !CourseId.HasValue || CourseId.Value == 0;
        if (!await AuthorizeAccessAsync(isCreating, ct)) return Forbid();

        if (!string.IsNullOrWhiteSpace(Input.ThumbnailUrl) && !LearningUrlValidator.IsValidResourceUrl(Input.ThumbnailUrl))
        {
            ModelState.AddModelError("Input.ThumbnailUrl", Loc.T("Thumbnail URL must use https (or a safe local upload path)."));
        }

        if (Input.AvailableFrom.HasValue && Input.AvailableUntil.HasValue && Input.AvailableUntil.Value < Input.AvailableFrom.Value)
        {
            ModelState.AddModelError("Input.AvailableUntil", Loc.T("End date cannot be earlier than start date."));
        }

        Course? existingCourseCheck = null;
        CourseVersion? targetVersionCheck = null;

        if (!isCreating)
        {
            (existingCourseCheck, targetVersionCheck) = await LoadVersionStateAsync(CourseId!.Value, companyId.Value, VersionId, ct);
            if (existingCourseCheck is null) return NotFound();
            if (existingCourseCheck.CompanyId != companyId.Value) return Forbid();
            if (targetVersionCheck is null) return NotFound();

            if (string.Equals(targetVersionCheck.Status, "Retired", StringComparison.OrdinalIgnoreCase))
            {
                ErrorMessage = Loc.T("Retired versions cannot be edited. Create a new version copied from this version instead.");
                return RedirectToPage(new { id = CourseId!.Value, versionId = targetVersionCheck.Id, roleDashboard });
            }
        }

        var isDraftEdit = isCreating
            || string.Equals(targetVersionCheck!.Status, "Draft", StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetVersionCheck!.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase);

        var moduleInputs = new List<ModuleContentInput>();
        QuizContentInput? quizInput = null;

        if (isDraftEdit)
        {
            moduleInputs = Input.Modules.Select(m => new ModuleContentInput
            {
                Id = m.Id,
                Title = m.Title,
                DurationMinutes = m.DurationMinutes,
                BlockType = m.BlockType,
                Content = m.Content,
                Blocks = m.Blocks.Select(b => new ModuleBlockContentInput
                {
                    Id = b.Id,
                    BlockType = b.BlockType,
                    Content = b.Content
                }).ToList()
            }).ToList();

            quizInput = new QuizContentInput
            {
                EnableQuiz = Input.EnableQuiz,
                QuizTitle = Input.QuizTitle,
                QuizPassingScore = Input.QuizPassingScore,
                QuizDurationMinutes = Input.QuizDurationMinutes,
                QuizMaxAttempts = Input.QuizMaxAttempts,
                QuizRetakeCooldownMinutes = Input.QuizRetakeCooldownMinutes,
                QuestionsToDraw = Input.QuizQuestionsToDraw,
                ShuffleQuestions = Input.QuizShuffleQuestions,
                ShuffleOptions = Input.QuizShuffleOptions,
                Questions = Input.QuizQuestions.Select(q => new QuestionContentInput
                {
                    Id = q.Id,
                    QuestionText = q.QuestionText,
                    CorrectOptionIndex = q.CorrectOptionIndex,
                    Option0 = q.Option0,
                    Option1 = q.Option1,
                    Option2 = q.Option2,
                    Option3 = q.Option3
                }).ToList()
            };

            var contentErrors = _courseContent.ValidateContent(moduleInputs, quizInput);
            foreach (var err in contentErrors)
            {
                ModelState.AddModelError(err.Field, err.Message);
            }
        }

        if (!ModelState.IsValid)
        {
            if (!isCreating && targetVersionCheck is not null && !isDraftEdit)
            {
                // Restore disabled Step 2 & 3 content so UI keeps showing read-only syllabus/quiz on validation error
                var (loadedModules, loadedQuiz) = await _courseContent.LoadVersionContentAsync(existingCourseCheck!.Id, targetVersionCheck.Id, ct);
                Input.Modules = loadedModules.Select(m => new ModuleInput
                {
                    Id = m.Id,
                    Title = m.Title,
                    DurationMinutes = m.DurationMinutes,
                    BlockType = m.BlockType,
                    Content = m.Content,
                    Blocks = m.Blocks.Select(b => new BlockInput
                    {
                        Id = b.Id,
                        BlockType = b.BlockType,
                        Content = b.Content
                    }).ToList()
                }).ToList();
                Input.EnableQuiz = loadedQuiz.EnableQuiz;
                Input.QuizTitle = loadedQuiz.QuizTitle;
                Input.QuizPassingScore = loadedQuiz.QuizPassingScore;
                Input.QuizDurationMinutes = loadedQuiz.QuizDurationMinutes;
                Input.QuizMaxAttempts = loadedQuiz.QuizMaxAttempts;
                Input.QuizRetakeCooldownMinutes = loadedQuiz.QuizRetakeCooldownMinutes;
                Input.QuizQuestionsToDraw = loadedQuiz.QuestionsToDraw;
                Input.QuizShuffleQuestions = loadedQuiz.ShuffleQuestions;
                Input.QuizShuffleOptions = loadedQuiz.ShuffleOptions;
                Input.QuizQuestions = loadedQuiz.Questions.Select(q => new QuestionInput
                {
                    Id = q.Id,
                    QuestionText = q.QuestionText,
                    CorrectOptionIndex = q.CorrectOptionIndex,
                    Option0 = q.Option0,
                    Option1 = q.Option1,
                    Option2 = q.Option2,
                    Option3 = q.Option3
                }).ToList();
            }
            return Page();
        }

        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentUserId);
        var now = DateTimeOffset.UtcNow;

        Course course;
        long savedVersionId = 0;

        if (!isCreating)
        {
            course = await db.Courses
                .FirstOrDefaultAsync(c => c.Id == CourseId!.Value && c.DeletedAt == null, ct)
                ?? throw new InvalidOperationException("Course not found.");

            if (course.CompanyId != companyId.Value) return Forbid();
            course.UpdatedAt = now;
            course.UpdatedBy = currentUserId > 0 ? currentUserId : null;
        }
        else
        {
            course = new Course
            {
                CompanyId = companyId.Value,
                Status = "Draft",
                TargetAudienceType = "ASSIGNED_ONLY",
                AutoEnroll = false,
                DueDays = null,
                CreatedAt = now,
                CreatedBy = currentUserId > 0 ? currentUserId : null
            };
            db.Courses.Add(course);
        }

        var trimmedTitle = Input.Title.Trim();
        var trimmedCategory = Input.Category?.Trim();
        var trimmedDescription = Input.Description?.Trim();
        var trimmedSkills = Input.Skills?.Trim();
        var trimmedThumb = string.IsNullOrWhiteSpace(Input.ThumbnailUrl) ? null : Input.ThumbnailUrl.Trim();

        if (isDraftEdit)
        {
            var computedDuration = moduleInputs.Sum(m => Math.Max(0, m.DurationMinutes));
            var effectiveDuration = computedDuration > 0 ? computedDuration : Math.Max(1, Input.DurationMinutes);
            var hasOtherReleasedVersion = !isCreating
                && existingCourseCheck is not null
                && existingCourseCheck.Versions.Any(v =>
                    v.DeletedAt == null
                    && v.Id != targetVersionCheck!.Id
                    && (string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(v.Status, "Retired", StringComparison.OrdinalIgnoreCase)));

            if (isCreating || !hasOtherReleasedVersion)
            {
                course.Title = trimmedTitle;
                course.Category = trimmedCategory;
                course.Description = trimmedDescription;
                course.Skills = trimmedSkills;
                course.DurationMinutes = effectiveDuration;
                course.IsMandatory = Input.IsMandatory;
                course.TrainingType = Input.TrainingType;
                course.ThumbnailUrl = trimmedThumb;
                course.CertificateValidityMonths = Input.CertificateValidityMonths;
            }

            var strategy = db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                var ownsTx = db.Database.CurrentTransaction is null;
                await using var tx = ownsTx ? await db.Database.BeginTransactionAsync(ct) : null;

                await db.SaveChangesAsync(ct);

                CourseVersion targetVersion;
                if (isCreating)
                {
                    targetVersion = new CourseVersion
                    {
                        CourseId = course.Id,
                        VersionNo = 1,
                        Status = "Draft",
                        ChangeNote = string.IsNullOrWhiteSpace(Input.ChangeNote) ? "Initial version" : Input.ChangeNote.Trim(),
                        AvailableFrom = Input.AvailableFrom,
                        AvailableUntil = Input.AvailableUntil,
                        CreatedAt = now,
                        CreatedBy = currentUserId > 0 ? currentUserId : null
                    };
                    targetVersion.CopyMetadataFrom(course);
                    db.CourseVersions.Add(targetVersion);
                    await db.SaveChangesAsync(ct);
                }
                else
                {
                    targetVersion = await db.CourseVersions
                        .FirstOrDefaultAsync(v => v.Id == targetVersionCheck!.Id && v.CourseId == course.Id && v.DeletedAt == null, ct)
                        ?? throw new InvalidOperationException("Course version not found.");

                    targetVersion.Title = trimmedTitle;
                    targetVersion.Category = trimmedCategory;
                    targetVersion.Description = trimmedDescription;
                    targetVersion.Skills = trimmedSkills;
                    targetVersion.DurationMinutes = effectiveDuration;
                    targetVersion.IsMandatory = Input.IsMandatory;
                    targetVersion.TrainingType = Input.TrainingType;
                    targetVersion.ThumbnailUrl = trimmedThumb;
                    targetVersion.CertificateValidityMonths = Input.CertificateValidityMonths;
                    targetVersion.AvailableFrom = Input.AvailableFrom;
                    targetVersion.AvailableUntil = Input.AvailableUntil;
                    if (!string.IsNullOrWhiteSpace(Input.ChangeNote))
                    {
                        targetVersion.ChangeNote = Input.ChangeNote.Trim();
                    }
                    targetVersion.UpdatedAt = now;
                }

                savedVersionId = targetVersion.Id;

                var contentSaveResult = await _courseContent.SaveVersionContentAsync(
                    course.Id,
                    targetVersion.Id,
                    moduleInputs,
                    quizInput,
                    currentUserId,
                    ct
                );
                if (!contentSaveResult.Succeeded)
                {
                    throw new InvalidOperationException(contentSaveResult.Message);
                }

                audit.Record(
                    "Course",
                    isCreating ? AuditAction.Create : AuditAction.Update,
                    course.Id,
                    isCreating
                        ? $"Created course '{trimmedTitle}' (v{targetVersion.VersionNo} Draft)"
                        : $"Updated draft v{targetVersion.VersionNo} for course '{trimmedTitle}'",
                    new
                    {
                        action = isCreating ? "create" : "edit_draft",
                        courseId = course.Id,
                        courseTitle = trimmedTitle,
                        versionId = targetVersion.Id,
                        versionNo = targetVersion.VersionNo,
                        availableFrom = Input.AvailableFrom?.ToString("yyyy-MM-dd"),
                        availableUntil = Input.AvailableUntil?.ToString("yyyy-MM-dd"),
                        targetAudience = course.TargetAudienceType,
                        companyId = course.CompanyId
                    }
                );

                await db.SaveChangesAsync(ct);
                if (tx is not null)
                {
                    await tx.CommitAsync(ct);
                }
            });

            var wantsPublish = string.Equals(SubmitAction, "publish", StringComparison.OrdinalIgnoreCase)
                || string.Equals(Input.Status, "Published", StringComparison.OrdinalIgnoreCase);

            if (wantsPublish)
            {
                var pubResult = await _versionService.PublishVersionAsync(course.Id, savedVersionId, User, ct);
                if (!pubResult.Succeeded)
                {
                    ErrorMessage = pubResult.Message;
                    Message = isCreating
                        ? Loc.T("Course '{0}' was saved as a Draft, but could not be published yet.", trimmedTitle)
                        : Loc.T("Draft v{0} saved, but publishing failed.", targetVersionCheck?.VersionNo ?? 1);
                    return RedirectToPage(new { id = course.Id, versionId = savedVersionId, roleDashboard });
                }

                Message = isCreating
                    ? Loc.T("Course '{0}' created and published! Assign employees on Assign Users.", trimmedTitle)
                    : Loc.T("Course '{0}' (v{1}) published successfully.", trimmedTitle, targetVersionCheck?.VersionNo ?? 1);
                if (pubResult.PreAssignedEnrolledCount > 0)
                {
                    Message += " " + Loc.T("{0} pre-assigned learner(s) enrolled.", pubResult.PreAssignedEnrolledCount);
                }
                return RedirectToPage(new { id = course.Id, versionId = savedVersionId, roleDashboard });
            }

            Message = isCreating
                ? Loc.T("Course '{0}' created as Draft v1.", trimmedTitle)
                : Loc.T("Draft changes for '{0}' saved successfully.", trimmedTitle);
            return RedirectToPage(new { id = course.Id, versionId = savedVersionId, roleDashboard });
        }
        else
        {
            // Editing metadata & availability dates ONLY on a Published version (content stays locked, learner progress untouched)
            course.Title = trimmedTitle;
            course.Category = trimmedCategory;
            course.Description = trimmedDescription;
            course.Skills = trimmedSkills;
            course.IsMandatory = Input.IsMandatory;
            course.TrainingType = Input.TrainingType;
            course.ThumbnailUrl = trimmedThumb;
            course.CertificateValidityMonths = Input.CertificateValidityMonths;

            var (pubModules, _) = await _courseContent.LoadVersionContentAsync(course.Id, targetVersionCheck!.Id, ct);
            var versionModuleTotal = pubModules.Sum(m => Math.Max(0, m.DurationMinutes));
            if (versionModuleTotal > 0)
            {
                course.DurationMinutes = versionModuleTotal;
            }

            var trackedPubVer = await db.CourseVersions
                .FirstOrDefaultAsync(v => v.Id == targetVersionCheck.Id && v.CourseId == course.Id && v.DeletedAt == null, ct);
            if (trackedPubVer is not null)
            {
                trackedPubVer.CopyMetadataFrom(course);
                trackedPubVer.UpdatedAt = now;
            }

            await db.SaveChangesAsync(ct);

            var dateRes = await _versionService.UpdateAvailabilityDatesAsync(
                course.Id,
                targetVersionCheck!.Id,
                Input.AvailableFrom,
                Input.AvailableUntil,
                User,
                ct
            );
            if (!dateRes.Succeeded)
            {
                ErrorMessage = dateRes.Message;
                return RedirectToPage(new { id = course.Id, versionId = targetVersionCheck.Id, roleDashboard });
            }

            audit.Record(
                "Course",
                AuditAction.Update,
                course.Id,
                $"Updated course details and availability dates for '{course.Title}' (v{targetVersionCheck.VersionNo})",
                new
                {
                    action = "edit_published_metadata",
                    courseId = course.Id,
                    courseTitle = course.Title,
                    versionId = targetVersionCheck.Id,
                    versionNo = targetVersionCheck.VersionNo,
                    availableFrom = Input.AvailableFrom?.ToString("yyyy-MM-dd"),
                    availableUntil = Input.AvailableUntil?.ToString("yyyy-MM-dd"),
                    companyId = course.CompanyId
                }
            );
            await db.SaveChangesAsync(ct);

            Message = Loc.T("Course details and availability dates updated for '{0}' (v{1}).", course.Title, targetVersionCheck.VersionNo);
            return RedirectToPage(new { id = course.Id, versionId = targetVersionCheck.Id, roleDashboard });
        }
    }

    public async Task<IActionResult> OnPostCreateNewVersionAsync(
        long courseId,
        long? sourceVersionId,
        string? changeNote,
        string? roleDashboard,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();
        if (!await AuthorizeAccessAsync(false, ct)) return Forbid();

        var res = await _versionService.CreateNewVersionFromAsync(courseId, sourceVersionId, User, changeNote, ct);
        if (!res.Succeeded)
        {
            ErrorMessage = res.Message;
            var redirectVersion = res.ExistingDraftVersionId ?? sourceVersionId;
            return RedirectToPage(new { id = courseId, versionId = redirectVersion, roleDashboard });
        }

        Message = res.Message;
        return RedirectToPage(new { id = courseId, versionId = res.VersionId, roleDashboard });
    }

    public async Task<IActionResult> OnPostPublishVersionAsync(
        long courseId,
        long versionId,
        string? roleDashboard,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();
        if (!await AuthorizeAccessAsync(false, ct)) return Forbid();

        var res = await _versionService.PublishVersionAsync(courseId, versionId, User, ct);
        if (!res.Succeeded)
        {
            ErrorMessage = res.Message;
        }
        else
        {
            Message = res.Message;
        }

        return RedirectToPage(new { id = courseId, versionId, roleDashboard });
    }

    public async Task<IActionResult> OnPostUploadBlockFileAsync(
        IFormFile? file,
        string? blockType,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();
        if (!await AuthorizeAccessAsync(false, ct)) return Forbid();

        var result = await _fileStore.SaveBlockFileAsync(file, blockType ?? "Pdf", ct);
        if (!result.Succeeded)
        {
            return BadRequest(new { error = result.ErrorMessage });
        }

        LearningAssetDelivery.AllowUploadPreview(HttpContext, result.Url!);
        return new JsonResult(new
        {
            url = result.Url,
            fileName = result.DisplayFileName,
            sizeBytes = result.FileSizeBytes
        });
    }
}
