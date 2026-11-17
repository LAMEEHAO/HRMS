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
public sealed class CourseEditModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    IHrmsAuditWriter audit,
    ICourseContentService? courseContent = null) : PageModel
{
    private readonly ICourseContentService _courseContent = courseContent ?? new CourseContentService(db);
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
        [StringLength(1000)]
        public string? Skills { get; set; }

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
        public bool EnableQuiz { get; set; } = false;
        public string QuizTitle { get; set; } = "Final Assessment";
        public int QuizPassingScore { get; set; } = 80;
        public int QuizDurationMinutes { get; set; } = 15;
        public int? QuizMaxAttempts { get; set; }
        public int? QuizRetakeCooldownMinutes { get; set; }
        public List<QuestionInput> QuizQuestions { get; set; } = new();

        // C1: Opt-in progress reset
        public bool ResetLearnerProgress { get; set; } = false;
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
                Skills = course.Skills,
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
                    new() { Title = "Module 1: Introduction", DurationMinutes = 10, BlockType = "Markdown", Content = string.Empty }
                },
                EnableQuiz = false,
                QuizTitle = "Final Assessment",
                QuizPassingScore = 80,
                QuizDurationMinutes = 10,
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

        // B.8 & C4: Validate SelectedDepartmentIds and SelectedEmployeeIds belong to active company
        if (Input.TargetAudienceType == "DEPARTMENT")
        {
            if (Input.SelectedDepartmentIds == null || Input.SelectedDepartmentIds.Count == 0)
            {
                ModelState.AddModelError("Input.SelectedDepartmentIds", Loc.T("At least one department must be selected."));
            }
            else
            {
                var validDeptIds = await db.Departments
                    .Where(d => d.CompanyId == companyId.Value && d.DeletedAt == null && Input.SelectedDepartmentIds.Contains(d.Id))
                    .Select(d => d.Id)
                    .ToListAsync(ct);

                if (validDeptIds.Count != Input.SelectedDepartmentIds.Distinct().Count())
                {
                    ModelState.AddModelError("Input.SelectedDepartmentIds", Loc.T("All selected departments must belong to the active company."));
                }
            }
        }

        if (Input.TargetAudienceType == "INDIVIDUAL")
        {
            if (Input.SelectedEmployeeIds == null || Input.SelectedEmployeeIds.Count == 0)
            {
                ModelState.AddModelError("Input.SelectedEmployeeIds", Loc.T("At least one employee must be selected."));
            }
            else
            {
                var validEmpIds = await db.Employees
                    .Where(e => e.CompanyId == companyId.Value && e.DeletedAt == null && Input.SelectedEmployeeIds.Contains(e.Id))
                    .Select(e => e.Id)
                    .ToListAsync(ct);

                if (validEmpIds.Count != Input.SelectedEmployeeIds.Distinct().Count())
                {
                    ModelState.AddModelError("Input.SelectedEmployeeIds", Loc.T("All selected employees must belong to the active company."));
                }
            }
        }

        // B.9: Validate URLs
        if (!string.IsNullOrWhiteSpace(Input.ThumbnailUrl) && !LearningUrlValidator.IsValidResourceUrl(Input.ThumbnailUrl))
        {
            ModelState.AddModelError("Input.ThumbnailUrl", Loc.T("Thumbnail URL must use https (or a safe local upload path)."));
        }

        var moduleInputs = Input.Modules.Select(m => new ModuleContentInput
        {
            Id = m.Id,
            Title = m.Title,
            DurationMinutes = m.DurationMinutes,
            BlockType = m.BlockType,
            Content = m.Content
        }).ToList();

        var quizInput = new QuizContentInput
        {
            EnableQuiz = Input.EnableQuiz,
            QuizTitle = Input.QuizTitle,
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
        course.Skills = Input.Skills?.Trim();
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

            // C1: Detect if syllabus content (modules or quiz) actually changed
            var syllabusContentChanged = false;
            if (!isCreating)
            {
                var existingActiveMods = course.Modules.Where(m => m.DeletedAt == null).OrderBy(m => m.SortOrder).ToList();
                var inputActiveMods = Input.Modules.Where(m => !string.IsNullOrWhiteSpace(m.Title)).ToList();
                if (existingActiveMods.Count != inputActiveMods.Count)
                {
                    syllabusContentChanged = true;
                }
                else
                {
                    for (var i = 0; i < existingActiveMods.Count; i++)
                    {
                        var em = existingActiveMods[i];
                        var im = inputActiveMods[i];
                        var block = em.Blocks.FirstOrDefault(b => b.DeletedAt == null);
                        if (!string.Equals(em.Title?.Trim(), im.Title?.Trim(), StringComparison.Ordinal) ||
                            em.DurationMinutes != im.DurationMinutes ||
                            block == null ||
                            !string.Equals(block.BlockType, im.BlockType, StringComparison.OrdinalIgnoreCase) ||
                            !string.Equals((block.Content ?? string.Empty).Trim(), (im.Content ?? string.Empty).Trim(), StringComparison.Ordinal))
                        {
                            syllabusContentChanged = true;
                            break;
                        }
                    }
                }

                if (!syllabusContentChanged)
                {
                    var existingQuiz = course.Quiz;
                    var hadQuiz = existingQuiz != null && existingQuiz.DeletedAt == null;
                    if (hadQuiz != Input.EnableQuiz)
                    {
                        syllabusContentChanged = true;
                    }
                    else if (hadQuiz && existingQuiz != null)
                    {
                        if (existingQuiz.PassingScore != Input.QuizPassingScore ||
                            existingQuiz.DurationMinutes != Input.QuizDurationMinutes)
                        {
                            syllabusContentChanged = true;
                        }
                        else
                        {
                            var existingQuestions = existingQuiz.Questions.Where(q => q.DeletedAt == null).OrderBy(q => q.SortOrder).ToList();
                            if (existingQuestions.Count != Input.QuizQuestions.Count)
                            {
                                syllabusContentChanged = true;
                            }
                            else
                            {
                                for (var i = 0; i < existingQuestions.Count; i++)
                                {
                                    var eq = existingQuestions[i];
                                    var iq = Input.QuizQuestions[i];
                                    var eqOpt0 = eq.Options.FirstOrDefault(o => o.OptionIndex == 0)?.OptionText?.Trim() ?? string.Empty;
                                    var eqOpt1 = eq.Options.FirstOrDefault(o => o.OptionIndex == 1)?.OptionText?.Trim() ?? string.Empty;
                                    var eqOpt2 = eq.Options.FirstOrDefault(o => o.OptionIndex == 2)?.OptionText?.Trim() ?? string.Empty;
                                    var eqOpt3 = eq.Options.FirstOrDefault(o => o.OptionIndex == 3)?.OptionText?.Trim() ?? string.Empty;

                                    if (!string.Equals(eq.QuestionText?.Trim(), iq.QuestionText?.Trim(), StringComparison.Ordinal) ||
                                        eq.CorrectOptionIndex != iq.CorrectOptionIndex ||
                                        !string.Equals(eqOpt0, (iq.Option0 ?? string.Empty).Trim(), StringComparison.Ordinal) ||
                                        !string.Equals(eqOpt1, (iq.Option1 ?? string.Empty).Trim(), StringComparison.Ordinal) ||
                                        !string.Equals(eqOpt2, (iq.Option2 ?? string.Empty).Trim(), StringComparison.Ordinal) ||
                                        !string.Equals(eqOpt3, (iq.Option3 ?? string.Empty).Trim(), StringComparison.Ordinal))
                                    {
                                        syllabusContentChanged = true;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                }
            }

            // E.1: In-place module and quiz updates via CourseContentService
            var contentSaveResult = await _courseContent.SaveVersionContentAsync(
                course.Id,
                version1.Id,
                moduleInputs,
                quizInput,
                currentUserId,
                ct
            );
            if (!contentSaveResult.Succeeded)
            {
                throw new InvalidOperationException(contentSaveResult.Message);
            }

            // C1 & C3: Reset enrolled learners' progress if content changed or admin opted in.
            // Safeguard active recertification with !enr.RecertStartedAt.HasValue
            if (!isCreating && (Input.ResetLearnerProgress || syllabusContentChanged))
            {
                var existingEnrollments = await db.CourseEnrollments
                    .Include(e => e.Progress)
                    .Where(e => e.CourseId == course.Id && e.DeletedAt == null && !e.RecertStartedAt.HasValue)
                    .ToListAsync(ct);

                if (existingEnrollments.Count > 0)
                {
                    foreach (var enr in existingEnrollments)
                    {
                        enr.ProgressPercentage = 0;
                        enr.CompletedItemsCsv = string.Empty;
                        enr.QuizScore = null;
                        if (enr.Status == "Completed")
                        {
                            enr.Status = "In Progress";
                        }
                        enr.CompletionDate = null;
                        enr.RecertCycle = (enr.RecertCycle <= 0 ? 1 : enr.RecertCycle) + 1;
                        enr.UpdatedAt = now;

                        if (enr.Progress.Count > 0)
                        {
                            db.CourseEnrollmentProgress.RemoveRange(enr.Progress);
                        }
                    }
                }
            }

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
                    hasQuiz = Input.EnableQuiz && Input.QuizQuestions.Count > 0,
                    companyId = course.CompanyId
                }
            );

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });

        Message = isCreating
            ? Loc.T("Course '{0}' created successfully.", course.Title)
            : Loc.T("Course '{0}' updated successfully.", course.Title);

        return RedirectToPage("/Learning/Manage", new { roleDashboard });
    }
}
