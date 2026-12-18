using CMS.ContentEngine;
using CMS.Websites;

using Kentico.Xperience.Lucene.Core.Indexing;

namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>
/// Finds the pages whose documents change when a page's membership access changes. Kentico re-indexes only the changed page, but an editor
/// can apply the access to its subpages too, whose documents then hold stale <see cref="SuiteDocument.Access"/>.
/// </summary>
public static class SuiteAccessReindex
{
    /// <summary>
    /// Returns <paramref name="page"/> and the published pages under its tree path in the same website channel and language whose documents may
    /// have changed. Return it from a strategy's <c>FindItemsToReindex(IndexEventWebPageItemModel)</c>. Kentico deletes every returned page
    /// from the index when the changed page becomes secured and secured items are not indexed, so then only the secured subpages are returned;
    /// a page that is no longer published (unpublished or deleted) returns just itself. The strategy maps each page as usual, so it must return
    /// null for pages its index does not hold and for secured pages while secured items are not indexed.
    /// </summary>
    /// <param name="executor">Runs the content query against the database.</param>
    /// <param name="page">The changed page.</param>
    /// <param name="searchOptions">Kentico Lucene's options; <see cref="LuceneSearchOptions.IncludeSecuredItems"/> says whether secured items are indexed.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The page first, then its subpages; just the page when it has no tree path or channel or is not published.</returns>
    /// <exception cref="ArgumentNullException">When an argument is null.</exception>
    public static async Task<IReadOnlyList<IndexEventWebPageItemModel>> Descendants(
        IContentQueryExecutor executor, IndexEventWebPageItemModel page, LuceneSearchOptions searchOptions, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(executor);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(searchOptions);

        if (string.IsNullOrEmpty(page.WebPageItemTreePath) || string.IsNullOrEmpty(page.WebsiteChannelName))
        {
            return [page];
        }

        // The section includes the page itself, which tells whether it is still published.
        var query = new ContentItemQueryBuilder()
            .ForContentTypes(types => types.ForWebsite(page.WebsiteChannelName, PathMatch.Section(page.WebPageItemTreePath)))
            .InLanguage(page.LanguageName, useLanguageFallbacks: false);

        var section = await executor.GetWebPageResult(
            query,
            row => new IndexEventWebPageItemModel(
                row.WebPageItemID,
                row.WebPageItemGUID,
                page.LanguageName,
                row.ContentTypeName,
                row.WebPageItemName,
                row.ContentItemIsSecured,
                row.ContentItemContentTypeID,
                row.ContentItemCommonDataContentLanguageID,
                page.WebsiteChannelName,
                row.WebPageItemTreePath,
                row.WebPageItemOrder,
                row.WebPageItemParentID),
            new ContentQueryExecutionOptions { ForPreview = false, IncludeSecuredItems = true },
            cancellationToken);

        if (!section.Any(item => item.ItemID == page.ItemID))
        {
            return [page];
        }

        // A secured page is deleted with everything returned when secured items are not indexed; its unsecured subpages stay indexed.
        var deleting = page.IsSecured && !searchOptions.IncludeSecuredItems;
        return [page, .. section.Where(item => item.ItemID != page.ItemID && (!deleting || item.IsSecured))];
    }
}
