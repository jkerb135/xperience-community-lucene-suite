using System.Net;
using System.Text.Json;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Core;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;

using Host = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.Host;
using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Type-ahead mode of the managed search endpoint, and the executor's prefix clause under analyzers the endpoint host does not use.</summary>
public sealed class SuiteSearchTypeAheadTests
{
    private const string Index = "endpoint-test";
    private const string TypeAhead = "/api/type-ahead";
    private const string Search = "/api/search";
    private const string Name = "Header search";

    private static readonly ProductDocument Gouge = new() { ItemGuid = Guid.NewGuid(), Title = "Gouge, 12 mm", Brand = "Hart", Url = "~/tools/gouge" };
    private static readonly ProductDocument Sharpener = new() { ItemGuid = Guid.NewGuid(), Title = "Gouge sharpener", Brand = "Anvil", Url = "~/tools/sharpener" };
    private static readonly ProductDocument Thermometer = new() { ItemGuid = Guid.NewGuid(), Title = "Thermometer", Brand = "Anvil", Url = "~/tools/thermometer" };
    private static readonly ProductDocument Bench = new() { ItemGuid = Guid.NewGuid(), Title = "Workbench", Brand = "Hart", Url = "~/tools/workbench" };

    private static readonly IndexSearcher Searcher = SuiteSearchEndpointTests.Build(
        new[] { Gouge, Sharpener, Thermometer, Bench }.Select(product => (product, SuiteDocumentWriterTests.ProductType)));

    private static readonly SuiteSearchDefinition<ProductDocument> Definition = SuiteSearchDefinition<ProductDocument>.Create(Index, b => b
        .Filter<TermFilter>("maker", d => d.Brand));

    [Theory]
    [InlineData("gou")]
    [InlineData("GOU")]
    [InlineData("bench gou")]
    public async Task LastWord_MatchesAsAPrefix_OnlyOnTheTypeAheadEndpoint(string q)
    {
        await using var host = await Start();

        var typeAhead = await Items(host, $"{TypeAhead}?q={Uri.EscapeDataString(q)}");
        var search = await Items(host, $"{Search}?q={Uri.EscapeDataString(q)}");

        Assert.Contains(Gouge.ItemGuid, typeAhead);
        Assert.DoesNotContain(Gouge.ItemGuid, search);
    }

    [Theory]
    [InlineData("g")]
    [InlineData("the")]
    public async Task OneLetterOrStopwordLastWord_AddsNoPrefix(string q)
    {
        await using var host = await Start();

        Assert.Empty(await Items(host, $"{TypeAhead}?q={q}"));
    }

    [Fact]
    public async Task PinsHidesAndFilters_ApplyToPrefixMatches_AsOnTheSearchEndpoint()
    {
        // Fires on every search: pins the thermometer first and hides the sharpener.
        var rule = new RuleDefinition(1, Index, 1, Publication.Always, [],
            new RuleActions([new RulePin(Thermometer.ItemGuid, 1)], [Sharpener.ItemGuid], [], null));
        await using var host = await Start(services => services.AddSingleton<RuleProvider>(new FixedRules([rule])));

        Assert.Equal([Thermometer.ItemGuid, Gouge.ItemGuid], await Items(host, $"{TypeAhead}?q=gou"));
        // The filter keeps Hart products only; the pin respects filters, so the Anvil thermometer drops out too.
        Assert.Equal([Gouge.ItemGuid], await Items(host, $"{TypeAhead}?q=gou&maker=Hart"));
    }

    [Fact]
    public async Task TrackedStep_IsRecordedAsANonSubmitStepOfTheBrowsersSearch_UnderTheEndpointsName()
    {
        await using var host = await Start();
        var searchId = Guid.NewGuid();

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync($"{TypeAhead}?q=gou&sid={searchId:N}&seq=3&submit=1"));

        var recorded = Assert.Single(host.Drain());
        Assert.Equal((searchId, 3, false, Name), (recorded.SearchId, recorded.Sequence, recorded.IsSubmit, recorded.Endpoint));
        Assert.Equal(searchId, json.RootElement.GetProperty("searchId").GetGuid());
        Assert.Equal($"{searchId:N}.3.1", json.RootElement.GetProperty("hits")[0].GetProperty("sr").GetString());
    }

    [Fact]
    public async Task TypeAhead_HasItsOwnBudget_SeparateFromSearches()
    {
        await using var host = await Host.Start(o => (o.SearchesPerMinute, o.TypeAheadPerMinute) = (1, 2), searcher: Searcher, map: app =>
        {
            app.MapLuceneSuiteSearch(TypeAhead, Definition, o => o.UseTypeAhead());
            app.MapLuceneSuiteSearch("/api/other-type-ahead", Definition, o => o.UseTypeAhead());
            app.MapLuceneSuiteSearch(Search, Definition);
        });

        var searches = new[] { await host.Client.GetAsync($"{Search}?q=gouge"), await host.Client.GetAsync($"{Search}?q=gouge") };
        var typeAhead = new[]
        {
            await host.Client.GetAsync($"{TypeAhead}?q=gou"), await host.Client.GetAsync("/api/other-type-ahead?q=gou"), await host.Client.GetAsync($"{TypeAhead}?q=gou"),
        };

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.TooManyRequests], searches.Select(r => r.StatusCode));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], typeAhead.Select(r => r.StatusCode));
        SuiteSearchEndpointTests.AssertRetryAfter(searches[1], "searches");
        SuiteSearchEndpointTests.AssertRetryAfter(typeAhead[2], "typeahead");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10_001)]
    public async Task TypeAheadPerMinuteOutOfRange_FailsAtStartup_NamingTheKey(int perMinute)
    {
        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => Host.Start(o => o.TypeAheadPerMinute = perMinute));

        Assert.Contains(nameof(SuiteWidgetsOptions.TypeAheadPerMinute), error.Message);
    }

    [Theory]
    [InlineData("no-sid")]
    [InlineData("cross-site")]
    [InlineData("track-off")]
    public async Task UntrackedKeystrokes_RecordNothing_AndReturnNoSearchId(string kind)
    {
        await using var host = await Start(map: app =>
        {
            app.MapLuceneSuiteSearch(TypeAhead, Definition, o => o.UseTypeAhead()).WithName(Name);
            app.MapLuceneSuiteSearch("/api/quiet", Definition, o =>
            {
                o.Track = false;
                o.UseTypeAhead();
            });
        });
        string continuation = $"&sid={Guid.NewGuid():N}&seq=2";
        using var request = new HttpRequestMessage(HttpMethod.Get, kind switch
        {
            "no-sid" => $"{TypeAhead}?q=gou",
            "track-off" => $"/api/quiet?q=gou{continuation}",
            _ => $"{TypeAhead}?q=gou{continuation}",
        });
        if (kind == "cross-site")
        {
            request.Headers.Add("Sec-Fetch-Site", "cross-site");
        }

        using var json = JsonDocument.Parse(await (await host.Client.SendAsync(request)).Content.ReadAsStringAsync());

        Assert.Equal("ok", json.RootElement.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("searchId").ValueKind);
        Assert.NotEmpty(json.RootElement.GetProperty("hits").EnumerateArray());
        Assert.Empty(host.Drain());
    }

    [Theory]
    [InlineData(" ", "UseTypeAhead")]
    [InlineData(nameof(ProductDocument.Price), "'Price'")]
    [InlineData(nameof(ProductDocument.InStock), "'InStock'")]
    [InlineData(nameof(ProductDocument.Added), "'Added'")]
    public async Task NonTextTypeAheadField_FailsAtMapping_NamingIt(string field, string expected)
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Start(map: app => app.MapLuceneSuiteSearch(TypeAhead, Definition, o => o.UseTypeAhead(field))));

        Assert.Contains(expected, error.Message);
    }

    [Theory]
    [InlineData(nameof(ProductDocument.Title))]
    [InlineData("StrategyWrittenField")]
    public async Task DeclaredTextOrUndeclaredTypeAheadField_Maps(string field)
    {
        await using var host = await Start(map: app => app.MapLuceneSuiteSearch(TypeAhead, Definition, o => o.UseTypeAhead(field)));

        Assert.Equal("ok", JsonDocument.Parse(await host.Client.GetStringAsync($"{TypeAhead}?q=gou")).RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public void Prefix_IsAnalyzedWithTheIndexAnalyzer_NotLowerCased()
    {
        // A case-keeping analyzer indexes "Gouge" as typed, so only a prefix analyzed the same way matches it.
        var analyzer = new WhitespaceAnalyzer(LuceneVersion.LUCENE_48);
        var searcher = Build(analyzer, [("Title", "Gouge")]);

        Assert.Equal(1, Executor().Search(Request("Gou", "Title"), analyzer, searcher).TotalHits);
        Assert.Equal(0, Executor().Search(Request("GOU", "Title"), analyzer, searcher).TotalHits);
    }

    [Fact]
    public void ShortPrefix_OverMoreTermsThanTheClauseLimit_ReturnsHits()
    {
        var analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);
        int count = BooleanQuery.MaxClauseCount + 100;
        var searcher = Build(analyzer, [.. Enumerable.Range(0, count).Select(i => ("Title", $"ab{i:D5}"))]);

        Assert.Equal(count, Executor().Search(Request("ab", "Title"), analyzer, searcher).TotalHits);
    }

    [Fact]
    public void FailingAnalysis_SearchesWithoutThePrefix_AndLeavesTheAnalyzerUsable()
    {
        var analyzer = new PrefixFieldFailingAnalyzer();
        var searcher = Build(analyzer, [("Title", "Gouge"), ("Prefix", "Gouge")]);
        analyzer.Fail = true;

        var executor = Executor();
        var failed = executor.Search(Request("gouge", "Prefix"), analyzer, searcher);
        Assert.Equal(1, failed.TotalHits);
        Assert.NotNull(executor.TypeAheadFailure);

        // A stream left open after the failure would break the next analysis of the field on this thread.
        analyzer.Fail = false;
        var next = Executor();
        Assert.Equal(1, next.Search(Request("gou", "Prefix"), analyzer, searcher).TotalHits);
        Assert.Null(next.TypeAheadFailure);
    }

    /// <summary>Starts the endpoint host over the type-ahead products: a type-ahead endpoint named <see cref="Name"/> and a plain search endpoint.</summary>
    private static Task<Host> Start(Action<IServiceCollection>? services = null, Action<WebApplication>? map = null) =>
        Host.Start(searcher: Searcher, services: services, map: map ?? (app =>
        {
            app.MapLuceneSuiteSearch(TypeAhead, Definition, o => o.UseTypeAhead()).WithName(Name);
            app.MapLuceneSuiteSearch(Search, Definition);
        }));

    /// <summary>The item GUIDs of a response's hits, in order.</summary>
    private static async Task<List<Guid>> Items(Host host, string url)
    {
        using var json = JsonDocument.Parse(await host.Client.GetStringAsync(url));
        return [.. json.RootElement.GetProperty("hits").EnumerateArray().Select(hit => hit.GetProperty("itemGuid").GetGuid())];
    }

    /// <summary>An executor searching the Title field only.</summary>
    private static SearchExecutor Executor()
    {
        var options = new SuiteSearchOptions();
        options.SearchFields["test"] = new() { ["Title"] = 1f };
        return new SearchExecutor(new DefaultSearchQueryFactory(Options.Create(options)), EffectiveIndexSettings.Defaults(options, "test"));
    }

    /// <summary>A type-ahead request on <paramref name="field"/>.</summary>
    private static SuiteSearchRequest Request(string query, string field) => new() { IndexName = "test", Query = query, TypeAheadField = field };

    /// <summary>Indexes one document per entry, each with an item GUID and the given text field, analyzed with <paramref name="analyzer"/>.</summary>
    private static IndexSearcher Build(Analyzer analyzer, (string Field, string Text)[] entries)
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, analyzer)))
        {
            // Entries on different fields of the same text share a document, so one hit is counted whichever field matches.
            foreach (var group in entries.GroupBy(entry => entry.Text))
            {
                var document = new Document { new StringField(BaseDocumentProperties.ITEM_GUID, Guid.NewGuid().ToString(), Field.Store.YES) };
                foreach (var (field, text) in group)
                {
                    document.Add(new TextField(field, text, Field.Store.YES));
                }

                writer.AddDocument(document);
            }
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    /// <summary>A Standard-like analyzer whose "Prefix" field fails while <see cref="Fail"/> is set; components are reused per field.</summary>
    private sealed class PrefixFieldFailingAnalyzer() : Analyzer(PER_FIELD_REUSE_STRATEGY)
    {
        public bool Fail { get; set; }

        protected override TokenStreamComponents CreateComponents(string fieldName, TextReader reader)
        {
            var tokenizer = new StandardTokenizer(LuceneVersion.LUCENE_48, reader);
            TokenStream stream = new LowerCaseFilter(LuceneVersion.LUCENE_48, tokenizer);
            return new TokenStreamComponents(tokenizer, fieldName == "Prefix" ? new FailingFilter(stream, this) : stream);
        }
    }

    /// <summary>Throws on every token while its analyzer's <see cref="PrefixFieldFailingAnalyzer.Fail"/> is set.</summary>
    private sealed class FailingFilter(TokenStream input, PrefixFieldFailingAnalyzer owner) : TokenFilter(input)
    {
        public override bool IncrementToken() => owner.Fail ? throw new InvalidOperationException("analysis failed") : m_input.IncrementToken();
    }
}
