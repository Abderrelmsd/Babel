# Babel

Translations for .NET: catalogs per area and culture (from code or JSON files), fallback from region to language to the
default culture, ICU-style placeholders and plurals with CLDR plural rules, a report of keys missing in shipped cultures,
whole-culture catalogs for clients, an `IStringLocalizer` adapter and text direction.

## Install

```bash
dotnet add package Babel
```

Requires .NET 10. Packages are published to GitHub Packages, so the feed needs signing in: set `GITHUB_USER` and `GITHUB_TOKEN` (a personal access token with `read:packages`) and use the `nuget.config` in this repository as a template.

## Quick start

```csharp
services.AddBabel(o => { o.DefaultCulture = "en"; o.Cultures = ["en", "et"]; });
services.AddTranslations("sales", "en", new Dictionary<string, string> { ["sales.due"] = "Due in {count, plural, one {# day} other {# days}}" });
services.AddTranslationFile("core", "et", File.ReadAllText("core.et.json"));
services.AddBabelLocalization(); // optional: IStringLocalizer<T> reads Babel

translations.Format("sales.due", "et-EE", new Dictionary<string, object?> { ["count"] = 3 });
translations.Missing();          // startup validation
translations.Catalog("et");      // what a client downloads
```

`translations` is an `ITranslations` resolved from the container. A key that is found nowhere comes back as itself, with `Translation.Found` set to false, so missing text is visible rather than empty.

## License

MIT. See [LICENSE](LICENSE).
