using System.Globalization;
using Microsoft.Extensions.Localization;

namespace HrmsLogin.Services.Localization;

/// <summary>IStringLocalizer over <see cref="TranslationCatalog"/>; the English text is the key.</summary>
public sealed class JsonStringLocalizer(TranslationCatalog catalog) : IStringLocalizer
{
    public LocalizedString this[string name]
    {
        get
        {
            name ??= string.Empty;
            var found = catalog.Find(AppCultures.Current, name);
            return new LocalizedString(name, found ?? name, resourceNotFound: found is null);
        }
    }

    public LocalizedString this[string name, params object[] arguments]
    {
        get
        {
            name ??= string.Empty;
            var found = catalog.Find(AppCultures.Current, name);
            var format = found ?? name;
            string value;
            try { value = string.Format(CultureInfo.CurrentCulture, format, arguments); }
            catch (FormatException) { value = string.Format(CultureInfo.CurrentCulture, name, arguments); }
            return new LocalizedString(name, value, resourceNotFound: found is null);
        }
    }

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) =>
        catalog.Entries(AppCultures.Current).Select(e => new LocalizedString(e.Key, e.Value, false));
}

/// <summary>Every type shares the one catalog, so IStringLocalizer&lt;AnyType&gt; works.</summary>
public sealed class JsonStringLocalizerFactory(TranslationCatalog catalog) : IStringLocalizerFactory
{
    private readonly JsonStringLocalizer _localizer = new(catalog);
    public IStringLocalizer Create(Type resourceSource) => _localizer;
    public IStringLocalizer Create(string baseName, string location) => _localizer;
}
