using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Tests.Localization;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Localization;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// The visitor strings: CLDR plural categories, the culture chain from the page language to the site default to the shipped English, site
/// resources and replacement localizers, placeholder encoding and checks, the missing-key warning, and registration.
/// </summary>
public sealed class LocalizationTests
{
    private static readonly JsonDocument Vectors = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "plural-vectors.json")));

    public static TheoryData<string> VectorLocales() => [.. Vectors.RootElement.GetProperty("locales").EnumerateObject().Select(locale => locale.Name)];

    [Theory]
    [MemberData(nameof(VectorLocales))]
    public void PluralCategories_MatchTheSharedCldrVectors(string locale)
    {
        var counts = Vectors.RootElement.GetProperty("counts").EnumerateArray().Select(count => count.GetInt64());
        var expected = Vectors.RootElement.GetProperty("locales").GetProperty(locale).EnumerateArray().Select(category => category.GetString());

        var actual = counts.Select(count => SuitePluralRules.Category(CultureInfo.GetCultureInfo(locale), count).ToString().ToLowerInvariant());

        Assert.Equal(SuitePluralRules.CldrVersion, Vectors.RootElement.GetProperty("cldrVersion").GetString());
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("de-CH", 1, "One")]
    [InlineData("de-CH", 2, "Other")]
    [InlineData("arn-CL", 1, "Other")]
    public void PluralCategory_OfACultureCldrDoesNotList_ComesFromItsParentLanguage_ThenOther(string culture, long count, string expected) =>
        Assert.Equal(expected, SuitePluralRules.Category(CultureInfo.GetCultureInfo(culture), count).ToString());

    [Fact]
    public void SiteSetWithoutTheCountsCategory_UsesItsOwnOtherString_NotTheShippedEnglish()
    {
        var (text, _) = Build("de-DE", null, services => services.AddLuceneSuiteStrings<SiteStrings>());

        Assert.Equal("1 Ergebnisse", Html(text.Count(LuceneSuiteStringKeys.ResultsCount, 1)));
        Assert.Equal("1.234 Ergebnisse", Html(text.Count(LuceneSuiteStringKeys.ResultsCount, 1234)));
    }

    [Theory]
    [InlineData("de-AT", null, "Alle Filter entfernen")]
    [InlineData("fr-FR", "de-DE", "Alle Filter entfernen")]
    [InlineData("fr-FR", null, "Clear all filters")]
    [InlineData("en-US", "de-DE", "Clear all filters")]
    public void CultureChain_RequestCultureAndParents_ThenSiteDefault_ThenShippedEnglish(string request, string? siteDefault, string expected)
    {
        var (text, _) = Build(request, siteDefault, services => services.AddLuceneSuiteStrings<SiteStrings>());

        Assert.Equal(expected, Html(text.Text(LuceneSuiteStringKeys.FiltersClearAll)));
        // A key the site does not translate keeps the shipped English in every culture.
        Assert.Equal("Filters", Html(text.Text(LuceneSuiteStringKeys.FiltersAriaLabel)));
    }

    // Bug: a declared label skips the chain the Suite's strings use (a de-AT page misses the de entry, a French page the site default), or an
    // English page takes another language's label.
    [Theory]
    [InlineData("de-AT", null, "Preis")]
    [InlineData("fr-FR", "de-DE", "Preis")]
    [InlineData("fr-FR", null, "Price")]
    [InlineData("en-US", "de-DE", "Price")]
    public void DeclaredLabel_IsTheSiteStringKeyedByItsText_InTheCultureChain_ElseTheTextAsWritten(string request, string? siteDefault, string expected)
    {
        var (text, _) = Build(request, siteDefault, services => services.AddLuceneSuiteStrings<SiteStrings>());

        Assert.Equal(expected, text.Label("Price"));
    }

    // Bug: a label without an entry, or a site without string resources, shows something other than the text as written, or the label is
    // reported as a missing key.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeclaredLabelWithoutAnEntry_IsTheTextAsWritten_AndNotReportedMissing(bool siteStrings)
    {
        var (text, log) = Build("de-DE", null, services =>
        {
            if (siteStrings)
            {
                services.AddLuceneSuiteStrings<SiteStrings>();
            }
        });

        Assert.Equal("Brand", text.Label("Brand"));
        Assert.Equal(siteStrings ? "Preis" : "Price", text.Label("Price"));
        Assert.DoesNotContain(log.Entries, entry => entry.Value("Keys")?.Contains("Brand", StringComparison.Ordinal) == true || entry.Value("Key") == "Brand");
    }

    [Fact]
    public void Placeholders_AreFilledByName_WithTheStringAndEveryTextValueEncoded_AndTheCountInThePageCulture()
    {
        var site = new DictionaryLocalizer(new() { ["de-DE"] = new() { ["Results.CountFor.Other"] = "{count} <b>Ergebnisse</b> für „{query}“" } });
        var (text, _) = Build("de-DE", null, services => services.AddLuceneSuiteStrings<SiteStrings>().AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));

        string html = Html(text.Count(LuceneSuiteStringKeys.ResultsCountFor, 1234, ("query", "<script>alert(1)</script>")));

        Assert.Equal("1.234 &lt;b&gt;Ergebnisse&lt;/b&gt; für „&lt;script&gt;alert(1)&lt;/script&gt;“", html);
    }

    [Fact]
    public void HtmlContentValues_AreWrittenAsGiven()
    {
        var (text, _) = Build("en-US", null, _ => { });

        Assert.Equal("Did you mean <a href=\"/x\">oak</a>?", Html(text.Text(LuceneSuiteStringKeys.DidYouMean, ("suggestion", new HtmlString("<a href=\"/x\">oak</a>")))));
    }

    [Theory]
    [InlineData(LuceneSuiteStringKeys.ResultsCount, "Results.Count.Other", "{count} Treffer für {suche}", "5 results")]
    [InlineData(LuceneSuiteStringKeys.ResultsCount, "Results.Count.Other", "Ergebnisse", "5 results")]
    [InlineData(LuceneSuiteStringKeys.ResultsCountFor, "Results.CountFor.Other", "{count} Treffer", "5 results for “oak”")]
    [InlineData(LuceneSuiteStringKeys.DidYouMean, "DidYouMean", "Meinten Sie?", "Did you mean oak?")]
    [InlineData(LuceneSuiteStringKeys.FilterClear, "Filter.Clear", "Entfernen {label} {count}", "Clear oak")]
    public void SiteStringWithAnUnknownOrMissingPlaceholder_ShowsTheShippedEnglish_AndIsLoggedOncePerCultureAndKey(string key, string siteKey, string template, string expected)
    {
        var site = new DictionaryLocalizer(new() { ["de-DE"] = new() { [siteKey] = template } });
        var (text, log) = Build("de-DE", null, services => services.AddLuceneSuiteStrings<SiteStrings>().AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));
        string Render() => Html(LuceneSuiteStringKeys.Plurals.Contains(key)
            ? text.Count(key, 5, ("query", "oak"))
            : text.Text(key, ("suggestion", "oak"), ("label", "oak")));

        string first = Render();
        string second = Render();

        Assert.Equal(expected, first);
        Assert.Equal(first, second);
        var warning = Assert.Single(log.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal(key, warning.Value("Key"));
        Assert.Equal("de-DE", warning.Value("Culture"));
    }

    [Fact]
    public void MissingSiteKeys_AreLoggedOncePerCulture_NamingTheCultureAndEveryMissingKey()
    {
        var (text, log) = Build("de-DE", null, services => services.AddLuceneSuiteStrings<CompleteStrings>());

        Assert.Equal("de Filters.AriaLabel", Html(text.Text(LuceneSuiteStringKeys.FiltersAriaLabel)));
        Assert.Equal("To", Html(text.Text(LuceneSuiteStringKeys.RangeTo)));
        _ = Html(text.Text(LuceneSuiteStringKeys.PaginationNext));

        var warning = Assert.Single(log.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal("de-DE", warning.Value("Culture"));
        Assert.Equal("Pagination.Next, Range.To, Results.Count.One", warning.Value("Keys"));
        Assert.StartsWith("Lucene Suite site strings for culture", warning.Value("{OriginalFormat}"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutSiteStrings_NothingIsLogged(bool englishPage)
    {
        var (text, log) = Build(englishPage ? "en-US" : "de-DE", null, _ => { });

        Assert.Equal("Clear all filters", Html(text.Text(LuceneSuiteStringKeys.FiltersClearAll)));
        Assert.Empty(log.Entries);
    }

    [Fact]
    public void AReplacementLocalizer_AnswersEveryKeyInTheRequestCulture_WithTheShippedEnglishForKeysItLacks()
    {
        var site = new DictionaryLocalizer(new()
        {
            ["de-DE"] = new() { ["Filters.ClearAll"] = "Alles entfernen" },
        });
        var (text, _) = Build("de-DE", null, services => services.AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));

        Assert.Equal("Alles entfernen", Html(text.Text(LuceneSuiteStringKeys.FiltersClearAll)));
        Assert.Equal("Filters", Html(text.Text(LuceneSuiteStringKeys.FiltersAriaLabel)));
        Assert.Contains("Filters.AriaLabel", site.Asked);
    }

    [Fact]
    public void HostResourcesPath_HidesNoShippedString_AndLocatesTheSiteResource()
    {
        static void HostPath(IServiceCollection services) => services.AddLocalization(o => o.ResourcesPath = "Resources").AddLuceneSuiteStrings<PathStrings>();
        // One request at a time: the HTTP context accessor is shared by every application in the process.
        var (german, _) = Build("de-DE", null, HostPath);
        Assert.Equal("Alle Filter entfernen (Ressourcenpfad)", Html(german.Text(LuceneSuiteStringKeys.FiltersClearAll)));

        var (english, _) = Build("en-US", null, HostPath);
        Assert.All(LuceneSuiteStrings.ShippedKeys.Where(key => !key.StartsWith("Results.Count", StringComparison.Ordinal)),
            key => Assert.Equal(Expected(LuceneSuiteStrings.ShippedString(key)!), Html(english.Text(key, ("label", "x"), ("suggestion", "x"), ("words", "x"), ("filters", "x"), ("text", "x"), ("count", 7)))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SiteStrings_ApplyWhicheverRegistrationComesFirst(bool stringsFirst)
    {
        var (text, _) = Build("de-DE", null, services =>
        {
            services.AddLuceneSuite();
            if (stringsFirst)
            {
                services.AddLuceneSuiteStrings<SiteStrings>().AddLuceneSuiteWidgets();
            }
            else
            {
                services.AddLuceneSuiteWidgets().AddLuceneSuiteStrings<SiteStrings>();
            }
        });

        Assert.Equal("Alle Filter entfernen", Html(text.Text(LuceneSuiteStringKeys.FiltersClearAll)));
    }

    [Fact]
    public void ASecondSiteResource_StopsRegistration_NamingBothTypes_WhileRepeatingTheSameOneIsHarmless()
    {
        var services = new ServiceCollection().AddLuceneSuiteStrings<SiteStrings>().AddLuceneSuiteStrings<SiteStrings>();

        var error = Assert.Throws<InvalidOperationException>(() => services.AddLuceneSuiteStrings<PathStrings>());

        Assert.Contains(typeof(SiteStrings).FullName!, error.Message, StringComparison.Ordinal);
        Assert.Contains(typeof(PathStrings).FullName!, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRequestsCultures_AreReadOncePerRequest()
    {
        var cultures = new FixedCultures("de-DE", "de-DE");
        var (text, _) = Build("de-DE", null, services => services.AddLuceneSuiteStrings<SiteStrings>().AddSingleton<ISuiteLanguageCultures>(cultures));

        for (int i = 0; i < 5; i++)
        {
            _ = Html(text.Count(LuceneSuiteStringKeys.ResultsCount, i));
        }

        Assert.Equal(1, cultures.Reads);
    }

    [Fact]
    public void OutsideKentico_TheRequestCultureIsTheCurrentUICulture()
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var context = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };

            Assert.Equal(new SuiteCultures(CultureInfo.GetCultureInfo("de-DE"), null), new KenticoLanguageCultures().Get(context));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Theory]
    [InlineData("pl-PL", null, "one,few,many,other", "{count} sugestie")]
    [InlineData("de-DE", "pl-PL", "one,few,many,other", "{count} sugestie")]
    [InlineData("de-DE", null, "one,other", "{count} suggestions available")]
    public void ScriptStrings_APluralKeyHoldsTheCategoriesOfTheLanguageItsStringsCameFrom(string request, string? siteDefault, string categories, string few)
    {
        var site = new DictionaryLocalizer(new()
        {
            ["pl-PL"] = new()
            {
                ["Suggestions.Available.One"] = "{count} sugestia",
                ["Suggestions.Available.Few"] = "{count} sugestie",
                ["Suggestions.Available.Many"] = "{count} sugestii",
                ["Suggestions.Available.Other"] = "{count} sugestii",
            },
        });
        var (text, _) = Build(request, siteDefault, services => services.AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));

        var plural = JsonNode.Parse(text.Script().Json)![LuceneSuiteStringKeys.SuggestionsAvailable]!.AsObject();

        Assert.Equal(categories, string.Join(',', plural.Select(entry => entry.Key)));
        Assert.Equal(few, (plural["few"] ?? plural["other"])!.GetValue<string>());
    }

    [Fact]
    public void ScriptStrings_APluralSetWithAnInvalidTemplate_IsTheShippedEnglishForTheWholeKey_AndIsLoggedOnce()
    {
        var site = new DictionaryLocalizer(new() { ["de-DE"] = new() { ["Suggestions.Available.One"] = "Ein Vorschlag", ["Suggestions.Available.Other"] = "{count} Vorschläge" } });
        var (text, log) = Build("de-DE", null, services => services.AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));

        string first = text.Script().Json;
        string second = text.Script().Json;

        var plural = JsonNode.Parse(first)![LuceneSuiteStringKeys.SuggestionsAvailable]!;
        Assert.Equal("{count} suggestion available", plural["one"]!.GetValue<string>());
        Assert.Equal("{count} suggestions available", plural["other"]!.GetValue<string>());
        Assert.Equal(first, second);
        var warning = Assert.Single(log.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal(LuceneSuiteStringKeys.SuggestionsAvailable, warning.Value("Key"));
    }

    [Theory]
    [InlineData(LuceneSuiteStringKeys.DidYouMean, "Meinten Sie {vorschlag}?", "Did you mean {suggestion}?")]
    [InlineData(LuceneSuiteStringKeys.DidYouMean, "Meinten Sie?", "Did you mean {suggestion}?")]
    [InlineData(LuceneSuiteStringKeys.AutocompleteRecent, "Letzte {count}", "Recent searches")]
    public void ScriptStrings_AStringWithAnUnknownOrMissingPlaceholder_IsTheShippedEnglish_AndIsLoggedOnce(string key, string template, string expected)
    {
        var site = new DictionaryLocalizer(new() { ["de-DE"] = new() { [key] = template } });
        var (text, log) = Build("de-DE", null, services => services.AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));

        string first = text.Script().Json;
        string second = text.Script().Json;

        Assert.Equal(expected, JsonNode.Parse(first)![key]!.GetValue<string>());
        Assert.Equal(first, second);
        var warning = Assert.Single(log.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal(key, warning.Value("Key"));
    }

    [Theory]
    [InlineData("de-CH", "de-CH")]
    [InlineData("", "en")]
    public void ScriptLanguage_IsTheRequestCulture_OrEnglishForTheInvariantCulture(string request, string language)
    {
        var (text, _) = Build(request, null, _ => { });

        Assert.Equal(language, text.Script().Language);
    }

    /// <summary>The text service of a fresh application whose request has the given cultures, after <paramref name="configure"/>.</summary>
    private static (LuceneSuiteText Text, RecordingProvider Log) Build(string request, string? siteDefault, Action<IServiceCollection> configure)
    {
        var log = new RecordingProvider();
        var services = new ServiceCollection().AddLogging(logging => logging.AddProvider(log));
        configure(services);
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(LuceneSuiteText)))
        {
            services.AddLuceneSuite().AddLuceneSuiteWidgets();
        }

        if (!services.Any(descriptor => descriptor.ImplementationInstance is FixedCultures))
        {
            services.AddSingleton<ISuiteLanguageCultures>(new FixedCultures(request, siteDefault));
        }

        var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { RequestServices = provider };
        return (provider.GetRequiredService<LuceneSuiteText>(), log);
    }

    /// <summary>The HTML of <paramref name="content"/> as a view writes it.</summary>
    private static string Html(IHtmlContent content)
    {
        using var writer = new StringWriter();
        content.WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }

    /// <summary>A shipped string with its placeholders filled with "x", HTML-encoded as the views write it.</summary>
    private static string Expected(string template) =>
        HtmlEncoder.Create(System.Text.Unicode.UnicodeRanges.All).Encode(template.Replace("{label}", "x").Replace("{suggestion}", "x").Replace("{words}", "x").Replace("{filters}", "x").Replace("{text}", "x").Replace("{count}", "7"));

    /// <summary>Fixed cultures of every request, as Kentico's language lookup would report them; counts its reads.</summary>
    private sealed class FixedCultures(string request, string? siteDefault) : ISuiteLanguageCultures
    {
        public int Reads { get; private set; }

        public SuiteCultures Get(HttpContext context)
        {
            Reads++;
            return new(CultureInfo.GetCultureInfo(request), siteDefault is null ? null : CultureInfo.GetCultureInfo(siteDefault));
        }
    }

    /// <summary>A site's own localizer over strings per culture name, as one reading a database would be; records the keys it was asked for.</summary>
    internal sealed class DictionaryLocalizer(Dictionary<string, Dictionary<string, string>> strings) : IStringLocalizer<LuceneSuiteStrings>
    {
        public List<string> Asked { get; } = [];

        public LocalizedString this[string name]
        {
            get
            {
                Asked.Add(name);
                return strings.TryGetValue(CultureInfo.CurrentUICulture.Name, out var set) && set.TryGetValue(name, out string? value)
                    ? new(name, value)
                    : new(name, name, resourceNotFound: true);
            }
        }

        public LocalizedString this[string name, params object[] arguments] => this[name];

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    /// <summary>Records every log entry with its structured values.</summary>
    internal sealed class RecordingProvider : ILoggerProvider
    {
        public List<Entry> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new Logger(this);

        public void Dispose()
        {
        }

        /// <summary>One entry: its level and its structured values, the message template under <c>{OriginalFormat}</c>.</summary>
        internal sealed record Entry(LogLevel Level, IReadOnlyList<KeyValuePair<string, object?>> Values)
        {
            public string? Value(string name) => Values.FirstOrDefault(pair => pair.Key == name).Value?.ToString();
        }

        private sealed class Logger(RecordingProvider provider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (provider.Entries)
                {
                    provider.Entries.Add(new(logLevel, state as IReadOnlyList<KeyValuePair<string, object?>> ?? []));
                }
            }
        }
    }
}
