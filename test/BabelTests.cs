using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Xunit;

namespace Babel.Tests;

public sealed class BabelTests
{
    private static ServiceProvider Build(Action<IServiceCollection>? extra = null)
    {
        var services = new ServiceCollection();
        services.AddBabel(o => o.Cultures = ["en", "et", "ar"]);
        services.AddTranslations("sales", "en", new Dictionary<string, string>
        {
            ["sales.invoice"] = "Invoice",
            ["sales.due"] = "Due in {count, plural, =0 {today} one {# day} other {# days}}",
            ["sales.total"] = "Total {0:N2} for {customer}",
            ["sales.only_en"] = "English only",
        });
        services.AddTranslations("sales", "et", new Dictionary<string, string>
        {
            ["sales.invoice"] = "Arve",
            ["sales.due"] = "Tähtaeg {count, plural, one {# päev} other {# päeva}}",
        });
        services.AddTranslationFile("core", "en", """{ "core": { "save": "Save", "cancel": "Cancel" } }""");
        extra?.Invoke(services);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void Falls_back_from_region_to_language_to_default()
    {
        var t = Build().GetRequiredService<ITranslations>();
        Assert.Equal("Arve", t.Get("sales.invoice", "et-EE").Text);
        Assert.Equal("et", t.Get("sales.invoice", "et-EE").Culture);
        Assert.Equal("English only", t.Get("sales.only_en", "et").Text);
        var missing = t.Get("nope", "et");
        Assert.False(missing.Found);
        Assert.Equal("nope", missing.Text);
    }

    [Fact]
    public void Formats_plurals_by_culture_and_exact_values()
    {
        var t = Build().GetRequiredService<ITranslations>();
        var args = (int n) => new Dictionary<string, object?> { ["count"] = n };
        Assert.Equal("Due in today", t.Format("sales.due", "en", args(0)));
        Assert.Equal("Due in 1 day", t.Format("sales.due", "en", args(1)));
        Assert.Equal("Due in 5 days", t.Format("sales.due", "en", args(5)));
        Assert.Equal("Tähtaeg 1 päev", t.Format("sales.due", "et", args(1)));
        Assert.Equal("Tähtaeg 2 päeva", t.Format("sales.due", "et", args(2)));
    }

    [Fact]
    public void Floating_point_counts_keep_the_number_a_person_means()
    {
        Assert.Equal((19.99m, 0.3m, 0.1m), (Decimals.From(19.99), Decimals.From(0.1 + 0.2), Decimals.From(0.1f)));
        Assert.Equal("Due in 1.5 days", Build().GetRequiredService<ITranslations>().Format("sales.due", "en", new Dictionary<string, object?> { ["count"] = 1.5 }));
    }

    [Fact]
    public void Formats_positional_and_named_arguments_in_the_culture()
    {
        var t = Build().GetRequiredService<ITranslations>();
        Assert.Equal("Total 1,234.50 for {customer}", t.Format("sales.total", "en", 1234.5m));
        Assert.Equal("Total 1 234,50 for {customer}".Replace(" ", " "), t.Format("sales.total", "et", 1234.5m).Replace(" ", " "));
    }

    [Fact]
    public void Plural_rules_follow_cldr_for_slavic_and_baltic_languages()
    {
        var pl = CultureInfo.GetCultureInfo("pl");
        Assert.Equal("one", PluralRules.Category(pl, 1));
        Assert.Equal("few", PluralRules.Category(pl, 3));
        Assert.Equal("many", PluralRules.Category(pl, 12));
        Assert.Equal("few", PluralRules.Category(pl, 22));
        var lv = CultureInfo.GetCultureInfo("lv");
        Assert.Equal("zero", PluralRules.Category(lv, 10));
        Assert.Equal("one", PluralRules.Category(lv, 21));
        Assert.Equal("other", PluralRules.Category(CultureInfo.GetCultureInfo("en"), 1.5m));
    }

    [Fact]
    public void Reports_keys_missing_in_shipped_cultures()
    {
        var missing = Build().GetRequiredService<ITranslations>().Missing();
        Assert.Contains(missing, m => m is { Key: "sales.only_en", Culture: "et", Area: "sales" });
        Assert.Contains(missing, m => m is { Key: "core.save", Culture: "ar", Area: "core" });
        Assert.DoesNotContain(missing, m => m is { Key: "sales.invoice", Culture: "et" });
    }

    [Fact]
    public void Catalog_applies_fallbacks()
    {
        var catalog = Build().GetRequiredService<ITranslations>().Catalog("et-EE");
        Assert.Equal("Arve", catalog["sales.invoice"]);
        Assert.Equal("Save", catalog["core.save"]);
    }

    [Fact]
    public void Two_areas_may_not_define_the_same_key()
    {
        var provider = Build(s => s.AddTranslations("other", "en", new Dictionary<string, string> { ["sales.invoice"] = "x" }));
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<ITranslations>());
    }

    [Fact]
    public void String_localizer_reads_the_current_ui_culture()
    {
        var provider = Build(s => s.AddBabelLocalization());
        var localizer = provider.GetRequiredService<IStringLocalizer<BabelTests>>();
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("et-EE");
            Assert.Equal("Arve", localizer["sales.invoice"].Value);
            Assert.True(localizer["nope"].ResourceNotFound);
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [Fact]
    public void Per_resource_keys_read_the_resources_embedded_files_and_fall_back_like_resx()
    {
        var provider = Build(s => s.AddTranslationResources(typeof(BabelTests).Assembly).AddBabelLocalization(perResourceKeys: true));
        var localizer = provider.GetRequiredService<IStringLocalizer<SampleStrings>>();
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("et-EE");
            Assert.Equal("Salvesta arve", localizer["Save"].Value);
            Assert.Equal("Hello Mari", localizer["Greeting", "Mari"].Value);   // Estonian missing: English
            Assert.Equal("Missing", localizer["Missing"].Value);                 // unknown: the name, as .resx did
            Assert.True(localizer["Missing"].ResourceNotFound);
            Assert.Contains("Save", localizer.GetAllStrings(true).Select(s => s.Name));
            Assert.DoesNotContain(localizer.GetAllStrings(true), s => s.Name.StartsWith("sales.", StringComparison.Ordinal));
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [Fact]
    public void Escaped_braces_and_unknown_placeholders_are_kept()
    {
        Assert.Equal("{literal} {x}", MessageFormat.Format("{{literal}} {x}", CultureInfo.InvariantCulture, _ => (false, null), _ => (false, null)));
    }

    [Fact]
    public void Direction_follows_the_script()
    {
        Assert.Equal("rtl", TextDirection.Of("ar"));
        Assert.Equal("ltr", TextDirection.Of("et"));
    }

    [Fact]
    public void Translation_files_flatten_nested_objects_and_reject_non_text()
    {
        Assert.Equal("Save", TranslationFiles.Parse("""{"a":{"b":"Save"}}""")["a.b"]);
        Assert.Throws<FormatException>(() => TranslationFiles.Parse("""{"a":1}"""));
    }
}

public sealed class SampleStrings;
