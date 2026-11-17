using System.Text.RegularExpressions;
using HrmsLogin.Services.Localization;
using Xunit;

namespace HRMS.Tests;

/// <summary>
/// Keeps the English / 中文 / Bahasa Melayu catalogs complete and consistent:
/// every string the code asks to translate has a Chinese and a Malay translation,
/// both catalogs hold the same keys, and {0}-style placeholders survive translation.
/// </summary>
public sealed partial class TranslationCatalogTests
{
    private static readonly string Root = FindRoot();
    private static readonly string I18n = Path.Combine(Root, "Resources", "i18n");
    private static readonly string[] Cultures = [AppCultures.Chinese, AppCultures.Malay];

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HRMS.Login.csproj"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static Dictionary<string, string> Load(string culture, bool scriptOnly = false)
    {
        var folder = Path.Combine(I18n, culture, scriptOnly ? "js" : "");
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(folder)) return map;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories))
            foreach (var (k, v) in TranslationCatalog.ReadFile(file))
                map.TryAdd(k, v);
        return map;
    }

    [Fact]
    public void Every_translation_file_is_valid_json_with_text_values()
    {
        foreach (var file in Directory.EnumerateFiles(I18n, "*.json", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            var parsed = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(text);
            Assert.NotNull(parsed);
            Assert.All(parsed!, pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value), $"{file}: empty translation for \"{pair.Key}\""));
        }
    }

    [Fact]
    public void Chinese_and_Malay_catalogs_have_the_same_keys()
    {
        var zh = Load(AppCultures.Chinese).Keys.ToHashSet();
        var ms = Load(AppCultures.Malay).Keys.ToHashSet();
        var onlyZh = zh.Except(ms).Order().Take(50).ToList();
        var onlyMs = ms.Except(zh).Order().Take(50).ToList();
        Assert.True(onlyZh.Count == 0, "Missing Malay translations:\n" + string.Join("\n", onlyZh));
        Assert.True(onlyMs.Count == 0, "Missing Chinese translations:\n" + string.Join("\n", onlyMs));

        var zhJs = Load(AppCultures.Chinese, true).Keys.ToHashSet();
        var msJs = Load(AppCultures.Malay, true).Keys.ToHashSet();
        Assert.True(zhJs.SetEquals(msJs), "js/ catalogs differ: " + string.Join(", ", zhJs.Except(msJs).Concat(msJs.Except(zhJs)).Take(30)));
    }

    [Fact]
    public void Placeholders_are_kept_in_translations()
    {
        var problems = new List<string>();
        foreach (var culture in Cultures)
            foreach (var (key, value) in Load(culture))
            {
                var expected = Placeholder().Matches(key).Select(m => m.Value).Order().ToList();
                var actual = Placeholder().Matches(value).Select(m => m.Value).Order().ToList();
                if (!expected.SequenceEqual(actual)) problems.Add($"[{culture}] \"{key}\" → \"{value}\"");
            }
        Assert.True(problems.Count == 0, string.Join("\n", problems.Take(50)));
    }

    [Fact]
    public void Every_string_marked_for_translation_has_Chinese_and_Malay_text()
    {
        var all = Cultures.ToDictionary(c => c, c => Load(c));
        var scripts = Cultures.ToDictionary(c => c, c => Load(c, true));
        var missing = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var (file, key, isScript) in UsedKeys(Root))
            foreach (var culture in Cultures)
                if (!(isScript ? scripts : all)[culture].ContainsKey(key))
                    missing.Add($"[{culture}{(isScript ? " js/" : "")}] {Path.GetRelativePath(Root, file)}: \"{key}\"");

        Assert.True(missing.Count == 0, $"{missing.Count} untranslated strings:\n" + string.Join("\n", missing.Take(80)));
    }

    [Fact]
    public void Catalog_translates_and_falls_back_to_english()
    {
        var catalog = new TranslationCatalog(I18n);
        Assert.Equal("Sign out", catalog.Translate(AppCultures.English, "Sign out"));
        Assert.Equal("退出登录", catalog.Translate(AppCultures.Chinese, "Sign out"));
        Assert.Equal("Log keluar", catalog.Translate(AppCultures.Malay, "Sign out"));
        Assert.Equal("No such text", catalog.Translate(AppCultures.Malay, "No such text"));
        Assert.Equal(AppCultures.Chinese, AppCultures.Normalize("zh-Hans-MY"));
        Assert.Equal(AppCultures.Malay, AppCultures.Normalize("ms-MY"));
        Assert.Null(AppCultures.Normalize("fr"));
        Assert.Contains("w.t=function", catalog.GetScript(AppCultures.Malay));
    }

    /// <summary>String literals passed to L["…"], Loc.T("…"), Loc.For(x, "…"), Loc.ForFormat(x, "…") and JS t('…').</summary>
    public static IEnumerable<(string File, string Key, bool IsScript)> UsedKeys(string root)
    {
        static bool Skip(string path) => path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
            || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
            || path.Contains($"{Path.DirectorySeparatorChar}tests{Path.DirectorySeparatorChar}")
            || path.Contains($"{Path.DirectorySeparatorChar}Tools{Path.DirectorySeparatorChar}")
            || path.Contains($"{Path.DirectorySeparatorChar}scratch{Path.DirectorySeparatorChar}")
            || path.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}")
            || path.Contains($"{Path.DirectorySeparatorChar}.claude{Path.DirectorySeparatorChar}")
            || path.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}");

        foreach (var file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
        {
            if (Skip(file)) continue;
            var ext = Path.GetExtension(file);
            if (ext is ".cshtml" or ".cs")
            {
                var text = File.ReadAllText(file);
                foreach (Match m in CSharpKey().Matches(text)) yield return (file, UnescapeCSharp(m.Groups["s"].Value), false);
            }
            else if (ext == ".js" && file.Contains($"wwwroot{Path.DirectorySeparatorChar}js"))
            {
                var text = File.ReadAllText(file);
                foreach (Match m in ScriptKey().Matches(text)) yield return (file, UnescapeJs(m.Groups["s"].Value), true);
            }
        }
    }

    private static string UnescapeCSharp(string s) => s.Replace("\\\"", "\"").Replace("\\n", "\n").Replace("\\t", "\t").Replace("\\\\", "\\");
    private static string UnescapeJs(string s) => s.Replace("\\'", "'").Replace("\\\"", "\"").Replace("\\n", "\n").Replace("\\\\", "\\");

    [GeneratedRegex(@"\{\d+(?:[,:][^}]*)?\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"(?:(?<![\w.])L\[\s*|\bLoc\.T\(\s*|\bLoc\.(?:For|ForFormat)\([^,()]+,\s*|\bErrorMessage\s*=\s*|\bDisplay\(\s*Name\s*=\s*)""(?<s>(?:\\.|[^""\\])*)""")]
    private static partial Regex CSharpKey();

    [GeneratedRegex(@"(?<![\w.$])t\(\s*(?<q>['""])(?<s>(?:\\.|(?!\k<q>).)*?)\k<q>\s*[,)]")]
    private static partial Regex ScriptKey();
}
