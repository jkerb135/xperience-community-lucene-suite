using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Analytics;

/// <summary>
/// The steps this instance recorded, per search ID: for each sequence a request carried, a hash of the state it searched and the sequence it was
/// recorded under, and per search ID the highest sequence recorded. It tells a repeated step (Back, reload) from a reused sequence for another
/// state. Held in memory only; the hashes are never logged, persisted or exposed. Thread-safe.
/// </summary>
internal sealed class SearchStepLedger(IOptions<SuiteSearchOptions> options, TimeProvider timeProvider)
{
    /// <summary>Most steps held; past it the oldest are forgotten first.</summary>
    internal const int Capacity = 50_000;

    /// <summary>Highest sequence a continuation link or an endpoint answer may carry; the page URL parser and the search endpoint reject anything above it.</summary>
    internal const int MaxSequence = 10_000;

    private readonly Lock gate = new();

    // Every held step, oldest first, so expiry and eviction both take from the front.
    private readonly LinkedList<Step> order = new();

    private readonly Dictionary<(Guid SearchId, int Sequence, long State), LinkedListNode<Step>> steps = [];

    // Held steps per (search ID, sequence carried); a sequence with any is "seen".
    private readonly Dictionary<(Guid SearchId, int Sequence), int> carried = [];

    // Per search ID: the highest sequence recorded and the number of held steps, so the entry goes when its last step does.
    private readonly Dictionary<Guid, (int Mark, int Steps)> searches = [];

    /// <summary>Decides the sequence a capture is recorded under and remembers it.</summary>
    /// <param name="searchId">The search the capture belongs to.</param>
    /// <param name="sequence">The sequence the request carried (1 for a search the server started).</param>
    /// <param name="state">The searched state's hash from <see cref="Fingerprint(SuiteSearchRequest)"/> or <see cref="Fingerprint(SearchRecord)"/>.</param>
    /// <param name="mayRenumber">Whether a seen sequence with another state may be recorded under a fresh sequence; false when the caller cannot learn it.</param>
    /// <returns>The sequence to record, and whether the capture repeats a step already recorded with the same state.</returns>
    /// <remarks>Forgets steps older than the attribution window and, past <see cref="Capacity"/>, the oldest steps.</remarks>
    internal (int Sequence, bool Repeat) Record(Guid searchId, int sequence, long state, bool mayRenumber)
    {
        var now = timeProvider.GetUtcNow();
        lock (gate)
        {
            Expire(now);

            // Repeat: the same step with the same state (Back, reload) keeps the sequence it was recorded under.
            if (steps.TryGetValue((searchId, sequence, state), out var known))
            {
                return (known.Value.Recorded, true);
            }

            // Reused: a seen sequence with another state (Back, then another option) is a new step, recorded after the highest one, unless
            // that would pass the highest sequence links may carry. The fresh sequence is held too, so a later request carrying it is "seen".
            int mark = searches.GetValueOrDefault(searchId).Mark;
            if (mayRenumber && carried.ContainsKey((searchId, sequence)) && mark < MaxSequence)
            {
                Add(searchId, mark + 1, state, mark + 1, now);
                Add(searchId, sequence, state, mark + 1, now);
                return (mark + 1, false);
            }

            // Unseen (or not renumbered): recorded as carried; the mark rises to it when higher.
            Add(searchId, sequence, state, sequence, now);
            return (sequence, false);
        }
    }

    /// <summary>Hashes the full state a suite search ran: index, scrubbed query text, page, facet values, typed and raw filters, access filter, language and sort, in a canonical order.</summary>
    /// <param name="request">The search request.</param>
    /// <returns>A 64-bit hash; the same state always gives the same value within a process.</returns>
    internal static long Fingerprint(SuiteSearchRequest request)
    {
        var state = Start(request.IndexName, request.Query, request.Page);
        // Values within a dimension are OR'd and dimensions AND'd, so neither order nor duplicates change the state.
        var facets = request.Facets.Where(facet => facet.Value.Count > 0).OrderBy(facet => facet.Key, StringComparer.Ordinal).ToList();
        Append(state, facets.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var (dimension, values) in facets)
        {
            var distinct = values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            Append(state, dimension);
            Append(state, distinct.Count.ToString(CultureInfo.InvariantCulture));
            distinct.ForEach(value => Append(state, value));
        }

        // Typed filters are AND'd, so their order does not change the state either.
        var filters = request.Filters.Select(filter => filter.ToString()).Order(StringComparer.Ordinal).ToList();
        Append(state, filters.Count.ToString(CultureInfo.InvariantCulture));
        filters.ForEach(filter => Append(state, filter));
        Append(state, request.FilterQuery?.ToString());
        Append(state, request.AccessFilter?.ToString());
        Append(state, request.LanguageName);
        Append(state, request.Sort?.ToString());
        return Hash(state);
    }

    /// <summary>Hashes the coarser state a <see cref="SearchRecord"/> describes: index, scrubbed query text, page and the number of filter values.</summary>
    /// <param name="search">The recorded search.</param>
    /// <returns>A 64-bit hash; the same state always gives the same value within a process.</returns>
    internal static long Fingerprint(SearchRecord search)
    {
        var state = Start(search.IndexName, search.Query, search.Page);
        Append(state, search.FacetFilterCount.ToString(CultureInfo.InvariantCulture));
        return Hash(state);
    }

    /// <summary>Starts a state with the parts both fingerprints share.</summary>
    /// <param name="indexName">The searched index.</param>
    /// <param name="query">The query text as sent; it is scrubbed and normalized like the stored text.</param>
    /// <param name="page">The 1-based page.</param>
    /// <returns>The state text so far.</returns>
    private static StringBuilder Start(string indexName, string? query, int page)
    {
        var state = new StringBuilder();
        Append(state, indexName);
        Append(state, QueryScrubber.Normalize(query));
        Append(state, page.ToString(CultureInfo.InvariantCulture));
        return state;
    }

    /// <summary>Appends one part, length-prefixed so no two different part lists give the same text; null is written apart from empty.</summary>
    /// <param name="state">The state text.</param>
    /// <param name="part">The part; null when absent.</param>
    private static void Append(StringBuilder state, string? part) =>
        (part is null ? state.Append('-') : state.Append(part.Length).Append(':').Append(part)).Append(';');

    /// <summary>The first 64 bits of the state text's SHA-256.</summary>
    /// <param name="state">The state text.</param>
    /// <returns>The hash.</returns>
    private static long Hash(StringBuilder state) => BitConverter.ToInt64(SHA256.HashData(Encoding.UTF8.GetBytes(state.ToString())));

    /// <summary>Holds a step and raises its search's mark; evicts the oldest step past <see cref="Capacity"/>. Call inside the lock.</summary>
    /// <param name="searchId">The search.</param>
    /// <param name="sequence">The sequence the request carried, or the fresh sequence it was recorded under.</param>
    /// <param name="state">The searched state's hash.</param>
    /// <param name="recorded">The sequence the step was recorded under.</param>
    /// <param name="at">When it was recorded.</param>
    private void Add(Guid searchId, int sequence, long state, int recorded, DateTimeOffset at)
    {
        steps.Add((searchId, sequence, state), order.AddLast(new Step(searchId, sequence, state, recorded, at)));
        carried[(searchId, sequence)] = carried.GetValueOrDefault((searchId, sequence)) + 1;
        var search = searches.GetValueOrDefault(searchId);
        searches[searchId] = (Math.Max(search.Mark, recorded), search.Steps + 1);
        // Bound: at most Capacity steps, so a flood of made-up search IDs can only push out the oldest real ones.
        if (order.Count > Capacity)
        {
            Remove(order.First!);
        }
    }

    /// <summary>Forgets steps recorded at least the attribution window before <paramref name="now"/>. Call inside the lock.</summary>
    /// <param name="now">The current time.</param>
    private void Expire(DateTimeOffset now)
    {
        // Bound: a step outlives no click it could be credited with; steps are held oldest first, so only the front is checked.
        var window = options.Value.Analytics.Attribution.AttributionWindow;
        while (order.First is { } oldest && now - oldest.Value.At >= window)
        {
            Remove(oldest);
        }
    }

    /// <summary>Forgets one step, and its search when it was the last one held. Call inside the lock.</summary>
    /// <param name="node">The step's node in the age order.</param>
    private void Remove(LinkedListNode<Step> node)
    {
        var step = node.Value;
        order.Remove(node);
        steps.Remove((step.SearchId, step.Sequence, step.State));
        var key = (step.SearchId, step.Sequence);
        int count = carried[key] - 1;
        if (count == 0)
        {
            carried.Remove(key);
        }
        else
        {
            carried[key] = count;
        }

        var search = searches[step.SearchId];
        if (search.Steps == 1)
        {
            searches.Remove(step.SearchId);
        }
        else
        {
            searches[step.SearchId] = (search.Mark, search.Steps - 1);
        }
    }

    /// <summary>A held step.</summary>
    /// <param name="SearchId">The search.</param>
    /// <param name="Sequence">The sequence the request carried, or the fresh one it was recorded under.</param>
    /// <param name="State">The searched state's hash.</param>
    /// <param name="Recorded">The sequence it was recorded under.</param>
    /// <param name="At">When it was recorded.</param>
    private sealed record Step(Guid SearchId, int Sequence, long State, int Recorded, DateTimeOffset At);
}
