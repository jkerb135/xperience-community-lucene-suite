using Heartwood.Features.Search.Setup;
using Heartwood.Indexing;

using XperienceCommunity.Lucene.Suite.Access;

[assembly: RegisterAccessFilter(typeof(PublishedArticles), IndexName = HeartwoodIndexingStrategy.IndexName)]
[assembly: RegisterAccessFilter(typeof(PublishedArticles), IndexName = HeartwoodMarket.BritishIndexName)]

namespace Heartwood.Features.Search.Setup;

/// <summary>
/// Hides a journal article until the day it is dated, in both stores: searches, suggestions, Did you mean and typo corrections know nothing of
/// it before. Products are always shown.
/// </summary>
/// <param name="clock">Today's date; the Suite registers <see cref="TimeProvider.System"/>.</param>
public sealed class PublishedArticles(TimeProvider clock) : ISuiteAccessFilter
{
    /// <inheritdoc/>
    public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context)
    {
        // Whole UTC days: an article appears at midnight UTC of its day.
        var endOfToday = clock.GetUtcNow().UtcDateTime.Date.AddDays(1).AddTicks(-1);
        access.AnyOf(any => any
            .Field(HeartwoodIndexingStrategy.TypeField, HeartwoodIndexingStrategy.ProductType)
            .Range(nameof(HeartwoodDocument.Published), null, endOfToday));
    }
}
