using Heartwood.Features.Search.Setup;
using Heartwood.Indexing;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Documents;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The example store's registered access filter, which hides journal articles until their day in both stores.</summary>
public sealed class HeartwoodAccessScenarioTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    // Bug: the filter is not registered for one of the stores or names a field its documents do not have, hides products (which have no date) or
    // today's article, or shows tomorrow's; or the query tester cannot look ahead.
    [Theory]
    [InlineData(HeartwoodIndexingStrategy.IndexName)]
    [InlineData(HeartwoodMarket.BritishIndexName)]
    public void AnArticle_IsHiddenUntilItsDay_AndProductsNever(string indexName)
    {
        Assert.Equal(["past", "product", "today"], Visible(indexName, null));
        Assert.Equal(["past", "product", "today", "tomorrow"],
            Visible(indexName, [new AssumedAccess(nameof(HeartwoodDocument.Published), [], null, new DateTime(2027, 1, 31, 0, 0, 0, DateTimeKind.Utc))]));
    }

    /// <summary>The titles the example's own registrations let a visitor see in an index of one product and three articles, sorted.</summary>
    /// <param name="indexName">The store's index.</param>
    /// <param name="assumed">What the query tester assumes, or null.</param>
    /// <returns>The titles.</returns>
    private static string[] Visible(string indexName, IReadOnlyList<AssumedAccess>? assumed)
    {
        var filters = new SiteAccessFilters([typeof(PublishedArticles).Assembly],
            new ServiceCollection().AddSingleton<TimeProvider>(new ManualClock(Now)).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            new ExampleIndexes(), TimeProvider.System, NullLogger<SiteAccessFilters>.Instance);
        var searcher = Index(
            new HeartwoodDocument { Title = "product", Type = HeartwoodIndexingStrategy.ProductType },
            Article("past", Now.UtcDateTime.AddYears(-1)),
            Article("today", Now.UtcDateTime.Date.AddHours(23)),
            Article("tomorrow", Now.UtcDateTime.Date.AddDays(1)));

        var decision = filters.Decide(indexName, null, MultiFields.GetMergedFieldInfos(searcher.IndexReader), assumed, anonymous: false);
        Assert.Equal(SiteAccessStatus.Applied, Assert.Single(decision.Rules).Status);

        return [.. searcher.Search(decision.Filter!, 10).ScoreDocs.Select(hit => searcher.Doc(hit.Doc).Get("Title")).Order(StringComparer.Ordinal)];
    }

    /// <summary>A journal article.</summary>
    private static HeartwoodDocument Article(string title, DateTime published) =>
        new() { Title = title, Type = HeartwoodIndexingStrategy.ArticleType, Published = published };

    /// <summary>The documents as the example's strategy writes them.</summary>
    private static IndexSearcher Index(params HeartwoodDocument[] documents)
    {
        var writer = new SuiteDocumentWriter<HeartwoodDocument>();
        var config = writer.CreateFacetsConfig();
        var directory = new RAMDirectory();
        var taxonomy = new DirectoryTaxonomyWriter(new RAMDirectory());
        using (var index = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, MemberAccessSearchTests.Analyzer)))
        {
            foreach (var document in documents)
            {
                Document written = writer.Write(document, new IndexEventReusableItemModel(1, Guid.NewGuid(), "en", "Test.Item", document.Title!, false, 1, 1));
                index.AddDocument(config.Build(taxonomy, written));
            }
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    /// <summary>The example site's indexes, so a registration for another name would be reported.</summary>
    private sealed class ExampleIndexes : ILuceneIndexManager
    {
        /// <inheritdoc/>
        public LuceneIndex? GetIndex(string indexName) => TestIndexes.Named(indexName, typeof(DefaultLuceneIndexingStrategy), MemberAccessSearchTests.Analyzer);

        /// <inheritdoc/>
        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        /// <inheritdoc/>
        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        /// <inheritdoc/>
        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }
}
