using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Babel;

/// <summary>A set of strings for one area (a module, say) in one culture.</summary>
public sealed record TranslationSource(string Area, string Culture, IReadOnlyDictionary<string, string> Strings);

/// <summary>Configuration of Babel.</summary>
public sealed class BabelOptions
{
    /// <summary>The culture every key must exist in, and the last fallback.</summary>
    public string DefaultCulture { get; set; } = "en";

    /// <summary>Cultures the product ships; <see cref="ITranslations.Missing"/> reports keys missing in any of them.</summary>
    public List<string> Cultures { get; set; } = ["en"];
}

/// <summary>A key's text in a culture, and where it came from.</summary>
public sealed record Translation(string Key, string Text, string Culture, bool Found);

/// <summary>A key missing in a culture the product ships.</summary>
public sealed record MissingTranslation(string Area, string Key, string Culture);

/// <summary>Looks up, formats and reports translations.</summary>
public interface ITranslations
{
    /// <summary>
    /// The key's text in <paramref name="culture"/>, falling back to its language (<c>et-EE</c> → <c>et</c>) and then the default culture. A key
    /// found nowhere comes back as itself, with <see cref="Translation.Found"/> false.
    /// </summary>
    Translation Get(string key, string culture);

    /// <summary>
    /// The text with its placeholders filled: <c>{0}</c> by position or <c>{name}</c> by name (with a .NET format after a colon,
    /// <c>{0:N2}</c>), and plurals
    /// <c>{count, plural, one {# day} other {# days}}</c> chosen by the culture's plural rules (<c>=0</c> for an exact value). Numbers and
    /// dates follow the culture.
    /// </summary>
    string Format(string key, string culture, params object?[] arguments);

    /// <summary>Same, with named arguments.</summary>
    string Format(string key, string culture, IReadOnlyDictionary<string, object?> arguments);

    /// <summary>Every key of every area in a culture, with fallbacks applied: what a client downloads.</summary>
    IReadOnlyDictionary<string, string> Catalog(string culture);

    /// <summary>Keys present in the default culture but missing in a shipped one (startup validation).</summary>
    IReadOnlyList<MissingTranslation> Missing();
}

internal sealed class Translations : ITranslations
{
    private readonly BabelOptions _options;
    // culture → key → (area, text)
    private readonly Dictionary<string, Dictionary<string, (string Area, string Text)>> _strings = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> _catalogs = new(StringComparer.OrdinalIgnoreCase);

    public Translations(IEnumerable<TranslationSource> sources, IOptions<BabelOptions> options)
    {
        _options = options.Value;
        foreach (var source in sources)
        {
            if (!_strings.TryGetValue(source.Culture, out var culture)) _strings[source.Culture] = culture = new(StringComparer.Ordinal);
            foreach (var (key, text) in source.Strings)
            {
                if (culture.TryGetValue(key, out var existing) && existing.Area != source.Area)
                    throw new InvalidOperationException($"'{key}' ({source.Culture}) is defined by both '{existing.Area}' and '{source.Area}'.");
                culture[key] = (source.Area, text);
            }
        }
    }

    public Translation Get(string key, string culture)
    {
        foreach (var candidate in Chain(culture))
        {
            if (_strings.TryGetValue(candidate, out var strings) && strings.TryGetValue(key, out var hit)) return new Translation(key, hit.Text, candidate, true);
        }

        return new Translation(key, key, _options.DefaultCulture, false);
    }

    public string Format(string key, string culture, params object?[] arguments) =>
        MessageFormat.Format(Get(key, culture).Text, Culture(culture), i => i < arguments.Length ? (true, arguments[i]) : (false, null), _ => (false, null));

    public string Format(string key, string culture, IReadOnlyDictionary<string, object?> arguments) =>
        MessageFormat.Format(Get(key, culture).Text, Culture(culture), _ => (false, null), n => arguments.TryGetValue(n, out var v) ? (true, v) : (false, null));

    public IReadOnlyDictionary<string, string> Catalog(string culture) => _catalogs.GetOrAdd(culture, c =>
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var candidate in Chain(c).Reverse())
        {
            if (_strings.TryGetValue(candidate, out var strings)) foreach (var (key, value) in strings) result[key] = value.Text;
        }

        return result;
    });

    public IReadOnlyList<MissingTranslation> Missing()
    {
        if (!_strings.TryGetValue(_options.DefaultCulture, out var reference)) return [];
        var missing = new List<MissingTranslation>();
        foreach (var culture in _options.Cultures.Where(c => !string.Equals(c, _options.DefaultCulture, StringComparison.OrdinalIgnoreCase)))
        {
            _strings.TryGetValue(culture, out var strings);
            foreach (var (key, value) in reference.OrderBy(k => k.Key, StringComparer.Ordinal))
                if (strings is null || !strings.ContainsKey(key)) missing.Add(new MissingTranslation(value.Area, key, culture));
        }

        return missing;
    }

    /// <summary><c>et-EE</c> → <c>et-EE</c>, <c>et</c>, then the default culture (each once).</summary>
    internal IEnumerable<string> Chain(string culture)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var c = (culture ?? "").Trim();
        while (c.Length > 0)
        {
            if (seen.Add(c)) yield return c;
            var dash = c.LastIndexOf('-');
            c = dash > 0 ? c[..dash] : "";
        }

        if (seen.Add(_options.DefaultCulture)) yield return _options.DefaultCulture;
    }

    private static CultureInfo Culture(string culture)
    {
        try { return CultureInfo.GetCultureInfo(culture); }
        catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
    }
}

/// <summary>Placeholders and plurals (a subset of ICU MessageFormat).</summary>
internal static class MessageFormat
{
    public static string Format(string pattern, CultureInfo culture, Func<int, (bool Found, object? Value)> byIndex, Func<string, (bool Found, object? Value)> byName)
    {
        var output = new StringBuilder(pattern.Length);
        var i = 0;
        while (i < pattern.Length)
        {
            var c = pattern[i];
            if (c == '{' && i + 1 < pattern.Length && pattern[i + 1] == '{') { output.Append('{'); i += 2; continue; }
            if (c == '}' && i + 1 < pattern.Length && pattern[i + 1] == '}') { output.Append('}'); i += 2; continue; }
            if (c != '{') { output.Append(c); i++; continue; }

            var end = Matching(pattern, i);
            if (end < 0) { output.Append(pattern, i, pattern.Length - i); break; }
            output.Append(Placeholder(pattern[(i + 1)..end], culture, byIndex, byName));
            i = end + 1;
        }

        return output.ToString();
    }

    private static string Placeholder(string body, CultureInfo culture, Func<int, (bool, object?)> byIndex, Func<string, (bool, object?)> byName)
    {
        var comma = body.IndexOf(',');
        var name = (comma < 0 ? body : body[..comma]).Trim();
        string? format = null;
        var colon = name.IndexOf(':');
        if (comma < 0 && colon > 0) (name, format) = (name[..colon].Trim(), name[(colon + 1)..]);
        var (found, value) = int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? byIndex(index) : byName(name);
        if (!found) return "{" + body + "}";
        if (comma < 0) return Text(value, culture, format);

        var rest = body[(comma + 1)..];
        var second = rest.IndexOf(',');
        var kind = (second < 0 ? rest : rest[..second]).Trim();
        if (kind == "plural" && second >= 0) return Plural(rest[(second + 1)..], value, culture, byIndex, byName);
        return Text(value, culture, kind.Length > 0 ? kind : null);
    }

    private static string Text(object? value, CultureInfo culture, string? format) => value switch
    {
        null => "",
        IFormattable f => f.ToString(format, culture),
        _ => value.ToString() ?? "",
    };

    private static string Plural(string options, object? value, CultureInfo culture, Func<int, (bool, object?)> byIndex, Func<string, (bool, object?)> byName)
    {
        var number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        var choices = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = 0;
        while (i < options.Length)
        {
            while (i < options.Length && char.IsWhiteSpace(options[i])) i++;
            var start = i;
            while (i < options.Length && options[i] != '{' && !char.IsWhiteSpace(options[i])) i++;
            var selector = options[start..i];
            while (i < options.Length && char.IsWhiteSpace(options[i])) i++;
            if (i >= options.Length || options[i] != '{') break;
            var end = Matching(options, i);
            if (end < 0) break;
            choices[selector] = options[(i + 1)..end];
            i = end + 1;
        }

        var category = PluralRules.Category(culture, number);
        var chosen = choices.TryGetValue("=" + number.ToString(CultureInfo.InvariantCulture), out var exact) ? exact
            : choices.TryGetValue(category, out var cat) ? cat
            : choices.GetValueOrDefault("other", "");
        return Format(chosen.Replace("#", number.ToString("#,0.##", culture), StringComparison.Ordinal), culture, byIndex, byName);
    }

    private static int Matching(string s, int open)
    {
        var depth = 0;
        for (var i = open; i < s.Length; i++)
        {
            if (s[i] == '{') depth++;
            else if (s[i] == '}' && --depth == 0) return i;
        }

        return -1;
    }
}

/// <summary>Plural categories (CLDR) for integers, for the languages that differ from "one when 1, else other".</summary>
public static class PluralRules
{
    public static string Category(CultureInfo culture, decimal number)
    {
        ArgumentNullException.ThrowIfNull(culture);
        if (number != decimal.Truncate(number)) return "other";
        var n = (long)Math.Abs(number);
        var (mod10, mod100) = (n % 10, n % 100);
        return culture.TwoLetterISOLanguageName switch
        {
            "pl" => n == 1 ? "one" : mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14 ? "few" : "many",
            "lt" => mod10 == 1 && mod100 is < 11 or > 19 ? "one" : mod10 is >= 2 and <= 9 && mod100 is < 11 or > 19 ? "few" : "other",
            "lv" => mod10 == 0 || mod100 is >= 11 and <= 19 ? "zero" : mod10 == 1 && mod100 != 11 ? "one" : "other",
            "ru" or "uk" => mod10 == 1 && mod100 != 11 ? "one" : mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14 ? "few" : "many",
            "ar" => n == 0 ? "zero" : n == 1 ? "one" : n == 2 ? "two" : mod100 is >= 3 and <= 10 ? "few" : mod100 is >= 11 and <= 99 ? "many" : "other",
            "fr" => n is 0 or 1 ? "one" : "other",
            "ja" or "zh" or "ko" or "vi" or "th" or "id" => "other",
            _ => n == 1 ? "one" : "other",
        };
    }
}

/// <summary>Writing direction of a culture's script.</summary>
public static class TextDirection
{
    public static bool IsRightToLeft(string culture)
    {
        try { return CultureInfo.GetCultureInfo(culture).TextInfo.IsRightToLeft; }
        catch (CultureNotFoundException) { return false; }
    }

    /// <summary><c>rtl</c> or <c>ltr</c>, for an HTML <c>dir</c> attribute.</summary>
    public static string Of(string culture) => IsRightToLeft(culture) ? "rtl" : "ltr";
}

/// <summary>Reads translation files: a flat JSON object of key → text, or nested objects whose keys join with dots.</summary>
public static class TranslationFiles
{
    public static IReadOnlyDictionary<string, string> Parse(string json)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        Flatten(doc.RootElement, "", result);
        return result;
    }

    private static void Flatten(JsonElement element, string prefix, Dictionary<string, string> into)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new FormatException("A translation file is a JSON object of keys and texts.");
        foreach (var property in element.EnumerateObject())
        {
            var key = prefix.Length == 0 ? property.Name : prefix + "." + property.Name;
            if (property.Value.ValueKind == JsonValueKind.Object) Flatten(property.Value, key, into);
            else if (property.Value.ValueKind == JsonValueKind.String) into[key] = property.Value.GetString()!;
            else throw new FormatException($"'{key}' is not text.");
        }
    }
}
