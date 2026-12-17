using CMS.DataEngine;

using Heartwood.Features.Search.Ranking;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.AbTesting;

namespace Heartwood.Features.Search.AbTesting;

/// <summary>
/// Creates the stopped A/B test "Demo: titles first" on startup, with sample daily results, so the test's Results page has numbers to show
/// without two weeks of real traffic. Runs only in the Development environment and while <c>Heartwood:SeedDemoTests</c> is not false. Writes
/// only what is missing by its fixed GUID: an existing test (with its variants) and existing daily rows are never changed, so a deleted demo test
/// comes back on the next start. Never stops the site from starting: failures are logged.
/// </summary>
/// <param name="tests">Reads and creates the test.</param>
/// <param name="variants">Creates the test's variants.</param>
/// <param name="days">Reads and creates the test's daily results.</param>
/// <param name="environment">Tells whether the site runs in Development.</param>
/// <param name="configuration">Holds the <c>Heartwood:SeedDemoTests</c> switch.</param>
/// <param name="time">The clock the test's dates are counted back from.</param>
/// <param name="logger">Logs the creation and failures.</param>
internal sealed class DemoTestSeeder(
    IInfoProvider<TestInfo> tests,
    IInfoProvider<TestVariantInfo> variants,
    IInfoProvider<TestDailyInfo> days,
    IHostEnvironment environment,
    IConfiguration configuration,
    TimeProvider time,
    ILogger<DemoTestSeeder> logger) : IHostedService
{
    /// <summary>The demo test's fixed GUID, which makes the creation run once.</summary>
    public static readonly Guid TestGuid = new("8a3f6c21-4d7e-4b95-a0c2-6e1d9b3f5a74");

    /// <summary>The demo test's name, marked as sample data.</summary>
    public const string Name = "Demo: titles first";

    /// <summary>The index the demo test ran on.</summary>
    private const string Index = "Heartwood";

    /// <summary>Days the demo test ran: it started 21 days before the seeding and stopped 7 days before it.</summary>
    public const int RunDays = 14;

    /// <summary>
    /// The control's seeded totals: 31% click-through, 6% no-result, and 6 converted searches, too few to compare conversions.
    /// </summary>
    internal static readonly Seeded Control = new("control", 1104, 66, 342, 410, 1066, 6, 6, 690);

    /// <summary>
    /// The "Titles first" variant's seeded totals: 36% click-through (significantly higher), a no-result rate equal to the control's within
    /// chance, and 14 converted searches.
    /// </summary>
    internal static readonly Seeded TitlesFirst = new("b", 1096, 64, 395, 470, 893, 14, 15, 680);

    /// <summary>Creates the demo test and its daily results where missing; does nothing outside Development or when switched off.</summary>
    /// <param name="cancellationToken">Not used: the writes are short and run in one transaction.</param>
    /// <returns>A completed task.</returns>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment() || !configuration.GetValue("Heartwood:SeedDemoTests", true))
        {
            return Task.CompletedTask;
        }

        try
        {
            Seed();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to create the demo A/B test {TestName}.", Name);
        }

        return Task.CompletedTask;
    }

    /// <summary>Does nothing.</summary>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>A completed task.</returns>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Writes the test with its variants and the daily rows, each only when missing, in one transaction.</summary>
    private void Seed()
    {
        bool testExists = tests.Get().WhereEquals(nameof(TestInfo.TestGuid), TestGuid).Count > 0;
        bool daysExist = days.Get().WhereEquals(nameof(TestDailyInfo.TestGuid), TestGuid).Count > 0;
        if (testExists && daysExist)
        {
            return;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var started = now.AddDays(-(RunDays + 7));
        using var scope = new CMSTransactionScope();
        if (!testExists)
        {
            var test = new TestInfo
            {
                TestGuid = TestGuid,
                IndexName = Index,
                DisplayName = Name,
                Description = "Sample results seeded by the example site, so the report has data to show.",
                // TestInfo's status values are internal to the library; "Stopped" is a test that ended without applying a variant.
                Status = "Stopped",
                StartedUtc = started,
                StoppedUtc = started.AddDays(RunDays),
            };
            tests.Set(test);
            variants.Set(new TestVariantInfo { TestID = test.TestID, VariantKey = Control.VariantKey, DisplayName = "Control", TrafficPercent = 50 });
            variants.Set(new TestVariantInfo
            {
                TestID = test.TestID,
                VariantKey = TitlesFirst.VariantKey,
                DisplayName = "Titles first",
                TrafficPercent = 50,
                Changes = $$"""{"rankingMethod":"{{TitleFirstRankingMethod.Identifier}}"}""",
            });
        }

        if (!daysExist)
        {
            // One row per variant for each UTC day from the start day to the day before the stop, the totals spread evenly over them.
            for (int day = 0; day < RunDays; day++)
            {
                days.Set(Row(Control, started.Date.AddDays(day), day));
                days.Set(Row(TitlesFirst, started.Date.AddDays(day), day));
            }
        }

        scope.Commit();
        logger.LogInformation("Created the missing parts of the demo A/B test {TestName} and its sample results.", Name);
    }

    /// <summary>A variant's daily row: its share of each total for the given day of the run.</summary>
    /// <param name="totals">The variant's totals over the run.</param>
    /// <param name="date">The row's UTC day, at midnight.</param>
    /// <param name="day">The day's 0-based place in the run.</param>
    /// <returns>The unsaved row.</returns>
    private static TestDailyInfo Row(Seeded totals, DateTime date, int day) => new()
    {
        Day = DateTime.SpecifyKind(date, DateTimeKind.Utc),
        TestGuid = TestGuid,
        VariantKey = totals.VariantKey,
        IndexName = Index,
        Searches = (int)Share(totals.Searches, day),
        ZeroResultSearches = (int)Share(totals.ZeroResult, day),
        ClickedSearches = (int)Share(totals.Clicked, day),
        Clicks = (int)Share(totals.Clicks, day),
        ClickPositionSum = Share(totals.PositionSum, day),
        ConvertedSearches = (int)Share(totals.Converted, day),
        Conversions = (int)Share(totals.Conversions, day),
        SessionCount = (int)Share(totals.Sessions, day),
    };

    /// <summary>One day's whole-number share of a total, so the shares of all days add up to the total exactly.</summary>
    /// <param name="total">The total over the run.</param>
    /// <param name="day">The 0-based day.</param>
    /// <returns>The day's share.</returns>
    private static long Share(long total, int day) => (total * (day + 1) / RunDays) - (total * day / RunDays);

    /// <summary>One variant's seeded totals over the whole run.</summary>
    /// <param name="VariantKey">The variant.</param>
    /// <param name="Searches">Counted searches.</param>
    /// <param name="ZeroResult">Searches that found nothing.</param>
    /// <param name="Clicked">Searches with a click.</param>
    /// <param name="Clicks">Clicks.</param>
    /// <param name="PositionSum">Sum of the clicks' 1-based positions.</param>
    /// <param name="Converted">Searches with a conversion.</param>
    /// <param name="Conversions">Conversions.</param>
    /// <param name="Sessions">Daily distinct sessions, summed over the days.</param>
    internal sealed record Seeded(string VariantKey, int Searches, int ZeroResult, int Clicked, int Clicks, long PositionSum, int Converted, int Conversions, int Sessions);
}
