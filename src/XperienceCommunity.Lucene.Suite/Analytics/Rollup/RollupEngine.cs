using System.Runtime.InteropServices;

using XperienceCommunity.Lucene.Suite.Search;

using ItemCounts = (int ClickedSearches, long ClickPositionSum, int Conversions);

namespace XperienceCommunity.Lucene.Suite.Analytics.Rollup;

/// <summary>Server-side merge settings the rollup needs; the client-only rules (typos, deep backspace) are not re-applied.</summary>
internal sealed record RollupSettings(TimeSpan TextChangeWindow, TimeSpan AttributionWindow)
{
    /// <summary>Longest a logical search lasts from its first row; a later row starts a new one.</summary>
    public TimeSpan MaxLogicalSearchDuration => AttributionWindow;

    /// <summary>Settings taken from the configured options.</summary>
    public static RollupSettings From(SuiteAnalyticsOptions options) =>
        new(options.Merge.TextChangeWindow, options.Attribution.AttributionWindow);
}

/// <summary>Pure, deterministic rollup of one UTC day of raw rows into daily query and item KPIs: no I/O, no clock.</summary>
/// <remarks>
/// Input contract for <see cref="Roll"/>: every raw search row of each SearchId that has at least one row in
/// [day start − AttributionWindow, day end + AttributionWindow], and the interactions received in
/// [day start, day end + 2 × AttributionWindow]. The engine decides which logical searches belong to the day.
/// The search rows also bring every row that followed a suggestion shown up to the day's end, since such a row is received within AttributionWindow of it.
/// </remarks>
internal static class RollupEngine
{
    /// <summary>The key item counts are kept under: the index, endpoint and language of the logical search, the item, and one of its segments.</summary>
    private readonly record struct ItemKey(string IndexName, string? Endpoint, string? LanguageName, Guid ItemGuid, int SegmentId);

    /// <summary>
    /// Rolls up the logical searches that start on <paramref name="day"/> (UTC): query KPIs ordered by index, endpoint, language and query text,
    /// and item KPIs ordered by index, endpoint, language and ItemGuid, counted at the same points as the query KPIs' clicks and conversions. A
    /// logical search belongs to the index, endpoint and language of its first row, so a search id continued from another source or in another
    /// language counts once, under its first source and language. Every KPI is written for segment 0 (all searches) and again for each report
    /// segment the logical search's first row matched.
    /// </summary>
    public static DailyRollup Roll(
        DateOnly day,
        IEnumerable<RawSearchRow> searches,
        IEnumerable<RawInteractionRow> interactions,
        RollupSettings settings)
    {
        var dayStart = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var dayEnd = dayStart.AddDays(1);
        var segmented = Segment(searches, settings);
        var owned = segmented
            .Where(search => search.First.ReceivedUtc >= dayStart && search.First.ReceivedUtc < dayEnd)
            .Select(search => new Tally(search))
            .ToList();

        var rowOwners = new Dictionary<(Guid SearchId, int Sequence), (Tally Tally, RawSearchRow Row)>();
        foreach (var tally in owned)
        {
            foreach (var row in tally.Search.Rows)
            {
                rowOwners[(row.SearchId, row.Sequence)] = (tally, row);
            }
        }

        var items = new Dictionary<ItemKey, ItemCounts>();
        Attribute(interactions, rowOwners, items, settings);
        var acceptances = DidYouMeanAcceptances(segmented, settings);

        var kpis = owned
            .SelectMany(tally => tally.Segments.Select(segment => (Tally: tally, Segment: segment)))
            .GroupBy(entry => (entry.Tally.Search.First.IndexName, entry.Tally.Search.First.Endpoint, entry.Tally.Search.First.LanguageName, entry.Tally.CountedText, entry.Segment))
            .Select(group => Kpi(day, group.Key.IndexName, group.Key.CountedText, group.Select(entry => entry.Tally).ToList(), acceptances) with
            {
                Endpoint = group.Key.Endpoint,
                LanguageName = group.Key.LanguageName,
                SegmentId = group.Key.Segment,
            })
            .OrderBy(kpi => kpi.IndexName, StringComparer.Ordinal)
            .ThenBy(kpi => kpi.Endpoint, StringComparer.Ordinal)
            .ThenBy(kpi => kpi.LanguageName, StringComparer.Ordinal)
            .ThenBy(kpi => kpi.QueryText, StringComparer.Ordinal)
            .ThenBy(kpi => kpi.SegmentId)
            .ToList();
        var itemKpis = items
            .OrderBy(item => item.Key.IndexName, StringComparer.Ordinal)
            .ThenBy(item => item.Key.Endpoint, StringComparer.Ordinal)
            .ThenBy(item => item.Key.LanguageName, StringComparer.Ordinal)
            .ThenBy(item => item.Key.ItemGuid)
            .ThenBy(item => item.Key.SegmentId)
            .Select(item => new ItemKpi(
                day, item.Key.IndexName, item.Key.ItemGuid, item.Value.ClickedSearches, item.Value.ClickPositionSum, item.Value.Conversions, item.Key.Endpoint, item.Key.LanguageName, item.Key.SegmentId))
            .ToList();
        return new DailyRollup(kpis, itemKpis) { Tests = TestKpis(day, owned) };
    }

    /// <summary>
    /// Sums the day's logical searches per A/B test variant, counted exactly as the query KPIs count them. A logical search counts toward the
    /// variant of its first row, and not at all when that row counts toward none.
    /// </summary>
    /// <param name="day">The rolled UTC day.</param>
    /// <param name="owned">The day's logical searches with their attributed clicks and conversions.</param>
    /// <returns>One KPI per (test, variant), ordered by test and variant.</returns>
    private static List<TestKpi> TestKpis(DateOnly day, List<Tally> owned) =>
        owned
            .Where(tally => tally.Search.First is { TestGuid: not null, VariantKey: not null })
            .GroupBy(tally => (TestGuid: tally.Search.First.TestGuid!.Value, VariantKey: tally.Search.First.VariantKey!))
            .OrderBy(group => group.Key.TestGuid)
            .ThenBy(group => group.Key.VariantKey, StringComparer.Ordinal)
            .Select(group => new TestKpi(
                day,
                group.Key.TestGuid,
                group.Key.VariantKey,
                group.First().Search.First.IndexName,
                group.Count(),
                group.Count(tally => IsZeroResult(tally)),
                group.Count(tally => tally.ClickedItems.Count > 0),
                group.Sum(tally => tally.ClickedItems.Count),
                group.Sum(tally => tally.ClickPositionSum),
                group.Count(tally => tally.Conversions > 0),
                group.Sum(tally => tally.Conversions),
                group.SelectMany(tally => tally.Search.Rows).Where(row => row.SessionId.HasValue).Select(row => row.SessionId!.Value).Distinct().Count()))
            .ToList();

    /// <summary>Whether every row of a logical search with its counted text found nothing; rows with an unknown count never do.</summary>
    /// <param name="tally">The logical search.</param>
    /// <returns>True for a search without results.</returns>
    private static bool IsZeroResult(Tally tally)
    {
        string counted = tally.CountedText;
        return tally.Search.Rows.Where(row => row.QueryText == counted).All(row => row.ResultCount == 0);
    }

    /// <summary>Deduplicates rows per (SearchId, Sequence) and splits each SearchId into logical searches.</summary>
    public static IReadOnlyList<LogicalSearch> Segment(IEnumerable<RawSearchRow> searches, RollupSettings settings)
    {
        // Duplicate (SearchId, Sequence): earliest ReceivedUtc wins, then the lowest row id, whatever the input order.
        var bySearchId = new Dictionary<Guid, Dictionary<int, RawSearchRow>>();
        foreach (var row in searches)
        {
            if (!bySearchId.TryGetValue(row.SearchId, out var bySequence))
            {
                bySearchId[row.SearchId] = bySequence = [];
            }

            if (!bySequence.TryGetValue(row.Sequence, out var kept)
                || (row.ReceivedUtc, row.Id).CompareTo((kept.ReceivedUtc, kept.Id)) < 0)
            {
                bySequence[row.Sequence] = row;
            }
        }

        var result = new List<LogicalSearch>();
        foreach (var bySequence in bySearchId.Values)
        {
            var rows = bySequence.Values.OrderBy(row => row.Sequence).ToList();
            int start = 0;
            for (int i = 1; i <= rows.Count; i++)
            {
                if (i == rows.Count || StartsNew(rows[start], rows[i - 1], rows[i], settings))
                {
                    result.Add(new LogicalSearch(rows.GetRange(start, i - start)));
                    start = i;
                }
            }
        }

        return result;
    }

    private static bool StartsNew(RawSearchRow first, RawSearchRow previous, RawSearchRow row, RollupSettings settings) =>
        (row.QueryText != previous.QueryText && row.ReceivedUtc - previous.ReceivedUtc > settings.TextChangeWindow)
        || row.ReceivedUtc - first.ReceivedUtc > settings.MaxLogicalSearchDuration;

    private static void Attribute(
        IEnumerable<RawInteractionRow> interactions,
        Dictionary<(Guid SearchId, int Sequence), (Tally Tally, RawSearchRow Row)> rowOwners,
        Dictionary<ItemKey, ItemCounts> items,
        RollupSettings settings)
    {
        var seenEvents = new HashSet<Guid>();
        foreach (var interaction in interactions.OrderBy(i => i.ReceivedUtc).ThenBy(i => i.Id))
        {
            if (!seenEvents.Add(interaction.EventId)
                || !rowOwners.TryGetValue((interaction.SearchId, interaction.Sequence), out var owner)
                || (interaction.ReceivedUtc - owner.Row.ReceivedUtc).Duration() > settings.AttributionWindow)
            {
                continue;
            }

            // Items are counted exactly where the query KPIs count, so per index, endpoint, language and day their sums match SearchDaily's Clicks and Conversions.
            if (interaction.Type == SearchInteractionType.Conversion)
            {
                owner.Tally.Conversions++;
                foreach (int segment in owner.Tally.Segments)
                {
                    ItemOf(items, owner.Tally, interaction, segment).Conversions++;
                }
            }
            else if (interaction.Type == SearchInteractionType.Click
                && interaction.Position is int position
                && (long)(owner.Row.Page - 1) * owner.Row.PageSize < position
                && position <= (long)owner.Row.Page * owner.Row.PageSize
                && owner.Tally.ClickedItems.Add(interaction.ItemGuid))
            {
                owner.Tally.ClickPositionSum += position;
                owner.Tally.ClickedSequences.Add(owner.Row.Sequence);
                foreach (int segment in owner.Tally.Segments)
                {
                    ref var item = ref ItemOf(items, owner.Tally, interaction, segment);
                    item.ClickedSearches++;
                    item.ClickPositionSum += position;
                }
            }
        }
    }

    /// <summary>
    /// Matches every row that followed a "Did you mean" suggestion to the row that showed it: the latest row of the <see cref="RawSearchRow.DidYouMeanOf"/>
    /// search on the same index that showed a suggestion and was received before it, at most <see cref="RollupSettings.AttributionWindow"/> earlier.
    /// A row with no such match is accepted nowhere; it stays an ordinary search of its own.
    /// </summary>
    /// <param name="searches">Every logical search of the rollup input, whatever its day.</param>
    /// <param name="settings">Supplies the attribution window.</param>
    /// <returns>Per matched showing row (SearchId, Sequence): whether any row that followed its suggestion found at least one result.</returns>
    internal static Dictionary<(Guid SearchId, int Sequence), bool> DidYouMeanAcceptances(IReadOnlyList<LogicalSearch> searches, RollupSettings settings)
    {
        var rows = searches.SelectMany(search => search.Rows).ToList();
        var showingRows = rows.Where(row => row.DidYouMeanText is not null).ToLookup(row => row.SearchId);
        var acceptances = new Dictionary<(Guid SearchId, int Sequence), bool>();
        foreach (var row in rows)
        {
            if (row.DidYouMeanOf is not Guid shownBy)
            {
                continue;
            }

            // The link came from the latest page of that search the visitor saw; a crafted or stale id from another index credits nothing here.
            var showing = showingRows[shownBy]
                .Where(shown => string.Equals(shown.IndexName, row.IndexName, StringComparison.Ordinal) && shown.ReceivedUtc < row.ReceivedUtc)
                .MaxBy(shown => (shown.ReceivedUtc, shown.Sequence));
            if (showing is null || row.ReceivedUtc - showing.ReceivedUtc > settings.AttributionWindow)
            {
                continue;
            }

            var key = (showing.SearchId, showing.Sequence);
            acceptances[key] = acceptances.GetValueOrDefault(key) || row.ResultCount > 0;
        }

        return acceptances;
    }

    /// <summary>
    /// The item counts an interaction adds to: those of its item under the index, endpoint and language of the logical search it belongs to, in
    /// one of the search's segments.
    /// </summary>
    /// <param name="items">Item counts by (index, endpoint, language, item, segment).</param>
    /// <param name="tally">The logical search the interaction is attributed to.</param>
    /// <param name="interaction">The click or conversion.</param>
    /// <param name="segment">0 for all searches, else one of the search's segments.</param>
    /// <returns>A reference to the counts, added as zeros when new.</returns>
    private static ref ItemCounts ItemOf(Dictionary<ItemKey, ItemCounts> items, Tally tally, RawInteractionRow interaction, int segment) =>
        ref CollectionsMarshal.GetValueRefOrAddDefault(
            items,
            new ItemKey(tally.Search.First.IndexName, tally.Search.First.Endpoint, tally.Search.First.LanguageName, interaction.ItemGuid, segment),
            out _);

    /// <summary>Sums the logical searches of one (index, counted text) group into its daily KPI.</summary>
    /// <param name="day">The rolled UTC day.</param>
    /// <param name="indexName">The group's index.</param>
    /// <param name="queryText">The group's counted text; only rows with this text count for latency, zero results and Did you mean.</param>
    /// <param name="tallies">The group's logical searches with their attributed clicks and conversions.</param>
    /// <param name="acceptances">Showing rows whose suggestion was followed, from <see cref="DidYouMeanAcceptances"/>.</param>
    /// <returns>The KPI; Did you mean counts each logical search at most once per counter.</returns>
    private static DailyKpi Kpi(DateOnly day, string indexName, string queryText, List<Tally> tallies, Dictionary<(Guid SearchId, int Sequence), bool> acceptances)
    {
        var buckets = new int[SearchDailyInfo.LatencyBucketCount];
        var sessions = new HashSet<Guid>();
        int zeroResult = 0;
        int submitted = 0;
        var didYouMean = new DidYouMeanCounts();
        foreach (var tally in tallies)
        {
            var countedRows = tally.Search.Rows.Where(row => row.QueryText == queryText).ToList();
            // Unknown values (searches recorded without them) add no response time and never count as a search without results.
            if (countedRows[0].LatencyMs is { } latency)
            {
                buckets[DailyKpi.LatencyBucket(latency)]++;
            }

            zeroResult += IsZeroResult(tally) ? 1 : 0;
            submitted += tally.Search.Rows.Any(row => row.IsSubmit) ? 1 : 0;
            sessions.UnionWith(tally.Search.Rows.Where(row => row.SessionId.HasValue).Select(row => row.SessionId!.Value));
            didYouMean.Add(countedRows, acceptances);
        }

        return new DailyKpi(
            day,
            indexName,
            queryText,
            tallies.Count,
            zeroResult,
            submitted,
            tallies.Count(t => t.ClickedItems.Count > 0),
            tallies.Sum(t => t.ClickedItems.Count),
            tallies.Sum(t => t.ClickPositionSum),
            tallies.Count(t => t.Conversions > 0),
            tallies.Sum(t => t.Conversions),
            sessions.Count,
            buckets,
            didYouMean.Shown,
            didYouMean.Accepted,
            didYouMean.Helped,
            didYouMean.PopularShown,
            didYouMean.PopularAccepted,
            didYouMean.PopularHelped,
            didYouMean.MostShownText());
    }

    /// <summary>Counted text: the earliest clicked row's, else the last row that is not a backspace fragment.</summary>
    private static string CountedText(LogicalSearch search, SortedSet<int> clickedSequences)
    {
        var rows = search.Rows;
        if (clickedSequences.Count > 0)
        {
            return rows.First(row => row.Sequence == clickedSequences.Min).QueryText;
        }

        // A row is a fragment when an earlier row's text strictly extends it; compare distinct texts once.
        var firstIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < rows.Count; i++)
        {
            firstIndex.TryAdd(rows[i].QueryText, i);
        }

        var earliestExtension = firstIndex.Keys.ToDictionary(
            text => text,
            text => firstIndex
                .Where(other => other.Key.Length > text.Length && other.Key.StartsWith(text, StringComparison.Ordinal))
                .Select(other => other.Value)
                .DefaultIfEmpty(int.MaxValue)
                .Min(),
            StringComparer.Ordinal);

        for (int i = rows.Count - 1; ; i--)
        {
            // Row 0 has no earlier row, so the loop always ends here at the latest.
            if (earliestExtension[rows[i].QueryText] >= i)
            {
                return rows[i].QueryText;
            }
        }
    }

    /// <summary>Did you mean counters of one KPI group, filled one logical search at a time.</summary>
    private sealed class DidYouMeanCounts
    {
        private readonly Dictionary<string, int> shownTexts = new(StringComparer.Ordinal);

        public int Shown { get; private set; }

        public int Accepted { get; private set; }

        public int Helped { get; private set; }

        public int PopularShown { get; private set; }

        public int PopularAccepted { get; private set; }

        public int PopularHelped { get; private set; }

        /// <summary>Counts one logical search: shown when a counted row showed a suggestion, accepted and helped when a showing row's suggestion was followed.</summary>
        /// <param name="countedRows">The logical search's rows with its counted text, in sequence order.</param>
        /// <param name="acceptances">Showing rows whose suggestion was followed, and whether that found results.</param>
        /// <remarks>The text and source are the last showing row's, the page the visitor saw last.</remarks>
        public void Add(List<RawSearchRow> countedRows, Dictionary<(Guid SearchId, int Sequence), bool> acceptances)
        {
            var showing = countedRows.FindAll(row => row.DidYouMeanText is not null);
            if (showing.Count == 0)
            {
                return;
            }

            var last = showing[^1];
            int popular = last.DidYouMeanSource == SearchEventInfo.DidYouMeanSourcePopularSearch ? 1 : 0;
            Shown++;
            PopularShown += popular;
            CollectionsMarshal.GetValueRefOrAddDefault(shownTexts, last.DidYouMeanText!, out _)++;

            var followed = showing.Where(row => acceptances.ContainsKey((row.SearchId, row.Sequence))).ToList();
            if (followed.Count > 0)
            {
                Accepted++;
                PopularAccepted += popular;
                if (followed.Exists(row => acceptances[(row.SearchId, row.Sequence)]))
                {
                    Helped++;
                    PopularHelped += popular;
                }
            }
        }

        /// <summary>The suggestion text shown in the most logical searches, ties broken by the ordinal-first text; null when none was shown.</summary>
        public string? MostShownText() =>
            shownTexts.OrderByDescending(text => text.Value).ThenBy(text => text.Key, StringComparer.Ordinal).Select(text => text.Key).FirstOrDefault();
    }

    private sealed class Tally(LogicalSearch search)
    {
        public LogicalSearch Search { get; } = search;

        /// <summary>0 (all searches), then the distinct positive segments of the first row: a logical search counts toward its first row's segments.</summary>
        public int[] Segments { get; } = [0, .. (search.First.SegmentIds ?? []).Where(id => id > 0).Distinct()];

        public HashSet<Guid> ClickedItems { get; } = [];

        public SortedSet<int> ClickedSequences { get; } = [];

        public long ClickPositionSum { get; set; }

        public int Conversions { get; set; }

        public string CountedText => RollupEngine.CountedText(Search, ClickedSequences);
    }
}
