using System.Net;
using System.Text.Json;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Typos;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

using Host = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.Host;
using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// A request's language on an index holding several languages: it binds hits, pins, totals, facets and the Did you mean check, and pages and
/// endpoints fill it in from the visitor's language.
/// </summary>
public sealed class SuiteLanguageScopeTests
{
    private const string Index = "language-scope-test";
    private const string Category = "Category";
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);

    // Items 0..3 each have an "en" and a "de" document titled "chisel i"; Kind is tools for even i, Shelf is "a" for i < 2, Category is Coffee
    // for i < 2 and Tea otherwise. EnglishOnly has an "en" document only.
    private static readonly Guid[] Items = [.. Enumerable.Range(0, 4).Select(_ => Guid.NewGuid())];
    private static readonly Guid EnglishOnly = Guid.NewGuid();
    private static readonly (IndexSearcher Searcher, DrillSideways DrillSideways, FacetsConfig Config) Faceted = Build();

    [Fact]
    public void ALanguage_LimitsHitsTotalAndFacetCounts_AndNoLanguageSearchesEveryLanguage()
    {
        var german = Search(Request() with { LanguageName = "de" });
        var english = Search(Request() with { LanguageName = "en" });
        var every = Search(Request());

        Assert.Equal(4, german.TotalHits);
        Assert.All(german.Hits, hit => Assert.Equal(["de"], hit.Fields[BaseDocumentProperties.LANGUAGE_NAME]));
        Assert.Equal((2, 2), (FacetCount(german, "Coffee"), FacetCount(german, "Tea")));
        Assert.Equal(5, english.TotalHits);
        Assert.Equal(9, every.TotalHits);
        Assert.Equal(["de", "en"], every.Hits.SelectMany(hit => hit.Fields[BaseDocumentProperties.LANGUAGE_NAME]).Distinct().Order());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APin_ShowsOnlyItsVersionInTheLanguage_AndAnItemWithoutOneIsNotPinned_WhateverTheRuleOption(bool respectFilters)
    {
        var response = Search(Request() with { LanguageName = "de" }, Pin(Items[3], 1, respectFilters), Pin(EnglishOnly, 2, respectFilters, id: 2));

        var pinned = response.Hits[0];
        Assert.Equal((Items[3], 1), (pinned.ItemGuid, pinned.PinnedByRuleId));
        Assert.Equal(["de"], pinned.Fields[BaseDocumentProperties.LANGUAGE_NAME]);
        Assert.DoesNotContain(response.Hits, hit => hit.ItemGuid == EnglishOnly);
        Assert.All(response.Hits, hit => Assert.Equal(["de"], hit.Fields[BaseDocumentProperties.LANGUAGE_NAME]));
        Assert.Equal(4, response.TotalHits);
    }

    [Fact]
    public void ADocument_MustMatchTheLanguageTheVisitorsAccessAndTheShowOnlyRestriction()
    {
        var response = Search(Request() with
        {
            LanguageName = "de",
            VisitorAccess = TestAccess.Only(new TermQuery(new Term("Kind", "tools"))),
            ShowOnly = new TermQuery(new Term("Shelf", "a")),
        });

        var hit = Assert.Single(response.Hits);
        Assert.Equal((Items[0], "de"), (hit.ItemGuid, hit.Fields[BaseDocumentProperties.LANGUAGE_NAME][0]));
        Assert.Equal(1, response.TotalHits);
    }

    [Fact]
    public void ALanguageTheIndexDoesNotHold_FindsNothing()
    {
        var response = Search(Request() with { LanguageName = "fr" });

        Assert.Equal(0, response.TotalHits);
        Assert.Empty(response.Hits);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void ABlankLanguage_IsRejected_NamingTheProperty(string blank)
    {
        var error = Assert.ThrowsAny<ArgumentException>(() => Search(Request() with { LanguageName = blank }));

        Assert.Contains(nameof(SuiteSearchRequest.LanguageName), error.Message);
    }

    // "runnig shoez" would become "running shoes", but running shoes exist only in English.
    [Fact]
    public void DidYouMean_CountsOnlyDocumentsInTheLanguage()
    {
        var searcher = new IndexSearcher(Titles(("running shoes", "en"), ("wool socks", "de"), ("trail socks", "de")));
        var service = Service([], didYouMeanBelow: 1);
        var every = Request("runnig shoez");
        var german = every with { LanguageName = "de" };

        var open = service.SearchWithRules(every, executor => executor.Search(every, Analyzer, searcher));
        var scoped = service.SearchWithRules(german, executor => executor.Search(german, Analyzer, searcher));

        Assert.Equal("running shoes", open.DidYouMean?.Text);
        Assert.Null(scoped.DidYouMean);
        Assert.False(scoped.DidYouMeanFailed);
    }

    // "running shoes" is a popular search in English only; both languages hold running shoes, so only the candidates tell them apart.
    [Fact]
    public void DidYouMean_InASearch_OffersOnlyPopularSearchesOfTheSearchedLanguage()
    {
        var searcher = new IndexSearcher(Titles(("running shoes", "en"), ("running shoes", "de")));
        var english = new SuggestionLists(SuggestionEngine.Candidates([new SuggestionRow("running shoes", 120, 0)], new SuiteSuggestionOptions()), []);
        var service = Service([], didYouMeanBelow: 1, suggestions: new FixedSuggestionLists(SuggestionLists.Empty, languages: new Dictionary<string, SuggestionLists> { ["en"] = english }));
        var inEnglish = Request("runnig shoez") with { LanguageName = "en" };
        var inGerman = inEnglish with { LanguageName = "de" };

        var englishResponse = service.SearchWithRules(inEnglish, executor => executor.Search(inEnglish, Analyzer, searcher));
        var germanResponse = service.SearchWithRules(inGerman, executor => executor.Search(inGerman, Analyzer, searcher));

        Assert.Equal(new SuiteDidYouMean("running shoes", SuiteDidYouMeanSource.PopularSearch), englishResponse.DidYouMean);
        Assert.NotEqual(SuiteDidYouMeanSource.PopularSearch, germanResponse.DidYouMean?.Source);
    }

    // "runnig shoez" would become "running shoes", which only the English documents hold.
    [Fact]
    public async Task DidYouMeanAsync_CountsOnlyDocumentsInTheLanguage_AndALanguageTheIndexDoesNotListGetsNone()
    {
        var options = SearchOptions();
        var source = new FixedSuggestionLists(
            SuggestionLists.Empty,
            indexManager: new LanguageIndexes(Index, "en", "de"),
            searchService: new CountingSearch(new IndexSearcher(Titles(("running shoes", "en"), ("wool socks", "de")))),
            indexSettings: new FixedIndexSettings(options, EffectiveIndexSettings.Defaults(options, Index) with { Typos = new TypoSettings(false, 4, 8, 0.5, 50) }),
            queryFactory: new DefaultSearchQueryFactory(Options.Create(options)));

        Assert.Equal("running shoes", (await source.DidYouMeanAsync(Index, "runnig shoez"))?.Text);
        Assert.Equal("running shoes", (await source.DidYouMeanAsync(Index, "runnig shoez", languageName: "EN"))?.Text);
        Assert.Null(await source.DidYouMeanAsync(Index, "runnig shoez", languageName: "de"));
        Assert.Null(await source.DidYouMeanAsync(Index, "runnig shoez", languageName: "fr"));
    }

    [Fact]
    public async Task OnSearching_MayChangeTheLanguage_AndTheLanguageItReturnsIsApplied()
    {
        var service = Hooked(request => request with { LanguageName = "de" });

        var response = await service.SearchAsync(Request() with { LanguageName = "en" });

        Assert.Equal(4, response.TotalHits);
        // The response names the language searched, which analytics records.
        Assert.Equal("de", response.LanguageName);
        Assert.All(response.Hits, hit => Assert.Equal(["de"], hit.Fields[BaseDocumentProperties.LANGUAGE_NAME]));
    }

    [Fact]
    public async Task OnSearching_ThatBlanksTheLanguage_FailsLikeACallerWould()
    {
        var service = Hooked(request => request with { LanguageName = " " });

        var error = await Assert.ThrowsAnyAsync<ArgumentException>(() => service.SearchAsync(Request() with { LanguageName = "de" }));

        Assert.Contains(nameof(SuiteSearchRequest.LanguageName), error.Message);
    }

    public static TheoryData<string?, string, string> EndpointTags => new()
    {
        { "de-DE", "en", "/de/oak" },
        { "dE-de", "en", "/de/oak" },
        { "de-CH", "en", "/de/oak" },
        { "de", "en", "/de/oak" },
        { "en-US", "de", "/en/oak" },
        { null, "de", "/de/oak" },
        { null, "en", "/en/oak" },
    };

    [Theory]
    [MemberData(nameof(EndpointTags))]
    public async Task AnEndpoint_ShowsTheLanguageItsTagNames_ElseKenticosPreferredLanguage(string? tag, string preferred, string expected)
    {
        await using var host = await StartWidgets(["en", "de"]);

        var (status, body) = await Get(host, Api + "?q=oak" + (tag is null ? "" : $"&lang={tag}"), preferred);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal([expected], Urls(body));
    }

    public static TheoryData<string> MalformedTags => ["lang=de_DE", "lang=" + new string('z', 36), "lang=", "lang=de-DE&lang=de"];

    [Theory]
    [MemberData(nameof(MalformedTags))]
    public async Task AMalformedTag_Is400NamingLang_AndLooksNothingUp(string query)
    {
        var lookups = new FixedLanguages();
        await using var host = await StartWidgets(["en", "de"], lookups: lookups);

        var (status, body) = await Get(host, Api + "?q=oak&" + query, "en");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(["lang"], JsonDocument.Parse(body).RootElement.GetProperty("errors").EnumerateObject().Select(error => error.Name));
        Assert.DoesNotContain("de_DE", body);
        Assert.Equal(0, lookups.Lookups);
    }

    [Fact]
    public async Task AWellFormedTagMatchingNoLanguage_SearchesEveryLanguage_WithOneWarningPerIndexAndTag()
    {
        var logger = new RecordingLogger<SuiteSearchLanguage>();
        await using var host = await StartWidgets(["en", "de"], logger: logger);

        var (status, body) = await Get(host, Api + "?q=oak&lang=zq-ZQ", "en");
        await Get(host, Api + "?q=oak&lang=zq-ZQ", "en");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(AllUrls, Urls(body));
        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains(WidgetsIndex, message);
        Assert.Contains("zq-ZQ", message);
    }

    // en-US and en-GB share "en": the exact culture wins, else the preferred language when it is one of them, else nothing can be chosen.
    [Theory]
    [InlineData("en-GB", "en", "/en-gb/oak")]
    [InlineData("en-AU", "en-gb", "/en-gb/oak")]
    [InlineData("en-AU", "en", "/en/oak")]
    [InlineData("en-AU", "de", null)]
    public async Task SeveralLanguagesSharingTheTagsLanguage_AreDecidedByTheExactCulture_ThenThePreferredLanguage(string tag, string preferred, string? expected)
    {
        await using var host = await StartWidgets(["en", "en-gb", "de"]);

        var (status, body) = await Get(host, Api + $"?q=oak&lang={tag}", preferred);

        if (expected is null)
        {
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal(["lang"], JsonDocument.Parse(body).RootElement.GetProperty("errors").EnumerateObject().Select(error => error.Name));
        }
        else
        {
            Assert.Equal([expected], Urls(body));
        }
    }

    [Theory]
    [InlineData(new[] { "en" }, true)]
    [InlineData(new[] { "en", "de" }, false)]
    public async Task OnAnIndexWithOneLanguage_OrWithTheScopeOff_EveryLanguageIsSearched_AndLangIsIgnored(string[] languages, bool scope)
    {
        var lookups = new FixedLanguages();
        await using var host = await StartWidgets(languages, configure: o => o.ScopeToLanguage = scope, lookups: lookups);

        var tagged = await Get(host, Api + "?q=oak&lang=de_DE", "de");
        var page = await GetPage(host, "?q=oak", "de");

        Assert.Equal(HttpStatusCode.OK, tagged.Status);
        Assert.Equal(AllUrls, Urls(tagged.Body));
        Assert.Equal(AllUrls, page.Urls.Order());
        Assert.Equal(0, lookups.Lookups);
    }

    [Fact]
    public async Task APage_SearchesInKenticosPreferredLanguage_IgnoringLang_AndNoLinkCarriesLang()
    {
        await using var host = await StartWidgets(["en", "de"]);

        var page = await GetPage(host, "?q=oak&lang=en-US", "de");
        var (_, body) = await Get(host, Api + "?q=oak&lang=de-DE", "en");

        Assert.Equal(["/de/oak"], page.Urls);
        Assert.Equal(["/de/oak"], Urls(body));
        Assert.NotNull(page.DidYouMeanLink);
        Assert.NotNull(JsonDocument.Parse(body).RootElement.GetProperty("didYouMean").GetProperty("query").GetString());
        Assert.All([page.Link, page.DidYouMeanLink!, page.PageData, .. page.Hrefs, body], text => Assert.DoesNotContain("lang", text));
    }

    [Fact]
    public async Task APreferredLanguageTheIndexDoesNotList_SearchesEveryLanguage_WithOneWarningPerIndexAndLanguage()
    {
        var logger = new RecordingLogger<SuiteSearchLanguage>();
        await using var host = await StartWidgets(["en", "de"], logger: logger);

        var (_, body) = await Get(host, Api + "?q=oak", "fr");
        await Get(host, Api + "?q=oak", "fr");
        var page = await GetPage(host, "?q=oak", "fr");

        Assert.Equal(AllUrls, Urls(body));
        Assert.Equal(AllUrls, page.Urls.Order());
        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains(WidgetsIndex, message);
        Assert.Contains("fr", message);
        Assert.DoesNotContain("oak", message);
    }

    [Fact]
    public async Task VisitorTags_AreWarnedForAtMost256_AndNeverSilenceASiteLanguage()
    {
        var logger = new RecordingLogger<SuiteSearchLanguage>();
        await using var host = await StartWidgets(["en", "de"], configure: o => o.SearchesPerMinute = 0, logger: logger);

        for (int i = 0; i <= 256; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await Get(host, Api + $"?q=oak&lang=x{i}", "en")).Status);
        }

        Assert.Equal(256, logger.Entries.Count);
        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("x256"));

        var page = await GetPage(host, "?q=oak", "en-gb");

        Assert.Equal(AllUrls, page.Urls.Order());
        Assert.Equal(257, logger.Entries.Count);
        Assert.Contains("en-gb", logger.Entries[^1].Message);
    }

    [Fact]
    public async Task PreferredNamesThatAreNoContentLanguage_ShareTheTagCap_AndNeverSilenceAContentLanguage()
    {
        var logger = new RecordingLogger<SuiteSearchLanguage>();
        await using var host = await StartWidgets(["en", "de"], configure: o => o.SearchesPerMinute = 0, logger: logger);

        for (int i = 0; i < 128; i++)
        {
            await Get(host, Api + $"?q=oak&lang=x{i}", "en");
        }

        for (int i = 0; i <= 128; i++)
        {
            await Get(host, Api + "?q=oak", $"p{i}");
        }

        Assert.Equal(256, logger.Entries.Count);
        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("p128"));

        await Get(host, Api + "?q=oak", "en-gb");

        Assert.Equal(257, logger.Entries.Count);
        Assert.Contains("en-gb", logger.Entries[^1].Message);
    }

    private const string WidgetsIndex = "language-scope-widgets";
    private const string Api = "/api/search";
    private const string Declared = "Tools";

    /// <summary>Every document's URL: the item in English, British English and German.</summary>
    private static readonly List<string?> AllUrls = ["/de/oak", "/en-gb/oak", "/en/oak"];

    /// <summary>"Oak chisel" in "en", "en-gb" and "de", each linking to its language's URL, indexed as Kentico writes the base fields.</summary>
    internal static readonly IndexSearcher Multilingual = BuildMultilingual();

    private static readonly SuiteSearchDefinition<ProductDocument> Definition = SuiteSearchDefinition<ProductDocument>.Create(WidgetsIndex, b => b.Filter<TermFilter>("maker", d => d.Brand));

    private static IndexSearcher BuildMultilingual()
    {
        var item = Guid.NewGuid();
        var writer = new SuiteDocumentWriter<ProductDocument>();
        var config = writer.CreateFacetsConfig();
        var directory = new RAMDirectory();
        using (var index = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, SuiteDocumentWriterTests.Analyzer)))
        using (var taxonomy = new DirectoryTaxonomyWriter(new RAMDirectory()))
        {
            foreach (string language in new[] { "en", "en-gb", "de" })
            {
                var product = new ProductDocument { ItemGuid = item, Title = "Oak chisel", Brand = "Hart", Url = $"/{language}/oak" };
                var document = writer.Write(product, new IndexEventReusableItemModel(1, item, language, SuiteDocumentWriterTests.ProductType, "item", false, 1, 1));
                document.Add(new StringField(BaseDocumentProperties.CONTENT_TYPE_NAME, SuiteDocumentWriterTests.ProductType, Field.Store.YES));
                document.Add(new StringField(BaseDocumentProperties.LANGUAGE_NAME, language, Field.Store.YES));
                document.Add(new StringField(BaseDocumentProperties.ITEM_GUID, item.ToString(), Field.Store.YES));
                index.AddDocument(config.Build(taxonomy, document));
            }
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    /// <summary>
    /// Starts a host over <see cref="Multilingual"/> on an index listing <paramref name="languages"/>: the search at <see cref="Api"/> and its page at
    /// <c>/page</c>, both proposing "oak chisel" as Did you mean.
    /// </summary>
    private static Task<Host> StartWidgets(string[] languages, Action<SuiteWidgetsOptions>? configure = null, FixedLanguages? lookups = null,
        RecordingLogger<SuiteSearchLanguage>? logger = null) =>
        Host.Start(configure, index: WidgetsIndex, searcher: Multilingual,
            services: services =>
            {
                services.AddSingleton<ILuceneIndexManager>(new LanguageIndexes(WidgetsIndex, languages));
                services.AddSingleton<ISuiteContentLanguages>(lookups ?? new FixedLanguages());
                if (logger is not null)
                {
                    services.AddSingleton<ILogger<SuiteSearchLanguage>>(logger);
                }

                services.AddLuceneSuiteSearch(Declared, Definition, o => o.UseSearch<SuggestingSearch>());
            },
            map: app =>
            {
                app.MapLuceneSuiteSearch(Api, Declared);
                app.MapGet("/page", async (HttpContext context) =>
                {
                    var page = await context.RequestServices.GetRequiredService<SuiteSearchPages>().GetAsync(context, Declared);
                    return Results.Json(new PageView([.. page.Hits.Select(hit => hit.Url)], [.. page.Hits.Select(hit => hit.Href ?? "")], page.LinkToPage(1),
                        page.DidYouMeanLink(), page.PageData(false)), JsonSerializerOptions.Web);
                });
            });

    /// <summary>Sends a GET with Kentico's preferred language set to <paramref name="preferred"/>.</summary>
    private static async Task<(HttpStatusCode Status, string Body)> Get(Host host, string url, string preferred)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(FixedLanguages.Header, preferred);
        using var response = await host.Client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>The page model of <c>/page</c> with <paramref name="query"/>, in Kentico's preferred language <paramref name="preferred"/>.</summary>
    private static async Task<PageView> GetPage(Host host, string query, string preferred) =>
        JsonSerializer.Deserialize<PageView>((await Get(host, "/page" + query, preferred)).Body, JsonSerializerOptions.Web)!;

    /// <summary>The hit URLs of an endpoint answer, in order.</summary>
    private static List<string?> Urls(string body) =>
        [.. JsonDocument.Parse(body).RootElement.GetProperty("hits").EnumerateArray().Select(hit => hit.GetProperty("data").GetProperty("url").GetString()).Order()];

    /// <summary>The page model as the test page writes it.</summary>
    private sealed record PageView(List<string?> Urls, List<string> Hrefs, string Link, string? DidYouMeanLink, string PageData);

    /// <summary>Kentico's index registry with one index listing the given languages.</summary>
    /// <param name="name">The index's name; any other index does not exist.</param>
    /// <param name="languages">The index's language code names.</param>
    internal sealed class LanguageIndexes(string name, params string[] languages) : ILuceneIndexManager
    {
        private readonly LuceneIndex index = TestIndexes.Named(name, typeof(DefaultLuceneIndexingStrategy), SuiteDocumentWriterTests.Analyzer, languages);

        public LuceneIndex? GetIndex(string indexName) => string.Equals(indexName, name, StringComparison.OrdinalIgnoreCase) ? index : null;

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }

    /// <summary>
    /// Kentico's languages as the test sets them: the preferred language from the header <see cref="Header"/> (none without it) and the cultures
    /// en-US, en-GB and de-DE of the languages en, en-gb and de, which are the only content languages; counts the culture lookups.
    /// </summary>
    internal sealed class FixedLanguages : ISuiteContentLanguages
    {
        public const string Header = "X-Test-Language";

        private static readonly Dictionary<string, string> Cultures = new(StringComparer.OrdinalIgnoreCase) { ["en"] = "en-US", ["en-gb"] = "en-GB", ["de"] = "de-DE" };
        private int lookups;

        public int Lookups => lookups;

        public string? Preferred(HttpContext context) => context.Request.Headers[Header] is { Count: > 0 } name ? name.ToString() : null;

        public string? CultureFormat(HttpContext context, string languageName)
        {
            Interlocked.Increment(ref lookups);
            return Cultures.GetValueOrDefault(languageName);
        }

        public bool IsContentLanguage(HttpContext context, string languageName) => Cultures.ContainsKey(languageName);
    }

    /// <summary>A search that always proposes "oak chisel", as Did you mean would for a misspelled query.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    private sealed class SuggestingSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchResponse OnSearched(SuiteSearchRequest request, SuiteSearchResponse response) =>
            response with { DidYouMean = new SuiteDidYouMean("oak chisel", SuiteDidYouMeanSource.IndexTerms) };
    }

    private static SuiteSearchRequest Request(string query = "chisel") => new() { IndexName = Index, Query = query, TrackAnalytics = false, PageSize = 20 };

    private static RuleDefinition Pin(Guid item, int position, bool respectFilters, int id = 1) =>
        new(id, Index, id, Publication.Always, [], new RuleActions([new RulePin(item, position)], [], [], null, respectFilters));

    private static SuiteSearchResponse Search(SuiteSearchRequest request, params RuleDefinition[] rules) =>
        Service(rules).SearchWithRules(request, executor => executor.Search(request, Analyzer, Faceted.Searcher, Faceted.DrillSideways, Faceted.Config));

    private static int FacetCount(SuiteSearchResponse response, string label) =>
        response.Facets.Single(facet => facet.Dimension == Category).Values.SingleOrDefault(value => value.Label == label)?.Count ?? 0;

    private static SuiteSearchOptions SearchOptions()
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        return options;
    }

    /// <summary>
    /// The Suite's search service over the given rules, with Did you mean proposed below <paramref name="didYouMeanBelow"/> hits from
    /// <paramref name="suggestions"/> (none when null).
    /// </summary>
    private static SuiteSearchService Service(RuleDefinition[] rules, int didYouMeanBelow = 0, FixedSuggestionLists? suggestions = null)
    {
        var options = SearchOptions();
        var settings = EffectiveIndexSettings.Defaults(options, Index) with { SuggestionDidYouMeanBelow = didYouMeanBelow, Typos = new TypoSettings(false, 4, 8, 0.5, 50) };
        return new SuiteSearchService(null!, null!, null!, new DefaultSearchQueryFactory(Options.Create(options)), new FixedIndexSettings(options, settings),
            new FixedRules(rules), FixedSynonyms.None, FixedStopwords.None, suggestions ?? FixedSuggestionLists.None, new HttpContextAccessor(), TimeProvider.System,
            NullLogger<SuiteSearchService>.Instance);
    }

    /// <summary>A search service subclass whose OnSearching runs <paramref name="searching"/>, over the faceted index's documents without facets.</summary>
    private static HookedSearch Hooked(Func<SuiteSearchRequest, SuiteSearchRequest> searching)
    {
        var options = SearchOptions();
        return new HookedSearch(new SuiteSearchServiceDependencies(
            new OneIndex(TestIndexes.Named(Index, typeof(DefaultLuceneIndexingStrategy), Analyzer)),
            new CountingSearch(Faceted.Searcher),
            new ServiceCollection().AddSingleton<DefaultLuceneIndexingStrategy>().AddSiteAccess().BuildServiceProvider(),
            new DefaultSearchQueryFactory(Options.Create(options)),
            new FixedIndexSettings(options),
            new FixedRules([]),
            FixedSynonyms.None,
            FixedStopwords.None,
            FixedSuggestionLists.None,
            new HttpContextAccessor(),
            TimeProvider.System,
            NullLogger<SuiteSearchService>.Instance), searching);
    }

    private static (IndexSearcher Searcher, DrillSideways DrillSideways, FacetsConfig Config) Build()
    {
        var config = new FacetsConfig();
        var directory = new RAMDirectory();
        var taxonomyDirectory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        using (var taxonomyWriter = new DirectoryTaxonomyWriter(taxonomyDirectory))
        {
            var documents = Items.SelectMany((item, i) => new[] { (item, i, "en"), (item, i, "de") }).Append((EnglishOnly, 9, "en"));
            foreach (var (item, i, language) in documents)
            {
                // The base fields as Kentico writes them: unanalyzed string fields.
                writer.AddDocument(config.Build(taxonomyWriter, new Document
                {
                    new StringField(BaseDocumentProperties.ITEM_GUID, item.ToString(), Field.Store.YES),
                    new StringField(BaseDocumentProperties.LANGUAGE_NAME, language, Field.Store.YES),
                    new TextField("Title", $"chisel {i}", Field.Store.YES),
                    new StringField("Kind", i % 2 == 0 ? "tools" : "toys", Field.Store.YES),
                    new StringField("Shelf", i < 2 ? "a" : "b", Field.Store.YES),
                    new FacetField(Category, i < 2 ? "Coffee" : "Tea"),
                }));
            }
        }

        var searcher = new IndexSearcher(DirectoryReader.Open(directory));
        return (searcher, new DrillSideways(searcher, config, new DirectoryTaxonomyReader(taxonomyDirectory)), config);
    }

    /// <summary>An in-memory index with one document per title, in the given language.</summary>
    private static DirectoryReader Titles(params (string Title, string Language)[] documents)
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            foreach (var (title, language) in documents)
            {
                writer.AddDocument(new Document
                {
                    new StringField(BaseDocumentProperties.ITEM_GUID, Guid.NewGuid().ToString(), Field.Store.YES),
                    new StringField(BaseDocumentProperties.LANGUAGE_NAME, language, Field.Store.YES),
                    new TextField("Title", title, Field.Store.YES),
                });
            }
        }

        return DirectoryReader.Open(directory);
    }

    /// <summary>A search service subclass whose OnSearching runs a delegate.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    /// <param name="searching">What OnSearching does.</param>
    private sealed class HookedSearch(SuiteSearchServiceDependencies dependencies, Func<SuiteSearchRequest, SuiteSearchRequest> searching) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) => searching(request);
    }

    /// <summary>Resolves one index by name.</summary>
    private sealed class OneIndex(LuceneIndex index) : ILuceneIndexManager
    {
        public LuceneIndex? GetIndex(string indexName) => string.Equals(indexName, index.IndexName, StringComparison.OrdinalIgnoreCase) ? index : null;

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }
}
