using System.Globalization;

namespace HrmsLogin.Services.Localization;

/// <summary>The interface languages HQ HRMS offers and how a request's language is chosen.</summary>
public static class AppCultures
{
    public const string English = "en";
    public const string Chinese = "zh-CN";
    public const string Malay = "ms";
    public const string Default = English;

    /// <summary>Cookie holding the chosen interface language (also read before sign-in).</summary>
    public const string CookieName = "HRMS.Lang";

    public static readonly IReadOnlyList<AppLanguage> Supported =
    [
        new(English, "EN", "English"),
        new(Chinese, "中文", "中文"),
        new(Malay, "BM", "Bahasa Melayu"),
    ];

    /// <summary>Maps any culture name (e.g. "zh", "zh-Hans-MY", "ms-MY", "en-GB") to a supported one, or null.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim().Replace('_', '-').ToLowerInvariant();
        if (v == "en" || v.StartsWith("en-", StringComparison.Ordinal)) return English;
        if (v == "zh" || v.StartsWith("zh-", StringComparison.Ordinal)) return Chinese;
        if (v == "ms" || v.StartsWith("ms-", StringComparison.Ordinal) || v == "bm" || v == "my") return Malay;
        return null;
    }

    public static bool IsSupported(string? value) => Normalize(value) is not null;

    /// <summary>The current request's interface language (one of the supported codes).</summary>
    public static string Current => Normalize(CultureInfo.CurrentUICulture.Name) ?? Default;

    /// <summary>Value for the HTML lang attribute.</summary>
    public static string HtmlLang => Current switch
    {
        Chinese => "zh-Hans",
        Malay => "ms",
        _ => "en",
    };
}

public sealed record AppLanguage(string Code, string ShortLabel, string NativeName);
