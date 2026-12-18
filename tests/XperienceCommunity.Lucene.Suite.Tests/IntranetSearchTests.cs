using System.Net;
using System.Text.Json;

using CMS.Websites;

using Heartwood.Intranet;
using Heartwood.Intranet.Search;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The intranet example's declared search over an index its strategy wrote.</summary>
public sealed class IntranetSearchTests
{
    private const string Api = "/api/intranet";

    // Bug: the intranet's search answers every request with "unavailable" (its index has no searched fields), or misses a page its strategy wrote.
    [Fact]
    public async Task IntranetSearch_FindsAPageByItsTitle()
    {
        var logger = new RecordingLogger<SuiteSearchEndpoint>();
        await using var host = await SuiteSearchEndpointTests.Host.Start(
            logger: logger,
            index: IntranetIndexingStrategy.IndexName,
            searcher: Index(),
            services: services =>
            {
                services.AddSingleton<ILuceneIndexManager>(new IntranetIndex());
                services.AddTransient(_ => Strategy());
                // The Suite's own query factory and index settings, as AddLuceneSuite registers them, with no field weights saved in the admin:
                // the searched fields come from the site's options only.
                services.AddSingleton<IndexSettingsProvider>(provider => new FixedIndexSettings(provider.GetRequiredService<IOptions<SuiteSearchOptions>>().Value));
                services.AddSingleton<ISearchQueryFactory>(provider => new DefaultSearchQueryFactory(
                    provider.GetRequiredService<IOptions<SuiteSearchOptions>>(), provider.GetRequiredService<IndexSettingsProvider>()));
                services.AddIntranetSearch();
            },
            map: app => app.MapLuceneSuiteSearch(Api, IntranetSearch.SearchName));

        using var response = await host.Client.GetAsync($"{Api}?q=payroll");
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Warning);
        Assert.Equal(1, JsonDocument.Parse(body).RootElement.GetProperty("hits").GetArrayLength());
    }

    /// <summary>The intranet strategy as Kentico resolves it, with secured items indexed.</summary>
    private static IntranetIndexingStrategy Strategy() =>
        new(null!, Options.Create(new LuceneSearchOptions { IncludeSecuredItems = true }), NullLogger<IntranetIndexingStrategy>.Instance);

    /// <summary>One public intranet page, written by the intranet strategy.</summary>
    private static IndexSearcher Index()
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, SuiteDocumentWriterTests.Analyzer)))
        {
            var page = new IntranetPage { Title = "Payroll calendar", Summary = "When salaries are paid.", Body = "<p>Paid monthly.</p>", SystemFields = new WebPageFields() };
            var item = new IndexEventWebPageItemModel(1, Guid.NewGuid(), "en", IntranetPage.CONTENT_TYPE_NAME, "payroll", false, 1, 1, "HeartwoodIntranet", "/payroll", 0);
            writer.AddDocument(Strategy().Map(page, item));
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    /// <summary>Resolves the intranet index, built with the intranet strategy, as Kentico Lucene does.</summary>
    private sealed class IntranetIndex : ILuceneIndexManager
    {
        private readonly LuceneIndex index = TestIndexes.Named(IntranetIndexingStrategy.IndexName, typeof(IntranetIndexingStrategy), SuiteDocumentWriterTests.Analyzer);

        public LuceneIndex? GetIndex(string indexName) => string.Equals(indexName, index.IndexName, StringComparison.OrdinalIgnoreCase) ? index : null;

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => [index];

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }
}
