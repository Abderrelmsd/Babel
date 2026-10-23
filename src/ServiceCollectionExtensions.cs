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

    /// <summary>Makes <see cref="IStringLocalizer"/> and <see cref="IStringLocalizer{T}"/> read Babel.</summary>
    public static IServiceCollection AddBabelLocalization(this IServiceCollection services)
    {
        services.RemoveAll<IStringLocalizerFactory>();
        services.AddSingleton<IStringLocalizerFactory, BabelStringLocalizerFactory>();
        services.TryAddTransient(typeof(IStringLocalizer<>), typeof(StringLocalizer<>));
        return services;
    }
}
