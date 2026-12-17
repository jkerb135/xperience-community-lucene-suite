using CMS.DataEngine;
using CMS.Helpers;

namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>Loads the running A/B tests through Kentico's cache, which any test or variant change clears (web farms included).</summary>
internal class TestProvider(IInfoProvider<TestInfo> tests, IInfoProvider<TestVariantInfo> variants, IProgressiveCache cache)
{
    /// <summary>How long the running tests stay cached when nothing changes.</summary>
    private const int CacheMinutes = 60;

    /// <summary>Returns every running test with its variants, ordered by key.</summary>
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
        return
        [
            .. running.Select(test => new TestDefinition(
                test.TestGuid,
                test.IndexName,
                [.. byTest[test.TestID].OrderBy(variant => variant.VariantKey, StringComparer.Ordinal)
                    .Select(variant => new TestVariantDefinition(variant.VariantKey, variant.DisplayName, variant.TrafficPercent))])),
        ];
    }
}
