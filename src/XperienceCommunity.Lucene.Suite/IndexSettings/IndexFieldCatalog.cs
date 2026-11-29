using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Index;

using Microsoft.Extensions.Logging;

namespace XperienceCommunity.Lucene.Suite.IndexSettings;

/// <summary>The indexed fields of a Lucene index, as read from its files.</summary>
/// <param name="Fields">Field names, ordinal-sorted; empty for an empty, rebuilding or unreadable index.</param>
/// <param name="Readable">False when the index files could not be read (never built, IO error).</param>
internal sealed record IndexFieldCatalogResult(IReadOnlyList<string> Fields, bool Readable);

/// <summary>Lists the fields an index actually holds, so field weights can be checked against them. Reads the index on every call (no cache): the list changes with each rebuild.</summary>
/// <param name="searchService">Kentico Lucene searcher access.</param>
/// <param name="logger">Receives the warning when the index cannot be read.</param>
internal sealed class IndexFieldCatalog(ILuceneSearchService searchService, ILogger<IndexFieldCatalog> logger)
{
    /// <summary>Reads the indexed field names of <paramref name="index"/>.</summary>
    /// <param name="index">The Lucene index.</param>
    /// <returns>The fields, ordinal-sorted; an empty, unreadable result (and one logged warning) when the index cannot be read. Never throws.</returns>
    public IndexFieldCatalogResult Read(LuceneIndex index)
    {
        try
        {
            var fields = searchService.UseSearcher(index, searcher => MultiFields.GetIndexedFields(searcher.IndexReader).Order(StringComparer.Ordinal).ToList());
            return new IndexFieldCatalogResult(fields, true);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Lucene Insights could not read the fields of index {Index}; field weights cannot be checked until it is rebuilt.", index.IndexName);
            return new IndexFieldCatalogResult([], false);
        }
    }
}
