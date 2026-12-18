using CMS.ContentEngine;
using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

namespace Heartwood.Intranet.Search;

/// <summary>
/// Creates the <see cref="IntranetIndexingStrategy.IndexName"/> index over the <see cref="ChannelName"/> channel on startup when it does not
/// exist, and queues a rebuild while the intranet's own copy of it is empty. Does nothing until the channel exists. Never stops the site from
/// starting: failures are logged.
/// </summary>
/// <param name="indexManager">Adds the index configuration.</param>
/// <param name="storage">Reads the stored index configuration.</param>
/// <param name="luceneClient">Reads index statistics and queues the rebuild.</param>
/// <param name="channels">Supplies the channels the index configuration requires.</param>
/// <param name="languages">Supplies the languages to index.</param>
/// <param name="logger">Logs creation, rebuilds and failures.</param>
internal sealed class IntranetIndexSeeder(
    ILuceneIndexManager indexManager,
    ILuceneConfigurationStorageService storage,
    ILuceneClient luceneClient,
    IInfoProvider<ChannelInfo> channels,
    IInfoProvider<ContentLanguageInfo> languages,
    ILogger<IntranetIndexSeeder> logger) : IHostedService
{
    /// <summary>Code name of the website channel the intranet serves.</summary>
    public const string ChannelName = "HeartwoodIntranet";

    /// <summary>Creates the index if missing and queues a rebuild when it has no documents.</summary>
    /// <param name="cancellationToken">Cancels the statistics read and the rebuild.</param>
    /// <returns>A task that completes when the index exists or the attempt is logged.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!channels.Get().WhereEquals(nameof(ChannelInfo.ChannelName), ChannelName).Any())
            {
                return;
            }

            if (await storage.GetIndexDataOrNullAsync(IntranetIndexingStrategy.IndexName) is null)
            {
                indexManager.AddIndex(BuildIndexConfiguration());
                logger.LogInformation("Created Lucene index {IndexName}.", IntranetIndexingStrategy.IndexName);
            }

            // Each site keeps its index files under its own App_Data, so the intranet fills its copy itself.
            var statistics = await luceneClient.GetStatistics(cancellationToken);
            if (statistics.FirstOrDefault(s => s.Name == IntranetIndexingStrategy.IndexName)?.Entries is null or 0)
            {
                // Rebuild only queues the items; the Lucene queue worker writes them in the background.
                await luceneClient.Rebuild(IntranetIndexingStrategy.IndexName, cancellationToken);
                logger.LogInformation("Queued a rebuild of the empty Lucene index {IndexName}.", IntranetIndexingStrategy.IndexName);
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to initialize the Lucene index {IndexName}.", IntranetIndexingStrategy.IndexName);
        }
    }

    /// <summary>Does nothing.</summary>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A completed task.</returns>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Index over every intranet page of the intranet channel, in every language.</summary>
    private LuceneIndexModel BuildIndexConfiguration()
    {
        // Unsaved path infos have ID 0, which is the path ID the content type below refers to.
        var path = new LuceneIncludedPathItemInfo
        {
            LuceneIncludedPathItemChannelName = ChannelName,
            LuceneIncludedPathItemAliasPath = "/%"
        };

        return new LuceneIndexModel
        {
            IndexName = IntranetIndexingStrategy.IndexName,
            StrategyName = IntranetIndexingStrategy.StrategyName,
            AnalyzerName = "Standard",
            LanguageNames = [.. languages.Get().Select(language => language.ContentLanguageName)],
            Channels = [new LuceneIndexChannelConfiguration([path], [new(IntranetPage.CONTENT_TYPE_NAME, "Intranet page", path.LuceneIncludedPathItemId)], [.. channels.Get()])]
        };
    }
}
