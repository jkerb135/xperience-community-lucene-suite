using CMS.Websites.Routing;

using Heartwood;
using Heartwood.Features.Search.Setup;
using Heartwood.Indexing;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Semantic;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The example store's registered access filter, which hides journal articles until their day in both stores.</summary>
public sealed class HeartwoodAccessScenarioTests
{
    private const string IntranetChannel = "HeartwoodIntranet";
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

    // Bug: the text of an article dated ahead is sent to the embedding provider before its day, or today's articles and the products, which have no
    // date, are no longer embedded.
    [Theory]
    [InlineData(HeartwoodIndexingStrategy.IndexName)]
    [InlineData(HeartwoodMarket.BritishIndexName)]
    public async Task AnArticle_IsNotEmbeddedBeforeItsDay(string indexName)
    {
        var generator = new FakeEmbeddings(_ => [1f]);
        var writer = new SuiteDocumentWriter<HeartwoodDocument> { IncludeContentTypeFacet = true, Embeddings = new SuiteDocumentEmbeddings(generator, new SuiteSemanticOptions(), Filters) };
        foreach (var document in Documents)
        {
            await writer.WriteAsync(document, Item(document), TestAccess.For(indexName));
        }

        Assert.Equal(["product", "past", "today"], generator.Calls.Select(call => call.Text));
    }

    // Bug: with the rule of the docs, which keeps the intranet's pages from visitors who are not signed in and leaves the store open, an intranet page
    // published in Heartwood's admin without "Requires sign-in" is embedded, or the store's pages no longer are.
    [Theory]
    [InlineData(IntranetChannel, 0)]
    [InlineData(HeartwoodConstants.ChannelName, 1)]
    public async Task ARuleForTheIntranetsChannel_KeepsItsPagesFromBeingEmbedded_AndTheStoresAreEmbedded(string channelName, int sent)
    {
        var accessor = new HttpContextAccessor();
        var generator = new FakeEmbeddings(_ => [1f]);
        var embeddings = TestAccess.Embeddings(generator, services: new ServiceCollection().AddChannels(accessor, HeartwoodConstants.ChannelName, IntranetChannel),
            filters: new RegisterAccessFilterAttribute(typeof(IntranetForStaff)));

        var written = await new SuiteDocumentWriter<HeartwoodDocument> { IncludeContentTypeFacet = true, Embeddings = embeddings }.WriteAsync(Documents[0],
            new IndexEventWebPageItemModel(1, Guid.NewGuid(), "en", "Test.Page", "page", false, 1, 1, channelName, "/page", 0), TestAccess.For("pages"));

        Assert.Equal(sent, generator.Calls.Count);
        Assert.Equal("product", written.Get("Title"));
    }

    /// <summary>The documented rule for one website channel.</summary>
    private sealed class IntranetForStaff(IHttpContextAccessor httpContextAccessor, IWebsiteChannelContext channel) : ISuiteAccessFilter
    {
        /// <inheritdoc/>
        public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context)
        {
            bool intranet = string.IsNullOrEmpty(channel.WebsiteChannelName) || channel.WebsiteChannelName == IntranetChannel;
            if (intranet && httpContextAccessor.HttpContext?.User.Identity?.IsAuthenticated != true)
            {
                // A group without conditions shows nothing.
                access.AnyOf(_ => { });
                return;
            }

            access.Everything();
        }
    }

    /// <summary>The example's own registrations, on the day of <see cref="Now"/>.</summary>
    private static SiteAccessFilters Filters() => new([typeof(PublishedArticles).Assembly],
        new ServiceCollection().AddSingleton<TimeProvider>(new ManualClock(Now)).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
        new ExampleIndexes(), TimeProvider.System, NullLogger<SiteAccessFilters>.Instance);

    /// <summary>One product and three articles.</summary>
    private static HeartwoodDocument[] Documents =>
    [
        new HeartwoodDocument { Title = "product", Type = HeartwoodIndexingStrategy.ProductType },
        Article("past", Now.UtcDateTime.AddYears(-1)),
        Article("today", Now.UtcDateTime.Date.AddHours(23)),
        Article("tomorrow", Now.UtcDateTime.Date.AddDays(1)),
    ];

    /// <summary>The item a document is written for.</summary>
    private static IndexEventReusableItemModel Item(HeartwoodDocument document) => new(1, Guid.NewGuid(), "en", "Test.Item", document.Title!, false, 1, 1);

    /// <summary>The titles the example's own registrations let a visitor see in an index of one product and three articles, sorted.</summary>
    /// <param name="indexName">The store's index.</param>
    /// <param name="assumed">What the query tester assumes, or null.</param>
    /// <returns>The titles.</returns>
    private static string[] Visible(string indexName, IReadOnlyList<AssumedAccess>? assumed)
    {
        var searcher = Index(Documents);

        var decision = Filters().Decide(indexName, null, MultiFields.GetMergedFieldInfos(searcher.IndexReader), assumed, anonymous: false);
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
                Document written = writer.Write(document, Item(document));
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
