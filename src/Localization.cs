using System.Globalization;
using Microsoft.Extensions.Localization;

namespace Babel;

/// <summary><see cref="IStringLocalizer"/> over Babel, so code written for Microsoft.Extensions.Localization reads Babel's catalogs (the current UI culture).</summary>
/// <remarks>With a <paramref name="prefix"/> (per-resource keys), names are looked up as <c>{prefix}{name}</c>; a missing one shows the bare name.</remarks>
internal sealed class BabelStringLocalizer(ITranslations translations, string prefix = "") : IStringLocalizer
{
    public LocalizedString this[string name]
    {
        get
        {
            var t = translations.Get(prefix + name, CultureInfo.CurrentUICulture.Name);
            return new LocalizedString(name, t.Found ? t.Text : name, !t.Found);
        }
    }

    public LocalizedString this[string name, params object[] arguments]
    {
        get
        {
            var t = translations.Get(prefix + name, CultureInfo.CurrentUICulture.Name);
            return new LocalizedString(name, t.Found ? translations.Format(prefix + name, CultureInfo.CurrentUICulture.Name, arguments) : name, !t.Found);
        }
    }

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) =>
        translations.Catalog(CultureInfo.CurrentUICulture.Name)
            .Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(kv => new LocalizedString(kv.Key[prefix.Length..], kv.Value, false));
}

internal sealed class BabelStringLocalizerFactory(ITranslations translations, bool perResourceKeys = false) : IStringLocalizerFactory
{
    public IStringLocalizer Create(Type resourceSource) =>
        new BabelStringLocalizer(translations, perResourceKeys ? resourceSource.Name + "." : "");

    public IStringLocalizer Create(string baseName, string location) =>
        new BabelStringLocalizer(translations, perResourceKeys ? baseName[(baseName.LastIndexOf('.') + 1)..] + "." : "");
}
