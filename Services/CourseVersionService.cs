using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public enum CourseAvailabilityState
{
    Draft,
    Retired,
    Scheduled,
    Active,
    Expired
}

public sealed record CourseVersionSummary(
    long Id,
    int VersionNo,
    string Status,
    string? ChangeNote,
    DateOnly? AvailableFrom,
    DateOnly? AvailableUntil,
    CourseAvailabilityState AvailabilityState,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? RetiredAt,
    int ModulesCount,
    bool HasQuiz,
    int? QuestionsToDraw,
    int QuizBankCount,
    int ActiveEnrollmentsCount,
    int CompletedEnrollmentsCount
);

public sealed record CourseVersionActionResult(
    bool Succeeded,
    string Message,
    long? VersionId = null,
    long? ExistingDraftVersionId = null,
    int PreAssignedEnrolledCount = 0
)
{
    public static CourseVersionActionResult Ok(string message, long? versionId = null, int preAssignedEnrolledCount = 0)
        => new(true, message, versionId, PreAssignedEnrolledCount: preAssignedEnrolledCount);

    public static CourseVersionActionResult Fail(string message, long? existingDraftVersionId = null)
        => new(false, message, ExistingDraftVersionId: existingDraftVersionId);
}

public sealed record CourseVersionDescriptor(
    long Id,
    int VersionNo,
    string Status,
    DateOnly? AvailableFrom,
    DateOnly? AvailableUntil
);

public sealed record MoveLearnersResult(
    bool Succeeded,
    string Message,
    int MovedCount = 0,
    long? TargetVersionId = null
);

public interface ICourseVersionService
{
    CourseAvailabilityState GetAvailabilityState(CourseVersion? version, DateOnly today);
    DateTimeOffset? ComputeEndOfDayUtc(DateOnly date, TimeZoneInfo companyTimeZone);
    DateTimeOffset? CapDueDateToAvailability(DateTimeOffset? candidateDueDate, DateOnly? availableUntil, TimeZoneInfo companyTimeZone);
    Task<CourseVersion> EnsureDefaultVersionAsync(long courseId, CancellationToken ct = default);
    Task<CourseVersionActionResult> CreateNewVersionFromAsync(long courseId, long? sourceVersionId, ClaimsPrincipal actor, string? changeNote = null, CancellationToken ct = default);
    Task<CourseVersionActionResult> PublishVersionAsync(long courseId, long versionId, ClaimsPrincipal actor, CancellationToken ct = default);
    Task<CourseVersionActionResult> DiscardDraftVersionAsync(long courseId, long versionId, ClaimsPrincipal actor, CancellationToken ct = default);
    Task<CourseVersionActionResult> UpdateAvailabilityDatesAsync(long courseId, long versionId, DateOnly? availableFrom, DateOnly? availableUntil, ClaimsPrincipal actor, CancellationToken ct = default);
    Task<MoveLearnersResult> MoveInProgressLearnersToLatestVersionAsync(long courseId, ClaimsPrincipal actor, CancellationToken ct = default);
}

public sealed class CourseVersionService(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    IHrmsAuditWriter audit,
    ICourseContentService? courseContent = null,
    ICourseAccessService? courseAccess = null) : ICourseVersionService
{
    private readonly ICourseContentService _courseContent = courseContent ?? new CourseContentService(db);

    public CourseAvailabilityState GetAvailabilityState(CourseVersion? version, DateOnly today)
        => ResolveAvailabilityState(version, today);

    public static CourseAvailabilityState ResolveAvailabilityState(CourseVersion? version, DateOnly today)
    {
        if (version is null) return CourseAvailabilityState.Draft;
        return ResolveAvailabilityState(version.Status, version.AvailableFrom, version.AvailableUntil, today);
    }

    public static CourseAvailabilityState ResolveAvailabilityState(CourseVersionDescriptor? version, DateOnly today)
    {
        if (version is null) return CourseAvailabilityState.Draft;
        return ResolveAvailabilityState(version.Status, version.AvailableFrom, version.AvailableUntil, today);
    }

    public static CourseAvailabilityState ResolveAvailabilityState(
        string? status,
        DateOnly? availableFrom,
        DateOnly? availableUntil,
        DateOnly today)
    {
        if (string.Equals(status, "Retired", StringComparison.OrdinalIgnoreCase)) return CourseAvailabilityState.Retired;
        if (!string.Equals(status, "Published", StringComparison.OrdinalIgnoreCase)) return CourseAvailabilityState.Draft;
        if (availableFrom.HasValue && today < availableFrom.Value) return CourseAvailabilityState.Scheduled;
        if (availableUntil.HasValue && today > availableUntil.Value) return CourseAvailabilityState.Expired;
        return CourseAvailabilityState.Active;
    }

    public static bool IsRetiredOrSupersededVersion(CourseVersion? version, CourseVersion? latestPublished)
    {
        if (version is null) return false;
        if (string.Equals(version.Status, "Retired", StringComparison.OrdinalIgnoreCase)) return true;
        if (latestPublished is not null && version.Id != latestPublished.Id) return true;
        return false;
    }

    public static bool IsRetiredOrSupersededVersion(CourseVersionDescriptor? version, CourseVersionDescriptor? latestPublished)
    {
        if (version is null) return false;
        if (string.Equals(version.Status, "Retired", StringComparison.OrdinalIgnoreCase)) return true;
        if (latestPublished is not null && version.Id != latestPublished.Id) return true;
        return false;
    }

    public static bool IsRetiredOrSupersededEnrollment(CourseEnrollment enrollment, Course? course = null)
    {
        var resolvedCourse = course ?? enrollment.Course;
        var latestPublished = resolvedCourse?.Versions
            .Where(v => v.Status == "Published" && v.DeletedAt == null)
            .OrderByDescending(v => v.VersionNo)
            .FirstOrDefault();

        var ver = enrollment.Version;
        if (ver is null && resolvedCourse is not null)
        {
            ver = enrollment.CourseVersionId.HasValue
                ? resolvedCourse.Versions.FirstOrDefault(v => v.Id == enrollment.CourseVersionId.Value && v.DeletedAt == null)
                : resolvedCourse.Versions.FirstOrDefault(v => v.VersionNo == 1 && v.DeletedAt == null);
        }

        if (ver is not null)
        {
            return IsRetiredOrSupersededVersion(ver, latestPublished);
        }

        return !enrollment.CourseVersionId.HasValue && latestPublished is not null && latestPublished.VersionNo > 1;
    }

    public static bool IsRetiredOrSupersededEnrollment(
        long? enrollmentCourseVersionId,
        CourseVersionDescriptor? enrollmentVersion,
        IReadOnlyList<CourseVersionDescriptor>? courseVersions)
    {
        var latestPublished = courseVersions?
            .Where(v => v.Status == "Published")
            .OrderByDescending(v => v.VersionNo)
            .FirstOrDefault();

        var ver = enrollmentVersion;
        if (ver is null && courseVersions is not null)
        {
            ver = enrollmentCourseVersionId.HasValue
                ? courseVersions.FirstOrDefault(v => v.Id == enrollmentCourseVersionId.Value)
                : courseVersions.FirstOrDefault(v => v.VersionNo == 1);
        }

        if (ver is not null)
        {
            return IsRetiredOrSupersededVersion(ver, latestPublished);
        }

        return !enrollmentCourseVersionId.HasValue && latestPublished is not null && latestPublished.VersionNo > 1;
    }

    public static bool IsSupersededIncompleteEnrollment(CourseEnrollment enrollment, Course? course = null)
        => !string.Equals(enrollment.Status, "Completed", StringComparison.OrdinalIgnoreCase)
           && IsRetiredOrSupersededEnrollment(enrollment, course);

    public static bool IsSupersededIncompleteEnrollment(
        string? enrollmentStatus,
        long? enrollmentCourseVersionId,
        CourseVersionDescriptor? enrollmentVersion,
        IReadOnlyList<CourseVersionDescriptor>? courseVersions)
        => !string.Equals(enrollmentStatus, "Completed", StringComparison.OrdinalIgnoreCase)
           && IsRetiredOrSupersededEnrollment(enrollmentCourseVersionId, enrollmentVersion, courseVersions);

    public static bool IsCurrentVersionEnrollment(CourseEnrollment enrollment, Course? course = null)
    {
        var resolvedCourse = course ?? enrollment.Course;
        if (resolvedCourse is null) return true;

        var activeVersions = resolvedCourse.Versions
            .Where(v => v.DeletedAt == null)
            .OrderByDescending(v => v.VersionNo)
            .ToList();
        var targetVer = activeVersions.FirstOrDefault(v =>
            string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase))
            ?? activeVersions.FirstOrDefault();

        if (targetVer is null) return true;

        return enrollment.CourseVersionId == targetVer.Id
            || (enrollment.CourseVersionId == null && targetVer.VersionNo == 1);
    }

    public static bool IsCurrentVersionEnrollment(
        long? enrollmentCourseVersionId,
        IReadOnlyList<CourseVersionDescriptor>? courseVersions)
    {
        if (courseVersions is null) return true;

        var ordered = courseVersions.OrderByDescending(v => v.VersionNo).ToList();
        var targetVer = ordered.FirstOrDefault(v =>
            string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase))
            ?? ordered.FirstOrDefault();

        if (targetVer is null) return true;

        return enrollmentCourseVersionId == targetVer.Id
            || (enrollmentCourseVersionId == null && targetVer.VersionNo == 1);
    }

    public static bool MatchesVersionFilter(CourseEnrollment enrollment, string? versionFilter, Course? course = null)
    {
        var mode = (versionFilter ?? "all").Trim().ToLowerInvariant();
        return mode switch
        {
            "current" => IsCurrentVersionEnrollment(enrollment, course),
            "previous" => !IsCurrentVersionEnrollment(enrollment, course),
            _ => true
        };
    }

    public static bool MatchesVersionFilter(
        long? enrollmentCourseVersionId,
        string? versionFilter,
        IReadOnlyList<CourseVersionDescriptor>? courseVersions)
    {
        var mode = (versionFilter ?? "all").Trim().ToLowerInvariant();
        return mode switch
        {
            "current" => IsCurrentVersionEnrollment(enrollmentCourseVersionId, courseVersions),
            "previous" => !IsCurrentVersionEnrollment(enrollmentCourseVersionId, courseVersions),
            _ => true
        };
    }

    public DateTimeOffset? ComputeEndOfDayUtc(DateOnly date, TimeZoneInfo companyTimeZone)
        => ToEndOfDayUtc(date, companyTimeZone);

    public static DateTimeOffset? ToEndOfDayUtc(DateOnly date, TimeZoneInfo companyTimeZone)
    {
        var localEnd = DateTime.SpecifyKind(date.ToDateTime(new TimeOnly(23, 59, 59)), DateTimeKind.Unspecified);
        if (companyTimeZone.IsInvalidTime(localEnd))
        {
            localEnd = localEnd.AddHours(1);
        }
        var utc = TimeZoneInfo.ConvertTimeToUtc(localEnd, companyTimeZone);
        return new DateTimeOffset(utc, TimeSpan.Zero);
    }

    public DateTimeOffset? CapDueDateToAvailability(DateTimeOffset? candidateDueDate, DateOnly? availableUntil, TimeZoneInfo companyTimeZone)
        => ClampDueDate(candidateDueDate, availableUntil, companyTimeZone);

    public static DateTimeOffset? ClampDueDate(DateTimeOffset? candidateDueDate, DateOnly? availableUntil, TimeZoneInfo companyTimeZone)
    {
        if (!candidateDueDate.HasValue || !availableUntil.HasValue) return candidateDueDate;
        var cutoff = ToEndOfDayUtc(availableUntil.Value, companyTimeZone);
        if (cutoff.HasValue && candidateDueDate.Value > cutoff.Value)
        {
            return cutoff.Value;
        }
        return candidateDueDate;
    }

    public async Task<CourseVersion> EnsureDefaultVersionAsync(long courseId, CancellationToken ct = default)
    {
        var existing = await db.CourseVersions
            .Where(v => v.CourseId == courseId && v.DeletedAt == null)
            .OrderByDescending(v => v.Status == "Published")
            .ThenByDescending(v => v.VersionNo)
            .FirstOrDefaultAsync(ct);

        if (existing is not null)
        {
            return existing;
        }

        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct)
            ?? throw new InvalidOperationException("Course not found.");

        var now = DateTimeOffset.UtcNow;
        var isPublished = string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase);

        var v1 = new CourseVersion
        {
            CourseId = course.Id,
            VersionNo = 1,
            Status = isPublished ? "Published" : "Draft",
            ChangeNote = "Initial version 1",
            CreatedBy = course.CreatedBy,
            CreatedAt = course.CreatedAt,
            PublishedBy = isPublished ? course.CreatedBy : null,
            PublishedAt = isPublished ? course.CreatedAt : null,
            UpdatedAt = now
        };
        v1.CopyMetadataFrom(course);
        db.CourseVersions.Add(v1);
        await db.SaveChangesAsync(ct);

        var legacyModules = await db.CourseModules
            .Where(m => m.CourseId == course.Id && m.CourseVersionId == null && m.DeletedAt == null)
            .ToListAsync(ct);
        foreach (var m in legacyModules)
        {
            m.CourseVersionId = v1.Id;
        }

        var legacyQuizzes = await db.CourseQuizzes
            .Where(q => q.CourseId == course.Id && q.CourseVersionId == null && q.DeletedAt == null)
            .ToListAsync(ct);
        foreach (var q in legacyQuizzes)
        {
            q.CourseVersionId = v1.Id;
        }

        var legacyEnrollments = await db.CourseEnrollments
            .Where(e => e.CourseId == course.Id && e.CourseVersionId == null && e.DeletedAt == null)
            .ToListAsync(ct);
        foreach (var e in legacyEnrollments)
        {
            e.CourseVersionId = v1.Id;
        }

        if (legacyModules.Count > 0 || legacyQuizzes.Count > 0 || legacyEnrollments.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return v1;
    }

    public async Task<CourseVersionActionResult> CreateNewVersionFromAsync(
        long courseId,
        long? sourceVersionId,
        ClaimsPrincipal actor,
        string? changeNote = null,
        CancellationToken ct = default)
    {
        var activeCompanyId = companyContext.CompanyId ?? actor.GetCompanyId();
        if (!activeCompanyId.HasValue)
        {
            return CourseVersionActionResult.Fail(Loc.T("Active company is required."));
        }

        var access = await navigation.GetModuleAccessAsync(actor, "courses-training", ct);
        if (access is null || (!access.CanEdit && !access.CanCreate))
        {
            return CourseVersionActionResult.Fail(Loc.T("You do not have permission to create course versions."));
        }

        var course = await db.Courses
            .Include(c => c.Versions)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null || course.CompanyId != activeCompanyId.Value)
        {
            return CourseVersionActionResult.Fail(Loc.T("Course not found in the active company."));
        }

        await EnsureDefaultVersionAsync(courseId, ct);

        var versions = await db.CourseVersions
            .Where(v => v.CourseId == courseId && v.DeletedAt == null)
            .OrderByDescending(v => v.VersionNo)
            .ToListAsync(ct);

        var existingDraft = versions.FirstOrDefault(v =>
            string.Equals(v.Status, "Draft", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(v.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase));

        if (existingDraft is not null)
        {
            return CourseVersionActionResult.Fail(
                Loc.T("Draft version v{0} already exists. Finish or publish it before creating another draft.", existingDraft.VersionNo),
                existingDraft.Id
            );
        }

        var sourceVersion = (sourceVersionId.HasValue
            ? versions.FirstOrDefault(v => v.Id == sourceVersionId.Value)
            : null)
            ?? versions.FirstOrDefault(v => string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase))
            ?? versions.First();

        long.TryParse(actor.FindFirstValue(ClaimTypes.NameIdentifier), out var actorUserId);
        var now = DateTimeOffset.UtcNow;
        var nextVersionNo = versions.Max(v => v.VersionNo) + 1;

        var strategy = db.Database.CreateExecutionStrategy();
        CourseVersionActionResult? opResult = null;

        await strategy.ExecuteAsync(async () =>
        {
            var ownsTx = db.Database.CurrentTransaction is null;
            await using var tx = ownsTx ? await db.Database.BeginTransactionAsync(ct) : null;

            var newVersion = new CourseVersion
            {
                CourseId = course.Id,
                VersionNo = nextVersionNo,
                Status = "Draft",
                ChangeNote = string.IsNullOrWhiteSpace(changeNote)
                    ? Loc.T("Copied from v{0}", sourceVersion.VersionNo)
                    : changeNote.Trim(),
                CreatedBy = actorUserId > 0 ? actorUserId : null,
                CreatedAt = now,
                AvailableFrom = null,
                AvailableUntil = null
            };
            newVersion.CopyMetadataFrom(sourceVersion, course);
            db.CourseVersions.Add(newVersion);
            await db.SaveChangesAsync(ct);

            var includeLegacyUnversioned = sourceVersion.VersionNo == 1;
            var sourceModules = await db.CourseModules
                .AsNoTracking()
                .Include(m => m.Blocks)
                .Where(m => (m.CourseVersionId == sourceVersion.Id || (includeLegacyUnversioned && m.CourseVersionId == null && m.CourseId == course.Id)) && m.DeletedAt == null)
                .OrderBy(m => m.SortOrder)
                .ToListAsync(ct);

            foreach (var sm in sourceModules)
            {
                var newMod = new CourseModule
                {
                    CourseId = course.Id,
                    CourseVersionId = newVersion.Id,
                    Title = sm.Title,
                    DurationMinutes = sm.DurationMinutes,
                    SortOrder = sm.SortOrder,
                    CreatedAt = now
                };
                db.CourseModules.Add(newMod);
                await db.SaveChangesAsync(ct);

                foreach (var sb in sm.Blocks.Where(b => b.DeletedAt == null).OrderBy(b => b.SortOrder))
                {
                    db.CourseContentBlocks.Add(new CourseContentBlock
                    {
                        ModuleId = newMod.Id,
                        BlockType = sb.BlockType,
                        Content = sb.Content,
                        SortOrder = sb.SortOrder,
                        CreatedAt = now
                    });
                }
            }

            var sourceQuiz = await db.CourseQuizzes
                .AsNoTracking()
                .Include(q => q.Questions)
                    .ThenInclude(qn => qn.Options)
                .FirstOrDefaultAsync(q => (q.CourseVersionId == sourceVersion.Id || (includeLegacyUnversioned && q.CourseVersionId == null && q.CourseId == course.Id)) && q.DeletedAt == null, ct);

            if (sourceQuiz is not null)
            {
                var newQuiz = new CourseQuiz
                {
                    CourseId = course.Id,
                    CourseVersionId = newVersion.Id,
                    Title = sourceQuiz.Title,
                    PassingScore = sourceQuiz.PassingScore,
                    DurationMinutes = sourceQuiz.DurationMinutes,
                    MaxAttempts = sourceQuiz.MaxAttempts,
                    RetakeCooldownMinutes = sourceQuiz.RetakeCooldownMinutes,
                    QuestionsToDraw = sourceQuiz.QuestionsToDraw,
                    ShuffleQuestions = sourceQuiz.ShuffleQuestions,
                    ShuffleOptions = sourceQuiz.ShuffleOptions,
                    CreatedAt = now
                };
                db.CourseQuizzes.Add(newQuiz);
                await db.SaveChangesAsync(ct);

                foreach (var sq in sourceQuiz.Questions.Where(x => x.DeletedAt == null).OrderBy(x => x.SortOrder))
                {
                    var newQ = new QuizQuestion
                    {
                        QuizId = newQuiz.Id,
                        QuestionText = sq.QuestionText,
                        CorrectOptionIndex = sq.CorrectOptionIndex,
                        SortOrder = sq.SortOrder,
                        CreatedAt = now
                    };
                    db.QuizQuestions.Add(newQ);
                    await db.SaveChangesAsync(ct);

                    foreach (var so in sq.Options.Where(o => o.DeletedAt == null).OrderBy(o => o.OptionIndex))
                    {
                        db.QuizOptions.Add(new QuizOption
                        {
                            QuestionId = newQ.Id,
                            OptionText = so.OptionText,
                            OptionIndex = so.OptionIndex,
                            CreatedAt = now
                        });
                    }
                }
            }

            audit.Record(
                db,
                "CourseVersion",
                AuditAction.Create,
                course.Id,
                $"Created draft v{newVersion.VersionNo} of course '{course.Title}' copied from v{sourceVersion.VersionNo}",
                new
                {
                    action = "create_version",
                    courseId = course.Id,
                    courseTitle = course.Title,
                    versionId = newVersion.Id,
                    versionNo = newVersion.VersionNo,
                    sourceVersionId = sourceVersion.Id,
                    sourceVersionNo = sourceVersion.VersionNo,
                    changeNote = newVersion.ChangeNote,
                    companyId = activeCompanyId.Value
                }
            );

            await db.SaveChangesAsync(ct);
            if (tx is not null)
            {
                await tx.CommitAsync(ct);
            }

            opResult = CourseVersionActionResult.Ok(
                Loc.T("Created Draft v{0} copied from v{1}.", newVersion.VersionNo, sourceVersion.VersionNo),
                newVersion.Id
            );
        });

        return opResult!;
    }

    public async Task<CourseVersionActionResult> PublishVersionAsync(
        long courseId,
        long versionId,
        ClaimsPrincipal actor,
        CancellationToken ct = default)
    {
        var activeCompanyId = companyContext.CompanyId ?? actor.GetCompanyId();
        if (!activeCompanyId.HasValue)
        {
            return CourseVersionActionResult.Fail(Loc.T("Active company is required."));
        }

        var access = await navigation.GetModuleAccessAsync(actor, "courses-training", ct);
        if (access is null || !access.CanEdit)
        {
            return CourseVersionActionResult.Fail(Loc.T("You do not have permission to publish courses."));
        }

        var version = await db.CourseVersions
            .AsSplitQuery()
            .Include(v => v.Course)
            .Include(v => v.Modules.Where(m => m.DeletedAt == null))
            .Include(v => v.Quiz)
                .ThenInclude(q => q!.Questions.Where(qn => qn.DeletedAt == null))
                    .ThenInclude(qn => qn.Options.Where(o => o.DeletedAt == null))
            .FirstOrDefaultAsync(v => v.Id == versionId && v.CourseId == courseId && v.DeletedAt == null, ct);

        if (version is null || version.Course is null || version.Course.DeletedAt != null || version.Course.CompanyId != activeCompanyId.Value)
        {
            return CourseVersionActionResult.Fail(Loc.T("Course version not found in the active company."));
        }

        if (string.Equals(version.Status, "Retired", StringComparison.OrdinalIgnoreCase))
        {
            return CourseVersionActionResult.Fail(Loc.T("Retired versions cannot be re-published directly. Create a new version instead."));
        }

        if (version.AvailableFrom.HasValue && version.AvailableUntil.HasValue && version.AvailableUntil.Value < version.AvailableFrom.Value)
        {
            return CourseVersionActionResult.Fail(Loc.T("End date cannot be earlier than start date."));
        }

        if (!version.Modules.Any(m => m.DeletedAt == null))
        {
            return CourseVersionActionResult.Fail(Loc.T("Course must have at least one module before publishing."));
        }

        if (version.Quiz is not null && version.Quiz.DeletedAt == null)
        {
            var quizErrors = _courseContent.ValidateQuizEntity(version.Quiz);
            if (quizErrors.Count > 0)
            {
                return CourseVersionActionResult.Fail(string.Join("; ", quizErrors));
            }
        }

        long.TryParse(actor.FindFirstValue(ClaimTypes.NameIdentifier), out var actorUserId);
        var now = DateTimeOffset.UtcNow;

        var olderPublished = await db.CourseVersions
            .Where(v => v.CourseId == courseId && v.Id != version.Id && v.Status == "Published" && v.DeletedAt == null)
            .ToListAsync(ct);

        foreach (var old in olderPublished)
        {
            old.Status = "Retired";
            old.RetiredAt = now;
            old.RetiredBy = actorUserId > 0 ? actorUserId : null;
            old.UpdatedAt = now;
        }

        version.Status = "Published";
        version.PublishedAt = now;
        version.PublishedBy = actorUserId > 0 ? actorUserId : null;
        version.UpdatedAt = now;

        version.ApplyMetadataTo(version.Course);
        version.Course.Status = "Published";
        var versionDuration = version.Modules.Where(m => m.DeletedAt == null).Sum(m => Math.Max(0, m.DurationMinutes));
        if (versionDuration > 0)
        {
            version.DurationMinutes = versionDuration;
            version.Course.DurationMinutes = versionDuration;
        }
        version.Course.UpdatedAt = now;
        version.Course.UpdatedBy = actorUserId > 0 ? actorUserId : null;

        audit.Record(
            db,
            "CourseVersion",
            AuditAction.Update,
            version.CourseId,
            $"Published version v{version.VersionNo} of course '{version.Course.Title}'",
            new
            {
                action = "publish_version",
                courseId = version.CourseId,
                courseTitle = version.Course.Title,
                versionId = version.Id,
                versionNo = version.VersionNo,
                availableFrom = version.AvailableFrom?.ToString("yyyy-MM-dd"),
                availableUntil = version.AvailableUntil?.ToString("yyyy-MM-dd"),
                companyId = activeCompanyId.Value
            }
        );

        await db.SaveChangesAsync(ct);

        var preAssignedEnrolledCount = await MaterializePreAssignmentsAsync(
            courseId,
            version.Id,
            activeCompanyId.Value,
            actor,
            now,
            ct);

        if (courseAccess is not null
            && version.Course.AutoEnroll
            && !string.Equals(version.Course.TargetAudienceType, "ASSIGNED_ONLY", StringComparison.OrdinalIgnoreCase))
        {
            await courseAccess.AutoEnrollCourseAsync(version.CourseId, db, ct);
        }

        var message = preAssignedEnrolledCount > 0
            ? Loc.T("Version v{0} published successfully. {1} pre-assigned learner(s) enrolled.", version.VersionNo, preAssignedEnrolledCount)
            : Loc.T("Version v{0} published successfully.", version.VersionNo);

        return CourseVersionActionResult.Ok(
            message,
            version.Id,
            preAssignedEnrolledCount
        );
    }

    private async Task<int> MaterializePreAssignmentsAsync(
        long courseId,
        long versionId,
        long companyId,
        ClaimsPrincipal actor,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var preAssignments = await db.CourseVersionPreAssignments
            .Include(p => p.Employee)
            .Where(p => p.CourseVersionId == versionId
                && p.CourseId == courseId
                && p.CompanyId == companyId
                && p.DeletedAt == null)
            .ToListAsync(ct);

        if (preAssignments.Count == 0)
        {
            return 0;
        }

        var validPreAssignments = new List<CourseVersionPreAssignment>(preAssignments.Count);
        var hasDirtyPreAssignments = false;

        foreach (var item in preAssignments)
        {
            if (item.Employee is not null && item.Employee.DeletedAt == null && item.Employee.IsActive)
            {
                validPreAssignments.Add(item);
            }
            else
            {
                item.DeletedAt = now;
                item.UpdatedAt = now;
                hasDirtyPreAssignments = true;
            }
        }

        var enrolledCount = 0;
        if (validPreAssignments.Count > 0)
        {
            var tzId = await db.Companies.AsNoTracking()
                .Where(c => c.Id == companyId && c.DeletedAt == null)
                .Select(c => c.Timezone)
                .SingleOrDefaultAsync(ct);
            var companyZone = CompanyTimeService.Resolve(tzId);
            var effectiveAccess = courseAccess ?? new CourseAccessService(db, navigation, companyContext, audit);

            foreach (var group in validPreAssignments.GroupBy(p => new { p.DueDaysOverride, p.ExplicitDueDate }))
            {
                var employeeIds = group.Select(p => p.EmployeeId).Distinct().ToList();
                var explicitDueUtc = group.Key.ExplicitDueDate.HasValue
                    ? ToEndOfDayUtc(group.Key.ExplicitDueDate.Value, companyZone)
                    : null;

                var assignResult = await effectiveAccess.AssignEmployeesAsync(
                    courseId,
                    employeeIds,
                    actor,
                    versionId,
                    group.Key.DueDaysOverride,
                    explicitDueUtc,
                    ct);

                if (assignResult.Succeeded)
                {
                    enrolledCount += assignResult.AssignedCount;
                    foreach (var row in group)
                    {
                        row.DeletedAt = now;
                        row.UpdatedAt = now;
                        hasDirtyPreAssignments = true;
                    }
                }
            }
        }

        if (hasDirtyPreAssignments)
        {
            await db.SaveChangesAsync(ct);
        }

        return enrolledCount;
    }

    public async Task<CourseVersionActionResult> UpdateAvailabilityDatesAsync(
        long courseId,
        long versionId,
        DateOnly? availableFrom,
        DateOnly? availableUntil,
        ClaimsPrincipal actor,
        CancellationToken ct = default)
    {
        var activeCompanyId = companyContext.CompanyId ?? actor.GetCompanyId();
        if (!activeCompanyId.HasValue)
        {
            return CourseVersionActionResult.Fail(Loc.T("Active company is required."));
        }

        var access = await navigation.GetModuleAccessAsync(actor, "courses-training", ct);
        if (access is null || !access.CanEdit)
        {
            return CourseVersionActionResult.Fail(Loc.T("You do not have permission to edit courses."));
        }

        if (availableFrom.HasValue && availableUntil.HasValue && availableUntil.Value < availableFrom.Value)
        {
            return CourseVersionActionResult.Fail(Loc.T("End date cannot be earlier than start date."));
        }

        var version = await db.CourseVersions
            .Include(v => v.Course)
            .FirstOrDefaultAsync(v => v.Id == versionId && v.CourseId == courseId && v.DeletedAt == null, ct);

        if (version is null || version.Course is null || version.Course.DeletedAt != null || version.Course.CompanyId != activeCompanyId.Value)
        {
            return CourseVersionActionResult.Fail(Loc.T("Course version not found in the active company."));
        }

        if (string.Equals(version.Status, "Retired", StringComparison.OrdinalIgnoreCase))
        {
            return CourseVersionActionResult.Fail(Loc.T("Retired version availability dates cannot be modified."));
        }

        version.AvailableFrom = availableFrom;
        version.AvailableUntil = availableUntil;
        version.UpdatedAt = DateTimeOffset.UtcNow;

        audit.Record(
            db,
            "CourseVersion",
            AuditAction.Update,
            version.CourseId,
            $"Updated availability dates for '{version.Course.Title}' (v{version.VersionNo})",
            new
            {
                action = "update_availability_dates",
                courseId = version.CourseId,
                versionId = version.Id,
                versionNo = version.VersionNo,
                availableFrom = availableFrom?.ToString("yyyy-MM-dd"),
                availableUntil = availableUntil?.ToString("yyyy-MM-dd"),
                companyId = activeCompanyId.Value
            }
        );

        await db.SaveChangesAsync(ct);
        return CourseVersionActionResult.Ok(Loc.T("Availability dates updated."), version.Id);
    }

    public async Task<MoveLearnersResult> MoveInProgressLearnersToLatestVersionAsync(
        long courseId,
        ClaimsPrincipal actor,
        CancellationToken ct = default)
    {
        var activeCompanyId = companyContext.CompanyId ?? actor.GetCompanyId();
        if (!activeCompanyId.HasValue)
        {
            return new MoveLearnersResult(false, Loc.T("Active company is required."));
        }

        var manageAccess = await navigation.GetModuleAccessAsync(actor, "courses-training", ct);
        var assignAccess = await navigation.GetModuleAccessAsync(actor, "learning-assign-users", ct);
        var canMove = (assignAccess is not null && assignAccess.CanEdit)
            || (manageAccess is not null && manageAccess.CanEdit);
        if (!canMove)
        {
            return new MoveLearnersResult(false, Loc.T("You do not have permission to manage course enrollments."));
        }

        var course = await db.Courses
            .Include(c => c.Versions)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null || (course.CompanyId.HasValue && course.CompanyId.Value != activeCompanyId.Value))
        {
            return new MoveLearnersResult(false, Loc.T("Course not found in the active company."));
        }

        var latestPublished = course.Versions
            .Where(v => v.Status == "Published" && v.DeletedAt == null)
            .OrderByDescending(v => v.VersionNo)
            .FirstOrDefault();

        if (latestPublished is null)
        {
            return new MoveLearnersResult(false, Loc.T("No published version available."));
        }

        var inProgressEnrollments = await db.CourseEnrollments
            .Include(e => e.Progress)
            .Where(e => e.CourseId == courseId
                && e.CompanyId == activeCompanyId.Value
                && e.DeletedAt == null
                && !e.RemovedByHr
                && e.Status != "Completed"
                && (e.CourseVersionId == null || e.CourseVersionId != latestPublished.Id))
            .ToListAsync(ct);

        if (inProgressEnrollments.Count == 0)
        {
            return new MoveLearnersResult(true, Loc.T("No in-progress learners needed to be moved."), 0, latestPublished.Id);
        }

        // Guard against duplicate rows if an employee already has an enrollment on latestPublished.Id
        var alreadyOnTargetEmpIds = await db.CourseEnrollments
            .AsNoTracking()
            .Where(e => e.CourseId == courseId
                && e.CompanyId == activeCompanyId.Value
                && e.CourseVersionId == latestPublished.Id
                && e.DeletedAt == null)
            .Select(e => e.EmployeeId)
            .ToHashSetAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var moved = 0;

        foreach (var enr in inProgressEnrollments)
        {
            if (alreadyOnTargetEmpIds.Contains(enr.EmployeeId))
            {
                continue;
            }

            enr.CourseVersionId = latestPublished.Id;
            enr.Status = "In Progress";
            enr.ProgressPercentage = 0;
            enr.CompletedItemsCsv = string.Empty;
            enr.QuizScore = null;
            enr.CompletionDate = null;
            enr.UpdatedAt = now;

            if (enr.Progress.Count > 0)
            {
                db.CourseEnrollmentProgress.RemoveRange(enr.Progress);
            }

            alreadyOnTargetEmpIds.Add(enr.EmployeeId);
            moved++;
        }

        audit.Record(
            db,
            "CourseEnrollment",
            AuditAction.Update,
            course.Id,
            $"Moved {moved} in-progress learner(s) on '{course.Title}' to v{latestPublished.VersionNo}",
            new
            {
                action = "move_in_progress_to_version",
                courseId = course.Id,
                targetVersionId = latestPublished.Id,
                targetVersionNo = latestPublished.VersionNo,
                movedCount = moved,
                companyId = activeCompanyId.Value
            }
        );

        await db.SaveChangesAsync(ct);
        return new MoveLearnersResult(
            true,
            Loc.T("Moved {0} in-progress learner(s) to v{1}.", moved, latestPublished.VersionNo),
            moved,
            latestPublished.Id
        );
    }

    public async Task<CourseVersionActionResult> DiscardDraftVersionAsync(
        long courseId,
        long versionId,
        ClaimsPrincipal actor,
        CancellationToken ct = default)
    {
        var activeCompanyId = companyContext.CompanyId ?? actor.GetCompanyId();
        if (!activeCompanyId.HasValue)
        {
            return CourseVersionActionResult.Fail(Loc.T("Active company is required."));
        }

        var access = await navigation.GetModuleAccessAsync(actor, "courses-training", ct);
        if (access is null || (!access.CanEdit && !access.CanDelete))
        {
            return CourseVersionActionResult.Fail(Loc.T("Cannot discard draft version."));
        }

        var version = await db.CourseVersions
            .AsSplitQuery()
            .Include(v => v.Course)
            .Include(v => v.Modules)
                .ThenInclude(m => m.Blocks)
            .Include(v => v.Quiz)
                .ThenInclude(q => q!.Questions)
                    .ThenInclude(qn => qn.Options)
            .FirstOrDefaultAsync(v => v.Id == versionId && v.CourseId == courseId && v.DeletedAt == null, ct);

        if (version is null || version.Course is null || version.Course.DeletedAt != null || version.Course.CompanyId != activeCompanyId.Value)
        {
            return CourseVersionActionResult.Fail(Loc.T("Draft version not found."));
        }

        if (!string.Equals(version.Status, "Draft", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(version.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase))
        {
            return CourseVersionActionResult.Fail(Loc.T("Only Draft or Pending Approval versions can be discarded."));
        }

        var hasOtherVersion = await db.CourseVersions
            .AsNoTracking()
            .AnyAsync(v => v.CourseId == courseId && v.Id != version.Id && v.DeletedAt == null, ct);
        if (!hasOtherVersion)
        {
            return CourseVersionActionResult.Fail(Loc.T("Cannot discard the only version of a course. Archive the course instead."));
        }

        var hasEnrollments = await db.CourseEnrollments
            .AsNoTracking()
            .AnyAsync(e => e.CourseId == courseId && e.CourseVersionId == version.Id && e.DeletedAt == null, ct);
        if (hasEnrollments)
        {
            return CourseVersionActionResult.Fail(Loc.T("Cannot discard a version that already has learner enrollments."));
        }

        var now = DateTimeOffset.UtcNow;
        version.DeletedAt = now;
        version.UpdatedAt = now;

        foreach (var mod in version.Modules.Where(m => m.DeletedAt == null))
        {
            mod.DeletedAt = now;
            foreach (var block in mod.Blocks.Where(b => b.DeletedAt == null))
            {
                block.DeletedAt = now;
            }
        }

        if (version.Quiz is not null && version.Quiz.DeletedAt == null)
        {
            version.Quiz.DeletedAt = now;
            foreach (var q in version.Quiz.Questions.Where(qn => qn.DeletedAt == null))
            {
                q.DeletedAt = now;
                foreach (var opt in q.Options.Where(o => o.DeletedAt == null))
                {
                    opt.DeletedAt = now;
                }
            }
        }

        var preAssignments = await db.CourseVersionPreAssignments
            .Where(p => p.CourseVersionId == version.Id
                && p.CourseId == courseId
                && p.CompanyId == activeCompanyId.Value
                && p.DeletedAt == null)
            .ToListAsync(ct);

        foreach (var pre in preAssignments)
        {
            pre.DeletedAt = now;
            pre.UpdatedAt = now;
        }

        audit.Record(
            db,
            "CourseVersion",
            AuditAction.Delete,
            version.CourseId,
            $"Discarded draft v{version.VersionNo} of course '{version.Course.Title}'",
            new
            {
                action = "discard_draft_version",
                courseId = version.CourseId,
                courseTitle = version.Course.Title,
                versionId = version.Id,
                versionNo = version.VersionNo,
                discardedPreAssignmentsCount = preAssignments.Count,
                companyId = activeCompanyId.Value
            }
        );

        await db.SaveChangesAsync(ct);
        return CourseVersionActionResult.Ok(Loc.T("Draft v{0} discarded.", version.VersionNo), version.Id);
    }
}
