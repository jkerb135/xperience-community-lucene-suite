using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Tests.Localization;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Localization;
using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;

using DictionaryLocalizer = XperienceCommunity.Lucene.Suite.Tests.LocalizationTests.DictionaryLocalizer;
using HeaderCultures = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.HeaderCultures;
using Host = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.Host;
using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The components in the page language: site strings, culture-formatted counts, the search box label, the relevance label and the editor placeholders.</summary>
public sealed partial class SuiteSearchComponentsTests
{
    [Fact]
    public async Task Localization_GermanPage_ShowsTheSitesGermanStringsWithGermanNumbers_AndTheShippedEnglishForEveryOtherKey()
    {
        await using var host = await Start(searcher: Bulk.Value, services: collection => collection.AddLuceneSuiteStrings<SiteStrings>());

        string german = await GetIn(host, "?price=..2000&part=all", "de-DE");
        string english = await GetIn(host, "?price=..2000&part=all", "en-US");

        Assert.Equal("<p class=\"lucene-suite-results__status\">1.001 Ergebnisse</p>", Region(german, "stats"));
        Assert.Contains(">Alle Filter entfernen</a>", Region(german, "filters"));
        Assert.Contains("<nav class=\"lucene-suite-facets\" aria-label=\"Filters\">", Region(german, "filters"));
        Assert.Contains("aria-label=\"Apply price\">Apply</button>", Region(german, "filters"));
        Assert.Contains("rel=\"next nofollow\">Next</a>", Region(german, "pagination"));

        Assert.Equal("<p class=\"lucene-suite-results__status\">1,001 results</p>", Region(english, "stats"));
        Assert.Contains(">Clear all filters</a>", Region(english, "filters"));
    }

    [Fact]
    public async Task Localization_QueryInATranslatedCount_IsEncodedInsideTheString()
    {
        var site = new DictionaryLocalizer(new() { ["de-DE"] = new() { ["Results.CountFor.One"] = "{count} Ergebnis für „{query}“" } });
        await using var host = await Start(services: collection => collection.AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));

        string stats = Region(await GetIn(host, "?q=" + Uri.EscapeDataString("oak <script>") + "&part=stats", "de-DE"), "stats");

        Assert.Equal("<p class=\"lucene-suite-results__status\">1 Ergebnis für „oak &lt;script&gt;“</p>", stats);
    }

    [Fact]
    public async Task Localization_SiteStringsMissingAPlaceholderOfTheirKey_ShowTheShippedEnglish_InTheComponentsAndTheSearchBoxScriptStrings()
    {
        var site = new DictionaryLocalizer(new()
        {
            ["de-DE"] = new() { ["DidYouMean"] = "Meinten Sie?", ["Results.CountFor.One"] = "{count} Ergebnis", ["Results.CountFor.Other"] = "{count} Ergebnisse" },
        });
        await using var host = await Start(search: o => o.UseSearch<HostileSuggestingSearch>(),
            services: collection => collection.AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));

        string page = await GetIn(host, "?q=chisel&part=all", "de-DE");

        Assert.StartsWith("<p class=\"lucene-suite-did-you-mean\">Did you mean <a href=", Region(page, "did-you-mean"), StringComparison.Ordinal);
        Assert.Matches("^<p class=\"lucene-suite-results__status\">[0-9.]+ results? for “chisel”</p>$", Region(page, "stats"));
        Assert.Equal("Did you mean {suggestion}?", ScriptStrings(Region(page, "box"))[LuceneSuiteStringKeys.DidYouMean]!.GetValue<string>());
    }

    [Theory]
    [InlineData("tag")]
    [InlineData("html")]
    public async Task Localization_SearchBoxWithoutALabel_TakesTheLabelString_WhileAGivenLabelIsWrittenAsGiven(string helper)
    {
        var site = new DictionaryLocalizer(new() { ["de-DE"] = new() { ["SearchBox.Label"] = "Suchen" } });
        await using var host = await Start(services: collection => collection.AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));

        string fallback = Region(await GetIn(host, $"?part=box&helper={helper}&label=default", "de-DE"), "box");
        string given = Region(await GetIn(host, $"?part=box&helper={helper}", "de-DE"), "box");

        Assert.Contains("<span class=\"lucene-suite-search-box__label-text\">Suchen</span>", fallback);
        Assert.Contains("type=\"submit\">Suchen</button>", fallback);
        Assert.Contains("<span class=\"lucene-suite-search-box__label-text\">Search</span>", given);
        Assert.Contains("type=\"submit\">Search</button>", given);
    }

    [Theory]
    [InlineData("de-DE", "Relevanz")]
    [InlineData("en-US", "Relevance")]
    public async Task Localization_RelevanceOptionWithoutADeclaredLabel_TakesTheRelevanceString_OnThePageAndInTheEndpoint(string culture, string label)
    {
        var site = new DictionaryLocalizer(new() { ["de-DE"] = new() { ["Sort.Relevance"] = "Relevanz" } });
        await using var host = await Start(services: collection => collection.AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));

        string filters = Region(await GetIn(host, "?q=chisel&part=all", culture), "filters");
        var options = SortOptions(await GetIn(host, "?q=chisel", culture, Api));

        Assert.Contains($"<option value=\"\" selected=\"selected\">{label}</option>", filters);
        Assert.Equal(label, options[0]!["label"]!.GetValue<string>());
        Assert.All(options, option => Assert.False(string.IsNullOrEmpty(option!["label"]?.GetValue<string>())));
    }

    // Bug: a declared heading, sort option label or relevance label stays English on a German page, the page and the endpoint disagree,
    // the endpoint translates only after a search, or a culture or site without the entry loses the text as written.
    [Theory]
    [InlineData("de-DE", true, true)]
    [InlineData("en-US", true, false)]
    [InlineData("de-DE", false, false)]
    public async Task Localization_DeclaredSortLabels_ComeFromTheSiteStringsKeyedByTheirText_OnThePageAndInTheEndpoint(string culture, bool siteStrings, bool german)
    {
        var strings = new Dictionary<string, string> { ["Sort"] = "Sortierung", ["Best match"] = "Beste Treffer", ["Price: low to high"] = "Preis: aufsteigend" };
        var labeled = SuiteSearchDefinition<ProductDocument>.Create(Index, b => b
            .Filter<SortFilter>("sort", new SortFilterProperties { RelevanceLabel = "Best match" }.Option("price", nameof(ProductDocument.Price), label: "Price: low to high"))
            .Label("sort", "Sort"));
        await using var host = await Start(map: app => app.MapLuceneSuiteSearch("/api/labeled", "Labeled"), services: collection =>
        {
            collection.AddLuceneSuiteSearch("Labeled", labeled);
            if (siteStrings)
            {
                collection.AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(new DictionaryLocalizer(new() { ["de-DE"] = strings }));
            }
        });
        string Shown(string text) => german ? strings[text] : text;

        string filters = Region(await GetIn(host, "?q=chisel", culture, "/test/widget/filters/Labeled/all"), "filters");
        var sort = JsonNode.Parse(await GetIn(host, "?q=chisel", culture, "/api/labeled"))!["filters"]![0]!;
        var notSearched = JsonNode.Parse(await GetIn(host, string.Empty, culture, "/api/labeled"))!["filters"]![0]!;

        Assert.Contains($">{Shown("Sort")}</label>", filters);
        Assert.Contains($"<option value=\"\" selected=\"selected\">{Shown("Best match")}</option>", filters);
        Assert.Contains($"<option value=\"price\">{Shown("Price: low to high")}</option>", filters);
        Assert.Contains($"aria-label=\"Apply {Shown("Sort")}\">", filters);
        Assert.Equal(Shown("Sort"), sort["label"]!.GetValue<string>());
        Assert.Equal([Shown("Best match"), Shown("Price: low to high")], sort["options"]!.AsArray().Select(option => option!["label"]!.GetValue<string>()));
        Assert.Equal(Shown("Sort"), notSearched["label"]!.GetValue<string>());
    }

    [Fact]
    public async Task Localization_EditModePlaceholders_ComeFromTheEditorStrings()
    {
        await using var host = await Start(services: collection => collection.AddSingleton<ISuiteEditorStrings>(new KeyEditorStrings()));

        string html = await Get(host, "?part=all", edit: true);

        Assert.Equal($"<p class=\"lucene-suite-facets__placeholder\">[{WidgetSearch.FiltersPlaceholderKey}]</p>", Region(html, "filters"));
        Assert.Equal($"<p class=\"lucene-suite-results__placeholder\">[{WidgetSearch.ResultsPlaceholderKey}]</p>", Region(html, "hits"));
    }

    [Theory]
    [InlineData(false, "en-US")]
    [InlineData(true, "en-US")]
    [InlineData(false, "de-DE")]
    [InlineData(true, "de-DE")]
    public async Task SearchBox_CarriesThePageLanguage_AndEveryScriptStringInIt_WithAndWithoutSuggestions(bool suggestions, string culture)
    {
        var site = new DictionaryLocalizer(new()
        {
            ["de-DE"] = new()
            {
                ["Autocomplete.Recent"] = "Letzte Suchen",
                ["Suggestions.Available.One"] = "{count} Vorschlag verfügbar",
                ["Suggestions.Available.Other"] = "{count} Vorschläge verfügbar",
            },
        });
        await using var host = await Start(o => o.SuggestionIndexes = suggestions ? [Index] : [],
            services: collection => collection.AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));

        string page = await GetIn(host, "?part=box", culture);
        string box = Region(page, "box");
        var strings = ScriptStrings(box);

        bool german = culture == "de-DE";
        Assert.Equal(suggestions, box.Contains("data-lucene-suite-suggest=", StringComparison.Ordinal));
        Assert.Contains($" lang=\"{culture}\" data-lucene-suite-strings=\"", box);
        Assert.Single(Regex.Matches(page, "data-lucene-suite-strings"));
        Assert.Equal(LuceneSuiteText.ScriptKeys, strings.Select(entry => entry.Key));
        Assert.Equal(german ? "Letzte Suchen" : "Recent searches", strings[LuceneSuiteStringKeys.AutocompleteRecent]!.GetValue<string>());
        Assert.Equal("Recent searches cleared", strings[LuceneSuiteStringKeys.AutocompleteRecentCleared]!.GetValue<string>());
        Assert.Equal("Did you mean {suggestion}?", strings[LuceneSuiteStringKeys.DidYouMean]!.GetValue<string>());
        Assert.Equal(german ? "{count} Vorschlag verfügbar" : "{count} suggestion available", strings[LuceneSuiteStringKeys.SuggestionsAvailable]!["one"]!.GetValue<string>());
        Assert.Equal(german ? "{count} Vorschläge verfügbar" : "{count} suggestions available", strings[LuceneSuiteStringKeys.SuggestionsAvailable]!["other"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("Letzte \" onfocus=\"alert(1)")]
    [InlineData("</form><script>alert(1)</script>")]
    [InlineData("&quot; ' & <")]
    public async Task SearchBoxScriptStrings_StayInsideTheAttribute_WhateverASiteStringHolds(string recent)
    {
        var site = new DictionaryLocalizer(new() { ["de-DE"] = new() { ["Autocomplete.Recent"] = recent } });
        await using var host = await Start(services: collection => collection.AddSingleton<IStringLocalizer<LuceneSuiteStrings>>(site));

        string box = Region(await GetIn(host, "?part=box", "de-DE"), "box");

        Assert.Equal(recent, ScriptStrings(box)[LuceneSuiteStringKeys.AutocompleteRecent]!.GetValue<string>());
        Assert.Single(Regex.Matches(box, "</form>"));
        Assert.DoesNotContain("<script>", box, StringComparison.Ordinal);
        Assert.DoesNotContain("onfocus=\"", box, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("10,50")]
    [InlineData("1.000,5")]
    public async Task ARangeBoundInAGermanNumberFormat_IsAnInvalidSearch_OnTheGermanPageAndAt400FromTheEndpoint(string bound)
    {
        await using var host = await Start();

        string hits = Region(await GetIn(host, $"?q=chisel&price.min={Uri.EscapeDataString(bound)}&part=hits", "de-DE"), "hits");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Api}?q=chisel&price={Uri.EscapeDataString(bound)}..2000");
        request.Headers.Add(HeaderCultures.Header, "de-DE");
        var response = await host.Client.SendAsync(request);

        Assert.Contains("<p class=\"lucene-suite-results__status\">This search could not be run. Try different words or remove some filters.</p>", hits);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>The search box form's <c>data-lucene-suite-strings</c>, HTML-decoded and parsed.</summary>
    private static JsonObject ScriptStrings(string box) =>
        JsonNode.Parse(WebUtility.HtmlDecode(Regex.Match(box, "data-lucene-suite-strings=\"([^\"]*)\"").Groups[1].Value))!.AsObject();

    /// <summary>The page at <paramref name="path"/> with <paramref name="query"/> for a request whose page language has the formatting culture <paramref name="culture"/>.</summary>
    private static async Task<string> GetIn(Host host, string query, string culture, string path = Page)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path + query);
        request.Headers.Add(HeaderCultures.Header, culture);
        var response = await host.Client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }

    /// <summary>The options of the sort filter in an endpoint response.</summary>
    private static JsonArray SortOptions(string json) =>
        JsonNode.Parse(json)!["filters"]!.AsArray().Single(filter => filter!["name"]!.GetValue<string>() == "sort")!["options"]!.AsArray();

    /// <summary>Editor strings that show their key, so a test sees which key a view asked for.</summary>
    private sealed class KeyEditorStrings : ISuiteEditorStrings
    {
        public string Get(HttpContext context, string key) => $"[{key}]";
    }
}
