using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class SharedCourseEditModel(
    ISharedCourseLibraryService sharedLibrary,
    INavigationPermissionService navigation,
    HrmsDbContext db,
    ICourseContentService? courseContent = null) : PageModel
{
    private readonly ICourseContentService _courseContent = courseContent ?? new CourseContentService(db);

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool IsNew => Input.CourseId == null || Input.CourseId == 0;
    public bool IsReadOnly { get; private set; }

    [BindProperty]
    public SharedCourseFormInput Input { get; set; } = new();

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

        [Range(1, 1000)]
        public int DurationMinutes { get; set; } = 30;

        [Range(1, 120)]
        public int? CertificateValidityMonths { get; set; }

        [Range(1, 365)]
        public int? DueDays { get; set; }

        [Required]
        public string EnrolmentMode { get; set; } = "SELF"; // SELF, REQUIRED, ASSIGNED_ONLY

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
        public bool EnableQuiz { get; set; } = true;
        public string QuizTitle { get; set; } = "Final Assessment";
        public int QuizPassingScore { get; set; } = 80;
        public int QuizDurationMinutes { get; set; } = 15;
        public int? QuizMaxAttempts { get; set; }
        public int? QuizRetakeCooldownMinutes { get; set; }
        public List<QuestionInput> QuizQuestions { get; set; } = new();
    }

    public sealed class ModuleInput
    {
        public long? Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public int DurationMinutes { get; set; } = 10;
        public string BlockType { get; set; } = "Markdown";
        public string Content { get; set; } = string.Empty;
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

        await LoadLookupsAsync(ct);

        if (id.HasValue && id.Value > 0)
        {
            var course = await sharedLibrary.GetCourseAsync(id.Value, ct);
            if (course is null) return NotFound();

            var version = (versionId.HasValue
                ? course.Versions.FirstOrDefault(v => v.Id == versionId.Value && v.DeletedAt == null)
                : null)
                ?? course.Versions.Where(v => v.DeletedAt == null).OrderByDescending(v => v.VersionNo).FirstOrDefault();

            IsReadOnly = string.Equals(version?.Status, "Published", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(version?.Status, "Retired", StringComparison.OrdinalIgnoreCase);

            Input = new SharedCourseFormInput
            {
                CourseId = course.Id,
                VersionId = version?.Id,
                VersionNo = version?.VersionNo ?? 1,
                VersionStatus = version?.Status ?? course.Status,
                Title = course.Title,
                Category = course.Category,
                Description = course.Description,
                DurationMinutes = course.DurationMinutes ?? 30,
                CertificateValidityMonths = course.CertificateValidityMonths,
                DueDays = course.DueDays,
                EnrolmentMode = course.EnrolmentMode ?? "SELF",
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
                    Content = m.Content
                }).ToList();

                if (loadedQuiz != null && loadedQuiz.EnableQuiz)
                {
                    Input.EnableQuiz = true;
                    Input.QuizTitle = loadedQuiz.QuizTitle;
                    Input.QuizPassingScore = loadedQuiz.QuizPassingScore;
                    Input.QuizDurationMinutes = loadedQuiz.QuizDurationMinutes;
                    Input.QuizMaxAttempts = loadedQuiz.QuizMaxAttempts;
                    Input.QuizRetakeCooldownMinutes = loadedQuiz.QuizRetakeCooldownMinutes;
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
                    BlockType = "Markdown",
                    Content = "Welcome to this course. In this module you will learn..."
                });
            }

            if (Input.QuizQuestions.Count == 0)
            {
                Input.QuizQuestions.Add(new QuestionInput
                {
                    QuestionText = "Question 1",
                    CorrectOptionIndex = 0,
                    Option0 = "Option A",
                    Option1 = "Option B"
                });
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

        if (Input.CourseId.HasValue && Input.CourseId.Value > 0)
        {
            var course = await sharedLibrary.GetCourseAsync(Input.CourseId.Value, ct);
            if (course is not null)
            {
                var targetVersion = (Input.VersionId.HasValue
                    ? course.Versions.FirstOrDefault(v => v.Id == Input.VersionId.Value && v.DeletedAt == null)
                    : null)
                    ?? course.Versions.Where(v => v.DeletedAt == null).OrderByDescending(v => v.VersionNo).FirstOrDefault();

                if (targetVersion != null && (string.Equals(targetVersion.Status, "Published", StringComparison.OrdinalIgnoreCase) ||
                                              string.Equals(targetVersion.Status, "Retired", StringComparison.OrdinalIgnoreCase)))
                {
                    ErrorMessage = $"Version {targetVersion.VersionNo} is {targetVersion.Status} and cannot be edited. Please create a new draft.";
                    return RedirectToPage(new { id = Input.CourseId, versionId = targetVersion.Id });
                }
            }
        }

        var moduleInputs = Input.Modules.Select(m => new ModuleContentInput
        {
            Id = m.Id,
            Title = m.Title,
            DurationMinutes = m.DurationMinutes,
            BlockType = m.BlockType,
            Content = m.Content
        }).ToList();

        var quizInput = !Input.EnableQuiz ? null : new QuizContentInput
        {
            EnableQuiz = true,
            QuizTitle = string.IsNullOrWhiteSpace(Input.QuizTitle) ? "Final Assessment" : Input.QuizTitle.Trim(),
            QuizPassingScore = Input.QuizPassingScore,
            QuizDurationMinutes = Input.QuizDurationMinutes,
            QuizMaxAttempts = Input.QuizMaxAttempts,
            QuizRetakeCooldownMinutes = Input.QuizRetakeCooldownMinutes,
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

        if (!ModelState.IsValid)
        {
            await LoadLookupsAsync(ct);
            return Page();
        }

        var deptSelections = new List<CompanyDepartmentSelection>();
        foreach (var key in Input.SelectedDepartmentKeys)
        {
            var parts = key.Split('_');
            if (parts.Length == 2 && long.TryParse(parts[0], out var cId) && long.TryParse(parts[1], out var dId))
            {
                deptSelections.Add(new CompanyDepartmentSelection(cId, dId));
            }
        }

        var saveInput = new SharedCourseInput(
            CourseId: Input.CourseId,
            VersionId: Input.VersionId,
            Title: Input.Title,
            Category: Input.Category,
            Description: Input.Description,
            DurationMinutes: Input.DurationMinutes,
            CertificateValidityMonths: Input.CertificateValidityMonths,
            DueDays: Input.DueDays,
            EnrolmentMode: Input.EnrolmentMode,
            AudienceScope: Input.AudienceScope,
            SelectedCompanyIds: Input.SelectedCompanyIds,
            AllDepartmentsCompanyIds: Input.AllDepartmentsCompanyIds,
            SelectedDepartments: deptSelections,
            ChangeNote: Input.ChangeNote,
            Modules: moduleInputs,
            Quiz: quizInput
        );

        var result = await sharedLibrary.SaveCourseAsync(saveInput, User, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
            await LoadLookupsAsync(ct);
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

        var result = await sharedLibrary.CreateDraftFromPublishedAsync(courseId, User, "New draft created from editor", ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
            return RedirectToPage(new { id = courseId });
        }

        Message = result.Message;
        return RedirectToPage(new { id = courseId, versionId = result.VersionId });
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
