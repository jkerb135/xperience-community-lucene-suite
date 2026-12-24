using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class StopwordSearchTests
{
    private const string Index = "stopwords-test";
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);
    private static readonly Guid Matrix = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid Film = Guid.Parse("cccccccc-0000-0000-0000-000000000002");
    private static readonly Guid Tickets = Guid.Parse("cccccccc-0000-0000-0000-000000000003");
    private static readonly string[] BuyThe = ["buy", "the"];
    private static readonly SynonymDefinition TheMatrix = new(7, Index, SynonymKind.OneWay, "the matrix", ["matrix film"]);

    [Fact]
    public void SynonymMatchesTheTypedText_ThenStopwordsAreRemovedFromTextAndVariant()
    {
        var factory = new RecordingFactory();

        var response = Search("buy the matrix", BuyThe, [TheMatrix], factory);

        Assert.Equal(new SuiteAppliedSynonym(7, "the matrix", "matrix film"), Assert.Single(response.AppliedSynonyms));
        Assert.Equal(["matrix", "matrix film"], factory.Texts);
        Assert.Equal(["buy", "the"], response.RemovedStopwords);
        Assert.False(response.StopwordsFailed);
        Assert.Contains(Film, response.Hits.Select(hit => hit.ItemGuid!.Value));
    }

    [Fact]
    public void StopwordInASynonymReplacement_IsRemoved_ButNotListedAsRemoved()
    {
        var factory = new RecordingFactory();

        var response = Search("flick", BuyThe, [new SynonymDefinition(8, Index, SynonymKind.OneWay, "flick", ["the film"])], factory);

        Assert.Equal(["flick", "film"], factory.Texts);
        Assert.Empty(response.RemovedStopwords);
        Assert.Equal(new SuiteAppliedSynonym(8, "flick", "the film"), Assert.Single(response.AppliedSynonyms));
    }

    [Fact]
    public void RemovedStopwords_AreInQueryOrder_WithoutDuplicates_AsTyped()
    {
        var factory = new RecordingFactory();

        var response = Search("The matrix, BUY! the buy", BuyThe, [], factory);

        Assert.Equal(["The", "BUY"], response.RemovedStopwords);
        Assert.Equal(["matrix,"], factory.Texts);
    }

    [Theory]
    [InlineData("the buy")]
    [InlineData("the - buy")]
    [InlineData("the & ?")]
    public void NothingMeaningfulLeft_SearchesTheFullText_WithTheSameHits(string query)
    {
        var factory = new RecordingFactory();

        var stripped = Search(query, BuyThe, [], factory);
        var unstripped = Search(query, BuyThe, [], applyStopwords: false);

        Assert.Equal([query], factory.Texts);
        Assert.Empty(stripped.RemovedStopwords);
        Assert.Equal(unstripped.Hits.Select(hit => (hit.ItemGuid, hit.Score)), stripped.Hits.Select(hit => (hit.ItemGuid, hit.Score)));
        Assert.Equal(unstripped.TotalHits, stripped.TotalHits);
    }

    [Fact]
    public void FullTextFallback_StillFindsDocuments()
    {
        // StandardAnalyzer already drops "the", so "the - buy" searches "buy" and finds the tickets document.
        var response = Search("the - buy", BuyThe, []);

        Assert.Equal([Tickets], response.Hits.Select(hit => hit.ItemGuid!.Value));
    }

    [Fact]
    public void VariantEqualToTheStrippedText_IsDropped_WithItsSubstitution()
    {
        var factory = new RecordingFactory();
        SynonymDefinition[] synonyms =
        [
            new(1, Index, SynonymKind.OneWay, "the", ["buy"]),
            new(2, Index, SynonymKind.OneWay, "matrix", ["film"]),
        ];

        var response = Search("the matrix", BuyThe, synonyms, factory);

        Assert.Equal(["matrix", "film"], factory.Texts);
        Assert.Equal(new SuiteAppliedSynonym(2, "matrix", "film"), Assert.Single(response.AppliedSynonyms));
        Assert.Equal(["the"], response.RemovedStopwords);
    }

    [Fact]
    public void VariantMadeOnlyOfStopwords_IsSearchedUnchanged()
    {
        var factory = new RecordingFactory();

        var response = Search("flick", BuyThe, [new SynonymDefinition(9, Index, SynonymKind.OneWay, "flick", ["the buy"])], factory);

        Assert.Equal(["flick", "the buy"], factory.Texts);
        Assert.Single(response.AppliedSynonyms);
    }

    [Fact]
    public void ApplyStopwordsOff_AndBlankQuery_NeverLoadStopwords()
    {
        var counting = new CountingStopwords(BuyThe);

        var off = Run(Request("buy the matrix") with { ApplyStopwords = false }, counting, []);
        var blank = Run(Request("   "), counting, []);
        var empty = Run(Request(null), counting, []);

        Assert.Equal(0, counting.Calls);
        Assert.Empty(off.RemovedStopwords);
        Assert.Equal(3, blank.TotalHits);
        Assert.Equal(3, empty.TotalHits);

        Run(Request("buy the matrix"), counting, []);
        Assert.Equal(1, counting.Calls);
    }

    [Fact]
    public void ApplyStopwordsOff_IgnoresAFailingProvider()
    {
        var response = Run(Request("buy the matrix") with { ApplyStopwords = false }, new FailingStopwords(), []);

        Assert.False(response.StopwordsFailed);
    }

    [Fact]
    public void ProviderFailure_SearchesTheFullText_AndSetsStopwordsFailed()
    {
        var factory = new RecordingFactory();

        var response = Run(Request("buy the matrix"), new FailingStopwords(), [], factory);

        Assert.True(response.StopwordsFailed);
        Assert.False(response.SynonymsFailed);
        Assert.Empty(response.RemovedStopwords);
        Assert.Equal(["buy the matrix"], factory.Texts);
        Assert.Contains(Matrix, response.Hits.Select(hit => hit.ItemGuid!.Value));
    }

    [Fact]
    public void FailureWhileSearchingTheStrippedText_RerunsWithTheFullText()
    {
        var factory = new RecordingFactory(failOn: "matrix");

        var response = Search("buy the matrix", BuyThe, [], factory);

        Assert.True(response.StopwordsFailed);
        Assert.False(response.SynonymsFailed);
        Assert.False(response.RulesFailed);
        Assert.Empty(response.RemovedStopwords);
        Assert.Equal(["matrix", "buy the matrix"], factory.Texts);
    }

    [Fact]
    public void RulesSeeTheTypedText_NotTheStrippedText()
    {
        var request = Request("buy the matrix");
        RuleDefinition[] rules =
        [
            new(1, Index, 1, Publication.Always, [new RuleQueryCondition(RuleAnchoring.Is, "buy the matrix", [], null)], new RuleActions([], [Film], [], null)),
            new(2, Index, 2, Publication.Always, [new RuleQueryCondition(RuleAnchoring.Is, "matrix", [], null)], new RuleActions([], [Matrix], [], null)),
        ];

        var response = Service(new FixedStopwords(BuyThe), FixedSynonyms.None, new FixedRules(rules), new DefaultSearchQueryFactory(Options.Create(SearchOptions())))
            .SearchWithRules(request, executor => executor.Search(request, Analyzer, BuildIndex()));

        Assert.Equal([1], response.FiredRuleIds);
        Assert.Equal(["buy", "the"], response.RemovedStopwords);
        Assert.Equal("buy the matrix", request.Query);
    }

    private static SuiteSearchResponse Search(string query, string[] stopwords, SynonymDefinition[] synonyms, ISearchQueryFactory? factory = null, bool applyStopwords = true) =>
        Run(Request(query) with { ApplyStopwords = applyStopwords }, new FixedStopwords(stopwords), synonyms, factory);

    private static SuiteSearchResponse Run(SuiteSearchRequest request, StopwordProvider stopwords, SynonymDefinition[] synonyms, ISearchQueryFactory? factory = null) =>
        Service(stopwords, new FixedSynonyms(synonyms), new FixedRules([]), factory ?? new DefaultSearchQueryFactory(Options.Create(SearchOptions())))
            .SearchWithRules(request, executor => executor.Search(request, Analyzer, BuildIndex()));

    private static SuiteSearchOptions SearchOptions()
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        return options;
    }

    private static SuiteSearchService Service(StopwordProvider stopwords, SynonymProvider synonyms, RuleProvider rules, ISearchQueryFactory factory) =>
        new(null!, null!, null!, factory, new FixedIndexSettings(SearchOptions()), rules, synonyms, stopwords, FixedSuggestionLists.None, new Microsoft.AspNetCore.Http.HttpContextAccessor(), TimeProvider.System, NullLogger<SuiteSearchService>.Instance);

    private static SuiteSearchRequest Request(string? query) => new() { IndexName = Index, Query = query, TrackAnalytics = false };

    private static IndexSearcher BuildIndex()
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            writer.AddDocument(Document(Matrix, "the matrix"));
            writer.AddDocument(Document(Film, "matrix film"));
            writer.AddDocument(Document(Tickets, "buy tickets"));
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    private static Document Document(Guid guid, string title) =>
    [
        new StringField(BaseDocumentProperties.ITEM_GUID, guid.ToString(), Field.Store.YES),
        new TextField("Title", title, Field.Store.YES),
    ];

    /// <summary>Builds the default query and records every text it is given; throws on a text equal to <paramref name="failOn"/>.</summary>
    private sealed class RecordingFactory(string? failOn = null) : ISearchQueryFactory
    {
        private readonly DefaultSearchQueryFactory inner = new(Options.Create(SearchOptions()));

        public List<string> Texts { get; } = [];

        public Query Create(string indexName, string queryText, Analyzer analyzer)
        {
            Texts.Add(queryText);
            if (queryText == failOn)
            {
                throw new InvalidOperationException("bad text");
            }

            return inner.Create(indexName, queryText, analyzer);
        }
    }
}

internal sealed class FixedStopwords(IEnumerable<string> words)
    : StopwordProvider(null!, null!, Options.Create(new SuiteSearchOptions()), TimeProvider.System, NullLogger<StopwordProvider>.Instance)
{
    private readonly StopwordSet set = new(words);

    public static FixedStopwords None { get; } = new([]);

    public override StopwordSet GetStopwords(string indexName) => set;
}

internal sealed class FailingStopwords()
    : StopwordProvider(null!, null!, Options.Create(new SuiteSearchOptions()), TimeProvider.System, NullLogger<StopwordProvider>.Instance)
{
    public override StopwordSet GetStopwords(string indexName) => throw new InvalidOperationException("database down");
}

internal sealed class CountingStopwords(IEnumerable<string> words)
    : StopwordProvider(null!, null!, Options.Create(new SuiteSearchOptions()), TimeProvider.System, NullLogger<StopwordProvider>.Instance)
{
    private readonly StopwordSet set = new(words);

    public int Calls { get; private set; }

    public override StopwordSet GetStopwords(string indexName)
    {
        Calls++;
        return set;
    }
}
