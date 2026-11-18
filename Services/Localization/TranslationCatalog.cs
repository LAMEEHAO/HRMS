using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace HrmsLogin.Services.Localization;

/// <summary>
/// English-keyed translation catalog. The English text itself is the key, so an
/// untranslated string simply shows in English. Translations live in
/// Resources/i18n/{culture}/**/*.json as flat {"English text": "translation"} objects,
/// one file per module so modules can be translated independently. Files under a
/// "js" sub-folder are also sent to the browser (see <see cref="GetScript"/>).
/// </summary>
public sealed class TranslationCatalog
{
    private readonly FrozenDictionary<string, FrozenDictionary<string, string>> _all;
    private readonly FrozenDictionary<string, string> _scripts;
    private readonly FrozenDictionary<string, string> _scriptVersions;

    public TranslationCatalog(string rootDirectory, ILogger<TranslationCatalog>? logger = null)
    {
        RootDirectory = rootDirectory;
        var all = new Dictionary<string, FrozenDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var scripts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var language in AppCultures.Supported)
        {
            var culture = language.Code;
            var entries = new Dictionary<string, string>(StringComparer.Ordinal);
            var jsEntries = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var folder = Path.Combine(rootDirectory, culture);
            if (culture != AppCultures.English && Directory.Exists(folder))
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                {
                    var relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
                    var isScript = relative.StartsWith("js/", StringComparison.OrdinalIgnoreCase);
                    foreach (var (key, value) in ReadFile(file, logger))
                    {
                        if (!entries.TryAdd(key, value) && entries[key] != value)
                            logger?.LogWarning("Translation for {Key} in {Culture} differs between files; {File} ignored.", key, culture, relative);
                        if (isScript) jsEntries[key] = entries[key];
                    }
                }
            }

            all[culture] = entries.ToFrozenDictionary(StringComparer.Ordinal);
            var json = JsonSerializer.Serialize(jsEntries, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            var script = BuildScript(culture, json);
            scripts[culture] = script;
            versions[culture] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(script)))[..12].ToLowerInvariant();
        }

        _all = all.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        _scripts = scripts.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        _scriptVersions = versions.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    public string RootDirectory { get; }

    /// <summary>All translations for a culture (empty for English).</summary>
    public IReadOnlyDictionary<string, string> Entries(string culture) =>
        _all.TryGetValue(AppCultures.Normalize(culture) ?? AppCultures.Default, out var e) ? e : FrozenDictionary<string, string>.Empty;

    /// <summary>Translation of <paramref name="english"/>, or null when none exists.</summary>
    public string? Find(string culture, string english)
    {
        if (string.IsNullOrEmpty(english)) return null;
        var normalized = AppCultures.Normalize(culture) ?? AppCultures.Default;
        if (normalized == AppCultures.English) return null;
        return _all.TryGetValue(normalized, out var entries) && entries.TryGetValue(english, out var value) ? value : null;
    }

    public string Translate(string culture, string english) => Find(culture, english) ?? english;

    public string GetScript(string culture) => _scripts.TryGetValue(AppCultures.Normalize(culture) ?? AppCultures.Default, out var s) ? s : _scripts[AppCultures.Default];

    public string GetScriptVersion(string culture) => _scriptVersions.TryGetValue(AppCultures.Normalize(culture) ?? AppCultures.Default, out var v) ? v : "0";

    public static IEnumerable<KeyValuePair<string, string>> ReadFile(string file, ILogger? logger = null)
    {
        Dictionary<string, string>? map = null;
        try
        {
            map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file, Encoding.UTF8),
                new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            logger?.LogError(ex, "Translation file {File} is not valid JSON and was skipped.", file);
        }

        foreach (var pair in map ?? [])
        {
            if (!string.IsNullOrEmpty(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
                yield return pair;
        }
    }

    private static string BuildScript(string culture, string json) =>
        "(function(w){var d=" + json + ";" +
        "w.HRMS_LANG=" + JsonSerializer.Serialize(culture) + ";w.HRMS_I18N=d;" +
        "w.t=function(s){var r=Object.prototype.hasOwnProperty.call(d,s)?d[s]:s;var a=arguments;" +
        "return a.length>1?String(r).replace(/\\{(\\d+)\\}/g,function(m,i){var v=a[+i+1];return v===undefined?m:v;}):r;};" +
        "})(window);";
}
