using System.Diagnostics;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Semantic;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The Hybrid ranking method end to end: embeddings written at index time, the query embedded at search time, fused and restricted.</summary>
public sealed class HybridSearchTests
{
    internal const string Index = "hybrid-test";
    private const string Hybrid = "LuceneSuite.Hybrid";
    private const string Standard = "LuceneSuite.Standard";
    internal static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);

    // Every document is a "tools" item but the toy; "water" is in two titles. Vectors point along three axes of meaning; the query "water" is [1, 0, 0].
    // The urn, close in meaning, is for the HR role only, so an anonymous visitor never finds it.
    private static readonly Entry Bottle = new("bottle", "water bottle", [0, 0, 1]);
    private static readonly Entry Kettle = new("kettle", "water kettle", [0.8f, 0.6f, 0]);
    private static readonly Entry Jug = new("jug", "electric jug", [0.95f, 0.312f, 0]);
    private static readonly Entry Hose = new("hose", "garden hose", [0.3f, 0.954f, 0]);
    private static readonly Entry Boiler = new("boiler", "boiler", [1, 0, 0]);
    private static readonly Entry Urn = new("urn", "urn", [0.99f, 0.141f, 0]) { Access = SuiteAccess.Roles(["HR"]) };
    private static readonly Entry Toy = new("toy", "toy stove", [0.98f, 0.199f, 0]) { Kind = "toys" };

    // Written by a model with two dimensions: as long as the query, it would be the closest document.
    private static readonly Entry OldModel = new("steam", "steam pot", [1, 0]);

    private static readonly Entry[] Entries = [Bottle, Kettle, Jug, Hose, Urn];

    // Bug: the fused ranking drops keyword matches, keeps a match by meaning below the floor, or orders the fused results by one ranking only.
    [Fact]
    public async Task Hybrid_FindsByMeaning_AboveTheFloor_AndRanksKeywordsAndMeaningAboveKeywordsOnly()
    {
        var index = await BuildAsync();

        var response = await Service(index, Hybrid, Embeddings()).SearchAsync(Request("water"));

        Assert.Equal(["kettle", "bottle", "jug"], Names(response));
        Assert.Equal(3, response.TotalHits);
    }

    // Bug: the fused candidates match documents without either signal, or the vector floor is not applied when nothing matches by keyword.
    [Fact]
    public async Task Hybrid_ReturnsNothing_WhenNothingMatchesByKeywordOrMeaning()
    {
        var index = await BuildAsync();

        var response = await Service(index, Hybrid, Embeddings()).SearchAsync(Request("zzz"));

        Assert.Empty(response.Hits);
        Assert.Equal(0, response.TotalHits);
    }

    // Bug: facet counts come from the unfused query or the candidates before restrictions, or a fused query fails under drill-sideways.
    [Fact]
    public async Task Hybrid_FacetCounts_AreTheVisibleFusedHits()
    {
        var index = await BuildAsync();

        var response = await Service(index, Hybrid, Embeddings()).SearchAsync(Request("water"));

        var kind = Assert.Single(response.Facets, facet => facet.Dimension == "Kind");
        Assert.Equal([("tools", 3)], kind.Values.Select(value => (value.Label, value.Count)));
    }

    // Bug: a missing, failing or slow provider fails the search, changes the standard order, or blocks the visitor until the provider answers.
    [Theory]
    [InlineData("none")]
    [InlineData("throwing")]
    [InlineData("slow")]
    public async Task Hybrid_WithoutAUsableEmbedding_RanksLikeTheStandardRanking(string generator)
    {
        var index = await BuildAsync();
        var logger = new RecordingLogger<SuiteSearchService>();
        var embeddings = generator switch
        {
            "throwing" => new FakeEmbeddings(text => throw new HttpRequestException($"provider rejected '{text}'")),
            "slow" => new FakeEmbeddings(_ => [1, 0, 0], delay: TimeSpan.FromSeconds(30)),
            _ => null,
        };
        var standard = await Service(index, Standard, null).SearchAsync(Request("water secret"));
        var stopwatch = Stopwatch.StartNew();

        var response = await Service(index, Hybrid, embeddings, logger, options => options.Semantic.QueryTimeout = TimeSpan.FromMilliseconds(100))
            .SearchAsync(Request("water secret"));

        Assert.Equal(Names(standard), Names(response));
        Assert.Equal(["bottle", "kettle"], Names(response));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"The search waited {stopwatch.Elapsed} for the provider.");
        Assert.All(logger.Entries, entry => Assert.DoesNotContain("secret", entry.Message));
        Assert.Equal(generator == "none" ? 0 : 1, logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
    }

    // Bug: a document the visitor may not see, a hidden item or one outside the search's show-only conditions comes back because it is the
    // closest in meaning; or a pin loses its position among fused results.
    [Fact]
    public async Task Hybrid_KeepsHidesAccessShowOnlyAndPins()
    {
        var index = await BuildAsync(Boiler, Toy);
        RuleDefinition[] rules = [new(1, Index, 1, Publication.Always, [], new RuleActions([new RulePin(Hose.ItemGuid, 1)], [Boiler.ItemGuid], [], null))];

        var response = await Service(index, Hybrid, Embeddings(), rules: rules).SearchAsync(Request("water") with { ShowOnly = new TermQuery(new Term("Kind", "tools")) });

        Assert.Equal(["hose", "kettle", "bottle", "jug"], Names(response));
    }

    // Bug: the visitor's email address, phone number or order number reaches the embedding provider, or the call does not say it embeds a query.
    [Fact]
    public async Task QueryEmbedding_MasksEmailsPhoneNumbersAndLongNumbers_AndSaysItIsAQuery()
    {
        var index = await BuildAsync();
        var embeddings = Embeddings();

        await Service(index, Hybrid, embeddings).SearchAsync(Request("water jane.doe@example.com +1 (555) 123-4567 order 123456"));

        var (text, purpose) = Assert.Single(embeddings.Calls);
        Assert.Equal(SuiteEmbeddingPurpose.Query, purpose);
        Assert.StartsWith("water ", text);
        Assert.DoesNotContain("jane", text);
        Assert.DoesNotContain("555", text);
        Assert.DoesNotContain("4567", text);
        Assert.DoesNotContain("123456", text);
    }

    // Bug: every keystroke of a type-ahead, or every search of an index that does not rank by meaning, calls the provider.
    [Theory]
    [InlineData(Hybrid, true)]
    [InlineData(Standard, false)]
    public async Task QueryEmbedding_IsNotRequested_ForTypeAheadOrTheStandardRanking(string method, bool typeAhead)
    {
        var index = await BuildAsync();
        var embeddings = Embeddings();

        await Service(index, method, embeddings).SearchAsync(Request("water") with { TypeAheadField = typeAhead ? "Title" : null });

        Assert.Empty(embeddings.Calls);
    }

    // Bug: an embedding from the model used before a rebuild is compared by its first values, matching nonsense, or throws on the length.
    [Fact]
    public async Task StoredEmbedding_OfAnotherLength_IsIgnored()
    {
        var index = await BuildAsync(OldModel);

        var response = await Service(index, Hybrid, Embeddings()).SearchAsync(Request("water"));

        Assert.Equal(["kettle", "bottle", "jug"], Names(response));
    }

    // Bug: after a switch to another model of the same length, embeddings of the old model are compared with the new model's query embedding
    // (or embeddings of the current model are ignored), so Hybrid matches by nonsense until the index is rebuilt.
    [Theory]
    [InlineData("model-a", "model-a", true)]
    [InlineData("model-a", "model-b", false)]
    [InlineData("model-a", null, false)]
    [InlineData(null, "model-b", false)]
    [InlineData(null, null, true)]
    public async Task StoredEmbedding_IsComparedOnlyWithTheModelItWasStoredWith(string? stored, string? current, bool byMeaning)
    {
        var index = await BuildAsync(stored);

        var response = await Service(index, Hybrid, new FakeEmbeddings(QueryVector, model: current)).SearchAsync(Request("water"));

        Assert.Equal(byMeaning ? ["kettle", "bottle", "jug"] : ["bottle", "kettle"], Names(response));
    }

    // Bug: a variant's Hybrid ranking is not given a query embedding, or the index's standard ranking turns into Hybrid for the control too.
    [Fact]
    public async Task AbTestVariant_SetToHybrid_RanksByMeaning_ForThatVariantOnly()
    {
        var index = await BuildAsync();
        var test = new TestDefinition(Guid.NewGuid(), Index, [new("control", "Current", 50), new("b", "Meaning", 50)])
        {
            VariantChanges = new Dictionary<string, TestVariantChanges> { ["b"] = TestVariantChanges.Parse($$"""{"rankingMethod":"{{Hybrid}}"}""", "changes").Changes! },
        };
        var service = Service(index, Standard, Embeddings(), register: services => services.AddSingleton(
            new SuiteTestAssignment(new FixedTests(test), new HttpContextAccessor(), Microsoft.Extensions.Options.Options.Create(new SuiteSearchOptions()), TimeProvider.System)));

        var control = await service.SearchAsync(Request("water") with { ViewAsVariant = (test.TestGuid, "control") });
        var variant = await service.SearchAsync(Request("water") with { ViewAsVariant = (test.TestGuid, "b") });

        Assert.Equal(["bottle", "kettle"], Names(control));
        Assert.Equal(["kettle", "bottle", "jug"], Names(variant));
        Assert.False(variant.TestRankingFailed);
    }

    // Bug: an aborted request is swallowed as a provider failure and the search goes on.
    [Fact]
    public async Task SearchAsync_CanceledWhileEmbedding_Throws()
    {
        var index = await BuildAsync();
        var service = Service(index, Hybrid, new FakeEmbeddings(_ => [1, 0, 0], delay: TimeSpan.FromSeconds(30)), configure: options => options.Semantic.QueryTimeout = TimeSpan.FromSeconds(30));
        using var canceled = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SearchAsync(Request("water"), canceled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SearchAsync(Request("water"), new CancellationToken(canceled: true)));
    }

    // Bug: the fused query cannot explain a result, so the query explanation of a Hybrid search throws.
    [Fact]
    public async Task FusedQuery_ExplainsAResult()
    {
        var index = await BuildAsync();
        var service = Service(index, Hybrid, Embeddings());
        Query? ranked = null;
        service.Build = (query, _) => ranked = query;

        await service.SearchAsync(Request("water"));

        int kettle = index.Searcher.Search(new TermQuery(new Term("Name", "kettle")), 1).ScoreDocs[0].Doc;
        int hose = index.Searcher.Search(new TermQuery(new Term("Name", "hose")), 1).ScoreDocs[0].Doc;
        Assert.True(index.Searcher.Explain(ranked!, kettle).IsMatch);
        Assert.False(index.Searcher.Explain(ranked!, hose).IsMatch);
    }

    private static SuiteSearchRequest Request(string query) => new() { IndexName = Index, Query = query, TrackAnalytics = false, PageSize = 20 };

    /// <summary>The names of the hits, in order.</summary>
    private static string[] Names(SuiteSearchResponse response) => [.. response.Hits.Select(hit => hit.Fields["Name"][0])];

    /// <summary>A generator that embeds every query starting with "water" along the first axis, and any other text away from every document.</summary>
    private static FakeEmbeddings Embeddings() => new(QueryVector);

    /// <summary>The query vector of <see cref="Embeddings"/>.</summary>
    private static float[] QueryVector(string text) => text.StartsWith("water", StringComparison.Ordinal) ? [1, 0, 0] : [0, 0, -1];

    /// <summary>
    /// The search service over <paramref name="index"/> for an anonymous visitor, with <paramref name="method"/> as the index's ranking method.
    /// The index is this class's test index unless <paramref name="luceneIndex"/> names another, whose strategy <paramref name="register"/> adds.
    /// Did you mean loads its candidates from <paramref name="suggestions"/>, by default none. A given <paramref name="indexSettings"/> replaces the
    /// fixed settings, <paramref name="method"/> included.
    /// </summary>
    internal static CapturingSearch Service(
        IndexParts index,
        string method,
        IEmbeddingGenerator<string, Embedding<float>>? embeddings,
        ILogger<SuiteSearchService>? logger = null,
        Action<SuiteSearchOptions>? configure = null,
        RuleDefinition[]? rules = null,
        Action<IServiceCollection>? register = null,
        LuceneIndex? luceneIndex = null,
        FixedSuggestionLists? suggestions = null,
        IndexSettingsProvider? indexSettings = null)
    {
        luceneIndex ??= TestIndexes.Named(Index, typeof(HybridStrategy), Analyzer);
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        configure?.Invoke(options);
        var context = RuleSearchTests.PreviewContext(isPreview: false);
        var services = new ServiceCollection()
            .AddSingleton<HybridStrategy>()
            .AddSingleton<MemberRoleReader>(new StubMember([], context))
            .AddSiteAccess()
            .AddSingleton(Microsoft.Extensions.Options.Options.Create(new LuceneSearchOptions { IncludeSecuredItems = true }))
            .AddSingleton(Microsoft.Extensions.Options.Options.Create(options))
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddSingleton(new RankingMethodRegistry([typeof(RankingMethodRegistry).Assembly]));
        if (embeddings is not null)
        {
            services.AddSingleton(embeddings);
        }

        register?.Invoke(services);
        return new CapturingSearch(new SuiteSearchServiceDependencies(
            new OneIndex(luceneIndex),
            new FacetedSearch(index),
            services.BuildServiceProvider(),
            new DefaultSearchQueryFactory(Microsoft.Extensions.Options.Options.Create(options)),
            indexSettings ?? new FixedIndexSettings(options, EffectiveIndexSettings.Defaults(options, luceneIndex.IndexName) with { RankingMethod = method }),
            new FixedRules(rules ?? []),
            FixedSynonyms.None,
            FixedStopwords.None,
            suggestions ?? FixedSuggestionLists.None,
            new FixedHttpContext(context),
            TimeProvider.System,
            logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<SuiteSearchService>.Instance));
    }

    /// <summary>Indexes the entries as Kentico does, with their embeddings written by <see cref="SuiteDocumentWriter{T}.WriteAsync"/>.</summary>
    /// <param name="extra">Documents indexed after the shared ones.</param>
    private static Task<IndexParts> BuildAsync(params Entry[] extra) => BuildAsync(null, extra);

    /// <summary>
    /// Indexes the entries as Kentico does, with their embeddings, secured ones included, written by <see cref="SuiteDocumentWriter{T}.WriteAsync"/>
    /// from a generator reporting <paramref name="model"/>.
    /// </summary>
    /// <param name="model">The generator's model id; null reports none.</param>
    /// <param name="extra">Documents indexed after the shared ones.</param>
    private static Task<IndexParts> BuildAsync(string? model, params Entry[] extra)
    {
        Entry[] all = [.. Entries, .. extra];
        var vectors = all.ToDictionary(entry => entry.Title, entry => entry.Vector);
        // Secured documents are embedded too, so the access tests see them as candidates by meaning.
        var writer = new SuiteDocumentWriter<HybridDocument>
        {
            Embeddings = TestAccess.Embeddings(new FakeEmbeddings(text => vectors[text], model: model), new SuiteSemanticOptions { EmbedSecuredDocuments = true }),
        };
        return IndexAsync(writer, all.Select(entry => (
            new HybridDocument { Title = entry.Title, Name = entry.Name, Kind = entry.Kind, Access = entry.Access },
            (IIndexEventItemModel)new IndexEventReusableItemModel(1, entry.ItemGuid, "en", "Shop.Product", entry.Name, entry.Access != SuiteAccess.Public, 1, 1))));
    }

    /// <summary>
    /// Indexes <paramref name="documents"/> in memory as Kentico does, each written by <paramref name="writer"/> (with its embedding when the
    /// writer has a generator) and its item's ItemGuid, language and content type, and opens a searcher with its drill-sideways counter.
    /// </summary>
    /// <param name="writer">Writes each document.</param>
    /// <param name="documents">The documents with the items they are written for, in index order.</param>
    internal static async Task<IndexParts> IndexAsync<T>(SuiteDocumentWriter<T> writer, IEnumerable<(T Document, IIndexEventItemModel Item)> documents)
        where T : SuiteDocument, new()
    {
        var config = writer.CreateFacetsConfig();
        var directory = new RAMDirectory();
        var taxonomy = new RAMDirectory();
        using (var index = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        using (var taxonomyWriter = new DirectoryTaxonomyWriter(taxonomy))
        {
            foreach (var (source, item) in documents)
            {
                var document = await writer.WriteAsync(source, item, TestAccess.For(Index));
                document.Add(new StringField(BaseDocumentProperties.ITEM_GUID, item.ItemGuid.ToString(), Field.Store.YES));
                document.Add(new StringField(BaseDocumentProperties.LANGUAGE_NAME, item.LanguageName, Field.Store.YES));
                document.Add(new StringField(BaseDocumentProperties.CONTENT_TYPE_NAME, item.ContentTypeName, Field.Store.YES));
                index.AddDocument(config.Build(taxonomyWriter, document));
            }
        }

        var searcher = new IndexSearcher(DirectoryReader.Open(directory));
        return new IndexParts(searcher, new DrillSideways(searcher, config, new DirectoryTaxonomyReader(taxonomy)));
    }

    /// <summary>A document to index: its name, title, embedding, facet value and access.</summary>
    private sealed record Entry(string Name, string Title, float[] Vector)
    {
        public Guid ItemGuid { get; } = Guid.NewGuid();

        public string Kind { get; init; } = "tools";

        public SuiteAccess Access { get; init; } = SuiteAccess.Public;
    }

    /// <summary>A searcher with its drill-sideways counter.</summary>
    internal sealed record IndexParts(IndexSearcher Searcher, DrillSideways DrillSideways);

    /// <summary>A product: its title, embedded for its meaning, its name and its facet value.</summary>
    public sealed class HybridDocument : SuiteDocument
    {
        [SuiteTextField(Semantic = true)]
        public string? Title { get; init; }

        [SuiteKeywordField]
        public string? Name { get; init; }

        [SuiteKeywordField(Facet = true)]
        public string? Kind { get; init; }
    }

    /// <summary>The index's strategy, which gives the facet configuration.</summary>
    private sealed class HybridStrategy : DefaultLuceneIndexingStrategy
    {
        /// <inheritdoc/>
        public override FacetsConfig FacetsConfigFactory() => new SuiteDocumentWriter<HybridDocument>().CreateFacetsConfig();
    }

    /// <summary>A search service that hands the ranked query to <see cref="Build"/>, so a test can read it.</summary>
    internal sealed class CapturingSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        public Func<Query, SuiteSearchRequest, Query>? Build { get; set; }

        /// <inheritdoc/>
        protected override Query BuildQuery(Query rankedQuery, SuiteSearchRequest request) => Build?.Invoke(rankedQuery, request) ?? rankedQuery;
    }

    /// <summary>Lends the fixed searcher and its drill-sideways counter.</summary>
    private sealed class FacetedSearch(IndexParts parts) : ILuceneSearchService
    {
        public TResult UseSearcher<TResult>(LuceneIndex index, Func<IndexSearcher, TResult> useIndexSearcher) => useIndexSearcher(parts.Searcher);

        public TResult UseSearcherWithFacets<TResult>(LuceneIndex index, Query query, int n, Func<IndexSearcher, MultiFacets, TResult> useIndexSearcher) =>
            throw new NotSupportedException();

        public TResult UseSearcherWithDrillSideways<TResult>(LuceneIndex index, Func<IndexSearcher, DrillSideways, TResult> useIndexSearcher) =>
            useIndexSearcher(parts.Searcher, parts.DrillSideways);
    }

    /// <summary>Resolves the one index by name.</summary>
    private sealed class OneIndex(LuceneIndex index) : ILuceneIndexManager
    {
        public LuceneIndex? GetIndex(string indexName) => string.Equals(indexName, index.IndexName, StringComparison.OrdinalIgnoreCase) ? index : null;

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }
}
