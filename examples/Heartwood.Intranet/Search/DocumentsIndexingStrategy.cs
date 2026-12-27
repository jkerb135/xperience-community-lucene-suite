using Heartwood.Intranet.Search;

using Kentico.Content.Web.Mvc;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Semantic;

using LuceneDocument = Lucene.Net.Documents.Document;

// Registered here, not with the filter: a site that indexes the documents with this strategy then cannot leave the filter out.
[assembly: RegisterAccessFilter(typeof(StaffDocumentsForStaff), IndexName = DocumentsIndexingStrategy.IndexName)]

namespace Heartwood.Intranet.Search;

/// <summary>
/// Indexes staff documents from the Content hub into the <see cref="IndexName"/> index as <see cref="StaffFileDocument"/>s: their title,
/// summary and the text of their PDF file, each with the item's own membership access, so a search shows a member only the documents
/// Kentico lets them open. Secured documents are indexed only when <c>CMSLuceneSearch:IncludeSecuredItems</c> is on. Registered in both the
/// intranet and Heartwood, which hosts the admin and indexes the documents editors publish there. With an embedding generator registered, only
/// documents a visitor who is not signed in may see would be embedded; <see cref="StaffDocumentsForStaff"/> leaves none.
/// </summary>
/// <param name="contentRetriever">Retrieves the indexed documents.</param>
/// <param name="assetText">Reads the text of a document's file.</param>
/// <param name="searchOptions">Kentico Lucene's options; they say whether secured documents are indexed.</param>
/// <param name="embeddings">The site's embeddings; no text is sent when the site has no generator.</param>
/// <param name="logger">Receives the writer's warning about a secured document written without access.</param>
public sealed class DocumentsIndexingStrategy(
    IContentRetriever contentRetriever,
    SuiteAssetText assetText,
    IOptions<LuceneSearchOptions> searchOptions,
    SuiteDocumentEmbeddings embeddings,
    ILogger<DocumentsIndexingStrategy> logger) : DefaultLuceneIndexingStrategy
{
    /// <summary>Name of the documents index.</summary>
    public const string IndexName = "HeartwoodDocuments";

    /// <summary>Name the strategy is registered under.</summary>
    public const string StrategyName = "HeartwoodDocuments";

    // An instance field: an invalid document class then fails each index run with a clear error instead of breaking the strategy type.
    private readonly SuiteDocumentWriter<StaffFileDocument> writer = new() { Logger = logger, Embeddings = embeddings };

    /// <summary>Maps a staff document, with its file's text, to an index document; returns null for every other item.</summary>
    /// <param name="item">The item Kentico is indexing.</param>
    /// <param name="context">The index the document is for.</param>
    /// <param name="cancellationToken">Cancels the document query and the file reading.</param>
    public override async Task<LuceneDocument?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
    {
        if (item is not IndexEventReusableItemModel { ContentTypeName: StaffDocument.CONTENT_TYPE_NAME } reusable
            || await GetDocument(reusable, cancellationToken) is not { } document)
        {
            return null;
        }

        // A file that cannot be read is indexed without its text; the reader logs why.
        string? text = await assetText.ReadAsync(document, nameof(StaffDocument.File), document.File, cancellationToken);
        return await Map(document, text, item, context, cancellationToken);
    }

    /// <summary>
    /// Writes the index document of a retrieved staff document with its file's text, linked to the file. Returns null, while secured items
    /// are not indexed, for a secured document.
    /// </summary>
    /// <param name="document">The retrieved staff document.</param>
    /// <param name="text">The text of its file, or null when it has none.</param>
    /// <param name="item">The item Kentico is indexing.</param>
    /// <param name="context">The index the document is for.</param>
    /// <param name="cancellationToken">Cancels the embedding request.</param>
    internal async Task<LuceneDocument?> Map(
        StaffDocument document, string? text, IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken = default)
    {
        var access = SuiteAccess.Of(document);

        // Until secured items are indexed there is no access filter on searches, so secured documents stay out.
        return access != SuiteAccess.Public && !searchOptions.Value.IncludeSecuredItems
            ? null
            : await writer.WriteAsync(
                new StaffFileDocument { Access = access, Title = document.Title, Summary = document.Summary, Body = text, Url = document.File?.Url },
                item, context, cancellationToken);
    }

    /// <summary>Retrieves the published document, secured or not, in the item's language; null when it is not found.</summary>
    /// <param name="item">The document Kentico is indexing.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    private async Task<StaffDocument?> GetDocument(IndexEventReusableItemModel item, CancellationToken cancellationToken)
    {
        var result = await contentRetriever.RetrieveContentByGuids<StaffDocument>(
            [item.ItemGuid],
            new RetrieveContentParameters
            {
                LanguageName = item.LanguageName,
                IsForPreview = false,
                IncludeSecuredItems = true
            },
            null,
            RetrievalCacheSettings.CacheDisabled,
            cancellationToken);

        return result.FirstOrDefault();
    }
}
