using CMS.ContentEngine;
using CMS.DataEngine;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

namespace Heartwood.Intranet.Search;

/// <summary>
/// Creates the intranet's indexes on startup when they do not exist: <see cref="IntranetIndexingStrategy.IndexName"/> over the pages of the
/// <see cref="ChannelName"/> channel and <see cref="DocumentsIndexingStrategy.IndexName"/> over the staff documents of the Content hub; and
/// queues a rebuild of each while the intranet's own copy of it is empty. Does nothing until the channel exists. Never stops the site from
/// starting: failures are logged per index.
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

    /// <summary>Creates each index if missing and queues a rebuild of each that has no documents.</summary>
    /// <param name="cancellationToken">Cancels the statistics reads and the rebuilds.</param>
    /// <returns>A task that completes when the indexes exist or the attempts are logged.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!channels.Get().WhereEquals(nameof(ChannelInfo.ChannelName), ChannelName).Any())
            {
                return;
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to read the intranet's channel; its Lucene indexes were not initialized.");
            return;
        }

        await Seed(IntranetIndexingStrategy.IndexName, BuildPagesConfiguration, cancellationToken);
        await Seed(DocumentsIndexingStrategy.IndexName, BuildDocumentsConfiguration, cancellationToken);
    }

    /// <summary>Creates the index if missing and queues a rebuild when it has no documents; logs a failure instead of throwing.</summary>
    /// <param name="indexName">The index's name.</param>
    /// <param name="configuration">Builds the index's configuration; called only when the index does not exist.</param>
    /// <param name="cancellationToken">Cancels the statistics read and the rebuild.</param>
    private async Task Seed(string indexName, Func<LuceneIndexModel> configuration, CancellationToken cancellationToken)
    {
        try
        {
            if (await storage.GetIndexDataOrNullAsync(indexName) is null)
            {
                indexManager.AddIndex(configuration());
                logger.LogInformation("Created Lucene index {IndexName}.", indexName);
            }

            // Each site keeps its index files under its own App_Data, so the intranet fills its copy itself.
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
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A completed task.</returns>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Index over every intranet page of the intranet channel, in every language.</summary>
    private LuceneIndexModel BuildPagesConfiguration()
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

    /// <summary>Index over every staff document in the Content hub, in every language; reusable items belong to no channel.</summary>
    private LuceneIndexModel BuildDocumentsConfiguration() => new()
    {
        IndexName = DocumentsIndexingStrategy.IndexName,
        StrategyName = DocumentsIndexingStrategy.StrategyName,
        AnalyzerName = "Standard",
        LanguageNames = [.. languages.Get().Select(language => language.ContentLanguageName)],
        ReusableContentTypeNames = [StaffDocument.CONTENT_TYPE_NAME]
    };
}
