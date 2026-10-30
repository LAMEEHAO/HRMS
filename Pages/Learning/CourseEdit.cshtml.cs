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
public sealed class CourseEditModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    IHrmsAuditWriter audit) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool IsNew => CourseId == null || CourseId == 0;

    [BindProperty]
    public long? CourseId { get; set; }

    [BindProperty]
    public CourseInputForm Input { get; set; } = new();

    public List<DepartmentOption> AvailableDepartments { get; private set; } = new();
    public List<EmployeeOption> AvailableEmployees { get; private set; } = new();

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

        [Range(1, 1000)]
        public int DurationMinutes { get; set; } = 30;

        public bool IsMandatory { get; set; }

        public string TrainingType { get; set; } = "ONLINE";

        // E.3: New courses default to Draft
        public string Status { get; set; } = "Draft";

        public string? ThumbnailUrl { get; set; }

        [Range(1, 120)]
        public int? CertificateValidityMonths { get; set; }

        // Target Audience (ALL, DEPARTMENT, INDIVIDUAL)
        [Required]
        public string TargetAudienceType { get; set; } = "ALL";

        public List<long> SelectedDepartmentIds { get; set; } = new();

        public List<long> SelectedEmployeeIds { get; set; } = new();

        public bool AutoEnroll { get; set; } = false;

        [Range(1, 365)]
        public int? DueDays { get; set; }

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

    public sealed class DepartmentOption
    {
        public long Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
    }

    public sealed class EmployeeOption
    {
        public long Id { get; set; }
        public string EmployeeNo { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string DepartmentName { get; set; } = string.Empty;
    }

    private async Task<bool> AuthorizeAccessAsync(bool isCreating, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null) return false;

        return isCreating ? access.CanCreate : (access.CanEdit || access.CanCreate);
    }

    private async Task LoadOptionsAsync(long companyId, CancellationToken ct)
    {
        AvailableDepartments = await db.Departments
            .AsNoTracking()
            .Where(d => d.CompanyId == companyId && d.DeletedAt == null && d.IsActive)
            .OrderBy(d => d.DepartmentName)
            .Select(d => new DepartmentOption
            {
                Id = d.Id,
                Code = d.DepartmentCode,
                Name = d.DepartmentName
            })
            .ToListAsync(ct);

        AvailableEmployees = await db.Employees
            .AsNoTracking()
            .Include(e => e.Department)
            .Where(e => e.CompanyId == companyId && e.DeletedAt == null && e.IsActive)
            .OrderBy(e => e.FullName)
            .Select(e => new EmployeeOption
            {
                Id = e.Id,
                EmployeeNo = e.EmployeeNo ?? "",
                FullName = e.FullName ?? "",
                DepartmentName = e.Department != null ? e.Department.DepartmentName : "General"
            })
            .ToListAsync(ct);
    }

    public async Task<IActionResult> OnGetAsync(
        long? id,
        string? roleDashboard,
        CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        if (!await AuthorizeAccessAsync(id == null || id == 0, ct)) return Forbid();

        await LoadOptionsAsync(companyId.Value, ct);

        CourseId = id;

        if (id.HasValue && id.Value > 0)
        {
            var course = await db.Courses
                .Include(c => c.Modules.OrderBy(m => m.SortOrder))
                    .ThenInclude(m => m.Blocks.OrderBy(b => b.SortOrder))
                .Include(c => c.Versions)
                    .ThenInclude(v => v.Quiz)
                        .ThenInclude(q => q!.Questions.OrderBy(x => x.SortOrder))
                            .ThenInclude(q => q.Options.OrderBy(o => o.OptionIndex))
                .Include(c => c.Quizzes)
                    .ThenInclude(q => q.Questions.OrderBy(x => x.SortOrder))
                        .ThenInclude(q => q.Options.OrderBy(o => o.OptionIndex))
                .Include(c => c.TargetDepartments)
                .Include(c => c.TargetEmployees)
                .FirstOrDefaultAsync(c => c.Id == id.Value && c.DeletedAt == null, ct);

            if (course is null) return NotFound();

            // B.4: User can only edit a course whose CompanyId equals active company.
            // Shared courses (CompanyId == null) are read-only for company users.
            if (course.CompanyId != companyId.Value)
            {
                return Forbid();
            }

            Input = new CourseInputForm
            {
                Title = course.Title,
                Category = course.Category,
                Description = course.Description,
                DurationMinutes = course.DurationMinutes ?? 30,
                IsMandatory = course.IsMandatory,
                TrainingType = course.TrainingType,
                Status = course.Status,
                ThumbnailUrl = course.ThumbnailUrl,
                CertificateValidityMonths = course.CertificateValidityMonths,
                TargetAudienceType = course.TargetAudienceType ?? "ALL",
                AutoEnroll = course.AutoEnroll,
                DueDays = course.DueDays,
                SelectedDepartmentIds = course.TargetDepartments
                    .Where(td => td.DeletedAt == null)
                    .Select(td => td.DepartmentId)
                    .ToList(),
                SelectedEmployeeIds = course.TargetEmployees
                    .Where(te => te.DeletedAt == null)
                    .Select(te => te.EmployeeId)
                    .ToList(),
                Modules = course.Modules.Where(m => m.DeletedAt == null).Select(m => new ModuleInput
                {
                    Id = m.Id,
                    Title = m.Title,
                    DurationMinutes = m.DurationMinutes,
                    BlockType = m.Blocks.FirstOrDefault(b => b.DeletedAt == null)?.BlockType ?? "Markdown",
                    Content = m.Blocks.FirstOrDefault(b => b.DeletedAt == null)?.Content ?? string.Empty
                }).ToList()
            };

            if (course.Quiz != null && course.Quiz.DeletedAt == null)
            {
                Input.EnableQuiz = true;
                Input.QuizTitle = course.Quiz.Title;
                Input.QuizPassingScore = course.Quiz.PassingScore;
                Input.QuizDurationMinutes = course.Quiz.DurationMinutes;
                Input.QuizMaxAttempts = course.Quiz.MaxAttempts;
                Input.QuizRetakeCooldownMinutes = course.Quiz.RetakeCooldownMinutes;
                Input.QuizQuestions = course.Quiz.Questions.Where(q => q.DeletedAt == null).Select(q =>
                {
                    var opts = q.Options.Where(o => o.DeletedAt == null).OrderBy(o => o.OptionIndex).ToList();
                    return new QuestionInput
                    {
                        Id = q.Id,
                        QuestionText = q.QuestionText,
                        CorrectOptionIndex = q.CorrectOptionIndex,
                        Option0 = opts.Count > 0 ? opts[0].OptionText : string.Empty,
                        Option1 = opts.Count > 1 ? opts[1].OptionText : string.Empty,
                        Option2 = opts.Count > 2 ? opts[2].OptionText : string.Empty,
                        Option3 = opts.Count > 3 ? opts[3].OptionText : string.Empty,
                    };
                }).ToList();
            }
            else
            {
                Input.EnableQuiz = false;
            }
        }
        else
        {
            // E.3: Seed defaults for fresh course (Status defaults to Draft)
            Input = new CourseInputForm
            {
                Title = "",
                Category = "Technical",
                DurationMinutes = 20,
                Status = "Draft",
                TargetAudienceType = "ALL",
                AutoEnroll = false,
                Modules = new List<ModuleInput>
                {
                    new() { Title = "Module 1: Introduction", DurationMinutes = 10, BlockType = "Markdown", Content = "# Welcome to the Course\n\nEnter training content here." }
                },
                EnableQuiz = true,
                QuizTitle = "Final Assessment",
                QuizPassingScore = 80,
                QuizDurationMinutes = 10,
                QuizQuestions = new List<QuestionInput>
                {
                    new()
                    {
                        QuestionText = "Sample Question 1?",
                        CorrectOptionIndex = 0,
                        Option0 = "Correct Answer",
                        Option1 = "Incorrect Option B",
                        Option2 = "Incorrect Option C",
                        Option3 = "Incorrect Option D"
                    }
                }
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

        // B.8: Validate SelectedDepartmentIds and SelectedEmployeeIds belong to active company
        if (Input.TargetAudienceType == "DEPARTMENT" && Input.SelectedDepartmentIds.Count > 0)
        {
            var validDeptIds = await db.Departments
                .Where(d => d.CompanyId == companyId.Value && d.DeletedAt == null && Input.SelectedDepartmentIds.Contains(d.Id))
                .Select(d => d.Id)
                .ToListAsync(ct);

            if (validDeptIds.Count != Input.SelectedDepartmentIds.Distinct().Count())
            {
                ModelState.AddModelError("Input.SelectedDepartmentIds", "All selected departments must belong to the active company.");
            }
        }

        if (Input.TargetAudienceType == "INDIVIDUAL" && Input.SelectedEmployeeIds.Count > 0)
        {
            var validEmpIds = await db.Employees
                .Where(e => e.CompanyId == companyId.Value && e.DeletedAt == null && Input.SelectedEmployeeIds.Contains(e.Id))
                .Select(e => e.Id)
                .ToListAsync(ct);

            if (validEmpIds.Count != Input.SelectedEmployeeIds.Distinct().Count())
            {
                ModelState.AddModelError("Input.SelectedEmployeeIds", "All selected employees must belong to the active company.");
            }
        }

        // B.9: Validate URLs
        if (!string.IsNullOrWhiteSpace(Input.ThumbnailUrl) && !LearningUrlValidator.IsValidResourceUrl(Input.ThumbnailUrl))
        {
            ModelState.AddModelError("Input.ThumbnailUrl", "Thumbnail URL must use https (or a safe local upload path).");
        }

        for (var i = 0; i < Input.Modules.Count; i++)
        {
            var m = Input.Modules[i];
            if (string.Equals(m.BlockType, "Video", StringComparison.OrdinalIgnoreCase))
            {
                if (!LearningUrlValidator.IsValidVideoUrl(m.Content, out _))
                {
                    ModelState.AddModelError($"Input.Modules[{i}].Content", $"Module #{i + 1} video link must be an https YouTube, Vimeo, or direct video URL.");
                }
            }
            else if (string.Equals(m.BlockType, "Pdf", StringComparison.OrdinalIgnoreCase))
            {
                if (!LearningUrlValidator.IsValidResourceUrl(m.Content))
                {
                    ModelState.AddModelError($"Input.Modules[{i}].Content", $"Module #{i + 1} document link must use https (or a local uploads path).");
                }
            }
        }

        // D.4: Validate quiz questions: PassingScore between 1-100, >= 2 non-blank options, CorrectOptionIndex valid
        if (Input.EnableQuiz)
        {
            if (Input.QuizPassingScore < 1 || Input.QuizPassingScore > 100)
            {
                ModelState.AddModelError("Input.QuizPassingScore", "Passing score must be between 1% and 100%.");
            }

            for (var q = 0; q < Input.QuizQuestions.Count; q++)
            {
                var qInput = Input.QuizQuestions[q];
                if (string.IsNullOrWhiteSpace(qInput.QuestionText)) continue;

                var options = new[] { qInput.Option0, qInput.Option1, qInput.Option2, qInput.Option3 }
                    .Select((txt, idx) => (Text: txt?.Trim(), Index: idx))
                    .Where(x => !string.IsNullOrEmpty(x.Text))
                    .ToList();

                if (options.Count < 2)
                {
                    ModelState.AddModelError($"Input.QuizQuestions[{q}].Option0", $"Question #{q + 1} must have at least two non-blank options.");
                }
                else if (!options.Any(o => o.Index == qInput.CorrectOptionIndex))
                {
                    ModelState.AddModelError($"Input.QuizQuestions[{q}].CorrectOptionIndex", $"Question #{q + 1} correct option selection must point to a non-blank option.");
                }
            }
        }

        if (!ModelState.IsValid)
        {
            await LoadOptionsAsync(companyId.Value, ct);
            return Page();
        }

        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var currentUserId);

        Course? course;
        if (!isCreating)
        {
            course = await db.Courses
                .Include(c => c.Modules)
                    .ThenInclude(m => m.Blocks)
                .Include(c => c.Versions)
                    .ThenInclude(v => v.Quiz)
                        .ThenInclude(q => q!.Questions)
                            .ThenInclude(q => q.Options)
                .Include(c => c.Quizzes)
                    .ThenInclude(q => q.Questions)
                        .ThenInclude(q => q.Options)
                .Include(c => c.TargetDepartments)
                .Include(c => c.TargetEmployees)
                .FirstOrDefaultAsync(c => c.Id == CourseId!.Value && c.DeletedAt == null, ct);

            if (course is null) return NotFound();

            // User can only edit course whose CompanyId equals active company
            if (course.CompanyId != companyId.Value)
            {
                return Forbid();
            }

            course.UpdatedAt = DateTimeOffset.UtcNow;
            course.UpdatedBy = currentUserId > 0 ? currentUserId : null;
        }
        else
        {
            course = new Course
            {
                CompanyId = companyId.Value,
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = currentUserId > 0 ? currentUserId : null
            };
            db.Courses.Add(course);
        }

        course.Title = Input.Title.Trim();
        course.Category = Input.Category?.Trim();
        course.Description = Input.Description?.Trim();
        course.DurationMinutes = Input.DurationMinutes;
        course.IsMandatory = Input.IsMandatory;
        course.TrainingType = Input.TrainingType;
        course.Status = Input.Status;
        course.ThumbnailUrl = string.IsNullOrWhiteSpace(Input.ThumbnailUrl) ? null : Input.ThumbnailUrl.Trim();
        course.CertificateValidityMonths = Input.CertificateValidityMonths;
        course.TargetAudienceType = Input.TargetAudienceType switch
        {
            "DEPARTMENT" => "DEPARTMENT",
            "INDIVIDUAL" => "INDIVIDUAL",
            _ => "ALL"
        };
        course.AutoEnroll = Input.AutoEnroll;
        course.DueDays = Input.DueDays;

        var now = DateTimeOffset.UtcNow;

        // E.2: Perform entire save in one transaction using the execution strategy
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            await db.SaveChangesAsync(ct);

            var version1 = await db.CourseVersions.FirstOrDefaultAsync(v => v.CourseId == course.Id && v.DeletedAt == null, ct);
            if (version1 == null)
            {
                version1 = new CourseVersion
                {
                    CourseId = course.Id,
                    VersionNo = 1,
                    Status = course.Status ?? "Draft",
                    ChangeNote = "Initial version",
                    CreatedAt = now,
                    CreatedBy = currentUserId > 0 ? currentUserId : null
                };
                db.CourseVersions.Add(version1);
                await db.SaveChangesAsync(ct);
            }

            // Target departments
            var existingDeptTargets = await db.CourseTargetDepartments
                .Where(td => td.CourseId == course.Id)
                .ToListAsync(ct);

            if (course.TargetAudienceType == "DEPARTMENT" && Input.SelectedDepartmentIds.Count > 0)
            {
                var distinctDepts = Input.SelectedDepartmentIds.Distinct().ToHashSet();
                foreach (var existing in existingDeptTargets)
                {
                    if (!distinctDepts.Contains(existing.DepartmentId))
                    {
                        existing.DeletedAt = now;
                    }
                    else
                    {
                        existing.DeletedAt = null;
                        distinctDepts.Remove(existing.DepartmentId);
                    }
                }

                foreach (var deptId in distinctDepts)
                {
                    db.CourseTargetDepartments.Add(new CourseTargetDepartment
                    {
                        CourseId = course.Id,
                        DepartmentId = deptId,
                        CreatedAt = now
                    });
                }
            }
            else
            {
                foreach (var dt in existingDeptTargets) dt.DeletedAt = now;
            }

            // Target employees
            var existingEmpTargets = await db.CourseTargetEmployees
                .Where(te => te.CourseId == course.Id)
                .ToListAsync(ct);

            if (course.TargetAudienceType == "INDIVIDUAL" && Input.SelectedEmployeeIds.Count > 0)
            {
                var distinctEmps = Input.SelectedEmployeeIds.Distinct().ToHashSet();
                foreach (var existing in existingEmpTargets)
                {
                    if (!distinctEmps.Contains(existing.EmployeeId))
                    {
                        existing.DeletedAt = now;
                    }
                    else
                    {
                        existing.DeletedAt = null;
                        distinctEmps.Remove(existing.EmployeeId);
                    }
                }

                foreach (var empId in distinctEmps)
                {
                    db.CourseTargetEmployees.Add(new CourseTargetEmployee
                    {
                        CourseId = course.Id,
                        EmployeeId = empId,
                        CreatedAt = now
                    });
                }
            }
            else
            {
                foreach (var et in existingEmpTargets) et.DeletedAt = now;
            }

            // E.1: In-place module updates (keep IDs stable, add new rows, soft delete removed)
            var inputModuleIds = Input.Modules
                .Where(m => m.Id.HasValue && m.Id.Value > 0)
                .Select(m => m.Id!.Value)
                .ToHashSet();

            // Soft-delete removed modules
            foreach (var existingMod in course.Modules.Where(m => m.DeletedAt == null))
            {
                if (!inputModuleIds.Contains(existingMod.Id))
                {
                    existingMod.DeletedAt = now;
                    foreach (var b in existingMod.Blocks.Where(x => x.DeletedAt == null))
                    {
                        b.DeletedAt = now;
                    }
                }
            }

            var modOrder = 1;
            foreach (var mInput in Input.Modules.Where(m => !string.IsNullOrWhiteSpace(m.Title)))
            {
                CourseModule mod;
                if (mInput.Id.HasValue && mInput.Id.Value > 0 && course.Modules.FirstOrDefault(m => m.Id == mInput.Id.Value) is { } matched)
                {
                    mod = matched;
                    mod.Title = mInput.Title.Trim();
                    mod.DurationMinutes = mInput.DurationMinutes;
                    mod.SortOrder = modOrder++;
                    mod.UpdatedAt = now;
                    mod.DeletedAt = null;
                    if (mod.CourseVersionId == null && version1 != null)
                    {
                        mod.CourseVersionId = version1.Id;
                    }
                }
                else
                {
                    mod = new CourseModule
                    {
                        CourseId = course.Id,
                        CourseVersionId = version1?.Id,
                        Title = mInput.Title.Trim(),
                        DurationMinutes = mInput.DurationMinutes,
                        SortOrder = modOrder++,
                        CreatedAt = now
                    };
                    db.CourseModules.Add(mod);
                    course.Modules.Add(mod);
                }

                await db.SaveChangesAsync(ct);

                // Update content block in place
                var block = mod.Blocks.FirstOrDefault(b => b.DeletedAt == null);
                if (!string.IsNullOrWhiteSpace(mInput.Content))
                {
                    if (block is null)
                    {
                        block = new CourseContentBlock
                        {
                            ModuleId = mod.Id,
                            BlockType = mInput.BlockType,
                            Content = mInput.Content.Trim(),
                            SortOrder = 1,
                            CreatedAt = now
                        };
                        db.CourseContentBlocks.Add(block);
                        mod.Blocks.Add(block);
                    }
                    else
                    {
                        block.BlockType = mInput.BlockType;
                        block.Content = mInput.Content.Trim();
                        block.UpdatedAt = now;
                        block.DeletedAt = null;
                    }
                }
                else if (block is not null)
                {
                    block.DeletedAt = now;
                }
            }

            // E.1: In-place Quiz updates
            if (Input.EnableQuiz && Input.QuizQuestions.Any(q => !string.IsNullOrWhiteSpace(q.QuestionText)))
            {
                CourseQuiz quiz;
                if (course.Quiz is not null)
                {
                    quiz = course.Quiz;
                    quiz.Title = string.IsNullOrWhiteSpace(Input.QuizTitle) ? "Final Assessment" : Input.QuizTitle.Trim();
                    quiz.PassingScore = Input.QuizPassingScore;
                    quiz.DurationMinutes = Input.QuizDurationMinutes;
                    quiz.MaxAttempts = Input.QuizMaxAttempts;
                    quiz.RetakeCooldownMinutes = Input.QuizRetakeCooldownMinutes;
                    quiz.UpdatedAt = now;
                    quiz.DeletedAt = null;
                    if (quiz.CourseVersionId == null && version1 != null)
                    {
                        quiz.CourseVersionId = version1.Id;
                    }
                }
                else
                {
                    quiz = new CourseQuiz
                    {
                        CourseId = course.Id,
                        CourseVersionId = version1?.Id,
                        Title = string.IsNullOrWhiteSpace(Input.QuizTitle) ? "Final Assessment" : Input.QuizTitle.Trim(),
                        PassingScore = Input.QuizPassingScore,
                        DurationMinutes = Input.QuizDurationMinutes,
                        MaxAttempts = Input.QuizMaxAttempts,
                        RetakeCooldownMinutes = Input.QuizRetakeCooldownMinutes,
                        CreatedAt = now
                    };
                    db.CourseQuizzes.Add(quiz);
                    course.Quizzes.Add(quiz);
                    course.Quiz = quiz;
                }

                await db.SaveChangesAsync(ct);

                var inputQIds = Input.QuizQuestions
                    .Where(q => q.Id.HasValue && q.Id.Value > 0)
                    .Select(q => q.Id!.Value)
                    .ToHashSet();

                // Soft-delete removed questions
                foreach (var existingQ in quiz.Questions.Where(q => q.DeletedAt == null))
                {
                    if (!inputQIds.Contains(existingQ.Id))
                    {
                        existingQ.DeletedAt = now;
                        foreach (var opt in existingQ.Options.Where(o => o.DeletedAt == null))
                        {
                            opt.DeletedAt = now;
                        }
                    }
                }

                var qOrder = 1;
                foreach (var qInput in Input.QuizQuestions.Where(q => !string.IsNullOrWhiteSpace(q.QuestionText)))
                {
                    QuizQuestion question;
                    if (qInput.Id.HasValue && qInput.Id.Value > 0 && quiz.Questions.FirstOrDefault(q => q.Id == qInput.Id.Value) is { } matchedQ)
                    {
                        question = matchedQ;
                        question.QuestionText = qInput.QuestionText.Trim();
                        question.CorrectOptionIndex = qInput.CorrectOptionIndex;
                        question.SortOrder = qOrder++;
                        question.UpdatedAt = now;
                        question.DeletedAt = null;
                    }
                    else
                    {
                        question = new QuizQuestion
                        {
                            QuizId = quiz.Id,
                            QuestionText = qInput.QuestionText.Trim(),
                            CorrectOptionIndex = qInput.CorrectOptionIndex,
                            SortOrder = qOrder++,
                            CreatedAt = now
                        };
                        db.QuizQuestions.Add(question);
                        quiz.Questions.Add(question);
                    }

                    await db.SaveChangesAsync(ct);

                    // Update options in place
                    var optInputs = new[] { qInput.Option0, qInput.Option1, qInput.Option2, qInput.Option3 };
                    for (var optIdx = 0; optIdx < optInputs.Length; optIdx++)
                    {
                        var optText = optInputs[optIdx]?.Trim() ?? "";
                        var existingOpt = question.Options.FirstOrDefault(o => o.OptionIndex == optIdx);
                        if (!string.IsNullOrEmpty(optText))
                        {
                            if (existingOpt is null)
                            {
                                existingOpt = new QuizOption
                                {
                                    QuestionId = question.Id,
                                    OptionIndex = optIdx,
                                    OptionText = optText,
                                    CreatedAt = now
                                };
                                db.QuizOptions.Add(existingOpt);
                                question.Options.Add(existingOpt);
                            }
                            else
                            {
                                existingOpt.OptionText = optText;
                                existingOpt.UpdatedAt = now;
                                existingOpt.DeletedAt = null;
                            }
                        }
                        else if (existingOpt is not null)
                        {
                            existingOpt.DeletedAt = now;
                        }
                    }
                }
            }
            else if (course.Quiz is not null)
            {
                course.Quiz.DeletedAt = now;
            }

            await db.SaveChangesAsync(ct);

            // Audit
            audit.Record(
                "Course",
                isCreating ? AuditAction.Create : AuditAction.Update,
                course.Id,
                isCreating
                    ? $"Created new course '{course.Title}' (Status: {course.Status})"
                    : $"Updated syllabus & details for course '{course.Title}'",
                new
                {
                    action = isCreating ? "create" : "edit",
                    courseId = course.Id,
                    courseTitle = course.Title,
                    status = course.Status,
                    targetAudience = course.TargetAudienceType,
                    autoEnroll = course.AutoEnroll,
                    modulesCount = course.Modules.Count(m => m.DeletedAt == null),
                    hasQuiz = course.Quiz != null && course.Quiz.DeletedAt == null,
                    companyId = course.CompanyId
                }
            );

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });

        Message = isCreating
            ? $"Course '{course.Title}' created successfully."
            : $"Course '{course.Title}' updated successfully.";

        return RedirectToPage("/Learning/Manage", new { roleDashboard });
    }
}
