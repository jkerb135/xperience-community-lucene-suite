using Heartwood.Features.Search.Ranking;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using XperienceCommunity.Lucene.Suite.Ranking;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The example store's own ranking method, which its demo A/B test compares with the standard ranking.</summary>
public sealed class HeartwoodRankingScenarioTests
{
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);

    // Bug: the method ignores the title, scores another field, or drops the standard query so the standard ranking's order comes back unchanged.
    [Fact]
    public void TitleFirst_RanksATitleMatch_AboveABodyOnlyMatchThatTheStandardRankingPutsFirst()
    {
        using var reader = DirectoryReader.Open(Index());
        var searcher = new IndexSearcher(reader);
        var standard = new BooleanQuery
        {
            { new TermQuery(new Term(TitleFirstRankingMethod.TitleField, "router")), Occur.SHOULD },
            { new TermQuery(new Term("Body", "router")), Occur.SHOULD },
        };
        var context = new RankingContext("Heartwood", "Router", standard,
            [new(TitleFirstRankingMethod.TitleField, 1f), new("Body", 1f)], Analyzer, reader);

        Assert.Equal(["bits", "table"], Ids(searcher, standard));
        Assert.Equal(["table", "bits"], Ids(searcher, new TitleFirstRankingMethod().Rank(context, CancellationToken.None)));
    }

    /// <summary>The ids of the documents a query finds, best first.</summary>
    private static string[] Ids(IndexSearcher searcher, Query query) =>
        [.. searcher.Search(query, 10).ScoreDocs.Select(hit => searcher.Doc(hit.Doc).Get("Id"))];

    /// <summary>
    /// Three products: a router table with "router" once in a long title, a bit set with "router" three times in its text only, and a product
    /// without the word.
    /// </summary>
    private static RAMDirectory Index()
    {
        var directory = new RAMDirectory();
        using var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer));
        writer.AddDocument(Product("table", "Benchtop router table, fence and featherboard", "A flat top for small parts."));
        writer.AddDocument(Product("bits", "Bit set", "Router bits for every router: twelve router profiles."));
        writer.AddDocument(Product("plane", "Block plane", "Low-angle plane for end grain."));
        return directory;
    }

    /// <summary>A product document with an id, a title and a body.</summary>
    private static Document Product(string id, string title, string body) =>
    [
        new StringField("Id", id, Field.Store.YES),
        new TextField(TitleFirstRankingMethod.TitleField, title, Field.Store.NO),
        new TextField("Body", body, Field.Store.NO),
    ];
}
