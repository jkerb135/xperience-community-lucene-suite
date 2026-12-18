using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Relevance;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class SuiteRelevanceTests
{
    internal const string Index = "relevance-test";
    internal static readonly Guid Machine = Guid.Parse("dddddddd-0000-0000-0000-000000000001");
    internal static readonly Guid Grinder = Guid.Parse("dddddddd-0000-0000-0000-000000000002");
    internal static readonly Guid Tea = Guid.Parse("dddddddd-0000-0000-0000-000000000003");

    // Bug: the gain or the rank discount is off by one, the ideal ranking is not sorted, or results below k count, so the scores compare rankings wrongly.
    [Theory]
    [InlineData(10, new[] { 3, 2, 1 }, 1.0)]
    [InlineData(10, new[] { 1, 2, 3 }, 0.6806)]
    [InlineData(10, new[] { 0, 3 }, 0.4702)]
    [InlineData(10, new int[0], 0.0)]
    [InlineData(1, new[] { 0, 3, 2, 1 }, 0.0)]
    public void Ndcg_ScoresARankingAgainstTheIdealOrder(int k, int[] ranked, double expected)
    {
        Assert.Equal(expected, SuiteRelevance.Ndcg(k, ranked, [1, 3, 2]), precision: 4);
    }

    // Bug: the best-first search scores below 1, a search with no relevant grade drags the mean down, or the compared ranking method is ignored
    // (or leaks into the index's own searches afterwards).
    [Fact]
    public async Task Measure_ScoresEachGradedSearch_AndAnotherMethodChangesTheMeasure()
    {
        var (relevance, search) = await RelevanceAsync();
        var grades = new Dictionary<string, IReadOnlyDictionary<Guid, int>>
        {
            ["espresso"] = new Dictionary<Guid, int> { [Grinder] = 3, [Machine] = 1 },
            ["tea"] = new Dictionary<Guid, int> { [Tea] = 3 },
            ["decaf"] = new Dictionary<Guid, int> { [Tea] = 0 },
        };

        var standard = await relevance.MeasureAsync(Index, null, null, grades, default);
        var summary = await relevance.MeasureAsync(Index, "Tests.Summary", null, grades, default);
        var again = await relevance.MeasureAsync(Index, null, null, grades, default);

        Assert.Equal("LuceneSuite.Standard", standard.RankingMethod);
        Assert.Equal(["decaf", "espresso", "tea"], standard.Searches.Select(score => score.Query));
        Assert.Equal([null, 0.131, 1.0], standard.Searches.Select(score => score.Ndcg is { } ndcg ? Math.Round(ndcg, 3) : (double?)null));
        Assert.Equal((1.0 + 0.131) / 2, standard.MeanNdcg!.Value, precision: 3);
        Assert.Equal(2, standard.Searches.Single(score => score.Query == "espresso").GradedResults);
        Assert.Equal("Tests.Summary", summary.RankingMethod);
        Assert.Equal(0.917, summary.Searches.Single(score => score.Query == "espresso").Ndcg!.Value, precision: 3);
        Assert.Equal(standard.MeanNdcg, again.MeanNdcg);
        Assert.All(search.Requests, request => Assert.False(request.TrackAnalytics));
    }

    // Bug: a typo in the compared method silently measures the standard ranking, or the measure runs no search when canceled midway.
    [Fact]
    public async Task Measure_RefusesAnUnregisteredMethod_AndHonorsCancellation()
    {
        var (relevance, _) = await RelevanceAsync();
        var grades = new Dictionary<string, IReadOnlyDictionary<Guid, int>> { ["tea"] = new Dictionary<Guid, int> { [Tea] = 3 } };
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => relevance.MeasureAsync(Index, "Tests.Missing", null, grades, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => relevance.MeasureAsync(Index, null, null, grades, canceled.Token));
    }

    /// <summary>
    /// The measure over three documents, searched in Title by the standard ranking: "espresso" is the machine's title and the grinder's summary,
    /// "tea" the tea's title. The Tests.Summary method searches the summary only. Grades are read from <paramref name="grades"/> (none: only the
    /// overload taking grades works). Also returns the search, which records the requests.
    /// </summary>
    internal static async Task<(SuiteRelevance Relevance, RecordingSearch Search)> RelevanceAsync(IInfoProvider<RelevanceGradeInfo>? grades = null)
    {
        var parts = await HybridSearchTests.IndexAsync(new SuiteDocumentWriter<RelevanceDocument>(),
        [
            (new RelevanceDocument { Title = "espresso machine", Summary = "grinder" }, Item(Machine)),
            (new RelevanceDocument { Title = "grinder", Summary = "espresso" }, Item(Grinder)),
            (new RelevanceDocument { Title = "tea", Summary = "decaf" }, Item(Tea)),
        ]);
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        var settings = new IndexSettingsProvider(null!, new SavedSettingsCache(options), Options.Create(options), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        var registry = new RankingMethodRegistry([typeof(SuiteRelevanceTests).Assembly, typeof(RankingMethodRegistry).Assembly]);
        var search = new RecordingSearch(HybridSearchTests.Service(
            parts,
            "LuceneSuite.Standard",
            null,
            configure: suite => suite.SearchFields[Index] = new() { ["Title"] = 1f },
            register: services => services.AddSingleton(registry).AddSingleton<DefaultLuceneIndexingStrategy>(),
            luceneIndex: TestIndexes.Named(Index, typeof(DefaultLuceneIndexingStrategy), HybridSearchTests.Analyzer),
            indexSettings: settings));
        return (new SuiteRelevance(search.Inner, grades!, new NamedIndexes((Index, typeof(DefaultLuceneIndexingStrategy))), settings, registry), search);
    }

    /// <summary>An item of the test index, in English.</summary>
    private static IIndexEventItemModel Item(Guid guid) => new IndexEventReusableItemModel(1, guid, "en", "Shop.Product", guid.ToString(), false, 1, 1);

    /// <summary>A product with a title and a summary.</summary>
    public sealed class RelevanceDocument : SuiteDocument
    {
        [SuiteTextField]
        public string? Title { get; init; }

        [SuiteTextField]
        public string? Summary { get; init; }
    }

    /// <summary>The search service, recording each request it builds a query for.</summary>
    internal sealed class RecordingSearch
    {
        /// <summary>Wraps <paramref name="inner"/>, recording through its query hook.</summary>
        public RecordingSearch(HybridSearchTests.CapturingSearch inner)
        {
            Inner = inner;
            inner.Build = (query, request) =>
            {
                Requests.Add(request);
                return query;
            };
        }

        /// <summary>The search service.</summary>
        public HybridSearchTests.CapturingSearch Inner { get; }

        /// <summary>The requests searched, in order.</summary>
        public List<SuiteSearchRequest> Requests { get; } = [];
    }
}
