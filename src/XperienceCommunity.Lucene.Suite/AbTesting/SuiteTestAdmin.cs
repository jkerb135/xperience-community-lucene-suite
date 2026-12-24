using CMS.Core;
using CMS.DataEngine;
using CMS.Helpers;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Rules;

namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>Makes the A/B tests admin's writes in database transactions that lock the test row, so two editors never both win.</summary>
/// <param name="tests">Kentico provider of tests.</param>
/// <param name="variants">Kentico provider of test variants.</param>
/// <param name="rules">Kentico provider of rules; supplies the validation context and the rules Apply turns on or off.</param>
/// <param name="indexSettings">Kentico provider of index settings rows, which Apply writes.</param>
/// <param name="rankingMethods">The registered ranking methods.</param>
/// <param name="eventLog">Receives an entry for each committed write: <c>TEST_SAVE</c>, <c>TEST_START</c>, <c>TEST_STOP</c>, <c>TEST_APPLY</c> and <c>TEST_DELETE</c>.</param>
/// <param name="timeProvider">Clock of the start and end times.</param>
internal sealed class SuiteTestAdmin(
    IInfoProvider<TestInfo> tests,
    IInfoProvider<TestVariantInfo> variants,
    IInfoProvider<RuleInfo> rules,
    IInfoProvider<IndexSettingsInfo> indexSettings,
    RankingMethodRegistry rankingMethods,
    IEventLogService eventLog,
    TimeProvider timeProvider) : ISuiteTestAdmin
{
    /// <inheritdoc/>
    public TestAdminResult Save(TestEdit test, string? version)
    {
        ArgumentNullException.ThrowIfNull(test);
        using var scope = new CMSTransactionScope();
        TestInfo info;
        List<TestVariantInfo> stored;
        if (test.TestId is { } id)
        {
            if (Lock(id) is not { } found || !string.Equals(found.IndexName, test.IndexName, StringComparison.OrdinalIgnoreCase))
            {
                return new(TestAdminOutcome.NotFound);
            }

            if (found.Version != version)
            {
                return new(TestAdminOutcome.Stale) { Test = found };
            }

            (info, stored) = (found, VariantsOf(id));
        }
        else
        {
            (info, stored) = (new TestInfo { TestGuid = Guid.NewGuid(), IndexName = test.IndexName, Status = TestInfo.StatusDraft }, []);
        }

        IReadOnlyList<RuleError> errors;
        if (info.Status == TestInfo.StatusDraft)
        {
            errors = TestValidator.Validate(test.DisplayName, test.Variants, Context(info.IndexName));
        }
        else
        {
            // A started test's variants and split are fixed: changing them would mix results from different setups. Names change no search,
            // so a running test's variant names stay editable; an ended test keeps them as its results show them.
            if (!SameVariants(stored, test.Variants, namesEditable: info.Status == TestInfo.StatusRunning))
            {
                return new(TestAdminOutcome.WrongStatus) { Test = info };
            }

            // The rules and ranking methods may have changed since the start; that must not block renaming, so only the shape is checked.
            errors = TestValidator.Validate(test.DisplayName, test.Variants);
        }

        if (errors.Count > 0)
        {
            return new(TestAdminOutcome.Invalid) { Errors = errors };
        }

        info.DisplayName = test.DisplayName;
        info.Description = string.IsNullOrWhiteSpace(test.Description) ? null : test.Description;
        tests.Set(info);

        // Rows are matched by key, and removed keys go first, so re-lettered variants never collide on the unique (test, key) index.
        foreach (var removed in stored.Where(row => !test.Variants.Any(variant => variant.Key == row.VariantKey)))
        {
            variants.Delete(removed);
        }

        foreach (var variant in test.Variants)
        {
            var row = stored.FirstOrDefault(existing => existing.VariantKey == variant.Key) ?? new TestVariantInfo { TestID = info.TestID, VariantKey = variant.Key };
            row.DisplayName = variant.DisplayName;

            // A started test's changes are equal in meaning to the submitted ones; their stored text is kept as the test ran with it.
            if (info.Status == TestInfo.StatusDraft)
            {
                row.TrafficPercent = variant.TrafficPercent;
                row.Changes = string.IsNullOrWhiteSpace(variant.Changes) ? null : variant.Changes;
            }

            variants.Set(row);
        }

        scope.Commit();
        TouchCaches();
        Log("TEST_SAVE", info, test.TestId is null ? "created" : "saved");
        return new(TestAdminOutcome.Done) { Test = info };
    }

    /// <inheritdoc/>
    public TestAdminResult Start(int testId, string? version)
    {
        string indexName;
        using (var scope = new CMSTransactionScope())
        {
            if (Check(testId, version, out var test, TestInfo.StatusDraft) is { } refused)
            {
                return refused;
            }

            TestVariantDefinition[] definitions = [.. VariantsOf(testId).Select(row => new TestVariantDefinition(row.VariantKey, row.DisplayName, row.TrafficPercent, row.Changes))];
            var errors = TestValidator.Validate(test.DisplayName, definitions, Context(test.IndexName));
            if (errors.Count > 0)
            {
                return new(TestAdminOutcome.Invalid) { Errors = errors, Test = test };
            }

            test.Status = TestInfo.StatusRunning;
            test.StartedUtc = timeProvider.GetUtcNow().UtcDateTime;

            // The filtered unique index refuses a second running test on the index, even when two starts race on two instances.
            try
            {
                tests.Set(test);
                scope.Commit();
                TouchCaches();
                Log("TEST_START", test, "started");
                return new(TestAdminOutcome.Done) { Test = test };
            }
            catch (Exception exception) when (exception.IsDuplicateKey())
            {
                indexName = test.IndexName;
            }
        }

        var running = tests.Get()
            .WhereEquals(nameof(TestInfo.IndexName), indexName)
            .WhereEquals(nameof(TestInfo.Status), TestInfo.StatusRunning)
            .TopN(1)
            .FirstOrDefault();
        return new(TestAdminOutcome.AnotherRunning) { RunningTest = running };
    }

    /// <inheritdoc/>
    public TestAdminResult Stop(int testId, string? version)
    {
        using var scope = new CMSTransactionScope();
        if (Check(testId, version, out var test, TestInfo.StatusRunning) is { } refused)
        {
            return refused;
        }

        test.Status = TestInfo.StatusStopped;
        test.StoppedUtc = timeProvider.GetUtcNow().UtcDateTime;
        tests.Set(test);
        scope.Commit();
        TouchCaches();
        Log("TEST_STOP", test, "stopped without applying a variant");
        return new(TestAdminOutcome.Done) { Test = test };
    }

    /// <inheritdoc/>
    public TestAdminResult Apply(int testId, string variantKey, string? version)
    {
        using var scope = new CMSTransactionScope();
        if (Check(testId, version, out var test, TestInfo.StatusRunning, TestInfo.StatusStopped) is { } refused)
        {
            return refused;
        }

        if (variantKey == TestValidator.Control || VariantsOf(testId).FirstOrDefault(row => row.VariantKey == variantKey) is not { } variant)
        {
            return new(TestAdminOutcome.NotFound) { Test = test };
        }

        var (changes, parseErrors) = TestVariantChanges.Parse(variant.Changes, "changes");
        if (changes is null)
        {
            return new(TestAdminOutcome.Invalid) { Errors = parseErrors, Test = test };
        }

        var log = new List<string> { $"{Describe(test)}: applied variant {variant.VariantKey} '{variant.DisplayName}'." };
        if (changes.Settings is not null || changes.RankingMethod is not null)
        {
            var row = indexSettings.Get().WhereEquals(nameof(IndexSettingsInfo.IndexName), test.IndexName).TopN(1).FirstOrDefault()
                ?? new IndexSettingsInfo { IndexName = test.IndexName, IndexSettingsGuid = IndexSettingsInfo.GuidFor(test.IndexName) };
            string before = SuiteChangeLog.DescribeIndexSettings(row);
            CopyChanges(changes, row);

            // The variant's values were valid on their own; together with the index's other saved values (a typo length pair) or a ranking
            // method unregistered since, they may not be, and the index must never be left with settings searches would ignore.
            var errors = IndexSettingsSerializer.Validate(row, identifier => rankingMethods.Find(identifier) is not null);
            if (errors.Count > 0)
            {
                return new(TestAdminOutcome.Invalid) { Errors = errors, Test = test };
            }

            indexSettings.Set(row);
            log.Add($"Before: {before}. After: {SuiteChangeLog.DescribeIndexSettings(row)}.");
        }

        var skipped = new List<Guid>();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var (guid, enabled) in changes.RulesOff.Select(guid => (guid, false)).Concat(changes.RulesOn.Select(guid => (guid, true))))
        {
            var rule = rules.Get()
                .WhereEquals(nameof(RuleInfo.RuleGuid), guid)
                .WhereEquals(nameof(RuleInfo.IndexName), test.IndexName)
                .TopN(1)
                .FirstOrDefault();
            if (rule is null)
            {
                skipped.Add(guid);
                log.Add($"Rule {guid} no longer exists and was skipped.");
                continue;
            }

            // Turning a rule on publishes it now; turning it off unpublishes it now. A rule already in that state keeps its dates.
            var publication = rule.Publication();
            log.Add($"Rule {rule.RuleID} '{rule.DisplayName}': {SuiteChangeLog.Describe(publication)} -> {(enabled ? "published" : "unpublished")}.");
            if (publication.IsLiveAt(now) != enabled)
            {
                rule.SetPublication(enabled ? new Publication(now, null) : publication with { UntilUtc = now });
                rules.Set(rule);
            }
        }

        // A stopped test keeps the time it stopped: its results end there.
        test.Status = TestInfo.StatusApplied;
        test.StoppedUtc ??= timeProvider.GetUtcNow().UtcDateTime;
        test.AppliedVariantKey = variant.VariantKey;
        tests.Set(test);
        scope.Commit();
        TouchCaches();
        eventLog.LogInformation(SuiteChangeLog.Source, "TEST_APPLY", SuiteChangeLog.Clip(string.Join(' ', log)));
        return new(TestAdminOutcome.Done) { Test = test, SkippedRules = skipped };
    }

    /// <inheritdoc/>
    public TestAdminResult Delete(int testId, string? version)
    {
        using var scope = new CMSTransactionScope();
        if (Lock(testId) is not { } test)
        {
            return new(TestAdminOutcome.NotFound);
        }

        if (version is not null && test.Version != version)
        {
            return new(TestAdminOutcome.Stale) { Test = test };
        }

        // Deleting a running test would end its assignment and delete its results without the Stop confirmation. Without a version the
        // deleter can't have seen the test's results, so only a Draft, which has none, may go.
        if (test.Status == TestInfo.StatusRunning || (version is null && test.Status != TestInfo.StatusDraft))
        {
            return new(TestAdminOutcome.WrongStatus) { Test = test };
        }

        tests.Delete(test);
        scope.Commit();
        TouchCaches();
        Log("TEST_DELETE", test, "deleted with its results");
        return new(TestAdminOutcome.Done);
    }

    /// <summary>Writes one clipped event-log line for a committed write: the test's ID, name and index, and what happened.</summary>
    /// <param name="code">The event code.</param>
    /// <param name="test">The written test.</param>
    /// <param name="action">What happened, such as "started".</param>
    private void Log(string code, TestInfo test, string action) =>
        eventLog.LogInformation(SuiteChangeLog.Source, code, SuiteChangeLog.Clip($"{Describe(test)}: {action}."));

    /// <summary>A test as event-log entries name it.</summary>
    /// <param name="test">The test.</param>
    /// <returns>"Test 12 'Lighter synonyms' on index 'store'".</returns>
    private static string Describe(TestInfo test) => $"Test {test.TestID} '{test.DisplayName}' on index '{test.IndexName}'";

    /// <summary>Copies a variant's changes onto an index settings row: each setting it sets, and its ranking method; the rest stay as saved.</summary>
    /// <param name="changes">The variant's changes.</param>
    /// <param name="row">The index's row, changed in memory.</param>
    private static void CopyChanges(TestVariantChanges changes, IndexSettingsInfo row)
    {
        if (changes.Settings is { } settings)
        {
            row.FieldWeights = settings.FieldWeights ?? row.FieldWeights;
            row.SynonymWeight = settings.SynonymWeight ?? row.SynonymWeight;
            row.SynonymMaxExpansions = settings.SynonymMaxExpansions ?? row.SynonymMaxExpansions;
            row.RuleMaxBoostFactor = settings.RuleMaxBoostFactor ?? row.RuleMaxBoostFactor;
            row.FacetValuesPerDimension = settings.FacetValuesPerDimension ?? row.FacetValuesPerDimension;
            row.SuggestionMaxResults = settings.SuggestionMaxResults ?? row.SuggestionMaxResults;
            row.SuggestionMinInputLength = settings.SuggestionMinInputLength ?? row.SuggestionMinInputLength;
            row.SuggestionDidYouMeanBelow = settings.SuggestionDidYouMeanBelow ?? row.SuggestionDidYouMeanBelow;
            row.TypoEnabled = settings.TypoEnabled ?? row.TypoEnabled;
            row.TypoMinWordLength = settings.TypoMinWordLength ?? row.TypoMinWordLength;
            row.TypoTwoEditMinLength = settings.TypoTwoEditMinLength ?? row.TypoTwoEditMinLength;
            row.TypoWeight = settings.TypoWeight ?? row.TypoWeight;
        }

        row.RankingMethod = changes.RankingMethod ?? row.RankingMethod;
    }

    /// <summary>Whether submitted variants equal the stored ones in keys, traffic and changes (and names, unless editable).</summary>
    /// <param name="stored">The stored variants.</param>
    /// <param name="submitted">The submitted variants.</param>
    /// <param name="namesEditable">Whether the names may differ.</param>
    /// <returns>True when nothing but allowed names changed.</returns>
    private static bool SameVariants(List<TestVariantInfo> stored, IReadOnlyList<TestVariantDefinition> submitted, bool namesEditable) =>
        stored.Count == submitted.Count
        && submitted.Select(variant => variant.Key).Distinct(StringComparer.Ordinal).Count() == stored.Count
        && submitted.All(variant => stored.Any(row =>
            row.VariantKey == variant.Key
            && row.TrafficPercent == variant.TrafficPercent
            && SameChanges(row.Changes, variant.Changes)
            && (namesEditable || row.DisplayName == variant.DisplayName)));

    /// <summary>Whether two changes JSON texts do the same, compared parsed so the editor's own serialization (order, spacing, GUID case) does not matter.</summary>
    /// <param name="stored">The stored text.</param>
    /// <param name="submitted">The submitted text.</param>
    /// <returns>True when both parse to equal changes, or neither parses and the texts are equal.</returns>
    private static bool SameChanges(string? stored, string? submitted) =>
        (TestVariantChanges.Parse(stored, "changes").Changes, TestVariantChanges.Parse(submitted, "changes").Changes) is ({ } a, { } b)
            ? a.SameAs(b)
            : string.Equals(stored, submitted, StringComparison.Ordinal);

    /// <summary>Locks a test and checks it exists, has the given version and one of the given statuses.</summary>
    /// <param name="testId">The test.</param>
    /// <param name="version">The version the caller loaded.</param>
    /// <param name="test">The locked test; only meaningful when the result is null.</param>
    /// <param name="statuses">The statuses that allow the write.</param>
    /// <returns>Null when the write may go on; otherwise the refusal.</returns>
    private TestAdminResult? Check(int testId, string? version, out TestInfo test, params string[] statuses)
    {
        test = Lock(testId)!;
        return test is null ? new(TestAdminOutcome.NotFound)
            : test.Version != version ? new(TestAdminOutcome.Stale) { Test = test }
            : !statuses.Contains(test.Status) ? new(TestAdminOutcome.WrongStatus) { Test = test }
            : null;
    }

    /// <summary>
    /// Reads a test after taking an update lock on its row for the rest of the current transaction, so a concurrent write waits and then sees
    /// the new version.
    /// </summary>
    /// <param name="testId">The test.</param>
    /// <returns>The test as stored, or null when none has the ID.</returns>
    private TestInfo? Lock(int testId)
    {
        ConnectionHelper.ExecuteQuery(
            $"SELECT {nameof(TestInfo.TestID)} FROM {TestInfo.CLASS_NAME.Replace('.', '_')} WITH (UPDLOCK, HOLDLOCK) WHERE {nameof(TestInfo.TestID)} = @TestID",
            new QueryDataParameters { { "@TestID", testId } },
            QueryTypeEnum.SQLQuery);
        return tests.Get().WhereEquals(nameof(TestInfo.TestID), testId).TopN(1).FirstOrDefault();
    }

    /// <summary>Reads a test's stored variants.</summary>
    /// <param name="testId">The test.</param>
    /// <returns>Its variants, ordered by key.</returns>
    private List<TestVariantInfo> VariantsOf(int testId) =>
        [.. variants.Get().WhereEquals(nameof(TestVariantInfo.TestID), testId).GetEnumerableTypedResult().OrderBy(row => row.VariantKey, StringComparer.Ordinal)];

    /// <summary>What validating a test's variants needs: its index's rules and whether a ranking method is registered.</summary>
    /// <param name="indexName">The test's index.</param>
    /// <returns>The context read from the database and the registry.</returns>
    private TestChangeContext Context(string indexName) => new(
        rules.Get()
            .WhereEquals(nameof(RuleInfo.IndexName), indexName)
            .Columns(nameof(RuleInfo.RuleGuid), nameof(RuleInfo.PublishedFromUtc), nameof(RuleInfo.PublishedUntilUtc))
            .GetEnumerableTypedResult()
            .ToDictionary(rule => rule.RuleGuid, rule => rule.Publication().IsLiveAt(timeProvider.GetUtcNow().UtcDateTime)),
        identifier => rankingMethods.Find(identifier) is not null);

    /// <summary>
    /// Clears the cached tests, rules and index settings once the transaction has committed, so a cache reloaded while it was open (from the
    /// committed rows) does not keep the old values.
    /// </summary>
    private static void TouchCaches()
    {
        foreach (string objectType in new[] { TestInfo.OBJECT_TYPE, TestVariantInfo.OBJECT_TYPE, RuleInfo.OBJECT_TYPE, IndexSettingsInfo.OBJECT_TYPE })
        {
            CacheHelper.TouchKey($"{objectType}|all");
        }
    }
}
