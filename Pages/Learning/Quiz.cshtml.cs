using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Learning;

[Authorize, ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class QuizModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    CourseCertificateService certificateService,
    ICourseAccessService courseAccess,
    IHrmsAuditWriter audit,
    ISkillEarningService? skillEarningService = null) : PageModel
{
    private readonly ISkillEarningService skillEarningService = skillEarningService ?? new SkillEarningService(db, audit);
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public Course CourseData { get; private set; } = null!;
    public CourseQuiz QuizData { get; private set; } = null!;
    public CourseEnrollment? Enrollment { get; private set; }

    public bool ShowResult { get; set; }
    public bool ResultPassed { get; set; }
    public int ResultScore { get; set; }
    public int ResultCorrectCount { get; set; }
    public int ResultTotalQuestions { get; set; }
    public long? GeneratedCertificateId { get; set; }
    public bool MaxAttemptsReached { get; set; }
    public bool CooldownActive { get; set; }
    public int CooldownRemainingMinutes { get; set; }
    public int RemainingSeconds { get; set; }

    public bool IsLockedByAvailability { get; set; }
    public bool IsUpcomingLock { get; set; }
    public bool IsExpiredLock { get; set; }
    public DateOnly? AvailableFrom { get; set; }
    public DateOnly? AvailableUntil { get; set; }
    public int BankQuestionCount { get; set; }
    public List<RenderedQuizQuestion> RenderedQuestions { get; private set; } = new();

    public List<QuestionFeedback> QuestionFeedbacks { get; set; } = new();

    public sealed record QuestionFeedback(
        long QuestionId,
        string QuestionText,
        string SelectedOptionText,
        bool IsCorrect
    );

    [BindProperty(SupportsGet = true)]
    public long? EnrollmentId { get; set; }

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

        var access = await courseAccess.ValidateCourseAccessAsync(courseId, User, EnrollmentId, ct);
        if (access.IsNotFound) return NotFound();
        if (access.IsForbidden || !access.IsAllowed) return Forbid();

        var course = access.Course!;
        if (course.Quiz is null) return NotFound();

        CourseData = course;
        QuizData = course.Quiz;
        BankQuestionCount = QuizData.Questions.Count(q => q.DeletedAt == null);
        AvailableFrom = access.AvailableFrom;
        AvailableUntil = access.AvailableUntil;

        var employeeId = access.EmployeeId;
        if (employeeId.HasValue && employeeId.Value > 0 && access.Enrollment is not null)
        {
            Enrollment = await db.CourseEnrollments
                .AsSplitQuery()
                .Include(e => e.Certificates)
                .Include(e => e.Progress)
                .Include(e => e.Version)
                .FirstOrDefaultAsync(e => e.Id == access.Enrollment.Id && e.DeletedAt == null, ct);

            if (Enrollment is null)
            {
                return RedirectToPage("/Learning/MyTraining", new { roleDashboard });
            }

            EnrollmentId = Enrollment.Id;
            var now = DateTimeOffset.UtcNow;
            var currentCycle = Enrollment.RecertCycle > 0 ? Enrollment.RecertCycle : 1;

            var validModuleIds = course.Modules.Where(m => m.DeletedAt == null).Select(m => m.Id).ToHashSet();
            var completedModuleIds = Enrollment.Progress
                .Where(p => validModuleIds.Contains(p.ModuleId) && (!Enrollment.RecertStartedAt.HasValue || p.CompletedAt >= Enrollment.RecertStartedAt.Value))
                .Select(p => p.ModuleId)
                .ToHashSet();

            var allModulesCompleted = validModuleIds.Count > 0 && validModuleIds.IsSubsetOf(completedModuleIds);

            // Early recertification: If user completed with a valid cert, but recertification was started, allow quiz
            var activeCert = Enrollment.Certificate;
            var hasValidCert = activeCert != null && (!activeCert.ExpiryDate.HasValue || activeCert.ExpiryDate.Value > now);

            if (Enrollment.Status == "Completed" && hasValidCert && !Enrollment.RecertStartedAt.HasValue)
            {
                ShowResult = true;
                ResultPassed = true;
                ResultScore = Enrollment.QuizScore ?? 100;
                var lastPaperCount = QuizPaperService.DeserializePaper(
                    await db.QuizAttempts
                        .Where(a => a.EnrollmentId == Enrollment.Id && a.QuizId == QuizData.Id && a.SubmittedAt != null && a.Passed == true)
                        .OrderByDescending(a => a.SubmittedAt)
                        .Select(a => a.QuestionPaperJson)
                        .FirstOrDefaultAsync(ct)
                )?.Items.Count;
                ResultTotalQuestions = lastPaperCount
                    ?? (QuizData.QuestionsToDraw.HasValue && QuizData.QuestionsToDraw.Value > 0
                        ? Math.Min(QuizData.QuestionsToDraw.Value, BankQuestionCount)
                        : BankQuestionCount);
                ResultCorrectCount = ResultTotalQuestions;
                GeneratedCertificateId = activeCert?.Id;
                return Page();
            }

            if (access.IsUpcoming)
            {
                IsLockedByAvailability = true;
                IsUpcomingLock = true;
                ErrorMessage = AvailableFrom.HasValue
                    ? Loc.T("This assessment opens on {0}.", AvailableFrom.Value.ToString("dd MMM yyyy"))
                    : Loc.T("This course is not yet open.");
                return Page();
            }

            // Gating: All course modules must be completed before quiz can be opened (since recert started, if applicable)
            if (validModuleIds.Count > 0 && !allModulesCompleted)
            {
                ErrorMessage = Loc.T("You must complete all course modules before taking the final assessment.");
                return RedirectToPage("/Learning/Player", new { roleDashboard, courseId, enrollmentId = Enrollment.Id });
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
                if (elapsed >= durationLimit)
                {
                    // Attempt timed out while abandoned or navigated away; finalize it
                    activeAttempt.SubmittedAt = now;
                    activeAttempt.Score = 0;
                    activeAttempt.Passed = false;
                    activeAttempt.AnswersJson = "{}";
                    await db.SaveChangesAsync(ct);
                    pastAttempts.Insert(0, activeAttempt);
                    activeAttempt = null;
                }
            }

            if (access.IsExpired && activeAttempt is null)
            {
                IsLockedByAvailability = true;
                IsExpiredLock = true;
                ErrorMessage = AvailableUntil.HasValue
                    ? Loc.T("This course closed on {0}. You can no longer start or retake this assessment.", AvailableUntil.Value.ToString("dd MMM yyyy"))
                    : Loc.T("This course window has expired.");
                return Page();
            }

            if (activeAttempt is null)
            {
                // Enforce Max Attempts and Cooldown for new attempt start
                if (QuizData.MaxAttempts.HasValue && pastAttempts.Count >= QuizData.MaxAttempts.Value)
                {
                    MaxAttemptsReached = true;
                    ErrorMessage = Loc.T("You have reached the maximum allowed attempts ({0}) for this assessment.", QuizData.MaxAttempts.Value);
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
                        ErrorMessage = Loc.T("Assessment retake cooldown is active. Please wait {0} minute(s) before trying again.", CooldownRemainingMinutes);
                        return Page();
                    }
                }

                // Generate randomized/shuffled paper once per attempt and persist server-side
                var newPaper = QuizPaperService.GeneratePaper(QuizData);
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
                    QuestionPaperJson = QuizPaperService.SerializePaper(newPaper),
                    CreatedAt = now
                };
                db.QuizAttempts.Add(activeAttempt);
                await db.SaveChangesAsync(ct);
                RenderedQuestions = QuizPaperService.RenderPaper(QuizData, newPaper);
            }
            else
            {
                var existingPaper = QuizPaperService.DeserializePaper(activeAttempt.QuestionPaperJson);
                if (existingPaper is null)
                {
                    existingPaper = QuizPaperService.GeneratePaper(QuizData);
                    activeAttempt.QuestionPaperJson = QuizPaperService.SerializePaper(existingPaper);
                    await db.SaveChangesAsync(ct);
                }
                RenderedQuestions = QuizPaperService.RenderPaper(QuizData, existingPaper);
            }

            RemainingSeconds = Math.Max(0, (int)Math.Ceiling((activeAttempt.StartedAt.AddMinutes(durationLimit) - now).TotalSeconds));
            StartedAtTicks = activeAttempt.StartedAt.ToUnixTimeSeconds().ToString();
        }
        else if (access.HasManagementAccess)
        {
            var previewPaper = QuizPaperService.GeneratePaper(QuizData);
            RenderedQuestions = QuizPaperService.RenderPaper(QuizData, previewPaper);
        }
        else
        {
            return RedirectToPage("/Learning/MyTraining", new { roleDashboard });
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

        var access = await courseAccess.ValidateCourseAccessAsync(courseId, User, EnrollmentId, ct);
        if (access.IsNotFound) return NotFound();
        if (access.IsForbidden || !access.IsAllowed) return Forbid();

        var course = access.Course!;
        if (course.Quiz is null) return NotFound();

        CourseData = course;
        QuizData = course.Quiz;
        BankQuestionCount = QuizData.Questions.Count(q => q.DeletedAt == null);
        AvailableFrom = access.AvailableFrom;
        AvailableUntil = access.AvailableUntil;

        var employeeId = access.EmployeeId;
        if (!employeeId.HasValue || employeeId.Value <= 0 || access.Enrollment is null)
        {
            return Forbid();
        }

        Enrollment = await db.CourseEnrollments
            .AsSplitQuery()
            .Include(e => e.Certificates)
            .Include(e => e.Progress)
            .Include(e => e.Version)
            .FirstOrDefaultAsync(e => e.Id == access.Enrollment.Id && e.DeletedAt == null, ct);

        if (Enrollment is null) return RedirectToPage("/Learning/MyTraining", new { roleDashboard });
        EnrollmentId = Enrollment.Id;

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
            ResultTotalQuestions = BankQuestionCount;
            ResultCorrectCount = BankQuestionCount;
            GeneratedCertificateId = activeCert?.Id;
            return Page();
        }

        if (access.IsUpcoming)
        {
            IsLockedByAvailability = true;
            IsUpcomingLock = true;
            ErrorMessage = AvailableFrom.HasValue
                ? Loc.T("This assessment opens on {0}.", AvailableFrom.Value.ToString("dd MMM yyyy"))
                : Loc.T("This course is not yet open.");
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
            ErrorMessage = Loc.T("You must complete all course modules before submitting the assessment.");
            return RedirectToPage("/Learning/Player", new { roleDashboard, courseId, enrollmentId = Enrollment.Id });
        }

        // Look up active server-side attempt (stop trusting client StartedAtTicks)
        var activeAttempt = await db.QuizAttempts
            .FirstOrDefaultAsync(a => a.EnrollmentId == Enrollment.Id && a.QuizId == QuizData.Id && a.Cycle == currentCycle && a.SubmittedAt == null, ct);

        if (activeAttempt is null)
        {
            if (access.IsExpired)
            {
                IsLockedByAvailability = true;
                IsExpiredLock = true;
                ErrorMessage = AvailableUntil.HasValue
                    ? Loc.T("This course closed on {0}. Submissions are no longer accepted.", AvailableUntil.Value.ToString("dd MMM yyyy"))
                    : Loc.T("This course window has expired.");
                return Page();
            }

            ErrorMessage = Loc.T("No active assessment attempt found or time has expired. Please restart the assessment.");
            return RedirectToPage("/Learning/Quiz", new { roleDashboard, courseId, enrollmentId = Enrollment.Id });
        }

        // Compute duration strictly from server-recorded activeAttempt.StartedAt
        var durationLimit = QuizData.DurationMinutes > 0 ? QuizData.DurationMinutes : 15;
        var elapsedMinutes = (now - activeAttempt.StartedAt).TotalMinutes;
        // Allow a 2-minute latency margin
        var isTimedOut = elapsedMinutes > (durationLimit + 2);

        if (access.IsExpired && isTimedOut)
        {
            IsLockedByAvailability = true;
            IsExpiredLock = true;
            activeAttempt.SubmittedAt = now;
            activeAttempt.Score = 0;
            activeAttempt.Passed = false;
            activeAttempt.AnswersJson = "{}";
            await db.SaveChangesAsync(ct);
            ErrorMessage = AvailableUntil.HasValue
                ? Loc.T("This course closed on {0}. Submissions are no longer accepted.", AvailableUntil.Value.ToString("dd MMM yyyy"))
                : Loc.T("This course window has expired.");
            return Page();
        }

        // Resolve the drawn questions for this attempt (fallback to all active questions if legacy attempt has no QuestionPaperJson)
        var paper = QuizPaperService.DeserializePaper(activeAttempt.QuestionPaperJson);
        var activeQuestionsMap = QuizData.Questions
            .Where(q => q.DeletedAt == null)
            .ToDictionary(q => q.Id);

        List<QuizQuestion> gradedQuestions;
        if (paper is not null)
        {
            gradedQuestions = new List<QuizQuestion>(paper.Items.Count);
            foreach (var item in paper.Items)
            {
                if (activeQuestionsMap.TryGetValue(item.QuestionId, out var q))
                {
                    gradedQuestions.Add(q);
                }
            }
        }
        else
        {
            gradedQuestions = QuizData.Questions
                .Where(q => q.DeletedAt == null)
                .OrderBy(q => q.SortOrder)
                .ThenBy(q => q.Id)
                .ToList();
        }

        var total = gradedQuestions.Count;
        var correct = 0;
        QuestionFeedbacks = new();

        foreach (var q in gradedQuestions)
        {
            var hasAns = Answers.TryGetValue(q.Id, out var selectedIndex);
            var isCorrect = !isTimedOut && hasAns && selectedIndex == q.CorrectOptionIndex;
            if (isCorrect)
            {
                correct++;
            }

            var chosenOptionText = Loc.T("No answer selected");
            if (hasAns)
            {
                var opt = q.Options.FirstOrDefault(o => o.DeletedAt == null && o.OptionIndex == selectedIndex);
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
        ResultTotalQuestions = total;
        ResultCorrectCount = isTimedOut ? 0 : correct;
        ResultPassed = !isTimedOut && score >= QuizData.PassingScore;
        ShowResult = true;

        if (isTimedOut)
        {
            ErrorMessage = Loc.T("Assessment duration expired ({0} minutes allowed). Your submission was graded as 0%.", durationLimit);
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
            await skillEarningService.AwardSkillsForCourseCompletionAsync(Enrollment.Id, ct);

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
