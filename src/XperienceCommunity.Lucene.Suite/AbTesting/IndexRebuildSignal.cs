using System.Collections.Concurrent;

using Kentico.Xperience.Lucene.Core.Indexing;

namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>
/// Tells whether a Kentico Lucene index is being rebuilt, so searches made meanwhile never count toward an A/B test. A rebuild writes a new,
/// unpublished index generation and publishes it when done; while the newest generation in the index storage is unpublished, the index is
/// being rebuilt.
/// </summary>
/// <param name="indexManager">Kentico Lucene's index manager.</param>
/// <param name="timeProvider">Clock of the short per-index cache.</param>
internal class IndexRebuildSignal(ILuceneIndexManager indexManager, TimeProvider timeProvider)
{
    /// <summary>How long one read of an index's storage is reused; reading lists the index storage folder, which may be remote.</summary>
    internal static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<string, (DateTimeOffset Until, bool? Rebuilding)> states = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="indexName"/> is being rebuilt; reads the index storage at most once per <see cref="CacheFor"/> per index.</summary>
    /// <param name="indexName">The searched index.</param>
    /// <param name="documentCount">Documents the search saw in the index, or null when unknown.</param>
    /// <returns>
    /// True while the index's newest generation is unpublished. When the storage cannot be read, an index without documents counts as being
    /// rebuilt. Never throws.
    /// </returns>
    public virtual bool IsRebuilding(string indexName, int? documentCount)
    {
        var now = timeProvider.GetUtcNow();
        if (!states.TryGetValue(indexName, out var state) || state.Until <= now)
        {
            states[indexName] = state = (now + CacheFor, Read(indexName));
        }

        return state.Rebuilding ?? documentCount == 0;
    }

    /// <summary>Reads whether the index's newest storage generation is unpublished.</summary>
    /// <param name="indexName">The index.</param>
    /// <returns>Whether it is being rebuilt; false for an unknown index; null when its storage cannot be read.</returns>
    private bool? Read(string indexName)
    {
        try
        {
            return indexManager.GetIndex(indexName) is { } index && !index.StorageContext.GetLastGeneration(defaultPublished: true).IsPublished;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
