using CMS.DataEngine;
using CMS.Helpers;

using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Analytics;

namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>Loads the running A/B tests through Kentico's cache, which any test or variant change clears (web farms included).</summary>
internal class TestProvider(
    IInfoProvider<TestInfo> tests,
    IInfoProvider<TestVariantInfo> variants,
    IProgressiveCache cache,
    TimeProvider timeProvider,
    ILogger<TestProvider> logger)
{
    /// <summary>How long the running tests stay cached when nothing changes.</summary>
    private const int CacheMinutes = 60;

    private readonly LogThrottle invalidTestThrottle = new(timeProvider, TimeSpan.FromMinutes(1));

    /// <summary>Returns every running test with its variants, ordered by key; a test that fails <see cref="TestValidator"/> is skipped and logged.</summary>
    /// <returns>The running tests; empty when none runs.</returns>
    public virtual IReadOnlyList<TestDefinition> GetRunning() =>
        cache.Load(
            settings =>
            {
                settings.CacheDependency = CacheHelper.GetCacheDependency([$"{TestInfo.OBJECT_TYPE}|all", $"{TestVariantInfo.OBJECT_TYPE}|all"]);
                return Load();
            },
            new CacheSettings(CacheMinutes, "lucenesuite", "tests", "running"));

    /// <summary>Returns the running test of an index.</summary>
    /// <param name="indexName">The index, matched ignoring case.</param>
    /// <returns>The test, or null when the index has no running test.</returns>
    public TestDefinition? GetRunning(string indexName) =>
        GetRunning().FirstOrDefault(test => string.Equals(test.IndexName, indexName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads the running tests and their variants from the database.</summary>
    private List<TestDefinition> Load()
    {
        var running = tests.Get().WhereEquals(nameof(TestInfo.Status), TestInfo.StatusRunning).GetEnumerableTypedResult().ToList();
        if (running.Count == 0)
        {
            return [];
        }

        var byTest = variants.Get()
            .WhereIn(nameof(TestVariantInfo.TestID), running.Select(test => test.TestID).ToList())
            .GetEnumerableTypedResult()
            .ToLookup(variant => variant.TestID);
        var definitions = new List<TestDefinition>();
        var skipped = new List<string>();
        foreach (var test in running)
        {
            TestVariantDefinition[] testVariants =
            [
                .. byTest[test.TestID].OrderBy(variant => variant.VariantKey, StringComparer.Ordinal)
                    .Select(variant => new TestVariantDefinition(variant.VariantKey, variant.DisplayName, variant.TrafficPercent, variant.Changes)),
            ];

            // Rows written past the editor (SQL, a CI/CD restore) may break the split or the changes; such a test assigns nobody rather than a skewed split.
            var errors = TestValidator.Validate(test.DisplayName, testVariants);
            if (errors.Count > 0)
            {
                skipped.Add($"{test.TestID} ({errors[0].Path})");
                continue;
            }

            definitions.Add(new TestDefinition(test.TestGuid, test.IndexName, testVariants)
            {
                VariantChanges = testVariants.ToDictionary(variant => variant.Key, variant => TestVariantChanges.Parse(variant.Changes, "changes").Changes!),
            });
        }

        if (skipped.Count > 0 && invalidTestThrottle.ShouldLog())
        {
            logger.LogWarning("Lucene Suite skipped invalid running A/B tests; their indexes search without a test: {Tests}.", string.Join(", ", skipped));
        }

        return definitions;
    }
}
