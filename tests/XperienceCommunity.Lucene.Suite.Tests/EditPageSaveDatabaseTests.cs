using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

using CMS.ContactManagement;
using CMS.DataEngine;
using CMS.Membership;
using CMS.Modules;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Search;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Admin.Publishing;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.Segments;
using XperienceCommunity.Lucene.Suite.Admin.Synonyms;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Segments;
using XperienceCommunity.Lucene.Suite.Synonyms;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Saves through the edit pages' ProcessFormData as an open form does: a successful save reloads the page, whose token comes from the database.</summary>
/// <remarks>Kentico components need its services, hence the database host; the items mimic the edit pages' shape (categories are siblings of their components).</remarks>
[Collection(DatabaseCollection.Name)]
public sealed class EditPageSaveDatabaseTests
{
    private const string Index = "edit-save-test";
    private const int IndexId = 41;

    [DatabaseFact]
    public async Task Rule_EachSaveReloadsTheEditPage_AndAStaleTokenIsRefusedEveryTime()
    {
        var services = Install();
        var rules = services.GetRequiredService<IInfoProvider<RuleInfo>>();
        var links = services.GetRequiredService<IPageLinkGenerator>();
        Cleanup();
        try
        {
            var rule = new RuleInfo
            {
                IndexName = Index,
                DisplayName = "Coffee",
                PublishedFromUtc = DateTime.UnixEpoch,
                Priority = 1,
                Conditions = """[{"anchoring":"contains","pattern":"coffee"}]""",
                Actions = """{"boosts":[{"field":"Type","value":"Article","strength":40}]}""",
            };
            rules.Set(rule);
            var page = new RuleEditPage(null!, null!, new OneIndex(), rules, null!, links, new WithRuleTypes(services)) { IndexIdentifier = IndexId, RuleId = rule.RuleID };
            string editPath = links.GetPath<RuleEditPage>(new PageParameterValues { { typeof(SearchTuningSectionPage), IndexId }, { typeof(RuleEditPage), rule.RuleID } });

            foreach (string name in new[] { "Coffee 2", "Coffee 3", "Coffee 4" })
            {
                // What the (re)loaded edit page puts in the hidden field.
                string? token = RuleEditMapping.FromRule(StoredRule.From(Stored(rules, rule.RuleID))).LoadedVersion;

                var response = Assert.IsType<NavigateResponse>(await SaveRule(page, rule.RuleID, name, token));

                Assert.Equal((editPath, true, "Rule saved."), (response.NavigationUrl, response.RefetchAll, Messages(response)));
                Assert.Equal(name, Stored(rules, rule.RuleID).DisplayName);
            }

            // Another editor saves: the open form's token is now stale, and a retry with the returned token stays refused.
            string? stale = RuleEditMapping.FromRule(StoredRule.From(Stored(rules, rule.RuleID))).LoadedVersion;
            Execute($"UPDATE LuceneSuite_Rule SET LastModified = DATEADD(second, 1, LastModified) WHERE RuleID = {rule.RuleID}");
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var response = (ICommandResponse<FormSubmissionResult>)await SaveRule(page, rule.RuleID, "Mine", stale);
                var items = response.Result.Items;

                Assert.Equal((FormSubmissionStatus.ValidationFailure, RuleEditPageBase.ConcurrencyMessage), (response.Result.Status, Messages(response)));
                Assert.Equal(stale, Token(items));
                Assert.True(Assert.Single(items.OfType<PublishStatusClientProperties>()).Conflict);
                Assert.Equal("Coffee 4", Stored(rules, rule.RuleID).DisplayName);
                stale = Token(items);
            }
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a save stores a developer's settings that break their form rules, which the editor refuses while editing; or valid ones, or any
    // action type, are not stored grouped as posted.
    [DatabaseFact]
    public async Task Rule_SaveRefusesADevelopersSettingsThatBreakTheirRules_AtTheirPath_AndStoresValidOnesAndEveryActionTypeGrouped()
    {
        var services = Install();
        var rules = services.GetRequiredService<IInfoProvider<RuleInfo>>();
        Cleanup();
        try
        {
            var page = new RuleCreatePage(null!, null!, new OneIndex(), rules, null!, services.GetRequiredService<IPageLinkGenerator>(), new WithRuleTypes(services))
            {
                IndexIdentifier = IndexId,
            };

            var refused = (ICommandResponse<FormSubmissionResult>)await Process(page, Sample(minimumResults: 0), Items());
            Assert.Equal(FormSubmissionStatus.ValidationFailure, refused.Result.Status);
            Assert.Contains("groups[0].conditions[0].properties.minimumResults", Messages(refused), StringComparison.Ordinal);
            Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Rule WHERE IndexName = '{Index}'"));

            Assert.IsType<NavigateResponse>(await Process(page, Sample(minimumResults: 2), Items()));
            var saved = rules.Get().WhereEquals(nameof(RuleInfo.IndexName), Index).Single();
            Assert.Contains("""{"type":"Tests.Editor.Sample","properties":{"phrase":"chuck","minimumResults":2}}""", saved.Conditions, StringComparison.Ordinal);
            Assert.Equal(Actions, saved.Actions);
        }
        finally
        {
            Cleanup();
        }

        static RuleEditModel Sample(int minimumResults) => new()
        {
            DisplayName = "Sample",
            Conditions = $$$"""{"match":"any","groups":[{"match":"all","conditions":[{"type":"Tests.Editor.Sample","properties":{"phrase":"chuck","minimumResults":{{{minimumResults}}}}}]}]}""",
            Actions = Actions,
        };

        static ICollection<IFormItem> Items() => [Named(new PublishStatusFormComponent(), nameof(RuleEditModel.Status), null)];
    }

    // In the order a save writes them: pins, hides, boosts, custom data, then other types.
    private const string Actions =
        """[{"type":"LuceneSuite.Pin","properties":{"itemGuid":"11111111-1111-1111-1111-111111111111","position":1,"respectFilters":false}},"""
        + """{"type":"LuceneSuite.Hide","properties":{"itemGuid":"22222222-2222-2222-2222-222222222222"}},"""
        + """{"type":"LuceneSuite.Boost","properties":{"field":"Type","value":"Article","strength":-20}},"""
        + """{"type":"LuceneSuite.CustomData","properties":{"data":{"a":1}}},"""
        + """{"type":"Tests.Editor.SampleAction","properties":{"weight":3}}]""";

    // Bug: a developer's setting that breaks its form rules passes the conditions check the editor runs while editing and on save, so the editor
    // cannot show it on its condition; or the check reports it under another path.
    [DatabaseFact]
    public async Task ConditionsCheck_ReportsADevelopersSettingError_AtItsConditionsPath()
    {
        await LeaveTestContext();
        var page = new RuleCreatePage(null!, null!, new OneIndex(), null!, null!, null!, new WithRuleTypes(KenticoServices.Value)) { IndexIdentifier = IndexId };
        string Conditions(int minimum) => $$$"""{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"is","pattern":"x"}},{"type":"Tests.Editor.Sample","properties":{"phrase":"chuck","minimumResults":{{{minimum}}}}}]}]}""";

        var refused = await page.ValidateSection(new RuleJsonValidationArguments { Section = "Conditions", Value = Conditions(0) }, CancellationToken.None);
        var passed = await page.ValidateSection(new RuleJsonValidationArguments { Section = "Conditions", Value = Conditions(2) }, CancellationToken.None);

        Assert.Equal("groups[0].conditions[1].properties.minimumResults", Assert.Single(refused.Result.Errors).Path);
        Assert.Empty(passed.Result.Errors);
    }

    // Bug: a developer's action setting that breaks its form rules passes the actions check the editor runs while editing and on save, so the
    // editor cannot show it on its action; or the check reports it under another path.
    [DatabaseFact]
    public async Task ActionsCheck_ReportsADevelopersSettingError_AtItsActionsPath()
    {
        await LeaveTestContext();
        var page = new RuleCreatePage(null!, null!, new OneIndex(), null!, null!, null!, new WithRuleTypes(KenticoServices.Value)) { IndexIdentifier = IndexId };
        string Actions(int weight) => $$$"""[{"type":"LuceneSuite.Boost","properties":{"field":"Type","value":"Article","strength":5}},{"type":"Tests.Editor.SampleAction","properties":{"weight":{{{weight}}}}}]""";

        var refused = await page.ValidateSection(new RuleJsonValidationArguments { Section = "Actions", Value = Actions(0) }, CancellationToken.None);
        var passed = await page.ValidateSection(new RuleJsonValidationArguments { Section = "Actions", Value = Actions(2) }, CancellationToken.None);

        Assert.Equal("actions[1].properties.weight", Assert.Single(refused.Result.Errors).Path);
        Assert.Empty(passed.Result.Errors);
    }

    // Bug: the "query matches a field" condition offers fields of another index, or an unreadable index looks like one without fields.
    [DatabaseFact]
    public async Task IndexFieldsCommand_ListsThePagesIndexFields_WithoutInternalOnes_AndSaysWhenTheIndexCannotBeRead()
    {
        // Edit pages resolve Kentico services on construction.
        await LeaveTestContext();
        _ = KenticoServices.Value;
        var readable = await Page(TestIndexes.Searcher(("Title", "espresso"), ("Brand", "acme"), ("$facets", "Brand/acme"))).IndexFields();
        var unreadable = await Page(searcher: null).IndexFields();

        Assert.Equal(["Brand", "Title"], readable.Result.Fields);
        Assert.True(readable.Result.Readable);
        Assert.Empty(unreadable.Result.Fields);
        Assert.False(unreadable.Result.Readable);

        static RuleCreatePage Page(IndexSearcher? searcher) =>
            new(null!, null!, new OneIndex(), null!, null!, null!, new ServiceCollection()
                .AddSingleton(new IndexFieldCatalog(new FakeLuceneSearch(searcher), NullLogger<IndexFieldCatalog>.Instance))
                .BuildServiceProvider())
            { IndexIdentifier = IndexId };
    }

    // The column must hold server-local time: Kentico's CI/CD and date input read it so, and would shift a UTC value.
    [DatabaseTheory]
    [InlineData(-5)]
    [InlineData(2)]
    public void RuleDates_AreStoredInServerTime_AndReadBackAsTheSameInstants(int offsetHours)
    {
        var zone = RuleDateTests.Zone(offsetHours);
        var from = new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var rules = Install().GetRequiredService<IInfoProvider<RuleInfo>>();
        Cleanup();
        try
        {
            var rule = new RuleInfo { IndexName = Index, ServerZone = zone };
            (StoredRule.New with { DisplayName = "Dates", Actions = """{"userData":{}}""" }).CopyTo(rule);
            rule.PublishedFromUtc = from;
            rules.Set(rule);

            var stored = Stored(rules, rule.RuleID);
            stored.ServerZone = zone;

            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM LuceneSuite_Rule WHERE RuleID = {rule.RuleID} AND PublishedFromUtc = '{from.AddHours(offsetHours):s}' AND PublishedUntilUtc IS NULL"));
            Assert.Equal(new Publication(from, null), stored.ToDefinition().Definition!.Publication);
            Assert.Equal((from, null), (stored.PublishedFromUtc, stored.PublishedUntilUtc));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task Synonym_EachSaveReloadsTheEditPage_AndAStaleTokenIsRefusedEveryTime()
    {
        var services = Install();
        var synonyms = services.GetRequiredService<IInfoProvider<SynonymInfo>>();
        var links = services.GetRequiredService<IPageLinkGenerator>();
        Cleanup();
        try
        {
            var synonym = new SynonymInfo { IndexName = Index, Kind = SynonymSerializer.TwoWay, Input = string.Empty, Terms = """["grinder","mill"]""", PublishedFromUtc = DateTime.UnixEpoch };
            synonyms.Set(synonym);
            var page = new SynonymEditPage(null!, null!, new OneIndex(), synonyms, null!, links) { IndexIdentifier = IndexId, SynonymId = synonym.SynonymID };
            string editPath = links.GetPath<SynonymEditPage>(new PageParameterValues { { typeof(SearchTuningSectionPage), IndexId }, { typeof(SynonymEditPage), synonym.SynonymID } });

            foreach (string third in new[] { "burr", "quern", "hopper" })
            {
                string? token = SynonymEditMapping.FromSynonym(StoredSynonym.From(Stored(synonyms, synonym.SynonymID))).LoadedVersion;

                var response = Assert.IsType<NavigateResponse>(await SaveSynonym(page, $"""["grinder","mill","{third}"]""", token));

                Assert.Equal((editPath, true, "Synonym saved."), (response.NavigationUrl, response.RefetchAll, Messages(response)));
                Assert.Contains(third, Stored(synonyms, synonym.SynonymID).Terms, StringComparison.Ordinal);
            }

            string? stale = SynonymEditMapping.FromSynonym(StoredSynonym.From(Stored(synonyms, synonym.SynonymID))).LoadedVersion;
            Execute($"UPDATE LuceneSuite_Synonym SET LastModified = DATEADD(second, 1, LastModified) WHERE SynonymID = {synonym.SynonymID}");
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var response = (ICommandResponse<FormSubmissionResult>)await SaveSynonym(page, """["grinder","mine"]""", stale);

                Assert.Equal((FormSubmissionStatus.ValidationFailure, SynonymEditPageBase.ConcurrencyMessage), (response.Result.Status, Messages(response)));
                Assert.Equal(stale, Token(response.Result.Items));
                Assert.Contains("hopper", Stored(synonyms, synonym.SynonymID).Terms, StringComparison.Ordinal);
                stale = Token(response.Result.Items);
            }
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a segment saves with a condition that needs the searched index or with broken conditions, a 21st segment is enabled, or turning a
    // segment off and on again moves the time its searches are counted from.
    [DatabaseFact]
    public async Task Segment_SaveRefusesIndexConditionsAndA21stEnabled_AndKeepsTheFirstEnabledTime()
    {
        var services = Install();
        var segments = services.GetRequiredService<IInfoProvider<SegmentInfo>>();
        var links = services.GetRequiredService<IPageLinkGenerator>();
        var log = services.GetRequiredService<CMS.Core.IEventLogService>();
        Execute("DELETE FROM LuceneSuite_Segment");
        try
        {
            var create = new SegmentCreatePage(null!, null!, segments, null!, links, log, new WithRuleTypes(services));
            const string member = """{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.SignedInMember"}]}]}""";
            const string byField = """{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.QueryMatchesField","properties":{"field":"Brand"}}]}]}""";
            const string broken = """{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"is"}}]}]}""";

            foreach (string conditions in new[] { byField, broken })
            {
                var refused = (ICommandResponse<FormSubmissionResult>)await Process(create, new SegmentEditModel { DisplayName = "Refused", Conditions = conditions }, []);
                Assert.Equal(FormSubmissionStatus.ValidationFailure, refused.Result.Status);
            }

            Assert.Equal(0, Scalar("SELECT COUNT(*) FROM LuceneSuite_Segment"));

            // Saved disabled: not counted yet. Enabled later: counted from then on, also after it is turned off and on again.
            Assert.IsType<NavigateResponse>(await Process(create, new SegmentEditModel { DisplayName = "Members", Enabled = false, Conditions = member }, []));
            var saved = segments.Get().Single();
            Assert.Null(saved.RecordedSinceUtc);
            var edit = new SegmentEditPage(null!, null!, segments, null!, links, log, new WithRuleTypes(services)) { SegmentId = saved.SegmentID };
            var since = new List<DateTime?>();
            foreach (bool enabled in new[] { true, false, true })
            {
                Assert.IsType<NavigateResponse>(await Process(edit, new SegmentEditModel { DisplayName = "Members", Enabled = enabled, Conditions = member }, []));
                since.Add(segments.Get().Single().RecordedSinceUtc);
            }

            Assert.NotNull(since[0]);
            Assert.Equal([since[0], since[0]], since.Skip(1));

            // With the most segments enabled, another one saves only disabled.
            for (int i = 1; i < SegmentInfo.MaxEnabled; i++)
            {
                segments.Set(new SegmentInfo { DisplayName = $"Filler {i}", Conditions = member, Enabled = true });
            }

            var tooMany = (ICommandResponse<FormSubmissionResult>)await Process(create, new SegmentEditModel { DisplayName = "One more", Enabled = true, Conditions = member }, []);
            Assert.Equal((FormSubmissionStatus.ValidationFailure, SegmentEditPageBase.TooManyEnabledMessage), (tooMany.Result.Status, Messages(tooMany)));
            Assert.IsType<NavigateResponse>(await Process(create, new SegmentEditModel { DisplayName = "One more", Enabled = false, Conditions = member }, []));
            // An enabled segment can still be saved enabled.
            Assert.IsType<NavigateResponse>(await Process(edit, new SegmentEditModel { DisplayName = "Members 2", Enabled = true, Conditions = member }, []));
            Assert.Equal(SegmentInfo.MaxEnabled, Scalar("SELECT COUNT(*) FROM LuceneSuite_Segment WHERE Enabled = 1"));
        }
        finally
        {
            Execute("DELETE FROM LuceneSuite_Segment");
        }
    }

    // Bug: Kentico stores the first-enabled time in server-local time, and a place that reads the stored value as UTC shows the day before on a
    // server west of UTC (the listing showed 2026-11-19 for a segment recorded since 2026-11-20 00:00 UTC).
    [DatabaseFact]
    public void Segment_RecordedSince_ReadsAndShowsAsTheUtcDay_WhateverTheServerZone()
    {
        var segments = Install().GetRequiredService<IInfoProvider<SegmentInfo>>();
        var since = new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc);
        Execute("DELETE FROM LuceneSuite_Segment");
        try
        {
            segments.Set(new SegmentInfo { DisplayName = "Members", Conditions = "", Enabled = true, RecordedSinceUtc = since });

            // The listing's formatter gets the column as stored, in this server's zone.
            var stored = DateTime.Parse(Strings("SELECT CONVERT(nvarchar(30), RecordedSinceUtc, 126) FROM LuceneSuite_Segment").Single(), CultureInfo.InvariantCulture);
            Assert.Equal(TimeZoneInfo.ConvertTimeFromUtc(since, TimeZoneInfo.Local), stored);
            Assert.Equal("2026-11-20", SegmentListingPage.RecordedSince(stored));
            Assert.Equal(since, segments.Get().Single().RecordedSinceUtc);
            Assert.Equal("2026-11-20", Assert.Single(SearchReportsPage.SegmentChoices(segments)).RecordedSince);

            // A server five hours west of UTC stores 19:00 the day before; the listing still shows the UTC day.
            var west = TimeZoneInfo.CreateCustomTimeZone("Test-West", TimeSpan.FromHours(-5), "Test-West", "Test-West");
            Assert.Equal("2026-11-20", SegmentListingPage.RecordedSince(new DateTime(2026, 11, 19, 19, 0, 0), west));
        }
        finally
        {
            Execute("DELETE FROM LuceneSuite_Segment");
        }
    }

    // Bug: editors enabling segments at the same moment each count 19 others and all save, so more than 20 segments are enabled.
    [DatabaseFact]
    public async Task Segment_ConcurrentEnablesOfThe20th_SaveOnlyOne()
    {
        var services = Install();
        var segments = services.GetRequiredService<IInfoProvider<SegmentInfo>>();
        var links = services.GetRequiredService<IPageLinkGenerator>();
        var log = services.GetRequiredService<CMS.Core.IEventLogService>();
        const string member = """{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.SignedInMember"}]}]}""";
        Execute("DELETE FROM LuceneSuite_Segment");
        try
        {
            for (int i = 1; i < SegmentInfo.MaxEnabled; i++)
            {
                segments.Set(new SegmentInfo { DisplayName = $"Filler {i}", Conditions = member, Enabled = true });
            }

            // Each save on its own thread, so each runs its own transaction on its own connection.
            var saves = Enumerable.Range(0, 6).Select(n => Task.Run(() =>
                Process(new SegmentCreatePage(null!, null!, segments, null!, links, log, new WithRuleTypes(services)), new SegmentEditModel { DisplayName = $"Racer {n}", Enabled = true, Conditions = member }, [])));
            var responses = await Task.WhenAll(saves);

            Assert.Single(responses, response => response is NavigateResponse);
            Assert.Equal(SegmentInfo.MaxEnabled, Scalar("SELECT COUNT(*) FROM LuceneSuite_Segment WHERE Enabled = 1"));
        }
        finally
        {
            Execute("DELETE FROM LuceneSuite_Segment");
        }
    }

    private static Task<ICommandResponse> SaveRule(RuleEditPage page, int ruleId, string name, string? token)
    {
        var model = RuleEditMapping.FromRule(StoredRule.From(Stored(KenticoServices.Value.GetRequiredService<IInfoProvider<RuleInfo>>(), ruleId)));
        model.DisplayName = name;
        model.LoadedVersion = token;
        ICollection<IFormItem> items =
        [
            new FormCategory { Title = "General", Order = 1 },
            Named(new PublishStatusFormComponent(), nameof(RuleEditModel.Status), null),
            new FormCategory { Title = "Custom data", Order = 30 },
            Named(new RuleHiddenFormComponent(), nameof(RuleEditModel.LoadedVersion), token),
        ];
        return Process(page, model, items);
    }

    private static Task<ICommandResponse> SaveSynonym(SynonymEditPage page, string terms, string? token)
    {
        var model = new SynonymEditModel { Kind = SynonymSerializer.TwoWay, Terms = terms, LoadedVersion = token };
        return Process(page, model, [Named(new RuleHiddenFormComponent(), nameof(SynonymEditModel.LoadedVersion), token)]);
    }

    // ProcessFormData is what Kentico's Submit calls after binding the client's values into the model and the items.
    private static Task<ICommandResponse> Process(object page, object model, ICollection<IFormItem> items) =>
        (Task<ICommandResponse>)page.GetType().BaseType!.GetMethod("ProcessFormData", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [model, items])!;

    // Kentico names components while building the form (IFormComponent.SetName is internal).
    private static IFormComponent Named(IFormComponent component, string name, string? value)
    {
        typeof(IFormComponent).GetMethod("SetName", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, [name]);
        component.SetObjectValue(value);
        return component;
    }

    private static string Messages(ICommandResponse response) => string.Join(" ", response.Messages.Select(message => message.Message));

    private static string? Token(IEnumerable<IFormItemClientProperties> items) =>
        items.OfType<FormComponentClientProperties<string>>().Single(item => item.Name == nameof(RuleEditModel.LoadedVersion)).Value;

    private static RuleInfo Stored(IInfoProvider<RuleInfo> rules, int id) => rules.Get().WhereEquals(nameof(RuleInfo.RuleID), id).First();

    private static SynonymInfo Stored(IInfoProvider<SynonymInfo> synonyms, int id) => synonyms.Get().WhereEquals(nameof(SynonymInfo.SynonymID), id).First();

    private static IServiceProvider Install()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        return services;
    }

    private static void Cleanup() =>
        Execute($"DELETE FROM LuceneSuite_Rule WHERE IndexName = '{Index}'; DELETE FROM LuceneSuite_Synonym WHERE IndexName = '{Index}'");

    /// <summary>
    /// Kentico's services plus the rule types of this test assembly and the name check over Kentico's contact groups and member roles, which the tests'
    /// Kentico host does not register.
    /// </summary>
    private sealed class WithRuleTypes(IServiceProvider services) : IServiceProvider
    {
        private static readonly RuleTypeRegistry Registry = new([typeof(RulePropertiesSample).Assembly, typeof(RuleTypeRegistry).Assembly]);

        private readonly RuleNames names = new(
            services.GetRequiredService<IInfoProvider<ContactGroupInfo>>(), services.GetRequiredService<IInfoProvider<MemberRoleInfo>>(), new CustomerDataPlatformGuard(false));

        public object? GetService(Type serviceType) =>
            serviceType == typeof(RuleTypeRegistry) ? Registry : serviceType == typeof(RuleNames) ? names : services.GetService(serviceType);
    }

    private sealed class OneIndex : ILuceneIndexManager
    {
        public LuceneIndex? GetIndex(int identifier)
        {
            if (identifier != IndexId)
            {
                return null;
            }

            // LuceneIndex has only an internal constructor; the pages read nothing but the name.
            var index = (LuceneIndex)RuntimeHelpers.GetUninitializedObject(typeof(LuceneIndex));
            typeof(LuceneIndex).GetField("<IndexName>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(index, Index);
            return index;
        }

        public LuceneIndex? GetIndex(string indexName) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }
}
