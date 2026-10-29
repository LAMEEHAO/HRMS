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

        public string Status { get; set; } = "Published";

        [Url(ErrorMessage = "Enter a valid image URL.")]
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

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        return roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER";
    }

    private async Task LoadOptionsAsync(long? companyId, CancellationToken ct)
    {
        AvailableDepartments = await db.Departments
            .AsNoTracking()
            .Where(d => (companyId == null || d.CompanyId == companyId.Value) && d.DeletedAt == null && d.IsActive)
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
            .Where(e => (companyId == null || e.CompanyId == companyId.Value) && e.DeletedAt == null && e.IsActive)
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
        if (!await AuthorizeAsync(ct)) return Forbid();

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        await LoadOptionsAsync(companyId, ct);

        CourseId = id;

        if (id.HasValue && id.Value > 0)
        {
            var course = await db.Courses
                .Include(c => c.Modules.OrderBy(m => m.SortOrder))
                    .ThenInclude(m => m.Blocks.OrderBy(b => b.SortOrder))
                .Include(c => c.Quiz)
                    .ThenInclude(q => q!.Questions.OrderBy(x => x.SortOrder))
                        .ThenInclude(q => q.Options.OrderBy(o => o.OptionIndex))
                .Include(c => c.TargetDepartments)
                .Include(c => c.TargetEmployees)
                .FirstOrDefaultAsync(c => c.Id == id.Value && c.DeletedAt == null, ct);

            if (course is null) return NotFound();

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
                Modules = course.Modules.Select(m => new ModuleInput
                {
                    Id = m.Id,
                    Title = m.Title,
                    DurationMinutes = m.DurationMinutes,
                    BlockType = m.Blocks.FirstOrDefault()?.BlockType ?? "Markdown",
                    Content = m.Blocks.FirstOrDefault()?.Content ?? string.Empty
                }).ToList()
            };

            if (course.Quiz != null)
            {
                Input.EnableQuiz = true;
                Input.QuizTitle = course.Quiz.Title;
                Input.QuizPassingScore = course.Quiz.PassingScore;
                Input.QuizDurationMinutes = course.Quiz.DurationMinutes;
                Input.QuizQuestions = course.Quiz.Questions.Select(q =>
                {
                    var opts = q.Options.OrderBy(o => o.OptionIndex).ToList();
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
            // Seed defaults for a fresh course
            Input = new CourseInputForm
            {
                Title = "",
                Category = "Technical",
                DurationMinutes = 20,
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
        if (!await AuthorizeAsync(ct)) return Forbid();

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();

        if (!ModelState.IsValid)
        {
            await LoadOptionsAsync(companyId, ct);
            return Page();
        }

        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var currentUserId);

        Course? course;
        if (CourseId.HasValue && CourseId.Value > 0)
        {
            course = await db.Courses
                .Include(c => c.Modules)
                    .ThenInclude(m => m.Blocks)
                .Include(c => c.Quiz)
                    .ThenInclude(q => q!.Questions)
                        .ThenInclude(q => q.Options)
                .Include(c => c.TargetDepartments)
                .Include(c => c.TargetEmployees)
                .FirstOrDefaultAsync(c => c.Id == CourseId.Value && c.DeletedAt == null, ct);

            if (course is null) return NotFound();
            course.UpdatedAt = DateTimeOffset.UtcNow;
            course.UpdatedBy = currentUserId > 0 ? currentUserId : null;
        }
        else
        {
            course = new Course
            {
                CompanyId = companyId,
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

        // Save course first to ensure ID is populated if new
        await db.SaveChangesAsync(ct);

        // Update target departments
        var existingDeptTargets = await db.CourseTargetDepartments
            .Where(td => td.CourseId == course.Id)
            .ToListAsync(ct);
        db.CourseTargetDepartments.RemoveRange(existingDeptTargets);

        if (course.TargetAudienceType == "DEPARTMENT" && Input.SelectedDepartmentIds.Count > 0)
        {
            foreach (var deptId in Input.SelectedDepartmentIds.Distinct())
            {
                db.CourseTargetDepartments.Add(new CourseTargetDepartment
                {
                    CourseId = course.Id,
                    DepartmentId = deptId,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }
        }

        // Update target employees
        var existingEmpTargets = await db.CourseTargetEmployees
            .Where(te => te.CourseId == course.Id)
            .ToListAsync(ct);
        db.CourseTargetEmployees.RemoveRange(existingEmpTargets);

        if (course.TargetAudienceType == "INDIVIDUAL" && Input.SelectedEmployeeIds.Count > 0)
        {
            foreach (var empId in Input.SelectedEmployeeIds.Distinct())
            {
                db.CourseTargetEmployees.Add(new CourseTargetEmployee
                {
                    CourseId = course.Id,
                    EmployeeId = empId,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }
        }

        // Update modules
        if (CourseId.HasValue && CourseId.Value > 0)
        {
            db.CourseContentBlocks.RemoveRange(course.Modules.SelectMany(m => m.Blocks));
            db.CourseModules.RemoveRange(course.Modules);
            if (course.Quiz != null)
            {
                db.QuizOptions.RemoveRange(course.Quiz.Questions.SelectMany(q => q.Options));
                db.QuizQuestions.RemoveRange(course.Quiz.Questions);
                db.CourseQuizzes.Remove(course.Quiz);
            }
            await db.SaveChangesAsync(ct);
        }

        // Add modules
        var modOrder = 1;
        foreach (var mInput in Input.Modules.Where(m => !string.IsNullOrWhiteSpace(m.Title)))
        {
            var mod = new CourseModule
            {
                CourseId = course.Id,
                Title = mInput.Title.Trim(),
                DurationMinutes = mInput.DurationMinutes,
                SortOrder = modOrder++,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.CourseModules.Add(mod);
            await db.SaveChangesAsync(ct);

            if (!string.IsNullOrWhiteSpace(mInput.Content))
            {
                var block = new CourseContentBlock
                {
                    ModuleId = mod.Id,
                    BlockType = mInput.BlockType,
                    Content = mInput.Content.Trim(),
                    SortOrder = 1,
                    CreatedAt = DateTimeOffset.UtcNow
                };
                db.CourseContentBlocks.Add(block);
            }
        }

        // Add quiz if enabled
        if (Input.EnableQuiz && Input.QuizQuestions.Any(q => !string.IsNullOrWhiteSpace(q.QuestionText)))
        {
            var quiz = new CourseQuiz
            {
                CourseId = course.Id,
                Title = string.IsNullOrWhiteSpace(Input.QuizTitle) ? "Final Assessment" : Input.QuizTitle.Trim(),
                PassingScore = Input.QuizPassingScore,
                DurationMinutes = Input.QuizDurationMinutes,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.CourseQuizzes.Add(quiz);
            await db.SaveChangesAsync(ct);

            var qOrder = 1;
            foreach (var qInput in Input.QuizQuestions.Where(q => !string.IsNullOrWhiteSpace(q.QuestionText)))
            {
                var question = new QuizQuestion
                {
                    QuizId = quiz.Id,
                    QuestionText = qInput.QuestionText.Trim(),
                    CorrectOptionIndex = qInput.CorrectOptionIndex,
                    SortOrder = qOrder++,
                    CreatedAt = DateTimeOffset.UtcNow
                };
                db.QuizQuestions.Add(question);
                await db.SaveChangesAsync(ct);

                var options = new[] { qInput.Option0, qInput.Option1, qInput.Option2, qInput.Option3 };
                for (var i = 0; i < options.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(options[i]))
                    {
                        var opt = new QuizOption
                        {
                            QuestionId = question.Id,
                            OptionText = options[i].Trim(),
                            OptionIndex = i,
                            CreatedAt = DateTimeOffset.UtcNow
                        };
                        db.QuizOptions.Add(opt);
                    }
                }
            }
        }

        // Auto-Enrollment logic: if AutoEnroll is checked and course is Published
        if (course.AutoEnroll && course.Status == "Published")
        {
            List<long> targetEmployeeIds = new();

            if (course.TargetAudienceType == "ALL")
            {
                targetEmployeeIds = await db.Employees
                    .Where(e => (companyId == null || e.CompanyId == companyId.Value) && e.DeletedAt == null && e.IsActive)
                    .Select(e => e.Id)
                    .ToListAsync(ct);
            }
            else if (course.TargetAudienceType == "DEPARTMENT" && Input.SelectedDepartmentIds.Count > 0)
            {
                targetEmployeeIds = await db.Employees
                    .Where(e => (companyId == null || e.CompanyId == companyId.Value) && e.DeletedAt == null && e.IsActive && Input.SelectedDepartmentIds.Contains(e.DepartmentId))
                    .Select(e => e.Id)
                    .ToListAsync(ct);
            }
            else if (course.TargetAudienceType == "INDIVIDUAL" && Input.SelectedEmployeeIds.Count > 0)
            {
                targetEmployeeIds = Input.SelectedEmployeeIds.Distinct().ToList();
            }

            if (targetEmployeeIds.Count > 0)
            {
                var alreadyEnrolled = await db.CourseEnrollments
                    .Where(e => e.CourseId == course.Id && targetEmployeeIds.Contains(e.EmployeeId) && e.DeletedAt == null)
                    .Select(e => e.EmployeeId)
                    .ToHashSetAsync(ct);

                var newTargetIds = targetEmployeeIds.Where(id => !alreadyEnrolled.Contains(id)).ToList();
                var dueDate = course.DueDays.HasValue && course.DueDays.Value > 0
                    ? (DateTimeOffset?)DateTimeOffset.UtcNow.AddDays(course.DueDays.Value)
                    : null;

                foreach (var empId in newTargetIds)
                {
                    db.CourseEnrollments.Add(new CourseEnrollment
                    {
                        CompanyId = companyId ?? 1,
                        CourseId = course.Id,
                        EmployeeId = empId,
                        Status = "In Progress",
                        ProgressPercentage = 0,
                        CompletedItemsCsv = "",
                        EnrolledAt = DateTimeOffset.UtcNow,
                        DueDate = dueDate,
                        CreatedAt = DateTimeOffset.UtcNow
                    });
                }
            }
        }

        await db.SaveChangesAsync(ct);

        if (CourseId.HasValue && CourseId.Value > 0)
        {
            audit.Record(
                "Course",
                AuditAction.Update,
                course.Id,
                $"Updated course '{course.Title}' (Category: {course.Category ?? "General"}, Audience: {course.TargetAudienceType}, Status: {course.Status})",
                new
                {
                    action = "edit",
                    title = course.Title,
                    category = course.Category,
                    audience = course.TargetAudienceType,
                    isMandatory = course.IsMandatory,
                    isPublished = course.Status == "Published",
                    autoEnroll = course.AutoEnroll,
                    dueDays = course.DueDays,
                    modulesCount = Input.Modules.Count(m => !string.IsNullOrWhiteSpace(m.Title)),
                    hasQuiz = Input.EnableQuiz,
                    companyId = companyId
                }
            );
        }
        else
        {
            audit.Record(
                "Course",
                AuditAction.Create,
                course.Id,
                $"Created course '{course.Title}' (Category: {course.Category ?? "General"}, Audience: {course.TargetAudienceType}, Status: {course.Status})",
                new
                {
                    action = "create",
                    title = course.Title,
                    category = course.Category,
                    audience = course.TargetAudienceType,
                    isMandatory = course.IsMandatory,
                    isPublished = course.Status == "Published",
                    autoEnroll = course.AutoEnroll,
                    dueDays = course.DueDays,
                    modulesCount = Input.Modules.Count(m => !string.IsNullOrWhiteSpace(m.Title)),
                    hasQuiz = Input.EnableQuiz,
                    companyId = companyId
                }
            );
        }

        await db.SaveChangesAsync(ct);

        Message = $"Course '{course.Title}' saved successfully!";
        return RedirectToPage("/Learning/Manage", new { roleDashboard });
    }
}
