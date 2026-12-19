using CMS.Helpers;

using Kentico.Content.Web.Mvc;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Documents;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Documents;

namespace Heartwood.Intranet.Search;

/// <summary>
/// Indexes intranet pages into the <see cref="IndexName"/> index as <see cref="IntranetDocument"/>s, each with the page's own membership
/// access, so a search shows a member only the pages Kentico lets them open. Secured pages are indexed only when
/// <c>CMSLuceneSearch:IncludeSecuredItems</c> is on. Registered in both the intranet and Heartwood, which hosts the admin and indexes the
/// pages editors publish there.
/// </summary>
/// <param name="contentRetriever">Retrieves the indexed pages.</param>
/// <param name="searchOptions">Kentico Lucene's options; they say whether secured pages are indexed.</param>
/// <param name="logger">Receives the writer's warning about a secured page written without access.</param>
public sealed class IntranetIndexingStrategy(
    IContentRetriever contentRetriever,
    IOptions<LuceneSearchOptions> searchOptions,
    ILogger<IntranetIndexingStrategy> logger) : DefaultLuceneIndexingStrategy
{
    /// <summary>Name of the intranet's index.</summary>
    public const string IndexName = "HeartwoodIntranet";

    /// <summary>Name the strategy is registered under.</summary>
    public const string StrategyName = "HeartwoodIntranet";

    // An instance field: an invalid document class then fails each index run with a clear error instead of breaking the strategy type.
    private readonly SuiteDocumentWriter<IntranetDocument> writer = new() { Logger = logger };

    /// <summary>Maps an intranet page to a document; returns null for every other item.</summary>
    /// <param name="item">The item Kentico is indexing.</param>
    /// <param name="context">The index the document is for.</param>
    /// <param name="cancellationToken">Cancels the page query.</param>
    public override async Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken) =>
        item is IndexEventWebPageItemModel { ContentTypeName: IntranetPage.CONTENT_TYPE_NAME } page ? Map(await GetPage(page, cancellationToken), item) : null;

    /// <summary>
    /// Writes the document of a retrieved intranet page. Returns null when the page was not found and, while secured items are not indexed,
    /// for a secured page.
    /// </summary>
    /// <param name="page">The retrieved page, or null when it was not found.</param>
    /// <param name="item">The item Kentico is indexing.</param>
    internal Document? Map(IntranetPage? page, IIndexEventItemModel item)
    {
        if (page is null)
        {
            return null;
        }

        var access = SuiteAccess.Of(page);

        // Until secured items are indexed there is no access filter on searches, so secured pages stay out.
        return access != SuiteAccess.Public && !searchOptions.Value.IncludeSecuredItems
            ? null
            : writer.Write(new IntranetDocument { Access = access, Title = page.Title, Summary = page.Summary, Body = HTMLHelper.StripTags(page.Body) }, item);
    }

    /// <summary>Retrieves the published page, secured or not, in the item's language and channel; null when it is not found.</summary>
    /// <param name="page">The page Kentico is indexing.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    private async Task<IntranetPage?> GetPage(IndexEventWebPageItemModel page, CancellationToken cancellationToken)
    {
        var result = await contentRetriever.RetrievePagesByGuids<IntranetPage>(
            [page.ItemGuid],
            new RetrievePagesParameters
            {
                LanguageName = page.LanguageName,
                ChannelName = page.WebsiteChannelName,
                IsForPreview = false,
                IncludeSecuredItems = true
            },
            RetrievePagesQueryParameters.Default,
            RetrievalCacheSettings.CacheDisabled,
            cancellationToken);

        return result.FirstOrDefault();
    }
}
