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
    public int RemainingSeconds { get; set; }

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

            var now = DateTimeOffset.UtcNow;
            var currentCycle = Enrollment.RecertCycle > 0 ? Enrollment.RecertCycle : 1;

            var validModuleIds = course.Modules.Where(m => m.DeletedAt == null).Select(m => m.Id).ToHashSet();
            var completedModuleIds = Enrollment.Progress
                .Where(p => validModuleIds.Contains(p.ModuleId) && (!Enrollment.RecertStartedAt.HasValue || p.CompletedAt >= Enrollment.RecertStartedAt.Value))
                .Select(p => p.ModuleId)
                .ToHashSet();

            var allModulesCompleted = validModuleIds.Count > 0 && validModuleIds.IsSubsetOf(completedModuleIds);

            // Auto-sync: If course was edited and has incomplete modules or unpassed quiz, reset stale 100%/Completed state
            if ((!allModulesCompleted || Enrollment.QuizScore == null) && (Enrollment.ProgressPercentage == 100 || Enrollment.Status == "Completed"))
            {
                Enrollment.ProgressPercentage = 0;
                Enrollment.CompletedItemsCsv = string.Empty;
                Enrollment.QuizScore = null;
                if (Enrollment.Status == "Completed")
                {
                    Enrollment.Status = "In Progress";
                }
                Enrollment.CompletionDate = null;
                Enrollment.RecertCycle = (Enrollment.RecertCycle <= 0 ? 1 : Enrollment.RecertCycle) + 1;
                Enrollment.RecertStartedAt = null;
                if (Enrollment.Progress.Count > 0 && !allModulesCompleted)
                {
                    db.CourseEnrollmentProgress.RemoveRange(Enrollment.Progress);
                    completedModuleIds.Clear();
                    allModulesCompleted = false;
                }
                await db.SaveChangesAsync(ct);
                currentCycle = Enrollment.RecertCycle;
            }

            // Early recertification: If user completed with a valid cert, but recertification was started, allow quiz
            var activeCert = Enrollment.Certificate;
            var hasValidCert = activeCert != null && (!activeCert.ExpiryDate.HasValue || activeCert.ExpiryDate.Value > now);

            if (Enrollment.Status == "Completed" && hasValidCert && !Enrollment.RecertStartedAt.HasValue)
            {
                ShowResult = true;
                ResultPassed = true;
                ResultScore = Enrollment.QuizScore ?? 100;
                ResultCorrectCount = QuizData.Questions.Count;
                GeneratedCertificateId = activeCert?.Id;
                return Page();
            }

            // Gating: All course modules must be completed before quiz can be opened (since recert started, if applicable)
            if (validModuleIds.Count > 0 && !allModulesCompleted)
            {
                ErrorMessage = "You must complete all course modules before taking the final assessment.";
                return RedirectToPage("/Learning/Player", new { roleDashboard, courseId });
            }

            // Query past completed attempts scoped to current recertification cycle
            var pastAttempts = await db.QuizAttempts
                .Where(a => a.EnrollmentId == Enrollment.Id && a.QuizId == QuizData.Id && a.Cycle == currentCycle && a.SubmittedAt != null)
                .OrderByDescending(a => a.SubmittedAt)
                .ToListAsync(ct);

            var durationLimit = QuizData.DurationMinutes > 0 ? QuizData.DurationMinutes : 15;

            // Check if there is an active (in-progress) attempt for this cycle
            var activeAttempt = await db.QuizAttempts
                .FirstOrDefaultAsync(a => a.EnrollmentId == Enrollment.Id && a.QuizId == QuizData.Id && a.Cycle == currentCycle && a.SubmittedAt == null, ct);

            if (activeAttempt is not null)
            {
                var elapsed = (now - activeAttempt.StartedAt).TotalMinutes;
                if (elapsed > (durationLimit + 2))
                {
                    // Attempt timed out while abandoned; finalize it
                    activeAttempt.SubmittedAt = now;
                    activeAttempt.Score = 0;
                    activeAttempt.Passed = false;
                    activeAttempt.AnswersJson = "{}";
                    await db.SaveChangesAsync(ct);
                    pastAttempts.Insert(0, activeAttempt);
                    activeAttempt = null;
                }
            }

            if (activeAttempt is null)
            {
                // Enforce Max Attempts and Cooldown for new attempt start
                if (QuizData.MaxAttempts.HasValue && pastAttempts.Count >= QuizData.MaxAttempts.Value)
                {
                    MaxAttemptsReached = true;
                    ErrorMessage = $"You have reached the maximum allowed attempts ({QuizData.MaxAttempts.Value}) for this assessment.";
                    return Page();
                }

                if (QuizData.RetakeCooldownMinutes.HasValue && pastAttempts.Count > 0)
                {
                    var lastAttempt = pastAttempts[0];
                    var cooldownEnd = lastAttempt.SubmittedAt!.Value.AddMinutes(QuizData.RetakeCooldownMinutes.Value);
                    if (cooldownEnd > now)
                    {
                        CooldownActive = true;
                        CooldownRemainingMinutes = (int)Math.Ceiling((cooldownEnd - now).TotalMinutes);
                        ErrorMessage = $"Assessment retake cooldown is active. Please wait {CooldownRemainingMinutes} minute(s) before trying again.";
                        return Page();
                    }
                }

                // Record server-side start of attempt
                activeAttempt = new QuizAttempt
                {
                    EnrollmentId = Enrollment.Id,
                    QuizId = QuizData.Id,
                    Cycle = currentCycle,
                    StartedAt = now,
                    SubmittedAt = null,
                    Score = null,
                    Passed = null,
                    AnswersJson = null,
                    CreatedAt = now
                };
                db.QuizAttempts.Add(activeAttempt);
                await db.SaveChangesAsync(ct);
            }

            RemainingSeconds = Math.Max(0, (int)((activeAttempt.StartedAt.AddMinutes(durationLimit) - now).TotalSeconds));
            StartedAtTicks = activeAttempt.StartedAt.ToUnixTimeSeconds().ToString();
        }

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
        var currentCycle = Enrollment.RecertCycle > 0 ? Enrollment.RecertCycle : 1;

        // Cycle-aware check: A completed enrolment with a valid certificate cannot be resubmitted unless recertifying
        var activeCert = Enrollment.Certificate;
        var hasValidCert = activeCert != null && (!activeCert.ExpiryDate.HasValue || activeCert.ExpiryDate.Value > now);

        if (Enrollment.Status == "Completed" && hasValidCert && !Enrollment.RecertStartedAt.HasValue)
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
            .Where(p => validModuleIds.Contains(p.ModuleId) && (!Enrollment.RecertStartedAt.HasValue || p.CompletedAt >= Enrollment.RecertStartedAt.Value))
            .Select(p => p.ModuleId)
            .ToHashSet();

        if (validModuleIds.Count > 0 && !validModuleIds.IsSubsetOf(completedModuleIds))
        {
            ErrorMessage = "You must complete all course modules before submitting the assessment.";
            return RedirectToPage("/Learning/Player", new { roleDashboard, courseId });
        }

        // Look up active server-side attempt (stop trusting client StartedAtTicks)
        var activeAttempt = await db.QuizAttempts
            .FirstOrDefaultAsync(a => a.EnrollmentId == Enrollment.Id && a.QuizId == QuizData.Id && a.Cycle == currentCycle && a.SubmittedAt == null, ct);

        if (activeAttempt is null)
        {
            ErrorMessage = "No active assessment attempt found or time has expired. Please restart the assessment.";
            return RedirectToPage("/Learning/Quiz", new { roleDashboard, courseId });
        }

        // Compute duration strictly from server-recorded activeAttempt.StartedAt
        var durationLimit = QuizData.DurationMinutes > 0 ? QuizData.DurationMinutes : 15;
        var elapsedMinutes = (now - activeAttempt.StartedAt).TotalMinutes;
        // Allow a 2-minute latency margin
        var isTimedOut = elapsedMinutes > (durationLimit + 2);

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
                if (opt is not null)
                {
                    chosenOptionText = opt.OptionText;
                }
            }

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

        // Update server-side attempt record
        activeAttempt.SubmittedAt = now;
        activeAttempt.Score = score;
        activeAttempt.Passed = ResultPassed;
        activeAttempt.AnswersJson = JsonSerializer.Serialize(Answers);

        // Store best score (C.4: pass check must not lower a stored best score)
        Enrollment.QuizScore = Math.Max(Enrollment.QuizScore ?? 0, score);
        Enrollment.UpdatedAt = now;

        await db.SaveChangesAsync(ct);

        audit.Record(
            "QuizAttempt",
            AuditAction.Create,
            activeAttempt.Id,
            $"Submitted quiz attempt for '{CourseData.Title}' with score {score}% (Passed: {ResultPassed})",
            new
            {
                action = "quiz_attempt",
                courseId = course.Id,
                courseTitle = CourseData.Title,
                employeeId = employeeId.Value,
                cycle = currentCycle,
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
            Enrollment.RecertStartedAt = null; // Recertification cycle successfully complete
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
                    cycle = currentCycle,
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
