using System.Collections.Concurrent;

using CMS.DataEngine;
using CMS.Helpers;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Stopwords;

/// <summary>Loads the words of an index's enabled, valid stopword sets through Kentico's cache, which any set change clears (web farms included).</summary>
/// <param name="sets">Kentico provider of stopword set rows.</param>
/// <param name="cache">Kentico progressive cache.</param>
/// <param name="options">Suite options; supplies the cache duration.</param>
/// <param name="timeProvider">Clock of the invalid-row warning throttle.</param>
/// <param name="logger">Receives the invalid-row warnings.</param>
internal class StopwordProvider(
    IInfoProvider<StopwordSetInfo> sets,
    IProgressiveCache cache,
    IOptions<SuiteSearchOptions> options,
    TimeProvider timeProvider,
    ILogger<StopwordProvider> logger)
{
    private readonly ConcurrentDictionary<string, LogThrottle> invalidThrottles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns the stopwords of <paramref name="indexName"/>; reads the database on a cache miss.</summary>
    /// <param name="indexName">Index whose sets are loaded (case-insensitive).</param>
    /// <returns>The union of the enabled, valid sets; <see cref="StopwordSet.Empty"/> when there are none. Invalid sets are skipped and logged at most once a minute per index.</returns>
    public virtual StopwordSet GetStopwords(string indexName) =>
        cache.Load(
            settings =>
            {
                settings.CacheDependency = CacheHelper.GetCacheDependency($"{StopwordSetInfo.OBJECT_TYPE}|all");
                return Load(indexName);
            },
            new CacheSettings(options.Value.Stopwords.CacheMinutes, "lucenesuite", "stopwords", indexName.ToLowerInvariant()));

    /// <summary>Reads and validates the enabled sets of <paramref name="indexName"/> from the database.</summary>
    /// <param name="indexName">Index whose sets are loaded.</param>
    /// <returns>The union of the valid sets' words.</returns>
    private StopwordSet Load(string indexName)
    {
        var words = new List<string>();
        var skipped = new List<string>();
        var rows = sets.Get()
            .WhereEquals(nameof(StopwordSetInfo.IndexName), indexName)
            .WhereTrue(nameof(StopwordSetInfo.Enabled))
            .Columns(nameof(StopwordSetInfo.StopwordSetID), nameof(StopwordSetInfo.IndexName), nameof(StopwordSetInfo.Words));
        foreach (var row in rows)
        {
            var result = row.ToWords();
            if (result.Words is { } valid)
            {
                words.AddRange(valid);
            }
            else
            {
                skipped.Add($"{row.StopwordSetID} ({result.Errors[0].Path})");
            }
        }

        if (skipped.Count > 0 && invalidThrottles.GetOrAdd(indexName, _ => new LogThrottle(timeProvider, TimeSpan.FromMinutes(1))).ShouldLog())
        {
            logger.LogWarning("Lucene Insights skipped invalid stopword sets on index {Index}: {Sets}.", indexName, string.Join(", ", skipped));
        }

        return words.Count == 0 ? StopwordSet.Empty : new StopwordSet(words);
    }
}
