using System.Globalization;

namespace HrmsLogin.Services.Localization;

/// <summary>
/// Static translation helper for C# code (page models, services, PDFs, emails) where
/// injecting a localizer is impractical. The English text is the key:
/// Loc.T(english) or Loc.T(englishFormat, args) - e.g. the text "Leave approved." or "{0} days left".
/// Uses the current request's language unless a culture is given explicitly
/// (background jobs, e-mails to another person): Loc.For(culture, english).
/// </summary>
public static class Loc
{
    private static TranslationCatalog? _catalog;

    public static void Initialize(TranslationCatalog catalog) => _catalog = catalog;

    public static string T(string english) => For(AppCultures.Current, english);

    public static string T(string english, params object?[] args) => ForFormat(AppCultures.Current, english, args);

    public static string For(string? culture, string english) =>
        _catalog?.Translate(AppCultures.Normalize(culture) ?? AppCultures.Default, english) ?? english;

    public static string ForFormat(string? culture, string english, params object?[] args)
    {
        var format = For(culture, english);
        try { return string.Format(CultureInfo.CurrentCulture, format, args); }
        catch (FormatException) { return string.Format(CultureInfo.CurrentCulture, english, args); }
    }

    /// <summary>Runs <paramref name="action"/> with the UI language temporarily switched (e.g. rendering an e-mail or PDF for someone else).</summary>
    public static T WithCulture<T>(string? culture, Func<T> action)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(AppCultures.Normalize(culture) ?? AppCultures.Default);
        try { return action(); }
        finally { CultureInfo.CurrentUICulture = previous; }
    }
}
