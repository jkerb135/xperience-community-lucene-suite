using CMS.DataEngine;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Segments;

namespace Heartwood.Features.Search.Segments;

/// <summary>
/// Creates the report segments "Signed-in members" and "Heartwood searchers" on startup, enabled, with 28 days of daily history taken as a
/// fixed share of the store's existing history, so the reports' Segment filter has numbers to show. Runs only in the Development environment
/// and while <c>Heartwood:SeedDemoSegments</c> is not false. Writes only what is missing: an existing segment is never changed, and a segment's
/// history is written only while it has none. The history holds counts only, copied from the all-searches rows; no visitor data. Never stops
/// the site from starting: failures are logged.
/// </summary>
/// <param name="segments">Reads and creates the segments.</param>
/// <param name="daily">Reads and writes the per-query daily rows.</param>
/// <param name="itemDaily">Reads and writes the per-item daily rows.</param>
/// <param name="environment">Tells whether the site runs in Development.</param>
/// <param name="configuration">Holds the <c>Heartwood:SeedDemoSegments</c> switch.</param>
/// <param name="time">The clock the seeded days are counted back from.</param>
/// <param name="logger">Logs the creation and failures.</param>
internal sealed class DemoSegmentSeeder(
    IInfoProvider<SegmentInfo> segments,
    IInfoProvider<SearchDailyInfo> daily,
    IInfoProvider<ItemDailyInfo> itemDaily,
    IHostEnvironment environment,
    IConfiguration configuration,
    TimeProvider time,
    ILogger<DemoSegmentSeeder> logger) : IHostedService
{
    /// <summary>Days of history seeded: the 28 UTC days before the seeding day.</summary>
    public const int SeededDays = 28;

    /// <summary>The index whose history the segments' history is taken from.</summary>
    private const string Index = "Heartwood";

    /// <summary>The "Signed-in members" segment: about a fifth of the searches.</summary>
    internal static readonly Seeded SignedInMembers = new(
        new Guid("3e7b9c14-6a2d-4f85-b1c0-8d4e2a6f9b31"),
        "Signed-in members",
        """{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.SignedInMember"}]}]}""",
        20);

    /// <summary>The "Heartwood searchers" segment: visitors in the contact group of returning searchers, about a third of the searches.</summary>
    internal static readonly Seeded HeartwoodSearchers = new(
        new Guid("9a1f5d27-3c8e-4b6a-a2d9-5e0c7b4f1a68"),
        "Heartwood searchers",
        """{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.ContactGroup","properties":{"contactGroups":["HeartwoodSearchers"]}}]}]}""",
        35);

    /// <summary>Creates the segments and their history where missing; does nothing outside Development or when switched off.</summary>
    /// <param name="cancellationToken">Not used: the writes are short and run in one transaction.</param>
    /// <returns>A completed task.</returns>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment() || !configuration.GetValue("Heartwood:SeedDemoSegments", true))
        {
            return Task.CompletedTask;
        }

        try
        {
            Seed();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to create the demo report segments.");
        }

        return Task.CompletedTask;
    }

    /// <summary>Does nothing.</summary>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A completed task.</returns>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Writes each segment and its history, each only when missing, in one transaction.</summary>
    private void Seed()
    {
        var today = time.GetUtcNow().UtcDateTime.Date;
        var first = DateTime.SpecifyKind(today.AddDays(-SeededDays), DateTimeKind.Utc);
        using var scope = new CMSTransactionScope();
        bool wrote = false;
        foreach (var seeded in new[] { SignedInMembers, HeartwoodSearchers })
        {
            var segment = segments.Get().WhereEquals(nameof(SegmentInfo.SegmentGuid), seeded.Guid).FirstOrDefault();
            if (segment is null)
            {
                // Recorded since the first seeded day, so the reports show no gap note over the seeded days.
                segment = new SegmentInfo { SegmentGuid = seeded.Guid, DisplayName = seeded.Name, Conditions = seeded.Conditions, Enabled = true, RecordedSinceUtc = first };
                segments.Set(segment);
                wrote = true;
            }

            if (daily.Get().WhereEquals(nameof(SearchDailyInfo.SegmentID), segment.SegmentID).TopN(1).Any()
                || itemDaily.Get().WhereEquals(nameof(ItemDailyInfo.SegmentID), segment.SegmentID).TopN(1).Any())
            {
                continue;
            }

            var queries = Copies(daily.Get(), nameof(SearchDailyInfo.Day), nameof(SearchDailyInfo.IndexName), nameof(SearchDailyInfo.SegmentID), first, today,
                nameof(SearchDailyInfo.SearchDailyID), segment.SegmentID, seeded.Percent);
            var items = Copies(itemDaily.Get(), nameof(ItemDailyInfo.Day), nameof(ItemDailyInfo.IndexName), nameof(ItemDailyInfo.SegmentID), first, today,
                nameof(ItemDailyInfo.ItemDailyID), segment.SegmentID, seeded.Percent);
            if (queries.Count > 0)
            {
                daily.BulkInsert(queries);
            }

            if (items.Count > 0)
            {
                itemDaily.BulkInsert(items);
            }

            wrote |= queries.Count + items.Count > 0;
        }

        scope.Commit();
        if (wrote)
        {
            logger.LogInformation("Created the missing demo report segments and their sample history.");
        }
    }

    /// <summary>
    /// The all-searches rows of the store's index on the seeded days as rows of a segment: every count scaled down to the segment's share
    /// (rounded down), rows whose counts all become 0 left out.
    /// </summary>
    /// <typeparam name="TInfo">The daily row type.</typeparam>
    /// <param name="query">All rows of the type.</param>
    /// <param name="dayColumn">The day column.</param>
    /// <param name="indexColumn">The index name column.</param>
    /// <param name="segmentColumn">The segment column.</param>
    /// <param name="first">The first seeded day.</param>
    /// <param name="today">The seeding day, which is not seeded.</param>
    /// <param name="idColumn">The primary key, cleared on the copies.</param>
    /// <param name="segmentId">The segment the copies belong to.</param>
    /// <param name="percent">The segment's share of each count, in percent.</param>
    /// <returns>The unsaved copies.</returns>
    private static List<TInfo> Copies<TInfo>(ObjectQuery<TInfo> query, string dayColumn, string indexColumn, string segmentColumn, DateTime first,
        DateTime today, string idColumn, int segmentId, int percent)
        where TInfo : AbstractInfo<TInfo, IInfoProvider<TInfo>>, new()
    {
        var copies = new List<TInfo>();
        foreach (var row in query.WhereEquals(segmentColumn, 0).WhereEquals(indexColumn, Index).WhereGreaterOrEquals(dayColumn, first).WhereLessThan(dayColumn, today))
        {
            var copy = row.Clone();
            copy.SetValue(idColumn, null);
            copy.SetValue(segmentColumn, segmentId);
            bool counted = false;
            foreach (string column in copy.ColumnNames.Where(column => column != idColumn && column != segmentColumn))
            {
                switch (copy.GetValue(column))
                {
                    case int count:
                        copy.SetValue(column, count * percent / 100);
                        counted |= count * percent / 100 > 0;
                        break;
                    case long sum:
                        copy.SetValue(column, sum * percent / 100);
                        break;
                }
            }

            if (counted)
            {
                copies.Add(copy);
            }
        }

        return copies;
    }

    /// <summary>A seeded segment.</summary>
    /// <param name="Guid">Its fixed GUID, which makes the creation run once.</param>
    /// <param name="Name">Its name.</param>
    /// <param name="Conditions">Its conditions JSON, in the rules' grouped shape.</param>
    /// <param name="Percent">Its share of the store's counts, in percent.</param>
    internal sealed record Seeded(Guid Guid, string Name, string Conditions, int Percent);
}
