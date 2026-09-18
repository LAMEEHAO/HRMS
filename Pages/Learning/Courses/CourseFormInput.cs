using HQHRMS.Data;
using HQHRMS.Models;
using System.ComponentModel.DataAnnotations;

namespace HQHRMS.Pages.Learning.Courses;

// Shared input shape used by both the Create and Edit course builder pages.
public class CourseFormInput
{
    [StringLength(200, ErrorMessage = "Title must be 200 characters or fewer.")]
    public string Title { get; set; } = string.Empty;

    [StringLength(100, ErrorMessage = "Category must be 100 characters or fewer.")]
    public string? Category { get; set; }

    public string Description { get; set; } = string.Empty;

    public bool IsMandatory { get; set; }

    public List<CourseFormModuleInput> Modules { get; set; } = new();

    public bool QuizEnabled { get; set; }

    public CourseFormQuizInput Quiz { get; set; } = new();

    [StringLength(500, ErrorMessage = "URL must be 500 characters or fewer.")]
    [Url(ErrorMessage = "Enter a valid image URL.")]
    public string? ThumbnailUrl { get; set; }

    // Months before a certificate from this course expires.
    // Null/blank = certificates from this course never expire.
    [Range(1, 120, ErrorMessage = "Validity must be between 1 and 120 months.")]
    public int? CertificateValidityMonths { get; set; }
}

public class CourseFormModuleInput
{
    public string Title { get; set; } = string.Empty;

    public int DurationMinutes { get; set; } = 10;

    public List<CourseFormBlockInput> Blocks { get; set; } = new();
}

public class CourseFormBlockInput
{
    public ContentBlockType Type { get; set; }

    public string Content { get; set; } = string.Empty;
}

public class CourseFormQuizInput
{
    public string Title { get; set; } = "Final Assessment";

    public int PassingScore { get; set; } = 80;

    [Range(1, 1000, ErrorMessage = "Duration must be a positive number.")]
    public int DurationMinutes { get; set; } = 15;

    public List<CourseFormQuestionInput> Questions { get; set; } = new();
}

public class CourseFormQuestionInput
{
    public string Text { get; set; } = string.Empty;

    public List<string> Options { get; set; } = new() { "", "", "", "" };

    public int CorrectOptionIndex { get; set; }
}