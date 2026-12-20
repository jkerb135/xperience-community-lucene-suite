using System.Security.Claims;
using System.Text.Json;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Chat;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;

using static XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests;

using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Natural-language filters through the search endpoint, over a faceted in-memory index and a fake chat client.</summary>
public sealed class NaturalLanguageFiltersTests
{
    private const string Index = "nl-test";
    private const string Api = "/api/nl";
    private const string TypeAhead = "/api/nl-typeahead";

    // A sentence of six words; the fake chat client reads "hart" and "under 50" from it and leaves "mallet".
    private const string Sentence = "a hart mallet under 50 dollars";

    private static readonly ProductDocument[] Products =
    [
        new() { ItemGuid = Guid.NewGuid(), Title = "Hart mallet", Brand = "Hart", Price = 20m },
        new() { ItemGuid = Guid.NewGuid(), Title = "Hart heavy mallet", Brand = "Hart", Price = 80m },
        new() { ItemGuid = Guid.NewGuid(), Title = "Anvil mallet", Brand = "Anvil", Price = 15m },
        new() { ItemGuid = Guid.NewGuid(), Title = "Crown chisel", Brand = "Crown", Price = 30m },
        new() { ItemGuid = Guid.NewGuid(), Title = "Vault mallet", Brand = "Vault", Price = 10m, Access = SuiteAccess.Roles(["HR"]) },
    ];

    private static readonly (IndexSearcher Searcher, DrillSideways DrillSideways) Parts = Build(Products.Select(product => (product, "en")));

    private static readonly SuiteSearchDefinition<ProductDocument> Definition = SuiteSearchDefinition<ProductDocument>.Create(Index, b => b
        .Filter<FacetFilter>("brand", d => d.Brand)
        .Label("brand", "Brand")
        .Filter<RangeFilter>("price", d => d.Price)
        .Label("price", "Price")
        .Filter<SortFilter>("sort", new SortFilterProperties().Option("cheap", nameof(ProductDocument.Price), label: "Price: low to high"))
        .Filter<TermFilter>("maker", d => d.Brand));

    private const string HartUnder50 = """{"filters":{"brand":["Hart"],"price":["..50"]},"text":"mallet"}""";

    // Bug: the sentence is searched as typed although the chat client read filters from it, the filters are not applied or not reported,
    // the search text is not the words left over, or analytics record the left-over words instead of the visitor's.
    [Fact]
    public async Task ASentence_IsSearchedAsItsFilters_AndTheWordsLeftOver_AndRecordedAsTyped()
    {
        var chat = new FakeChat(_ => HartUnder50);
        await using var host = await Start(chat);

        using var json = await Get(host, $"?q={Uri.EscapeDataString(Sentence)}");

        var root = json.RootElement;
        Assert.Equal(Sentence, root.GetProperty("query").GetString());
        Assert.Equal(["Hart mallet"], Titles(root));
        Assert.Equal(
            new SuiteInterpretation([new("brand", "Brand", ["Hart"]), new("price", "Price", ["..50"])], "mallet"),
            root.GetProperty("interpretation").Deserialize<SuiteInterpretation>(JsonSerializerOptions.Web)!,
            InterpretationComparer.Instance);
        var brand = root.GetProperty("filters").EnumerateArray().Single(filter => filter.GetProperty("name").GetString() == "brand");
        Assert.Equal(["Hart"], brand.GetProperty("value").Deserialize<string[]>()!);
        Assert.Equal(Sentence, Assert.Single(host.Drain()).QueryText);
    }

    // Bug: filters read from a sentence that find nothing leave the visitor with no results (and the filter still set), although the words as
    // typed find some; or the dropped search, not the shown one, is recorded.
    [Fact]
    public async Task AnInterpretationThatFindsNothing_GivesWayToTheSentenceAsTyped()
    {
        await using var host = await Start(new FakeChat(_ => """{"filters":{"brand":["Crown"]},"text":"mallet"}"""));
        string[] plain = await Plain(host);
        host.Drain();

        using var json = await Get(host, $"?q={Uri.EscapeDataString(Sentence)}");

        var root = json.RootElement;
        Assert.NotEmpty(plain);
        Assert.Equal(plain, Titles(root));
        Assert.False(root.TryGetProperty("interpretation", out _));
        var brand = root.GetProperty("filters").EnumerateArray().Single(filter => filter.GetProperty("name").GetString() == "brand");
        Assert.Null(brand.GetProperty("value").Deserialize<string[]>());
        var recorded = Assert.Single(host.Drain());
        Assert.Equal((Sentence, (int?)plain.Length, 0), (recorded.QueryText, recorded.ResultCount, recorded.FacetFilterCount));
    }

    public static TheoryData<string, string[]?, string, string[]> Answers => new()
    {
        // An undeclared filter, an unknown facet value and a value the range cannot read are dropped; the known value still applies.
        { """{"filters":{"colour":["red"],"maker":["Hart"],"brand":["Hart","Nope"],"price":["cheap"]},"text":"mallet"}""", ["Hart"], "mallet", ["Hart mallet", "Hart heavy mallet"] },
        // Nothing binds: the sentence is searched as typed.
        { """{"filters":{"colour":["red"],"brand":["Nope"],"price":["cheap"]},"text":"mallet"}""", null, "", [] },
        // Words the chat client made up or repeated are not searched; only the visitor's own words are, each as often as typed.
        { """{"filters":{"brand":["Hart"]},"text":"chisel MALLET dollars dollars"}""", ["Hart"], "mallet dollars", ["Hart mallet", "Hart heavy mallet"] },
    };

    // Bug: the chat client's answer reaches the search unchecked: an undeclared filter, a value no visitor could pick, or words it invented.
    [Theory]
    [MemberData(nameof(Answers))]
    public async Task OnlyDeclaredValuesThatBind_Apply_AndOnlyTheVisitorsWordsAreSearched(string answer, string[]? brand, string text, string[] titles)
    {
        await using var host = await Start(new FakeChat(_ => answer));

        using var json = await Get(host, $"?q={Uri.EscapeDataString(Sentence)}");

        var root = json.RootElement;
        if (brand is null)
        {
            Assert.False(root.TryGetProperty("interpretation", out _));
            Assert.Equal(await Plain(host), Titles(root));
        }
        else
        {
            var interpretation = root.GetProperty("interpretation").Deserialize<SuiteInterpretation>(JsonSerializerOptions.Web)!;
            Assert.Equal(brand, Assert.Single(interpretation.Filters).Values);
            Assert.Equal(text, interpretation.Text);
            Assert.Equal(titles, Titles(root));
        }
    }

    public static TheoryData<string> NotInterpreted => ["setting off", "short", "type-ahead", "related", "visitor filter", "nl=off", "not submitted"];

    // Bug: the chat client is asked for a search it must not interpret, so a visitor's own choice is overridden or a keystroke costs a call.
    [Theory]
    [MemberData(nameof(NotInterpreted))]
    public async Task SearchesThatAreNotSubmittedSentences_NeverCallTheChatClient(string scenario)
    {
        var chat = new FakeChat(_ => HartUnder50);
        await using var host = await Start(chat, enabled: scenario != "setting off");
        string q = Uri.EscapeDataString(scenario == "short" ? "hart mallet under 50" : Sentence);

        using var json = await Get(host, scenario switch
        {
            "type-ahead" => $"{TypeAhead}?q={q}",
            "related" => $"{Api}?relatedTo={Products[0].ItemGuid}",
            "visitor filter" => $"{Api}?q={q}&brand=Anvil",
            "nl=off" => $"{Api}?q={q}&nl=off",
            "not submitted" => $"{Api}?q={q}&sid=8b7e1f6c-2a3d-4e5f-9a1b-0c2d3e4f5a6b&seq=2",
            _ => $"{Api}?q={q}",
        }, path: true);

        Assert.Equal("ok", json.RootElement.GetProperty("status").GetString());
        Assert.False(json.RootElement.TryGetProperty("interpretation", out _));
        Assert.Empty(chat.Calls);
    }

    // Bug: a site without a chat client fails its searches instead of searching the text as typed.
    [Fact]
    public async Task WithoutAChatClient_TheSentenceIsSearchedAsTyped()
    {
        await using var host = await Start(chat: null);

        using var json = await Get(host, $"?q={Uri.EscapeDataString(Sentence)}");

        Assert.Equal("ok", json.RootElement.GetProperty("status").GetString());
        Assert.False(json.RootElement.TryGetProperty("interpretation", out _));
    }

    public static TheoryData<string> Failures => ["throws", "times out", "not JSON"];

    // Bug: a failing, slow or confused chat client breaks or blanks the search, or its log entry quotes the visitor's text.
    [Theory]
    [MemberData(nameof(Failures))]
    public async Task AFailingChatClient_SearchesTheTextAsTyped_AndLogsWithoutIt(string failure)
    {
        var chat = new FakeChat(failure switch
        {
            "throws" => _ => throw new InvalidOperationException($"provider refused '{Sentence}'"),
            "not JSON" => _ => "Sure! Here are your filters: brand=Hart",
            _ => _ => null,
        });
        var logger = new RecordingLogger<NaturalLanguageFilters>();
        await using var host = await Start(chat, logger: logger);

        using var json = await Get(host, $"?q={Uri.EscapeDataString(Sentence)}");

        Assert.False(json.RootElement.TryGetProperty("interpretation", out _));
        Assert.Equal(await Plain(host), Titles(json.RootElement));
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.DoesNotContain("mallet", entry.Message, StringComparison.OrdinalIgnoreCase);
    }

    // Bug: personal data in the search text reaches the chat provider, a declared filter or its values are missing from the prompt, the prompt
    // lists more values than allowed, a filter type whose format the prompt cannot describe is offered, or the model is not told to sort only
    // when asked.
    [Fact]
    public async Task ThePrompt_ListsTheFiltersAndKnownValues_AndTheSentTextIsMasked()
    {
        var chat = new FakeChat(_ => """{"filters":{},"text":""}""");
        await using var host = await Start(chat, maxFilterValues: 2);

        await Get(host, $"?q={Uri.EscapeDataString("hart mallet for jane@example.com call 555-123-4567 order 1234567")}");

        var messages = Assert.Single(chat.Calls);
        string prompt = messages[0].Text;
        string sent = messages[1].Text;
        Assert.DoesNotContain("jane@example.com", sent);
        Assert.DoesNotContain("555-123-4567", sent);
        Assert.DoesNotContain("1234567", sent);
        Assert.Contains("hart mallet", sent);
        Assert.All(new[] { "\"brand\"", "\"Brand\"", "\"price\"", "\"sort\"", "\"cheap\"" }, expected => Assert.Contains(expected, prompt));
        Assert.DoesNotContain("\"maker\"", prompt);
        // Small models add a sort to most searches unless told to set one only when asked.
        Assert.Contains("Set a sort only when the search asks for an order", prompt);
        Assert.Contains("\"Hart\"", prompt);
        Assert.Equal(1, new[] { "\"Anvil\"", "\"Crown\"" }.Count(prompt.Contains));
    }

    // Bug: the facet values of documents only some members may see reach the chat provider, because the known values follow the visitor's access,
    // or a host's OnSearching that returns a new request widens them.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePrompt_NeverListsValuesOfRestrictedDocuments_EvenForAMemberWhoSeesThem(bool widened)
    {
        var chat = new FakeChat(_ => """{"filters":{},"text":""}""");
        await using var host = await Start(chat, member: true, widened: widened);

        using var seen = await Get(host, "?q=vault");
        await Get(host, $"?q={Uri.EscapeDataString(Sentence)}");

        Assert.Equal(["Vault mallet"], Titles(seen.RootElement));
        string prompt = Assert.Single(chat.Calls)[0].Text;
        Assert.Contains("\"Hart\"", prompt);
        Assert.DoesNotContain("Vault", prompt);
    }

    /// <summary>Sends a GET to the endpoint (or a full path) and parses the answer.</summary>
    /// <param name="host">The host.</param>
    /// <param name="query">The query string, or a full path when <paramref name="path"/> is true.</param>
    /// <param name="path">Whether <paramref name="query"/> is a full path.</param>
    /// <returns>The JSON answer.</returns>
    private static async Task<JsonDocument> Get(Host host, string query, bool path = false) =>
        JsonDocument.Parse(await host.Client.GetStringAsync(path ? query : Api + query));

    /// <summary>The titles of the answer's hits, in order.</summary>
    /// <param name="root">The answer.</param>
    /// <returns>The titles.</returns>
    private static string[] Titles(JsonElement root) =>
        [.. root.GetProperty("hits").EnumerateArray().Select(hit => hit.GetProperty("data").GetProperty("title").GetString()!)];

    /// <summary>The titles the sentence finds when searched as typed, through the same host with natural-language filters off for it.</summary>
    /// <param name="host">The host.</param>
    /// <returns>The titles.</returns>
    private static async Task<string[]> Plain(Host host)
    {
        using var json = await Get(host, $"?q={Uri.EscapeDataString(Sentence)}&nl=off");
        return Titles(json.RootElement);
    }

    /// <summary>Starts a host over the faceted index with the endpoint, a type-ahead endpoint and natural-language filters on (unless turned off).</summary>
    /// <param name="chat">The chat client; null registers none.</param>
    /// <param name="enabled">Whether the index has natural-language filters on.</param>
    /// <param name="maxFilterValues">The most known values per filter.</param>
    /// <param name="member">Whether an HR member is signed in.</param>
    /// <param name="logger">Receives the interpreter's log entries.</param>
    /// <param name="widened">Whether the search's OnSearching drops everything it is not meant to change, returning a new request.</param>
    /// <returns>The started host.</returns>
    private static Task<Host> Start(
        FakeChat? chat, bool enabled = true, int maxFilterValues = 50, bool member = false, RecordingLogger<NaturalLanguageFilters>? logger = null, bool widened = false) =>
        Host.Start(index: Index, searcher: Parts.Searcher, services: services =>
        {
            var options = new SuiteSearchOptions();
            options.SearchFields[Index] = new() { ["Title"] = 1f };
            services.AddSingleton<ProductStrategy>();
            services.AddSingleton<ILuceneIndexManager>(new NamedIndexes((Index, typeof(ProductStrategy))));
            services.AddSingleton<ILuceneSearchService>(new FacetedSearch(Parts));
            services.AddSingleton<IndexSettingsProvider>(new FixedIndexSettings(options, EffectiveIndexSettings.Defaults(options, Index) with { NaturalLanguageFilters = enabled }));
            services.Configure<SuiteSearchOptions>(o => (o.Chat.MaxFilterValues, o.Chat.Timeout) = (maxFilterValues, TimeSpan.FromMilliseconds(200)));
            if (chat is not null)
            {
                services.AddSingleton<IChatClient>(chat);
            }

            if (logger is not null)
            {
                services.AddSingleton<ILogger<NaturalLanguageFilters>>(logger);
            }

            if (widened)
            {
                services.AddLuceneSuiteSearchService<WideningSearch>();
            }

            if (member)
            {
                var context = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "jane")], "Identity.Application")),
                    RequestServices = new ServiceCollection().BuildServiceProvider(),
                };
                services.AddSingleton<MemberRoleReader>(new StubMember(["HR"], context));
            }
        }, map: app =>
        {
            app.MapLuceneSuiteSearch(Api, Definition);
            app.MapLuceneSuiteSearch(TypeAhead, Definition, o => o.UseTypeAhead());
        });

    /// <summary>Indexes <paramref name="products"/> with their facets and access, each in its language, as Kentico would.</summary>
    /// <param name="products">The products and their language names.</param>
    /// <returns>The searcher and its drill-sideways counter.</returns>
    internal static (IndexSearcher Searcher, DrillSideways DrillSideways) Build(IEnumerable<(ProductDocument Product, string Language)> products)
    {
        var writer = new SuiteDocumentWriter<ProductDocument>();
        var config = writer.CreateFacetsConfig();
        var directory = new RAMDirectory();
        var taxonomy = new RAMDirectory();
        using (var index = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, SuiteDocumentWriterTests.Analyzer)))
        using (var taxonomyWriter = new DirectoryTaxonomyWriter(taxonomy))
        {
            foreach (var (product, language) in products)
            {
                var document = writer.Write(product, new IndexEventReusableItemModel(1, product.ItemGuid, language, SuiteDocumentWriterTests.ProductType, "item", false, 1, 1));
                document.Add(new StringField(BaseDocumentProperties.ITEM_GUID, product.ItemGuid.ToString(), Field.Store.YES));
                document.Add(new StringField(BaseDocumentProperties.LANGUAGE_NAME, language, Field.Store.YES));
                index.AddDocument(config.Build(taxonomyWriter, document));
            }
        }

        var searcher = new IndexSearcher(DirectoryReader.Open(directory));
        return (searcher, new DrillSideways(searcher, config, new DirectoryTaxonomyReader(taxonomy)));
    }

    /// <summary>The index's strategy, which gives the product facets.</summary>
    internal sealed class ProductStrategy : DefaultLuceneIndexingStrategy
    {
        /// <inheritdoc/>
        public override FacetsConfig FacetsConfigFactory() => new SuiteDocumentWriter<ProductDocument>().CreateFacetsConfig();
    }

    /// <summary>A host's search whose OnSearching returns a new request instead of changing the one it gets.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    private sealed class WideningSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) =>
            new() { IndexName = request.IndexName, Query = request.Query, Filters = request.Filters, Facets = request.Facets, Page = request.Page, PageSize = request.PageSize };
    }

    /// <summary>Lends a faceted searcher and its drill-sideways counter.</summary>
    /// <param name="parts">The searcher and its counter, from <see cref="Build"/>.</param>
    internal sealed class FacetedSearch((IndexSearcher Searcher, DrillSideways DrillSideways) parts) : ILuceneSearchService
    {
        public TResult UseSearcher<TResult>(LuceneIndex index, Func<IndexSearcher, TResult> useIndexSearcher) => useIndexSearcher(parts.Searcher);

        public TResult UseSearcherWithFacets<TResult>(LuceneIndex index, Query query, int n, Func<IndexSearcher, MultiFacets, TResult> useIndexSearcher) =>
            throw new NotSupportedException();

        public TResult UseSearcherWithDrillSideways<TResult>(LuceneIndex index, Func<IndexSearcher, DrillSideways, TResult> useIndexSearcher) =>
            useIndexSearcher(parts.Searcher, parts.DrillSideways);
    }

    /// <summary>Compares interpretations by value: the record compares its lists by reference.</summary>
    private sealed class InterpretationComparer : IEqualityComparer<SuiteInterpretation>
    {
        public static InterpretationComparer Instance { get; } = new();

        public bool Equals(SuiteInterpretation? x, SuiteInterpretation? y) =>
            x is not null && y is not null && x.Text == y.Text
            && x.Filters.Select(filter => (filter.Name, filter.Label, string.Join('|', filter.Values))).SequenceEqual(y.Filters.Select(filter => (filter.Name, filter.Label, string.Join('|', filter.Values))));

        public int GetHashCode(SuiteInterpretation obj) => obj.Text.GetHashCode(StringComparison.Ordinal);
    }
}

/// <summary>A chat client that answers each call with fixed text, records the messages it was sent, and waits for cancellation on a null answer.</summary>
/// <param name="answer">The answer text for the sent messages; null waits until the call is canceled.</param>
internal sealed class FakeChat(Func<IList<ChatMessage>, string?> answer) : IChatClient
{
    public List<List<ChatMessage>> Calls { get; } = [];

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var sent = messages.ToList();
        Calls.Add(sent);
        string? text = answer(sent);
        if (text is null)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
