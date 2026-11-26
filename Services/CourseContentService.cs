using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class ModuleBlockContentInput
{
    public ModuleBlockContentInput() { }
    public ModuleBlockContentInput(long? id, string blockType = "Text", string content = "")
    {
        Id = id;
        BlockType = blockType;
        Content = content;
    }

    public long? Id { get; set; }
    public string BlockType { get; set; } = "Text";
    public string Content { get; set; } = string.Empty;
}

public sealed record CourseModuleBlocksPartialModel(
    int ModuleIndex,
    List<ModuleBlockContentInput> Blocks,
    bool IsReadOnly);

public sealed class ModuleContentInput
{
    public ModuleContentInput() { }
    public ModuleContentInput(long? id, string title, int durationMinutes = 10, string blockType = "Markdown", string content = "")
    {
        Id = id;
        Title = title;
        DurationMinutes = durationMinutes;
        BlockType = blockType;
        Content = content;
    }

    public long? Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public int DurationMinutes { get; set; } = 10;
    public string BlockType { get; set; } = "Markdown";
    public string Content { get; set; } = string.Empty;
    public List<ModuleBlockContentInput> Blocks { get; set; } = new();

    public List<ModuleBlockContentInput> GetEffectiveBlocks()
    {
        if (Blocks is { Count: > 0 })
        {
            return Blocks;
        }

        if (!string.IsNullOrWhiteSpace(Content) || string.Equals(BlockType, "Video", StringComparison.OrdinalIgnoreCase))
        {
            return [new ModuleBlockContentInput(null, string.IsNullOrWhiteSpace(BlockType) ? "Text" : BlockType, Content)];
        }

        return [];
    }
}

public sealed class QuestionContentInput
{
    public QuestionContentInput() { }
    public QuestionContentInput(long? id, string questionText, int correctOptionIndex = 0, string option0 = "", string option1 = "", string? option2 = null, string? option3 = null)
    {
        Id = id;
        QuestionText = questionText;
        CorrectOptionIndex = correctOptionIndex;
        Option0 = option0;
        Option1 = option1;
        Option2 = option2 ?? string.Empty;
        Option3 = option3 ?? string.Empty;
    }

    public long? Id { get; set; }
    public string QuestionText { get; set; } = string.Empty;
    public int CorrectOptionIndex { get; set; } = 0;
    public string Option0 { get; set; } = string.Empty;
    public string Option1 { get; set; } = string.Empty;
    public string Option2 { get; set; } = string.Empty;
    public string Option3 { get; set; } = string.Empty;
}

public sealed class QuizContentInput
{
    public bool EnableQuiz { get; set; } = true;
    public string QuizTitle { get; set; } = "Final Assessment";
    public int QuizPassingScore { get; set; } = 80;
    public int QuizDurationMinutes { get; set; } = 15;
    public int? QuizMaxAttempts { get; set; }
    public int? QuizRetakeCooldownMinutes { get; set; }
    public int? QuestionsToDraw { get; set; }
    public bool ShuffleQuestions { get; set; } = true;
    public bool ShuffleOptions { get; set; } = true;
    public List<QuestionContentInput> Questions { get; set; } = new();
}

public sealed record CourseContentValidationError(string Field, string Message);

public sealed record CourseContentSaveResult(bool Succeeded, string Message, List<string> Errors)
{
    public static CourseContentSaveResult Ok(string? message = null) => new(true, message ?? Loc.T("Content saved successfully."), []);
    public static CourseContentSaveResult Fail(string message, List<string>? errors = null) => new(false, message, errors ?? [message]);
}

public interface ICourseContentService
{
    List<CourseContentValidationError> ValidateContent(List<ModuleContentInput>? modules, QuizContentInput? quiz);
    List<string> ValidateQuizEntity(CourseQuiz quiz);
    Task<(List<ModuleContentInput> Modules, QuizContentInput Quiz)> LoadVersionContentAsync(long courseId, long versionId, CancellationToken ct = default);
    Task<CourseContentSaveResult> SaveVersionContentAsync(long courseId, long versionId, List<ModuleContentInput>? modules, QuizContentInput? quiz, long? currentUserId, CancellationToken ct = default);
}

public sealed class CourseContentService(HrmsDbContext db) : ICourseContentService
{
    public List<CourseContentValidationError> ValidateContent(List<ModuleContentInput>? modules, QuizContentInput? quiz)
    {
        var errors = new List<CourseContentValidationError>();

        if (modules != null)
        {
            for (var i = 0; i < modules.Count; i++)
            {
                var m = modules[i];
                var effectiveBlocks = m.GetEffectiveBlocks();
                var hasExplicitBlocks = m.Blocks is { Count: > 0 };

                for (var bi = 0; bi < effectiveBlocks.Count; bi++)
                {
                    var b = effectiveBlocks[bi];
                    var fieldKey = hasExplicitBlocks
                        ? $"Input.Modules[{i}].Blocks[{bi}].Content"
                        : $"Input.Modules[{i}].Content";

                    if (string.Equals(b.BlockType, "Video", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!LearningUrlValidator.IsValidVideoUrl(b.Content, out _))
                        {
                            errors.Add(new CourseContentValidationError(
                                fieldKey,
                                Loc.T("Module #{0} video link must be an https YouTube, Vimeo, or direct video URL.", i + 1)
                            ));
                        }
                    }
                    else if (string.Equals(b.BlockType, "Pdf", StringComparison.OrdinalIgnoreCase)
                             || string.Equals(b.BlockType, "Ppt", StringComparison.OrdinalIgnoreCase)
                             || string.Equals(b.BlockType, "Image", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!LearningUrlValidator.IsValidResourceUrl(b.Content))
                        {
                            errors.Add(new CourseContentValidationError(
                                fieldKey,
                                Loc.T("Module #{0} document link must use https (or a safe local upload path).", i + 1)
                            ));
                        }
                    }
                }
            }
        }

        if (quiz != null && quiz.EnableQuiz)
        {
            if (quiz.QuizPassingScore < 1 || quiz.QuizPassingScore > 100)
            {
                errors.Add(new CourseContentValidationError("Input.QuizPassingScore", Loc.T("Passing score must be between 1% and 100%.")));
            }

            var nonBlankQuestionsCount = quiz.Questions.Count(q => !string.IsNullOrWhiteSpace(q.QuestionText));
            if (quiz.QuestionsToDraw.HasValue)
            {
                if (quiz.QuestionsToDraw.Value < 1)
                {
                    errors.Add(new CourseContentValidationError(
                        "Input.QuizQuestionsToDraw",
                        Loc.T("Questions to show per attempt must be at least 1.")
                    ));
                }
                else if (nonBlankQuestionsCount > 0 && quiz.QuestionsToDraw.Value > nonBlankQuestionsCount)
                {
                    errors.Add(new CourseContentValidationError(
                        "Input.QuizQuestionsToDraw",
                        Loc.T("Questions to show ({0}) cannot exceed the total questions in the bank ({1}).", quiz.QuestionsToDraw.Value, nonBlankQuestionsCount)
                    ));
                }
            }

            for (var q = 0; q < quiz.Questions.Count; q++)
            {
                var qInput = quiz.Questions[q];
                if (string.IsNullOrWhiteSpace(qInput.QuestionText)) continue;

                var options = new[] { qInput.Option0, qInput.Option1, qInput.Option2, qInput.Option3 }
                    .Select((txt, idx) => (Text: txt?.Trim(), Index: idx))
                    .Where(x => !string.IsNullOrEmpty(x.Text))
                    .ToList();

                if (options.Count < 2)
                {
                    errors.Add(new CourseContentValidationError(
                        $"Input.QuizQuestions[{q}].Option0",
                        Loc.T("Question #{0} must have at least two non-blank options.", q + 1)
                    ));
                }
                else if (!options.Any(o => o.Index == qInput.CorrectOptionIndex))
                {
                    errors.Add(new CourseContentValidationError(
                        $"Input.QuizQuestions[{q}].CorrectOptionIndex",
                        Loc.T("Question #{0} correct option selection must point to a non-blank option.", q + 1)
                    ));
                }
            }
        }

        return errors;
    }

    public List<string> ValidateQuizEntity(CourseQuiz quiz)
    {
        var errors = new List<string>();

        if (quiz.PassingScore < 1 || quiz.PassingScore > 100)
        {
            errors.Add(Loc.T("Quiz passing score must be between 1% and 100%."));
        }

        var nonDeletedQuestions = quiz.Questions.Where(q => q.DeletedAt == null).ToList();
        if (nonDeletedQuestions.Count == 0)
        {
            errors.Add(Loc.T("Quiz must have at least one question."));
            return errors;
        }

        if (quiz.QuestionsToDraw.HasValue)
        {
            if (quiz.QuestionsToDraw.Value < 1)
            {
                errors.Add(Loc.T("Questions to show per attempt must be at least 1."));
            }
            else if (quiz.QuestionsToDraw.Value > nonDeletedQuestions.Count)
            {
                errors.Add(Loc.T("Questions to show ({0}) cannot exceed the total questions in the bank ({1}).", quiz.QuestionsToDraw.Value, nonDeletedQuestions.Count));
            }
        }

        for (var i = 0; i < nonDeletedQuestions.Count; i++)
        {
            var q = nonDeletedQuestions[i];
            if (string.IsNullOrWhiteSpace(q.QuestionText))
            {
                errors.Add(Loc.T("Question #{0} text cannot be empty.", i + 1));
                continue;
            }

            var validOptions = q.Options
                .Where(o => o.DeletedAt == null && !string.IsNullOrWhiteSpace(o.OptionText))
                .ToList();

            if (validOptions.Count < 2)
            {
                errors.Add(Loc.T("Question #{0} ('{1}') must have at least two options.", i + 1, q.QuestionText));
            }
            else if (!validOptions.Any(o => o.OptionIndex == q.CorrectOptionIndex))
            {
                errors.Add(Loc.T("Question #{0} ('{1}') correct option selection must point to a valid option.", i + 1, q.QuestionText));
            }
        }

        return errors;
    }

    public async Task<(List<ModuleContentInput> Modules, QuizContentInput Quiz)> LoadVersionContentAsync(long courseId, long versionId, CancellationToken ct = default)
    {
        var versionNo = await db.CourseVersions
            .AsNoTracking()
            .Where(v => v.Id == versionId && v.CourseId == courseId && v.DeletedAt == null)
            .Select(v => (int?)v.VersionNo)
            .FirstOrDefaultAsync(ct);
        var includeUnversionedLegacy = versionNo == 1;

        var modulesQuery = await db.CourseModules
            .AsNoTracking()
            .Include(m => m.Blocks.OrderBy(b => b.SortOrder))
            .Where(m => (m.CourseVersionId == versionId || (includeUnversionedLegacy && m.CourseId == courseId && m.CourseVersionId == null)) && m.DeletedAt == null)
            .OrderBy(m => m.SortOrder)
            .ToListAsync(ct);

        var modules = modulesQuery.Select(m =>
        {
            var activeBlocks = m.Blocks
                .Where(b => b.DeletedAt == null)
                .OrderBy(b => b.SortOrder)
                .Select(b => new ModuleBlockContentInput
                {
                    Id = b.Id,
                    BlockType = NormalizeBlockType(b.BlockType),
                    Content = b.Content
                })
                .ToList();

            var firstBlock = activeBlocks.FirstOrDefault();
            return new ModuleContentInput
            {
                Id = m.Id,
                Title = m.Title,
                DurationMinutes = m.DurationMinutes,
                BlockType = firstBlock?.BlockType ?? "Text",
                Content = firstBlock?.Content ?? string.Empty,
                Blocks = activeBlocks
            };
        }).ToList();

        var quizEntity = await db.CourseQuizzes
            .AsNoTracking()
            .Include(q => q.Questions.OrderBy(x => x.SortOrder))
                .ThenInclude(q => q.Options.OrderBy(o => o.OptionIndex))
            .FirstOrDefaultAsync(q => (q.CourseVersionId == versionId || (includeUnversionedLegacy && q.CourseId == courseId && q.CourseVersionId == null)) && q.DeletedAt == null, ct);

        var quiz = new QuizContentInput();
        if (quizEntity != null)
        {
            quiz.EnableQuiz = true;
            quiz.QuizTitle = quizEntity.Title;
            quiz.QuizPassingScore = quizEntity.PassingScore;
            quiz.QuizDurationMinutes = quizEntity.DurationMinutes;
            quiz.QuizMaxAttempts = quizEntity.MaxAttempts;
            quiz.QuizRetakeCooldownMinutes = quizEntity.RetakeCooldownMinutes;
            quiz.QuestionsToDraw = quizEntity.QuestionsToDraw;
            quiz.ShuffleQuestions = quizEntity.ShuffleQuestions;
            quiz.ShuffleOptions = quizEntity.ShuffleOptions;
            quiz.Questions = quizEntity.Questions
                .Where(q => q.DeletedAt == null)
                .Select(q =>
                {
                    var opts = q.Options.Where(o => o.DeletedAt == null).OrderBy(o => o.OptionIndex).ToList();
                    return new QuestionContentInput
                    {
                        Id = q.Id,
                        QuestionText = q.QuestionText,
                        CorrectOptionIndex = q.CorrectOptionIndex,
                        Option0 = opts.Count > 0 ? opts[0].OptionText : string.Empty,
                        Option1 = opts.Count > 1 ? opts[1].OptionText : string.Empty,
                        Option2 = opts.Count > 2 ? opts[2].OptionText : string.Empty,
                        Option3 = opts.Count > 3 ? opts[3].OptionText : string.Empty
                    };
                }).ToList();
        }
        else
        {
            quiz.EnableQuiz = false;
        }

        return (modules, quiz);
    }

    public async Task<CourseContentSaveResult> SaveVersionContentAsync(
        long courseId,
        long versionId,
        List<ModuleContentInput>? modules,
        QuizContentInput? quiz,
        long? currentUserId,
        CancellationToken ct = default)
    {
        var version = await db.CourseVersions
            .FirstOrDefaultAsync(v => v.Id == versionId && v.CourseId == courseId && v.DeletedAt == null, ct);

        if (version is null)
        {
            return CourseContentSaveResult.Fail(Loc.T("Course version not found."));
        }

        // Only a Draft or PendingApproval version may be edited
        if (string.Equals(version.Status, "Published", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(version.Status, "Retired", StringComparison.OrdinalIgnoreCase))
        {
            return CourseContentSaveResult.Fail(Loc.T("Version {0} is {1} and cannot be edited. Please create a new draft.", version.VersionNo, Loc.T(version.Status)));
        }

        var validationErrors = ValidateContent(modules, quiz);
        if (validationErrors.Count > 0)
        {
            return CourseContentSaveResult.Fail(Loc.T("Validation failed."), validationErrors.Select(e => e.Message).ToList());
        }

        var now = DateTimeOffset.UtcNow;
        modules ??= [];

        var includeUnversionedLegacy = version.VersionNo == 1;

        // 1. In-place module updates
        var existingModules = await db.CourseModules
            .Include(m => m.Blocks)
            .Where(m => (m.CourseVersionId == versionId || (includeUnversionedLegacy && m.CourseId == courseId && m.CourseVersionId == null)) && m.DeletedAt == null)
            .ToListAsync(ct);

        var inputModuleIds = modules
            .Where(m => m.Id.HasValue && m.Id.Value > 0)
            .Select(m => m.Id!.Value)
            .ToHashSet();

        // Soft-delete removed modules
        foreach (var existingMod in existingModules)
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
        foreach (var mInput in modules.Where(m => !string.IsNullOrWhiteSpace(m.Title)))
        {
            CourseModule mod;
            if (mInput.Id.HasValue && mInput.Id.Value > 0 && existingModules.FirstOrDefault(m => m.Id == mInput.Id.Value) is { } matched)
            {
                mod = matched;
                mod.Title = mInput.Title.Trim();
                mod.DurationMinutes = mInput.DurationMinutes;
                mod.SortOrder = modOrder++;
                mod.UpdatedAt = now;
                mod.DeletedAt = null;
                mod.CourseVersionId = versionId;
            }
            else
            {
                mod = new CourseModule
                {
                    CourseId = courseId,
                    CourseVersionId = versionId,
                    Title = mInput.Title.Trim(),
                    DurationMinutes = mInput.DurationMinutes,
                    SortOrder = modOrder++,
                    CreatedAt = now
                };
                db.CourseModules.Add(mod);
            }

            await db.SaveChangesAsync(ct);

            // Sync multi-block module content in place (also supports legacy single-block inputs)
            var activeInputs = mInput.GetEffectiveBlocks()
                .Where(b => !string.IsNullOrWhiteSpace(b.Content))
                .ToList();

            var usedLegacySingleInput = mInput.Blocks is { Count: 0 } && activeInputs.Count == 1 && !activeInputs[0].Id.HasValue;
            if (usedLegacySingleInput)
            {
                var firstExisting = mod.Blocks.FirstOrDefault(b => b.DeletedAt == null);
                if (firstExisting is not null)
                {
                    activeInputs[0].Id = firstExisting.Id;
                }
            }

            var inputBlockIds = activeInputs
                .Where(b => b.Id.HasValue && b.Id.Value > 0)
                .Select(b => b.Id!.Value)
                .ToHashSet();

            foreach (var existingBlock in mod.Blocks.Where(b => b.DeletedAt == null))
            {
                if (!inputBlockIds.Contains(existingBlock.Id))
                {
                    existingBlock.DeletedAt = now;
                }
            }

            var blockOrder = 1;
            foreach (var bInput in activeInputs)
            {
                var normalizedType = NormalizeBlockType(bInput.BlockType);
                var trimmedContent = bInput.Content.Trim();

                if (bInput.Id.HasValue && bInput.Id.Value > 0
                    && mod.Blocks.FirstOrDefault(b => b.Id == bInput.Id.Value) is { } matchedBlock)
                {
                    matchedBlock.BlockType = normalizedType;
                    matchedBlock.Content = trimmedContent;
                    matchedBlock.SortOrder = blockOrder++;
                    matchedBlock.UpdatedAt = now;
                    matchedBlock.DeletedAt = null;
                }
                else
                {
                    var newBlock = new CourseContentBlock
                    {
                        ModuleId = mod.Id,
                        BlockType = normalizedType,
                        Content = trimmedContent,
                        SortOrder = blockOrder++,
                        CreatedAt = now
                    };
                    db.CourseContentBlocks.Add(newBlock);
                    mod.Blocks.Add(newBlock);
                }
            }
        }

        // 2. In-place Quiz updates
        var existingQuiz = await db.CourseQuizzes
            .Include(q => q.Questions)
                .ThenInclude(q => q.Options)
            .FirstOrDefaultAsync(q => (q.CourseVersionId == versionId || (includeUnversionedLegacy && q.CourseId == courseId && q.CourseVersionId == null)) && q.DeletedAt == null, ct);

        if (quiz != null && quiz.EnableQuiz && quiz.Questions.Any(q => !string.IsNullOrWhiteSpace(q.QuestionText)))
        {
            CourseQuiz currentQuiz;
            if (existingQuiz is not null)
            {
                currentQuiz = existingQuiz;
                currentQuiz.Title = string.IsNullOrWhiteSpace(quiz.QuizTitle) ? "Final Assessment" : quiz.QuizTitle.Trim();
                currentQuiz.PassingScore = quiz.QuizPassingScore;
                currentQuiz.DurationMinutes = quiz.QuizDurationMinutes;
                currentQuiz.MaxAttempts = quiz.QuizMaxAttempts;
                currentQuiz.RetakeCooldownMinutes = quiz.QuizRetakeCooldownMinutes;
                currentQuiz.QuestionsToDraw = quiz.QuestionsToDraw;
                currentQuiz.ShuffleQuestions = quiz.ShuffleQuestions;
                currentQuiz.ShuffleOptions = quiz.ShuffleOptions;
                currentQuiz.UpdatedAt = now;
                currentQuiz.DeletedAt = null;
                currentQuiz.CourseVersionId = versionId;
            }
            else
            {
                currentQuiz = new CourseQuiz
                {
                    CourseId = courseId,
                    CourseVersionId = versionId,
                    Title = string.IsNullOrWhiteSpace(quiz.QuizTitle) ? "Final Assessment" : quiz.QuizTitle.Trim(),
                    PassingScore = quiz.QuizPassingScore,
                    DurationMinutes = quiz.QuizDurationMinutes,
                    MaxAttempts = quiz.QuizMaxAttempts,
                    RetakeCooldownMinutes = quiz.QuizRetakeCooldownMinutes,
                    QuestionsToDraw = quiz.QuestionsToDraw,
                    ShuffleQuestions = quiz.ShuffleQuestions,
                    ShuffleOptions = quiz.ShuffleOptions,
                    CreatedAt = now
                };
                db.CourseQuizzes.Add(currentQuiz);
            }

            await db.SaveChangesAsync(ct);

            var inputQIds = quiz.Questions
                .Where(q => q.Id.HasValue && q.Id.Value > 0)
                .Select(q => q.Id!.Value)
                .ToHashSet();

            // Soft-delete removed questions
            foreach (var existingQ in currentQuiz.Questions.Where(q => q.DeletedAt == null))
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
            foreach (var qInput in quiz.Questions.Where(q => !string.IsNullOrWhiteSpace(q.QuestionText)))
            {
                QuizQuestion question;
                if (qInput.Id.HasValue && qInput.Id.Value > 0 && currentQuiz.Questions.FirstOrDefault(q => q.Id == qInput.Id.Value) is { } matchedQ)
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
                        QuizId = currentQuiz.Id,
                        QuestionText = qInput.QuestionText.Trim(),
                        CorrectOptionIndex = qInput.CorrectOptionIndex,
                        SortOrder = qOrder++,
                        CreatedAt = now
                    };
                    db.QuizQuestions.Add(question);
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
        else if (existingQuiz is not null)
        {
            existingQuiz.DeletedAt = now;
        }

        await db.SaveChangesAsync(ct);
        return CourseContentSaveResult.Ok();
    }

    public static string NormalizeBlockType(string? blockType) => (blockType ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "markdown" => "Markdown",
        "video" => "Video",
        "pdf" => "Pdf",
        "ppt" => "Ppt",
        "image" => "Image",
        _ => "Text"
    };
}
