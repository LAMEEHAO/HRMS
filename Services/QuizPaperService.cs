using System.Security.Cryptography;
using System.Text.Json;
using HrmsLogin.Models;

namespace HrmsLogin.Services;

public sealed record QuizPaperItem(long QuestionId, List<int> OptionOrder);

public sealed record QuizPaper(List<QuizPaperItem> Items);

public sealed record RenderedQuizOption(int OptionIndex, string DisplayLetter, string OptionText);

public sealed record RenderedQuizQuestion(
    long QuestionId,
    int DisplayNumber,
    string QuestionText,
    List<RenderedQuizOption> Options
);

public static class QuizPaperService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static QuizPaper GeneratePaper(CourseQuiz quiz)
    {
        ArgumentNullException.ThrowIfNull(quiz);

        var activeQuestions = quiz.Questions
            .Where(q => q.DeletedAt == null && !string.IsNullOrWhiteSpace(q.QuestionText))
            .OrderBy(q => q.SortOrder)
            .ThenBy(q => q.Id)
            .ToList();

        if (activeQuestions.Count == 0)
        {
            return new QuizPaper([]);
        }

        var takeCount = quiz.QuestionsToDraw.HasValue && quiz.QuestionsToDraw.Value > 0
            ? Math.Min(quiz.QuestionsToDraw.Value, activeQuestions.Count)
            : activeQuestions.Count;

        List<QuizQuestion> selectedQuestions;
        if (quiz.ShuffleQuestions)
        {
            selectedQuestions = new List<QuizQuestion>(activeQuestions);
            ShuffleInPlace(selectedQuestions);
            if (takeCount < selectedQuestions.Count)
            {
                selectedQuestions = selectedQuestions.GetRange(0, takeCount);
            }
        }
        else if (takeCount < activeQuestions.Count)
        {
            var pool = activeQuestions.Select((q, idx) => (Question: q, OriginalIndex: idx)).ToList();
            ShuffleInPlace(pool);
            selectedQuestions = pool
                .Take(takeCount)
                .OrderBy(x => x.OriginalIndex)
                .Select(x => x.Question)
                .ToList();
        }
        else
        {
            selectedQuestions = activeQuestions;
        }

        var items = new List<QuizPaperItem>(selectedQuestions.Count);
        foreach (var q in selectedQuestions)
        {
            var optionIndices = q.Options
                .Where(o => o.DeletedAt == null && !string.IsNullOrWhiteSpace(o.OptionText))
                .OrderBy(o => o.OptionIndex)
                .Select(o => o.OptionIndex)
                .ToList();

            if (quiz.ShuffleOptions && optionIndices.Count > 1)
            {
                ShuffleInPlace(optionIndices);
            }

            items.Add(new QuizPaperItem(q.Id, optionIndices));
        }

        return new QuizPaper(items);
    }

    public static string SerializePaper(QuizPaper paper)
        => JsonSerializer.Serialize(paper, JsonOptions);

    public static QuizPaper? DeserializePaper(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var parsed = JsonSerializer.Deserialize<QuizPaper>(json, JsonOptions);
            return parsed is { Items.Count: > 0 } ? parsed : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static List<RenderedQuizQuestion> RenderPaper(CourseQuiz quiz, QuizPaper paper)
    {
        var questionMap = quiz.Questions
            .Where(q => q.DeletedAt == null)
            .ToDictionary(q => q.Id);

        var rendered = new List<RenderedQuizQuestion>(paper.Items.Count);
        var displayNo = 1;

        foreach (var item in paper.Items)
        {
            if (!questionMap.TryGetValue(item.QuestionId, out var q))
            {
                continue;
            }

            var optionMap = q.Options
                .Where(o => o.DeletedAt == null && !string.IsNullOrWhiteSpace(o.OptionText))
                .ToDictionary(o => o.OptionIndex);

            var renderedOptions = new List<RenderedQuizOption>(item.OptionOrder.Count);
            var letterIdx = 0;

            foreach (var canonicalOptIndex in item.OptionOrder)
            {
                if (!optionMap.TryGetValue(canonicalOptIndex, out var opt))
                {
                    continue;
                }

                var letter = ((char)('A' + (letterIdx % 26))).ToString();
                letterIdx++;
                renderedOptions.Add(new RenderedQuizOption(opt.OptionIndex, letter, opt.OptionText));
            }

            // Fallback in case option indices were modified before resuming
            if (renderedOptions.Count == 0)
            {
                foreach (var opt in q.Options.Where(o => o.DeletedAt == null).OrderBy(o => o.OptionIndex))
                {
                    var letter = ((char)('A' + (letterIdx % 26))).ToString();
                    letterIdx++;
                    renderedOptions.Add(new RenderedQuizOption(opt.OptionIndex, letter, opt.OptionText));
                }
            }

            rendered.Add(new RenderedQuizQuestion(q.Id, displayNo++, q.QuestionText, renderedOptions));
        }

        return rendered;
    }

    private static void ShuffleInPlace<T>(IList<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
