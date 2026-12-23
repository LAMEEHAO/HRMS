using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class SharedCourseEditModel(
    ISharedCourseLibraryService sharedLibrary,
    INavigationPermissionService navigation,
    HrmsDbContext db,
    ICourseContentService? courseContent = null,
    ILearningFileStore? fileStore = null) : PageModel
{
    private readonly ICourseContentService _courseContent = courseContent ?? new CourseContentService(db);
    private readonly ILearningFileStore _fileStore = fileStore ?? new LearningFileStore(Path.Combine(Directory.GetCurrentDirectory(), "App_Data"), db);

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool IsNew => Input.CourseId == null || Input.CourseId == 0;
    public bool IsReadOnly { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanApprove { get; private set; }

    public List<CourseVersionSummary> Versions { get; private set; } = new();
    public CourseVersionSummary? CurrentVersion { get; private set; }
    public bool HasDraftVersion { get; private set; }
    public long? DraftVersionId { get; private set; }
    public int? DraftVersionNo { get; private set; }
    public string? DraftVersionStatus { get; private set; }
    public bool CurrentVersionHasPlannedAudience { get; private set; }

    [BindProperty]
    public SharedCourseFormInput Input { get; set; } = new();

    [BindProperty]
    public long? CopySourceVersionId { get; set; }

    [BindProperty]
    public string? CopyChangeNote { get; set; }

    public List<CompanyAudienceOption> AvailableCompanies { get; private set; } = new();

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed class SharedCourseFormInput
    {
        public long? CourseId { get; set; }
        public long? VersionId { get; set; }
        public int VersionNo { get; set; } = 1;
        public string VersionStatus { get; set; } = "Draft";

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

        [Range(1, 120)]
        public int? CertificateValidityMonths { get; set; }

        public string? ThumbnailUrl { get; set; }

        [Range(1, 365)]
        public int? DueDays { get; set; }

        public DateOnly? AvailableFrom { get; set; }
        public DateOnly? AvailableUntil { get; set; }

        [Required]
        public string EnrolmentMode { get; set; } = "ASSIGNED_ONLY"; // ASSIGNED_ONLY, SELF, REQUIRED

        [Required]
        public string AudienceScope { get; set; } = "ALL"; // ALL, SELECTED

        public List<long> SelectedCompanyIds { get; set; } = new();
        public List<long> AllDepartmentsCompanyIds { get; set; } = new();
        public List<string> SelectedDepartmentKeys { get; set; } = new(); // format: "{companyId}_{departmentId}"

        [StringLength(500)]
        public string? ChangeNote { get; set; }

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

    public sealed record CompanyAudienceOption(
        long CompanyId,
        string CompanyName,
        string CompanyCode,
        List<DepartmentOption> Departments
    );

    public sealed record DepartmentOption(
        long DepartmentId,
        string DepartmentName,
        string DepartmentCode
    );

    public async Task<IActionResult> OnGetAsync(long? id, long? versionId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct))
        {
            return Forbid();
        }

        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var access = await sharedLibrary.GetAccessAsync(User, ct);
        if (access is null) return Forbid();

        await PopulateAccessFlagsAsync(access, ct);

        if (id.HasValue && id.Value > 0)
        {
            var course = await sharedLibrary.GetCourseAsync(id.Value, ct);
            if (course is null) return NotFound();

            var version = (versionId.HasValue
                ? course.Versions.FirstOrDefault(v => v.Id == versionId.Value && v.DeletedAt == null)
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

            await LoadVersionsAsync(course, version?.Id, ct);

            IsReadOnly = string.Equals(version?.Status, "Published", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(version?.Status, "Retired", StringComparison.OrdinalIgnoreCase);

            Input = new SharedCourseFormInput
            {
                CourseId = course.Id,
                VersionId = version?.Id,
                VersionNo = version?.VersionNo ?? 1,
                VersionStatus = version?.Status ?? course.Status,
                Title = version is not null ? version.ResolveTitle(course) : course.Title,
                Category = version is not null ? version.ResolveCategory(course) : course.Category,
                Description = version is not null ? version.ResolveDescription(course) : course.Description,
                Skills = version is not null ? version.ResolveSkills(course) : course.Skills,
                DurationMinutes = (version is not null ? version.ResolveDurationMinutes(course) : course.DurationMinutes) ?? 30,
                CertificateValidityMonths = version is not null ? version.ResolveCertificateValidityMonths(course) : course.CertificateValidityMonths,
                ThumbnailUrl = version is not null ? version.ResolveThumbnailUrl(course) : course.ThumbnailUrl,
                DueDays = course.DueDays,
                AvailableFrom = version?.AvailableFrom,
                AvailableUntil = version?.AvailableUntil,
                EnrolmentMode = course.EnrolmentMode ?? "ASSIGNED_ONLY",
                AudienceScope = course.AudienceScope ?? "ALL",
                ChangeNote = version?.ChangeNote,
                SelectedCompanyIds = course.AudienceCompanies
                    .Where(ac => ac.DeletedAt == null)
                    .Select(ac => ac.CompanyId)
                    .ToList(),
                AllDepartmentsCompanyIds = course.AudienceCompanies
                    .Where(ac => ac.DeletedAt == null && ac.AllDepartments)
                    .Select(ac => ac.CompanyId)
                    .ToList(),
                SelectedDepartmentKeys = course.AudienceDepartments
                    .Where(ad => ad.DeletedAt == null)
                    .Select(ad => $"{ad.CompanyId}_{ad.DepartmentId}")
                    .ToList()
            };

            if (version != null)
            {
                var (loadedModules, loadedQuiz) = await _courseContent.LoadVersionContentAsync(course.Id, version.Id, ct);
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

                var modulesTotal = Input.Modules.Sum(m => Math.Max(0, m.DurationMinutes));
                if (modulesTotal > 0)
                {
                    Input.DurationMinutes = modulesTotal;
                }

                if (loadedQuiz != null && loadedQuiz.EnableQuiz)
                {
                    Input.EnableQuiz = true;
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
                else
                {
                    Input.EnableQuiz = false;
                }
            }
        }
        else
        {
            if (Input.Modules.Count == 0)
            {
                Input.Modules.Add(new ModuleInput
                {
                    Title = "Module 1: Introduction",
                    DurationMinutes = 10,
                    BlockType = "Text",
                    Content = string.Empty,
                    Blocks = new List<BlockInput>()
                });
            }

            var modulesTotal = Input.Modules.Sum(m => Math.Max(0, m.DurationMinutes));
            if (modulesTotal > 0)
            {
                Input.DurationMinutes = modulesTotal;
            }
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct))
        {
            return Forbid();
        }

        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var access = await sharedLibrary.GetAccessAsync(User, ct);
        if (access is null || (!access.CanEdit && !access.CanCreate))
        {
            return Forbid();
        }

        await PopulateAccessFlagsAsync(access, ct);

        Course? existingCourse = null;
        if (Input.CourseId.HasValue && Input.CourseId.Value > 0)
        {
            existingCourse = await sharedLibrary.GetCourseAsync(Input.CourseId.Value, ct);
            if (existingCourse is not null)
            {
                var targetVersion = (Input.VersionId.HasValue
                    ? existingCourse.Versions.FirstOrDefault(v => v.Id == Input.VersionId.Value && v.DeletedAt == null)
                    : null)
                    ?? existingCourse.Versions.Where(v => v.DeletedAt == null).OrderByDescending(v => v.VersionNo).FirstOrDefault();

                if (targetVersion != null && (string.Equals(targetVersion.Status, "Published", StringComparison.OrdinalIgnoreCase) ||
                                              string.Equals(targetVersion.Status, "Retired", StringComparison.OrdinalIgnoreCase)))
                {
                    ErrorMessage = Loc.T("Version {0} is {1} and cannot be edited. Please create a new draft.", targetVersion.VersionNo, Loc.T(targetVersion.Status));
                    return RedirectToPage(new { id = Input.CourseId, versionId = targetVersion.Id });
                }
            }
        }

        if (Input.AvailableFrom.HasValue && Input.AvailableUntil.HasValue && Input.AvailableUntil.Value < Input.AvailableFrom.Value)
        {
            ModelState.AddModelError("Input.AvailableUntil", Loc.T("End date cannot be earlier than start date."));
        }

        var moduleInputs = Input.Modules.Select(m => new ModuleContentInput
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

        var quizInput = !Input.EnableQuiz ? null : new QuizContentInput
        {
            EnableQuiz = true,
            QuizTitle = string.IsNullOrWhiteSpace(Input.QuizTitle) ? "Final Assessment" : Input.QuizTitle.Trim(),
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

        if (!string.IsNullOrWhiteSpace(Input.ThumbnailUrl) && !LearningUrlValidator.IsValidResourceUrl(Input.ThumbnailUrl))
        {
            ModelState.AddModelError("Input.ThumbnailUrl", Loc.T("Thumbnail URL must use https (or a safe local upload path)."));
        }

        if (!ModelState.IsValid)
        {
            await ReloadEditorStateOnErrorAsync(ct);
            return Page();
        }

        var computedDuration = moduleInputs.Sum(m => Math.Max(0, m.DurationMinutes));

        // Preserve existing audience & enrolment rules when editing; new courses default to Assigned Only + All Companies
        var effectiveEnrolmentMode = existingCourse?.EnrolmentMode ?? "ASSIGNED_ONLY";
        var effectiveDueDays = existingCourse?.DueDays;
        var effectiveAudienceScope = existingCourse?.AudienceScope ?? "ALL";
        var effectiveSelectedCompanies = existingCourse is not null
            ? existingCourse.AudienceCompanies.Where(ac => ac.DeletedAt == null).Select(ac => ac.CompanyId).ToList()
            : new List<long>();
        var effectiveAllDeptsCompanies = existingCourse is not null
            ? existingCourse.AudienceCompanies.Where(ac => ac.DeletedAt == null && ac.AllDepartments).Select(ac => ac.CompanyId).ToList()
            : new List<long>();
        var effectiveSelectedDepts = existingCourse is not null
            ? existingCourse.AudienceDepartments.Where(ad => ad.DeletedAt == null).Select(ad => new CompanyDepartmentSelection(ad.CompanyId, ad.DepartmentId)).ToList()
            : new List<CompanyDepartmentSelection>();

        var saveInput = new SharedCourseInput(
            CourseId: Input.CourseId,
            VersionId: Input.VersionId,
            Title: Input.Title,
            Category: Input.Category,
            Description: Input.Description,
            Skills: Input.Skills,
            DurationMinutes: computedDuration > 0 ? computedDuration : Input.DurationMinutes,
            CertificateValidityMonths: Input.CertificateValidityMonths,
            DueDays: effectiveDueDays,
            EnrolmentMode: effectiveEnrolmentMode,
            AudienceScope: effectiveAudienceScope,
            SelectedCompanyIds: effectiveSelectedCompanies,
            AllDepartmentsCompanyIds: effectiveAllDeptsCompanies,
            SelectedDepartments: effectiveSelectedDepts,
            ChangeNote: Input.ChangeNote,
            Modules: moduleInputs,
            Quiz: quizInput,
            AvailableFrom: Input.AvailableFrom,
            AvailableUntil: Input.AvailableUntil,
            ThumbnailUrl: Input.ThumbnailUrl
        );

        var result = await sharedLibrary.SaveCourseAsync(saveInput, User, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
            await ReloadEditorStateOnErrorAsync(ct);
            return Page();
        }

        Message = result.Message;
        return RedirectToPage("/Learning/SharedLibrary");
    }

    public async Task<IActionResult> OnPostCreateDraftAsync(long courseId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct))
        {
            return Forbid();
        }

        var note = string.IsNullOrWhiteSpace(CopyChangeNote) ? "New draft created from editor" : CopyChangeNote.Trim();
        var result = await sharedLibrary.CreateDraftFromVersionAsync(courseId, CopySourceVersionId, User, note, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
            return RedirectToPage(new { id = courseId });
        }

        Message = result.Message;
        return RedirectToPage(new { id = courseId, versionId = result.VersionId });
    }

    public async Task<IActionResult> OnPostSubmitVersionAsync(long courseId, long versionId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var result = await sharedLibrary.SubmitVersionAsync(courseId, versionId, User, ct);
        if (!result.Succeeded) ErrorMessage = result.Message;
        else Message = result.Message;

        return RedirectToPage(new { id = courseId, versionId });
    }

    public async Task<IActionResult> OnPostPublishVersionAsync(long courseId, long versionId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var result = await sharedLibrary.PublishVersionAsync(courseId, versionId, User, ct);
        if (!result.Succeeded) ErrorMessage = result.Message;
        else Message = result.Message;

        return RedirectToPage(new { id = courseId, versionId });
    }

    public async Task<IActionResult> OnPostUploadBlockFileAsync(
        IFormFile? file,
        string? blockType,
        CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var access = await sharedLibrary.GetAccessAsync(User, ct);
        if (access is null || (!access.CanEdit && !access.CanCreate))
        {
            return Forbid();
        }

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

    private Task PopulateAccessFlagsAsync(ModuleAccess access, CancellationToken ct)
    {
        CanEdit = access.CanEdit || access.CanCreate;
        CanApprove = access.CanApprove;
        return Task.CompletedTask;
    }

    private async Task ReloadEditorStateOnErrorAsync(CancellationToken ct)
    {
        if (Input.CourseId.HasValue && Input.CourseId.Value > 0)
        {
            var course = await sharedLibrary.GetCourseAsync(Input.CourseId.Value, ct);
            if (course is not null)
            {
                await LoadVersionsAsync(course, Input.VersionId, ct);
            }
        }
    }

    private async Task LoadVersionsAsync(Course course, long? selectedVersionId, CancellationToken ct)
    {
        var enrollmentCounts = await db.CourseEnrollments
            .AsNoTracking()
            .Where(e => e.CourseId == course.Id && e.DeletedAt == null && !e.RemovedByHr)
            .GroupBy(e => new { e.CourseVersionId, IsCompleted = e.Status == "Completed" })
            .Select(g => new { g.Key.CourseVersionId, g.Key.IsCompleted, Count = g.Count() })
            .ToListAsync(ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);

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
                    CourseVersionService.ResolveAvailabilityState(v, today),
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
        DraftVersionStatus = draftSummary?.Status;

        CurrentVersion = selectedVersionId.HasValue
            ? Versions.FirstOrDefault(v => v.Id == selectedVersionId.Value) ?? Versions.FirstOrDefault()
            : Versions.FirstOrDefault();

        if (CurrentVersion is not null
            && (string.Equals(CurrentVersion.Status, "Draft", StringComparison.OrdinalIgnoreCase)
                || string.Equals(CurrentVersion.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase)))
        {
            var verEntity = course.Versions.FirstOrDefault(v => v.Id == CurrentVersion.Id && v.DeletedAt == null);
            CurrentVersionHasPlannedAudience = SharedCourseLibraryService.TryParseDraftAudiencePlan(verEntity?.PlannedAudienceJson) is not null;
        }
        else
        {
            CurrentVersionHasPlannedAudience = false;
        }
    }

    private async Task LoadLookupsAsync(CancellationToken ct)
    {
        var companies = await db.Companies
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && c.IsActive)
            .OrderBy(c => c.CompanyName)
            .ToListAsync(ct);

        var departments = await db.Departments
            .AsNoTracking()
            .Where(d => d.DeletedAt == null && d.IsActive)
            .OrderBy(d => d.DepartmentName)
            .ToListAsync(ct);

        var deptsByCompany = departments.GroupBy(d => d.CompanyId).ToDictionary(g => g.Key, g => g.ToList());

        AvailableCompanies = companies.Select(c => new CompanyAudienceOption(
            c.Id,
            c.CompanyName,
            c.CompanyCode,
            (deptsByCompany.TryGetValue(c.Id, out var depts) ? depts : [])
                .Select(d => new DepartmentOption(d.Id, d.DepartmentName, d.DepartmentCode))
                .ToList()
        )).ToList();
    }
}
