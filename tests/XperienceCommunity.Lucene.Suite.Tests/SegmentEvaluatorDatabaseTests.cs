using CMS.DataEngine;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Segments;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The enabled-segment read of <see cref="SegmentEvaluator"/> on the disposable database.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class SegmentEvaluatorDatabaseTests
{
    // Bug: segments enabled past the admin's limit (by a CI/CD restore or a database write) are all evaluated on every recorded search, or the
    // cap keeps arbitrary ones, or nobody learns that some are ignored, or the warning names the segments.
    [DatabaseFact]
    public void MoreThanTheMostEnabled_MatchesTheLowestIds_AndWarnsWithTheOthersIds()
    {
        var segments = KenticoServices.Value.GetRequiredService<IInfoProvider<SegmentInfo>>();
        const string coffee = """{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"contains","pattern":"coffee"}}]}]}""";
        Execute("DELETE FROM LuceneSuite_Segment");
        try
        {
            var ids = Enumerable.Range(1, SegmentInfo.MaxEnabled + 1).Select(i =>
            {
                var segment = new SegmentInfo { DisplayName = $"Secret {i}", Conditions = coffee, Enabled = true };
                segments.Set(segment);
                return segment.SegmentID;
            }).ToList();
            var logger = new RecordingLogger<SegmentEvaluator>();
            var evaluator = new SegmentEvaluator(
                segments,
                new PassThroughCache(),
                new ServiceCollection().BuildServiceProvider(),
                Microsoft.Extensions.Options.Options.Create(new SuiteAnalyticsOptions()),
                TimeProvider.System,
                logger);

            string? matched = evaluator.Match(new SuiteSearchRequest { IndexName = "products", Query = "coffee" });

            Assert.Equal(string.Join(',', ids[..SegmentInfo.MaxEnabled]), matched);
            var (level, message) = Assert.Single(logger.Entries);
            Assert.Equal(LogLevel.Warning, level);
            Assert.Contains(ids[^1].ToString(System.Globalization.CultureInfo.InvariantCulture), message, StringComparison.Ordinal);
            Assert.DoesNotContain("Secret", message, StringComparison.Ordinal);
        }
        finally
        {
            Execute("DELETE FROM LuceneSuite_Segment");
        }
    }
}
