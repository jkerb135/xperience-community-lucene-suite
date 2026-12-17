using CMS.DataEngine;
using CMS.Helpers;

using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Rules;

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

    /// <summary>The rules the running test of an index turns on or off, for the admin to mark them.</summary>
    /// <param name="indexName">The index, matched ignoring case.</param>
    /// <returns>Rule GUID to each variant's change of it, in variant key order; empty when the index runs no test.</returns>
    public IReadOnlyDictionary<Guid, IReadOnlyList<TestRuleChange>> RulesInRunningTest(string indexName)
    {
        if (GetRunning(indexName) is not { } test)
        {
            return new Dictionary<Guid, IReadOnlyList<TestRuleChange>>();
        }

        return test.Variants
            .SelectMany(variant =>
            {
                var changes = test.ChangesOf(variant.Key);
                return changes.RulesOff.Select(rule => (Rule: rule, Change: new TestRuleChange(test.TestId, test.DisplayName, variant.Key, TurnsOn: false)))
                    .Concat(changes.RulesOn.Select(rule => (Rule: rule, Change: new TestRuleChange(test.TestId, test.DisplayName, variant.Key, TurnsOn: true))));
            })
            .GroupBy(entry => entry.Rule, entry => entry.Change)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<TestRuleChange>)[.. group]);
    }

    /// <summary>Returns a stored test of an index in any status (Draft, running or ended) with its variants, through the same cache.</summary>
    /// <param name="indexName">The index, matched ignoring case.</param>
    /// <param name="testGuid">The test.</param>
    /// <returns>The test; null when the index has no such test or its stored variants fail <see cref="TestValidator"/>.</returns>
    public virtual TestDefinition? Get(string indexName, Guid testGuid) =>
        cache.Load(
            settings =>
            {
                settings.CacheDependency = CacheHelper.GetCacheDependency([$"{TestInfo.OBJECT_TYPE}|all", $"{TestVariantInfo.OBJECT_TYPE}|all"]);
                var test = tests.Get()
                    .WhereEquals(nameof(TestInfo.TestGuid), testGuid)
                    .WhereEquals(nameof(TestInfo.IndexName), indexName)
                    .TopN(1)
                    .FirstOrDefault();
                return test is null ? null : ToDefinition(test, variants.Get().WhereEquals(nameof(TestVariantInfo.TestID), test.TestID).GetEnumerableTypedResult()).Definition;
            },
            new CacheSettings(CacheMinutes, "lucenesuite", "tests", indexName.ToLowerInvariant(), testGuid));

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
            // Rows written past the editor (SQL, a CI/CD restore) may break the split or the changes; such a test assigns nobody rather than a skewed split.
            var (definition, errors) = ToDefinition(test, byTest[test.TestID]);
            if (definition is null)
            {
                skipped.Add($"{test.TestID} ({errors[0].Path})");
                continue;
            }

            definitions.Add(definition);
        }

        if (skipped.Count > 0 && invalidTestThrottle.ShouldLog())
        {
            logger.LogWarning("Lucene Suite skipped invalid running A/B tests; their indexes search without a test: {Tests}.", string.Join(", ", skipped));
        }

        return definitions;
    }

    /// <summary>Builds the definition searches read from a test and its variant rows, after checking them with <see cref="TestValidator"/>.</summary>
    /// <param name="test">The test row.</param>
    /// <param name="rows">Its variant rows.</param>
    /// <returns>The definition with its variants ordered by key and their parsed changes, or null and every error when the rows are not valid.</returns>
    private static (TestDefinition? Definition, IReadOnlyList<RuleError> Errors) ToDefinition(TestInfo test, IEnumerable<TestVariantInfo> rows)
    {
        TestVariantDefinition[] testVariants =
        [
            .. rows.OrderBy(variant => variant.VariantKey, StringComparer.Ordinal)
                .Select(variant => new TestVariantDefinition(variant.VariantKey, variant.DisplayName, variant.TrafficPercent, variant.Changes)),
        ];
        var errors = TestValidator.Validate(test.DisplayName, testVariants);
        return errors.Count > 0
            ? (null, errors)
            : (new TestDefinition(test.TestGuid, test.IndexName, testVariants)
            {
                TestId = test.TestID,
                DisplayName = test.DisplayName,
                VariantChanges = testVariants.ToDictionary(variant => variant.Key, variant => TestVariantChanges.Parse(variant.Changes, "changes").Changes!),
            }, []);
    }
}
