using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Localization;

namespace Babel;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers <see cref="ITranslations"/>.</summary>
    public static IServiceCollection AddBabel(this IServiceCollection services, Action<BabelOptions>? configure = null)
    {
        var options = services.AddOptions<BabelOptions>();
        if (configure is not null) options.Configure(configure);
        services.TryAddSingleton<ITranslations, Translations>();
        return services;
    }

    /// <summary>Adds an area's strings in a culture.</summary>
    public static IServiceCollection AddTranslations(this IServiceCollection services, string area, string culture, IReadOnlyDictionary<string, string> strings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(area);
        ArgumentException.ThrowIfNullOrWhiteSpace(culture);
        ArgumentNullException.ThrowIfNull(strings);
        return services.AddSingleton(new TranslationSource(area, culture, strings));
    }

    /// <summary>Adds an area's strings from a JSON translation file (see <see cref="TranslationFiles"/>).</summary>
    public static IServiceCollection AddTranslationFile(this IServiceCollection services, string area, string culture, string json) =>
        services.AddTranslations(area, culture, TranslationFiles.Parse(json));

    /// <summary>
    /// Adds the translation files embedded in <paramref name="assembly"/>: resources named <c>babel.{area}.{culture}.json</c> (for example
    /// <c>babel.SalesStrings.et.json</c>, embedded with <c>LogicalName="babel.%(Filename).json" WithCulture="false"</c>, since MSBuild would
    /// otherwise move a file named for a culture into a satellite assembly), each a JSON translation file.
    /// </summary>
    public static IServiceCollection AddTranslationResources(this IServiceCollection services, System.Reflection.Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("babel.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)))
        {
            var parts = name[..^".json".Length].Split('.');
            if (parts.Length < 3) continue;
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            services.AddTranslationFile(string.Join('.', parts[1..^1]), parts[^1], reader.ReadToEnd());
        }

        return services;
    }

    /// <summary>
    /// Makes <see cref="IStringLocalizer"/> and <see cref="IStringLocalizer{T}"/> read Babel. With <paramref name="perResourceKeys"/>, a
    /// localizer for a resource type reads that type's keys (<c>IStringLocalizer&lt;SalesStrings&gt;["Due"]</c> reads <c>SalesStrings.Due</c>),
    /// so the same short key can mean different things in different resources, as with .resx files.
    /// </summary>
    public static IServiceCollection AddBabelLocalization(this IServiceCollection services, bool perResourceKeys = false)
    {
        services.RemoveAll<IStringLocalizerFactory>();
        services.AddSingleton<IStringLocalizerFactory>(sp => new BabelStringLocalizerFactory(sp.GetRequiredService<ITranslations>(), perResourceKeys));
        services.TryAddTransient(typeof(IStringLocalizer<>), typeof(StringLocalizer<>));
        return services;
    }
}
