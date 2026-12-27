namespace XperienceCommunity.Lucene.Suite;

/// <summary>
/// The items of a cached load that are live at a moment, built once for each stretch of time between publish and unpublish dates, so a
/// scheduled item takes effect at its date while the cache stays warm.
/// </summary>
/// <typeparam name="TItem">A loaded item.</typeparam>
/// <typeparam name="TResult">What the live items are built into.</typeparam>
/// <param name="items">Every loaded item with its publication; drafts can be left out.</param>
/// <param name="build">Builds the result from the items live at a moment, in load order; called again only after a date passes.</param>
internal sealed class PublishedSet<TItem, TResult>(IReadOnlyList<(Publication Publication, TItem Item)> items, Func<IReadOnlyList<TItem>, TResult> build)
{
    private Snapshot? current;

    /// <summary>The result built from the items live at <paramref name="nowUtc"/>.</summary>
    /// <param name="nowUtc">The moment, in UTC.</param>
    /// <returns>The built result; the same instance for every moment until the next publish or unpublish date.</returns>
    public TResult At(DateTime nowUtc)
    {
        // A snapshot holds from the latest date at or before its moment until the next one after it; outside that it is rebuilt.
        var snapshot = current;
        if (snapshot is null || nowUtc < snapshot.FromUtc || nowUtc >= snapshot.UntilUtc)
        {
            snapshot = Build(nowUtc);
            current = snapshot;
        }

        return snapshot.Result;
    }

    /// <summary>Builds the snapshot of <paramref name="nowUtc"/> and the stretch of time it holds for.</summary>
    /// <param name="nowUtc">The moment, in UTC.</param>
    private Snapshot Build(DateTime nowUtc)
    {
        var dates = items.SelectMany(entry => new[] { entry.Publication.FromUtc, entry.Publication.UntilUtc }).OfType<DateTime>().ToList();
        var from = dates.Where(date => date <= nowUtc).DefaultIfEmpty(DateTime.MinValue).Max();
        var until = dates.Where(date => date > nowUtc).DefaultIfEmpty(DateTime.MaxValue).Min();
        return new Snapshot(from, until, build([.. items.Where(entry => entry.Publication.IsLiveAt(nowUtc)).Select(entry => entry.Item)]));
    }

    /// <summary>A built result and the stretch of time it holds for.</summary>
    /// <param name="FromUtc">Inclusive start.</param>
    /// <param name="UntilUtc">Exclusive end.</param>
    /// <param name="Result">The built result.</param>
    private sealed record Snapshot(DateTime FromUtc, DateTime UntilUtc, TResult Result);
}
