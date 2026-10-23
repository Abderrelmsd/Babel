using System.Globalization;
using Microsoft.Extensions.Localization;

namespace Babel;

/// <summary><see cref="IStringLocalizer"/> over Babel, so code written for Microsoft.Extensions.Localization reads Babel's catalogs (the current UI culture).</summary>
internal sealed class BabelStringLocalizer(ITranslations translations) : IStringLocalizer
{
    public LocalizedString this[string name]
    {
        get
        {
            var t = translations.Get(name, CultureInfo.CurrentUICulture.Name);
            return new LocalizedString(name, t.Text, !t.Found);
        }
    }

    public LocalizedString this[string name, params object[] arguments]
    {
        get
        {
            var t = translations.Get(name, CultureInfo.CurrentUICulture.Name);
            return new LocalizedString(name, translations.Format(name, CultureInfo.CurrentUICulture.Name, arguments), !t.Found);
        }
    }

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) =>
        translations.Catalog(CultureInfo.CurrentUICulture.Name).Select(kv => new LocalizedString(kv.Key, kv.Value, false));
}

internal sealed class BabelStringLocalizerFactory(ITranslations translations) : IStringLocalizerFactory
{
    public IStringLocalizer Create(Type resourceSource) => new BabelStringLocalizer(translations);

    public IStringLocalizer Create(string baseName, string location) => new BabelStringLocalizer(translations);
}
