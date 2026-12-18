using CMS.ContentEngine;
using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Heartwood.Models;

namespace Heartwood.Indexing;

/// <summary>
/// Creates the store's indexes on startup when they do not exist and queues a rebuild of each while it is empty, so a database restored from
/// the CI repository searches without admin setup: <see cref="HeartwoodIndexingStrategy.IndexName"/> in every language, and the UK market's
/// <see cref="HeartwoodUkIndexingStrategy.IndexName"/> in English. Never stops the site from starting: failures are logged, per index.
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
    /// <summary>Creates each index if missing and queues a rebuild of each that has no documents.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            // An empty channel table means a fresh database before the CI restore: nothing to index yet.
            if (!channels.Get().WhereEquals(nameof(ChannelInfo.ChannelName), HeartwoodConstants.ChannelName).Any())
            {
                return;
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to read the Heartwood channel; the Lucene indexes were not initialized.");
            return;
        }

        await Seed(HeartwoodIndexingStrategy.IndexName, HeartwoodIndexingStrategy.StrategyName, null, cancellationToken);
        // The UK market sells from the English pages only.
        await Seed(HeartwoodUkIndexingStrategy.IndexName, HeartwoodUkIndexingStrategy.StrategyName, "en", cancellationToken);
    }

    /// <summary>Creates one index if missing and queues its rebuild when it has no documents; logs a failure instead of throwing.</summary>
    /// <param name="indexName">The index.</param>
    /// <param name="strategyName">The strategy that writes it.</param>
    /// <param name="languageName">The one language it indexes; null for every language.</param>
    /// <param name="cancellationToken">Stops reading the statistics or queuing the rebuild.</param>
    private async Task Seed(string indexName, string strategyName, string? languageName, CancellationToken cancellationToken)
    {
        try
        {
            if (await storage.GetIndexDataOrNullAsync(indexName) is null)
            {
                indexManager.AddIndex(BuildIndexConfiguration(indexName, strategyName, languageName));
                logger.LogInformation("Created Lucene index {IndexName}.", indexName);
            }

            var statistics = await luceneClient.GetStatistics(cancellationToken);
            if (statistics.FirstOrDefault(s => s.Name == indexName)?.Entries is null or 0)
            {
                // Rebuild only queues the items; the Lucene queue worker writes them in the background.
                await luceneClient.Rebuild(indexName, cancellationToken);
                logger.LogInformation("Queued a rebuild of the empty Lucene index {IndexName}.", indexName);
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to initialize the Lucene index {IndexName}.", indexName);
        }
    }

    /// <summary>Does nothing.</summary>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Index over the whole Heartwood channel for product and article pages. The product type is listed as a
    /// reusable type so a product edit raises the event that reindexes the pages linking it.
    /// </summary>
    /// <param name="indexName">The index.</param>
    /// <param name="strategyName">The strategy that writes it.</param>
    /// <param name="languageName">The one language it indexes; null for every language.</param>
    private LuceneIndexModel BuildIndexConfiguration(string indexName, string strategyName, string? languageName)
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
            IndexName = indexName,
            StrategyName = strategyName,
            AnalyzerName = "Standard",
            LanguageNames = languageName is null ? [.. languages.Get().Select(language => language.ContentLanguageName)] : [languageName],
            Channels = [new LuceneIndexChannelConfiguration([path], contentTypes, [.. channels.Get()])],
            ReusableContentTypeNames = [Product.CONTENT_TYPE_NAME]
        };
    }
}
