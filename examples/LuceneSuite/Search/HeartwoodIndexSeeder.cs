using CMS.ContentEngine;
using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using LuceneSuiteExample.Models;

namespace LuceneSuiteExample.Search;

/// <summary>
/// Creates the <see cref="HeartwoodIndexingStrategy.IndexName"/> index on startup when it does not exist and
/// queues a rebuild while it is empty, so a database restored from the CI repository searches without admin setup.
/// Never stops the site from starting: failures are logged.
/// </summary>
/// <param name="indexManager">Adds the index configuration.</param>
/// <param name="storage">Reads the stored index configuration.</param>
/// <param name="luceneClient">Reads index statistics and queues the rebuild.</param>
/// <param name="channels">Supplies the channels the index configuration requires.</param>
/// <param name="languages">Supplies the languages to index.</param>
/// <param name="logger">Logs creation, rebuilds and failures.</param>
internal sealed class HeartwoodIndexSeeder(
    ILuceneIndexManager indexManager,
    ILuceneConfigurationStorageService storage,
    ILuceneClient luceneClient,
    IInfoProvider<ChannelInfo> channels,
    IInfoProvider<ContentLanguageInfo> languages,
    ILogger<HeartwoodIndexSeeder> logger) : IHostedService
{
    /// <summary>Creates the index if missing and queues a rebuild when it has no documents.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            // An empty channel table means a fresh database before the CI restore: nothing to index yet.
            if (!channels.Get().WhereEquals(nameof(ChannelInfo.ChannelName), HeartwoodConstants.ChannelName).Any())
            {
                return;
            }

            if (await storage.GetIndexDataOrNullAsync(HeartwoodIndexingStrategy.IndexName) is null)
            {
                indexManager.AddIndex(BuildIndexConfiguration());
                logger.LogInformation("Created Lucene index {IndexName}.", HeartwoodIndexingStrategy.IndexName);
            }

            var statistics = await luceneClient.GetStatistics(cancellationToken);
            if (statistics.FirstOrDefault(s => s.Name == HeartwoodIndexingStrategy.IndexName)?.Entries is null or 0)
            {
                // Rebuild only queues the items; the Lucene queue worker writes them in the background.
                await luceneClient.Rebuild(HeartwoodIndexingStrategy.IndexName, cancellationToken);
                logger.LogInformation("Queued a rebuild of the empty Lucene index {IndexName}.", HeartwoodIndexingStrategy.IndexName);
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to initialize the Lucene index {IndexName}.", HeartwoodIndexingStrategy.IndexName);
        }
    }

    /// <summary>Does nothing.</summary>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Index over the whole Heartwood channel for product and article pages. The product type is listed as a
    /// reusable type so a product edit raises the event that reindexes the pages linking it.
    /// </summary>
    private LuceneIndexModel BuildIndexConfiguration()
    {
        // Unsaved path infos have ID 0, which is the path ID the content types below refer to.
        var path = new LuceneIncludedPathItemInfo
        {
            LuceneIncludedPathItemChannelName = HeartwoodConstants.ChannelName,
            LuceneIncludedPathItemAliasPath = "/%"
        };

        List<LuceneIndexContentType> contentTypes =
        [
            new(ProductPage.CONTENT_TYPE_NAME, "Product page", path.LuceneIncludedPathItemId),
            new(ArticlePage.CONTENT_TYPE_NAME, "Article page", path.LuceneIncludedPathItemId)
        ];

        return new LuceneIndexModel
        {
            IndexName = HeartwoodIndexingStrategy.IndexName,
            StrategyName = HeartwoodIndexingStrategy.StrategyName,
            AnalyzerName = "Standard",
            LanguageNames = [.. languages.Get().Select(language => language.ContentLanguageName)],
            Channels = [new LuceneIndexChannelConfiguration([path], contentTypes, [.. channels.Get()])],
            ReusableContentTypeNames = [Product.CONTENT_TYPE_NAME]
        };
    }
}
