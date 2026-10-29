using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class QuizModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    CourseCertificateService certificateService,
    ICourseAccessService courseAccess,
    IHrmsAuditWriter audit) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public Course CourseData { get; private set; } = null!;
    public CourseQuiz QuizData { get; private set; } = null!;
    public CourseEnrollment? Enrollment { get; private set; }

    public bool ShowResult { get; set; }
    public bool ResultPassed { get; set; }
    public int ResultScore { get; set; }
    public int ResultCorrectCount { get; set; }
    public long? GeneratedCertificateId { get; set; }
    public bool MaxAttemptsReached { get; set; }
    public bool CooldownActive { get; set; }
    public int CooldownRemainingMinutes { get; set; }

    public List<QuestionFeedback> QuestionFeedbacks { get; set; } = new();

    public sealed record QuestionFeedback(
        long QuestionId,
        string QuestionText,
        string SelectedOptionText,
        bool IsCorrect
    );

    [BindProperty]
    public Dictionary<long, int> Answers { get; set; } = new();

    [BindProperty]
    public string? StartedAtTicks { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(
        long courseId,
        string? roleDashboard,
        CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();

        var access = await courseAccess.ValidateCourseAccessAsync(courseId, User, ct);
        if (access.IsNotFound) return NotFound();
        if (access.IsForbidden || !access.IsAllowed) return Forbid();

        var course = access.Course!;
        if (course.Quiz is null) return NotFound();

        CourseData = course;
        QuizData = course.Quiz;

        var employeeId = access.EmployeeId;
        if (employeeId.HasValue && employeeId.Value > 0)
        {
            Enrollment = await db.CourseEnrollments
                .Include(e => e.Certificates)
                .Include(e => e.Progress)
                .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId.Value && e.DeletedAt == null, ct);

            if (Enrollment is null)
            {
                return RedirectToPage("/Learning/MyTraining", new { roleDashboard });
            }

            // Gating: All course modules must be completed before quiz can be opened
            var validModuleIds = course.Modules.Where(m => m.DeletedAt == null).Select(m => m.Id).ToHashSet();
            var completedModuleIds = Enrollment.Progress
                .Where(p => validModuleIds.Contains(p.ModuleId))
                .Select(p => p.ModuleId)
                .ToHashSet();

            if (validModuleIds.Count > 0 && !validModuleIds.IsSubsetOf(completedModuleIds))
            {
                ErrorMessage = "You must complete all course modules before taking the final assessment.";
                return RedirectToPage("/Learning/Player", new { roleDashboard, courseId });
            }

            // Check if user already passed and has an unexpired certificate
            var now = DateTimeOffset.UtcNow;
            var activeCert = Enrollment.Certificate;
            var hasValidCert = activeCert != null && (!activeCert.ExpiryDate.HasValue || activeCert.ExpiryDate.Value > now);

            if (Enrollment.Status == "Completed" && hasValidCert)
            {
                ShowResult = true;
                ResultPassed = true;
                ResultScore = Enrollment.QuizScore ?? 100;
                ResultCorrectCount = QuizData.Questions.Count;
                GeneratedCertificateId = activeCert?.Id;
                return Page();
            }

            // Enforce Max Attempts and Cooldown
            var pastAttempts = await db.QuizAttempts
                .Where(a => a.EnrollmentId == Enrollment.Id && a.QuizId == QuizData.Id)
                .OrderByDescending(a => a.SubmittedAt)
                .ToListAsync(ct);

            if (QuizData.MaxAttempts.HasValue && pastAttempts.Count >= QuizData.MaxAttempts.Value)
            {
                MaxAttemptsReached = true;
                ErrorMessage = $"You have reached the maximum allowed attempts ({QuizData.MaxAttempts.Value}) for this assessment.";
                return Page();
            }

            if (QuizData.RetakeCooldownMinutes.HasValue && pastAttempts.Count > 0)
            {
                var lastAttempt = pastAttempts[0];
                var cooldownEnd = lastAttempt.SubmittedAt.AddMinutes(QuizData.RetakeCooldownMinutes.Value);
                if (cooldownEnd > now)
                {
                    CooldownActive = true;
                    CooldownRemainingMinutes = (int)Math.Ceiling((cooldownEnd - now).TotalMinutes);
                    ErrorMessage = $"Assessment retake cooldown is active. Please wait {CooldownRemainingMinutes} minute(s) before trying again.";
                    return Page();
                }
            }
        }

        StartedAtTicks = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        return Page();
    }

    public Task<IActionResult> OnPostSubmitQuizAsync(long courseId, string? roleDashboard, CancellationToken ct)
        => OnPostSubmitAsync(courseId, roleDashboard, ct);

    public async Task<IActionResult> OnPostSubmitAsync(
        long courseId,
        string? roleDashboard,
        CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();

        var access = await courseAccess.ValidateCourseAccessAsync(courseId, User, ct);
        if (access.IsNotFound) return NotFound();
        if (access.IsForbidden || !access.IsAllowed) return Forbid();

        var course = access.Course!;
        if (course.Quiz is null) return NotFound();

        CourseData = course;
        QuizData = course.Quiz;

        var employeeId = access.EmployeeId;
        if (!employeeId.HasValue || employeeId.Value <= 0)
        {
            return Forbid();
        }

        Enrollment = await db.CourseEnrollments
            .Include(e => e.Certificates)
            .Include(e => e.Progress)
            .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId.Value && e.DeletedAt == null, ct);

        if (Enrollment is null) return RedirectToPage("/Learning/MyTraining", new { roleDashboard });

        var now = DateTimeOffset.UtcNow;
        var activeCert = Enrollment.Certificate;
        var hasValidCert = activeCert != null && (!activeCert.ExpiryDate.HasValue || activeCert.ExpiryDate.Value > now);

        // A completed enrolment with a valid certificate cannot be resubmitted
        if (Enrollment.Status == "Completed" && hasValidCert)
        {
            ShowResult = true;
            ResultPassed = true;
            ResultScore = Enrollment.QuizScore ?? 100;
            ResultCorrectCount = QuizData.Questions.Count;
            GeneratedCertificateId = activeCert?.Id;
            return Page();
        }

        // Gating: All modules must be complete
        var validModuleIds = course.Modules.Where(m => m.DeletedAt == null).Select(m => m.Id).ToHashSet();
        var completedModuleIds = Enrollment.Progress
            .Where(p => validModuleIds.Contains(p.ModuleId))
            .Select(p => p.ModuleId)
            .ToHashSet();

        if (validModuleIds.Count > 0 && !validModuleIds.IsSubsetOf(completedModuleIds))
        {
            ErrorMessage = "You must complete all course modules before submitting the assessment.";
            return RedirectToPage("/Learning/Player", new { roleDashboard, courseId });
        }

        // Server-side attempts and cooldown check
        var pastAttempts = await db.QuizAttempts
            .Where(a => a.EnrollmentId == Enrollment.Id && a.QuizId == QuizData.Id)
            .OrderByDescending(a => a.SubmittedAt)
            .ToListAsync(ct);

        if (QuizData.MaxAttempts.HasValue && pastAttempts.Count >= QuizData.MaxAttempts.Value)
        {
            MaxAttemptsReached = true;
            ErrorMessage = $"You have reached the maximum allowed attempts ({QuizData.MaxAttempts.Value}) for this assessment.";
            return Page();
        }

        if (QuizData.RetakeCooldownMinutes.HasValue && pastAttempts.Count > 0)
        {
            var lastAttempt = pastAttempts[0];
            var cooldownEnd = lastAttempt.SubmittedAt.AddMinutes(QuizData.RetakeCooldownMinutes.Value);
            if (cooldownEnd > now)
            {
                CooldownActive = true;
                CooldownRemainingMinutes = (int)Math.Ceiling((cooldownEnd - now).TotalMinutes);
                ErrorMessage = $"Assessment retake cooldown is active. Please wait {CooldownRemainingMinutes} minute(s) before trying again.";
                return Page();
            }
        }

        // Server-side duration enforcement using started_at
        var startedAt = now;
        if (long.TryParse(StartedAtTicks, out var unixSeconds) && unixSeconds > 0)
        {
            var parsedStart = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            if (parsedStart <= now)
            {
                startedAt = parsedStart;
            }
        }

        var durationLimit = QuizData.DurationMinutes > 0 ? QuizData.DurationMinutes : 15;
        // Allow a 2-minute latency margin
        var isTimedOut = (now - startedAt).TotalMinutes > (durationLimit + 2);

        var total = QuizData.Questions.Count;
        var correct = 0;
        QuestionFeedbacks = new();

        foreach (var q in QuizData.Questions)
        {
            var hasAns = Answers.TryGetValue(q.Id, out var selectedIndex);
            var isCorrect = !isTimedOut && hasAns && selectedIndex == q.CorrectOptionIndex;
            if (isCorrect)
            {
                correct++;
            }

            var chosenOptionText = "No answer selected";
            if (hasAns)
            {
                var opt = q.Options.FirstOrDefault(o => o.OptionIndex == selectedIndex);
                if (opt is not null) chosenOptionText = opt.OptionText;
            }

            // Per-question feedback WITHOUT revealing the correct answer
            QuestionFeedbacks.Add(new QuestionFeedback(
                q.Id,
                q.QuestionText,
                chosenOptionText,
                isCorrect
            ));
        }

        var score = isTimedOut ? 0 : (total == 0 ? 100 : (int)Math.Round(correct * 100.0 / total));
        ResultScore = score;
        ResultCorrectCount = isTimedOut ? 0 : correct;
        ResultPassed = !isTimedOut && score >= QuizData.PassingScore;
        ShowResult = true;

        if (isTimedOut)
        {
            ErrorMessage = $"Assessment duration expired ({durationLimit} minutes allowed). Your submission was graded as 0%.";
        }

        // Store best score (C.4: pass check must not lower a stored best score)
        Enrollment.QuizScore = Math.Max(Enrollment.QuizScore ?? 0, score);
        Enrollment.UpdatedAt = now;

        // Record attempt row in dbo.quiz_attempts (D.1)
        var attempt = new QuizAttempt
        {
            EnrollmentId = Enrollment.Id,
            QuizId = QuizData.Id,
            StartedAt = startedAt,
            SubmittedAt = now,
            Score = score,
            Passed = ResultPassed,
            AnswersJson = JsonSerializer.Serialize(Answers),
            CreatedAt = now
        };
        db.QuizAttempts.Add(attempt);
        await db.SaveChangesAsync(ct);

        audit.Record(
            "QuizAttempt",
            AuditAction.Create,
            attempt.Id,
            $"Submitted quiz attempt for '{CourseData.Title}' with score {score}% (Passed: {ResultPassed})",
            new
            {
                action = "quiz_attempt",
                courseId = course.Id,
                courseTitle = CourseData.Title,
                employeeId = employeeId.Value,
                score = score,
                passed = ResultPassed,
                isTimedOut = isTimedOut,
                companyId = CourseData.CompanyId
            }
        );

        if (ResultPassed)
        {
            Enrollment.Status = "Completed";
            Enrollment.ProgressPercentage = 100;
            Enrollment.CompletionDate = now;
            await db.SaveChangesAsync(ct);

            // Issue or renew certificate
            var cert = await certificateService.IssueOrRenewCertificateAsync(Enrollment, CourseData, ct);
            GeneratedCertificateId = cert?.Id;

            // Audit record created AFTER SaveChanges with real cert Id (F.4)
            audit.Record(
                "CourseCertificate",
                AuditAction.Create,
                cert?.Id ?? Enrollment.Id,
                $"Passed quiz for '{CourseData.Title}' with score {score}% and issued certificate {cert?.CertificateCode}",
                new
                {
                    action = "certificate_issued",
                    courseId = course.Id,
                    courseTitle = CourseData.Title,
                    employeeId = employeeId.Value,
                    score = score,
                    passed = true,
                    certificateCode = cert?.CertificateCode,
                    certificateId = cert?.Id,
                    companyId = CourseData.CompanyId
                }
            );
            await db.SaveChangesAsync(ct);
        }
        else
        {
            await db.SaveChangesAsync(ct);
        }

        return Page();
    }
}
