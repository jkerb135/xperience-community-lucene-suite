using System.Reflection;
using System.Text.Json;

using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;

using Lucene.Net.Search;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Admin.IndexSettings;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Search;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Drives the index settings page's load and save paths against the database, as an open form does.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class IndexSettingsEditDatabaseTests
{
    private const string Index = "indexsettings-edit-test";

    [DatabaseFact]
    public async Task FirstSave_CreatesTheRow_ASecondSaveUpdatesIt_AndTheNextReadSeesIt()
    {
        var (rows, links) = Install();
        var provider = new IndexSettingsProvider(rows, KenticoServices.Value.GetRequiredService<IProgressiveCache>(), Options.Create(AppsettingsOptions()), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        Cleanup();
        try
        {
            SettingsAssert.Same(EffectiveIndexSettings.Defaults(AppsettingsOptions(), Index), provider.Get(Index));

            var page = Page(rows, links, Fields());
            var opened = LoadedModel(page);
            Assert.Equal((string.Empty, string.Empty, null), (opened.FieldWeights, opened.LoadedVersion, opened.SynonymWeight));

            var created = Assert.IsType<NavigateResponse>(await Save(page, new IndexSettingsEditModel { FieldWeights = """{"Summary":5,"Title":1}""", SynonymWeight = 0.25m, LoadedVersion = opened.LoadedVersion }));
            Assert.Equal((SettingsPath(links), true, "Index settings saved."), (created.NavigationUrl, created.RefetchAll, Messages(created)));

            var row = Assert.Single(Rows(rows));
            Assert.Equal(("""{"Summary":5,"Title":1}""", 0.25, (int?)null), (row.FieldWeights, row.SynonymWeight, row.FacetValuesPerDimension));
            Assert.NotEqual(Guid.Empty, row.IndexSettingsGuid);
            Assert.Equal([new("Summary", 5f), new("Title", 1f)], provider.Get(Index).FieldWeights);

            var reopened = LoadedModel(Page(rows, links, Fields()));
            Assert.Equal(("""{"Summary":5,"Title":1}""", 0.25m), (reopened.FieldWeights, reopened.SynonymWeight));
            Assert.IsType<NavigateResponse>(await Save(Page(rows, links, Fields()), new IndexSettingsEditModel { FieldWeights = string.Empty, FacetValuesPerDimension = 7, LoadedVersion = reopened.LoadedVersion }));

            var updated = Assert.Single(Rows(rows));
            Assert.Equal((row.IndexSettingsID, null, null, (int?)7), (updated.IndexSettingsID, updated.FieldWeights, updated.SynonymWeight, updated.FacetValuesPerDimension));
            SettingsAssert.Same(EffectiveIndexSettings.Defaults(AppsettingsOptions(), Index) with { FacetValuesPerDimension = 7 }, provider.Get(Index));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task OutOfRangeValuesAndUnknownFields_AreRefusedUnderTheirField_AndWriteNothing()
    {
        var (rows, links) = Install();
        Cleanup();
        try
        {
            string tooMany = "{" + string.Join(",", Enumerable.Range(1, 51).Select(i => $"\"Title{i}\":1")) + "}";
            var cases = new (IndexSettingsEditModel Model, string Field, string Expected)[]
            {
                (new() { SynonymWeight = 1.5m }, nameof(IndexSettingsEditModel.SynonymWeight), "Must be greater than 0 and at most 1."),
                (new() { FacetValuesPerDimension = 0 }, nameof(IndexSettingsEditModel.FacetValuesPerDimension), "Must be between 1 and 100."),
                (new() { FieldWeights = tooMany }, nameof(IndexSettingsEditModel.FieldWeights), "Between 1 and 50 fields."),
                (new() { FieldWeights = """{"Title":0}""" }, nameof(IndexSettingsEditModel.FieldWeights), "Row 1 (Title): Weight must be a number greater than 0 and at most 100."),
                (new() { FieldWeights = """{"Title":101}""" }, nameof(IndexSettingsEditModel.FieldWeights), "Row 1 (Title): Weight must be a number greater than 0 and at most 100."),
                (new() { FieldWeights = """{"Title":1,"Body":1}""" }, nameof(IndexSettingsEditModel.FieldWeights), "Row 2 (Body): Body is not a field of this index."),
            };

            foreach (var (model, field, expected) in cases)
            {
                var items = Items(model);
                var refused = (ICommandResponse<FormSubmissionResult>)await Process(Page(rows, links, Fields()), model, items);

                Assert.Equal((FormSubmissionStatus.ValidationFailure, IndexSettingsEditPage.InvalidMessage), (refused.Result.Status, Messages(refused)));
                Assert.Contains(expected, string.Join(" ", ServerErrors(items, field)), StringComparison.Ordinal);
                Assert.Empty(Rows(rows));
            }
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task AnIndexWithoutFields_RefusesAChangedList_ButSavesAnUnchangedListWithNewNumbers()
    {
        var (rows, links) = Install();
        Cleanup();
        try
        {
            rows.Set(new IndexSettingsInfo { IndexName = Index, IndexSettingsGuid = Guid.NewGuid(), FieldWeights = """{"Title":2,"Gone":1}""" });

            foreach (var searcher in new[] { TestIndexes.Searcher(), null })
            {
                var page = Page(rows, links, searcher);
                var loaded = LoadedModel(page);
                var items = Items(loaded);
                var changed = (ICommandResponse<FormSubmissionResult>)await Process(page, new IndexSettingsEditModel { FieldWeights = """{"Title":3}""", LoadedVersion = loaded.LoadedVersion }, items);

                Assert.Equal(FormSubmissionStatus.ValidationFailure, changed.Result.Status);
                Assert.Equal([IndexSettingsEditMapping.RebuildMessage], ServerErrors(items, nameof(IndexSettingsEditModel.FieldWeights)));
                Assert.Equal("""{"Title":2,"Gone":1}""", Assert.Single(Rows(rows)).FieldWeights);
            }

            // The field list as loaded (it names a field the index no longer has) plus number changes still saves while the index is unreadable.
            var unreadable = Page(rows, links, null);
            var form = LoadedModel(unreadable);
            Assert.IsType<NavigateResponse>(await Save(unreadable, new IndexSettingsEditModel { FieldWeights = form.FieldWeights, SuggestionMaxResults = 4, LoadedVersion = form.LoadedVersion }));
            Assert.Equal(("""{"Title":2,"Gone":1}""", (int?)4), (Assert.Single(Rows(rows)).FieldWeights, Rows(rows)[0].SuggestionMaxResults));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task ASaveOverSomeoneElsesChange_IsRefused_AndWritesNothing()
    {
        var (rows, links) = Install();
        Cleanup();
        try
        {
            rows.Set(new IndexSettingsInfo { IndexName = Index, IndexSettingsGuid = Guid.NewGuid(), SynonymWeight = 0.5 });
            var stale = LoadedModel(Page(rows, links, Fields())).LoadedVersion;
            Execute($"UPDATE LuceneSuite_IndexSettings SET LastModified = DATEADD(second, 1, LastModified) WHERE IndexName = '{Index}'");

            var refused = (ICommandResponse<FormSubmissionResult>)await Save(Page(rows, links, Fields()), new IndexSettingsEditModel { SynonymWeight = 0.9m, LoadedVersion = stale });

            Assert.Equal((FormSubmissionStatus.ValidationFailure, IndexSettingsEditPage.ConcurrencyMessage), (refused.Result.Status, Messages(refused)));
            Assert.Equal(0.5, Assert.Single(Rows(rows)).SynonymWeight);

            // A form opened before the index had any row is stale once someone saved the first one.
            Cleanup();
            string? empty = LoadedModel(Page(rows, links, Fields())).LoadedVersion;
            rows.Set(new IndexSettingsInfo { IndexName = Index, IndexSettingsGuid = Guid.NewGuid(), SynonymWeight = 0.5 });
            var late = (ICommandResponse<FormSubmissionResult>)await Save(Page(rows, links, Fields()), new IndexSettingsEditModel { SynonymWeight = 0.9m, LoadedVersion = empty });
            Assert.Equal(IndexSettingsEditPage.ConcurrencyMessage, Messages(late));
            Assert.Equal(0.5, Assert.Single(Rows(rows)).SynonymWeight);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task Reset_ClearsEveryStoredSetting_AndSearchUsesTheSiteDefaults_ButNotOverSomeoneElsesSave()
    {
        var (rows, links) = Install();
        var provider = new IndexSettingsProvider(rows, KenticoServices.Value.GetRequiredService<IProgressiveCache>(), Options.Create(AppsettingsOptions()), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        Cleanup();
        try
        {
            var full = new StoredIndexSettings("""{"Summary":5}""", 0.5, 4, 25.5, 15, 5, 3, 0, true, 5, 9, 0.25, null);
            var row = new IndexSettingsInfo { IndexName = Index, IndexSettingsGuid = Guid.NewGuid() };
            full.CopyTo(row);
            rows.Set(row);
            string? stale = LoadedModel(Page(rows, links, Fields())).LoadedVersion;
            Execute($"UPDATE LuceneSuite_IndexSettings SET LastModified = DATEADD(second, 1, LastModified) WHERE IndexName = '{Index}'");

            var refused = await Reset(Page(rows, links, Fields()), stale);

            Assert.IsNotType<NavigateResponse>(refused);
            Assert.Equal(IndexSettingsEditPage.ConcurrencyMessage, Messages(refused));
            Assert.Equal(full, StoredIndexSettings.From(Assert.Single(Rows(rows))) with { LastModified = null });

            // Read before the reset, so the cached settings must be cleared too.
            Assert.Equal(5, provider.Get(Index).SuggestionMaxResults);
            var reset = Assert.IsType<NavigateResponse>(await Reset(Page(rows, links, Fields()), LoadedModel(Page(rows, links, Fields())).LoadedVersion));

            Assert.Equal((SettingsPath(links), true), (reset.NavigationUrl, reset.RefetchAll));
            Assert.Equal(StoredIndexSettings.None, StoredIndexSettings.From(Assert.Single(Rows(rows))) with { LastModified = null });
            SettingsAssert.Same(EffectiveIndexSettings.Defaults(AppsettingsOptions(), Index), provider.Get(Index));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task TwoFirstSavesAtTheSameMoment_LeaveOneRow_AndTheSecondGetsTheConcurrencyMessage()
    {
        var (rows, links) = Install();
        Cleanup();
        try
        {
            // The competing insert lands after the page's read and before its own insert, as when two users save at once.
            var racing = RacingProvider.Wrap(rows, () => Execute(
                $"""
                INSERT INTO LuceneSuite_IndexSettings (IndexSettingsGuid, IndexName, SynonymWeight, LastModified)
                VALUES (NEWID(), '{Index}', 0.5, SYSUTCDATETIME())
                """));
            var page = Page(racing, links, Fields());
            string? version = LoadedModel(page).LoadedVersion;

            var refused = (ICommandResponse<FormSubmissionResult>)await Save(page, new IndexSettingsEditModel { SynonymWeight = 0.9m, LoadedVersion = version });

            Assert.Equal((FormSubmissionStatus.ValidationFailure, IndexSettingsEditPage.ConcurrencyMessage), (refused.Result.Status, Messages(refused)));
            Assert.Equal(0.5, Assert.Single(Rows(rows)).SynonymWeight);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task OneEventLogEntryPerSave_NoneForARefusedSave()
    {
        // Its own index: event-log writes queued by the other tests of this class may land after start.
        const string index = "indexsettings-edit-eventlog";
        var (rows, links) = Install();
        int start = Scalar("SELECT ISNULL(MAX(EventID), 0) FROM CMS_EventLog");
        Cleanup(index);
        try
        {
            var opened = LoadedModel(Page(rows, links, Fields(), index: index));
            await Save(Page(rows, links, Fields(), index: index), new IndexSettingsEditModel { SynonymWeight = 2m, LoadedVersion = opened.LoadedVersion });
            await Save(Page(rows, links, Fields(), index: index), new IndexSettingsEditModel { SynonymWeight = 0.5m, LoadedVersion = "stale" });
            Assert.Equal(0, EntryCount(start, wait: false, index));

            await Save(Page(rows, links, Fields(), index: index), new IndexSettingsEditModel { SynonymWeight = 0.5m, LoadedVersion = opened.LoadedVersion });
            Assert.Equal(1, EntryCount(start, wait: true, index));

            var reopened = LoadedModel(Page(rows, links, Fields(), index: index));
            await Save(Page(rows, links, Fields(), index: index), new IndexSettingsEditModel { SynonymWeight = 0.75m, LoadedVersion = reopened.LoadedVersion });
            for (int attempt = 0; attempt < 50 && EntryCount(start, wait: false, index) < 2; attempt++)
            {
                Thread.Sleep(100);
            }

            Assert.Equal(2, EntryCount(start, wait: false, index));
        }
        finally
        {
            Cleanup(index);
            Execute($"DELETE FROM CMS_EventLog WHERE Source = '{SuiteChangeLog.Source}' AND EventID > {start} AND EventDescription LIKE '%''{index}''%'");
        }
    }

    [DatabaseFact]
    public async Task DidYouMeanBelow_SavesZeroForThisIndexOnly_Reopens_AndClearsBackToTheSiteDefault()
    {
        var (rows, links) = Install();
        var provider = new IndexSettingsProvider(rows, KenticoServices.Value.GetRequiredService<IProgressiveCache>(), Options.Create(AppsettingsOptions()), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        Cleanup();
        try
        {
            var opened = LoadedModel(Page(rows, links, Fields()));
            Assert.Null(opened.SuggestionDidYouMeanBelow);

            Assert.IsType<NavigateResponse>(await Save(Page(rows, links, Fields()), new IndexSettingsEditModel { SuggestionDidYouMeanBelow = 0, LoadedVersion = opened.LoadedVersion }));

            Assert.Equal((int?)0, Assert.Single(Rows(rows)).SuggestionDidYouMeanBelow);
            Assert.Equal((0, 1), (provider.Get(Index).SuggestionDidYouMeanBelow, provider.Get("indexsettings-edit-other").SuggestionDidYouMeanBelow));

            var reopened = LoadedModel(Page(rows, links, Fields()));
            Assert.Equal((int?)0, reopened.SuggestionDidYouMeanBelow);

            Assert.IsType<NavigateResponse>(await Save(Page(rows, links, Fields()), new IndexSettingsEditModel { LoadedVersion = reopened.LoadedVersion }));

            Assert.Null(Assert.Single(Rows(rows)).SuggestionDidYouMeanBelow);
            Assert.Equal(1, provider.Get(Index).SuggestionDidYouMeanBelow);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task TypoSettings_SaveForThisIndexOnly_Reopen_AndClearBackToTheSiteDefaults()
    {
        var (rows, links) = Install();
        var provider = new IndexSettingsProvider(rows, KenticoServices.Value.GetRequiredService<IProgressiveCache>(), Options.Create(AppsettingsOptions()), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        Cleanup();
        try
        {
            var opened = LoadedModel(Page(rows, links, Fields()));
            Assert.Equal(("default", (int?)null, (int?)null, (decimal?)null), (opened.TypoEnabled, opened.TypoMinWordLength, opened.TypoTwoEditMinLength, opened.TypoWeight));

            Assert.IsType<NavigateResponse>(await Save(Page(rows, links, Fields()), new IndexSettingsEditModel { TypoEnabled = "on", TypoMinWordLength = 5, TypoTwoEditMinLength = 9, LoadedVersion = opened.LoadedVersion }));

            var row = Assert.Single(Rows(rows));
            Assert.Equal(((bool?)true, (int?)5, (int?)9, (double?)null), (row.TypoEnabled, row.TypoMinWordLength, row.TypoTwoEditMinLength, row.TypoWeight));
            Assert.Equal(new TypoSettings(true, 5, 9, 0.5, 50), provider.Get(Index).Typos);
            Assert.Equal(new TypoSettings(false, 4, 8, 0.5, 50), provider.Get("indexsettings-edit-other").Typos);

            var reopened = LoadedModel(Page(rows, links, Fields()));
            Assert.Equal(("on", (int?)5, (int?)9, (decimal?)null), (reopened.TypoEnabled, reopened.TypoMinWordLength, reopened.TypoTwoEditMinLength, reopened.TypoWeight));

            Assert.IsType<NavigateResponse>(await Save(Page(rows, links, Fields()), new IndexSettingsEditModel { TypoEnabled = "default", LoadedVersion = reopened.LoadedVersion }));

            var cleared = Assert.Single(Rows(rows));
            Assert.Equal(((bool?)null, (int?)null, (int?)null, (double?)null), (cleared.TypoEnabled, cleared.TypoMinWordLength, cleared.TypoTwoEditMinLength, cleared.TypoWeight));
            SettingsAssert.Same(EffectiveIndexSettings.Defaults(AppsettingsOptions(), Index), provider.Get(Index));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: the checkbox does not save, does not reopen checked, leaves searches off, or unchecking leaves the feature on.
    [DatabaseFact]
    public async Task NaturalLanguageFilters_SaveForThisIndexOnly_Reopen_AndUncheckBackToOff()
    {
        var (rows, links) = Install();
        var provider = new IndexSettingsProvider(rows, KenticoServices.Value.GetRequiredService<IProgressiveCache>(), Options.Create(AppsettingsOptions()), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        Cleanup();
        try
        {
            var opened = LoadedModel(Page(rows, links, Fields()));
            Assert.False(opened.NaturalLanguageFilters);

            Assert.IsType<NavigateResponse>(await Save(Page(rows, links, Fields()), new IndexSettingsEditModel { NaturalLanguageFilters = true, LoadedVersion = opened.LoadedVersion }));

            Assert.True(Assert.Single(Rows(rows)).NaturalLanguageFilters);
            Assert.True(provider.Get(Index).NaturalLanguageFilters);
            Assert.False(provider.Get("indexsettings-edit-other").NaturalLanguageFilters);
            var reopened = LoadedModel(Page(rows, links, Fields()));
            Assert.True(reopened.NaturalLanguageFilters);

            Assert.IsType<NavigateResponse>(await Save(Page(rows, links, Fields()), new IndexSettingsEditModel { LoadedVersion = reopened.LoadedVersion }));

            Assert.Null(Assert.Single(Rows(rows)).NaturalLanguageFilters);
            Assert.False(provider.Get(Index).NaturalLanguageFilters);
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: the AI review checkbox does not save, does not reopen checked, leaves the review off, or unchecking leaves it on.
    [DatabaseFact]
    public async Task AiReview_SaveForThisIndexOnly_Reopen_AndUncheckBackToOff()
    {
        var (rows, links) = Install();
        var provider = new IndexSettingsProvider(rows, KenticoServices.Value.GetRequiredService<IProgressiveCache>(), Options.Create(AppsettingsOptions()), TimeProvider.System, NullLogger<IndexSettingsProvider>.Instance);
        Cleanup();
        try
        {
            var opened = LoadedModel(Page(rows, links, Fields()));
            Assert.False(opened.AiReview);

            Assert.IsType<NavigateResponse>(await Save(Page(rows, links, Fields()), new IndexSettingsEditModel { AiReview = true, LoadedVersion = opened.LoadedVersion }));

            var row = Assert.Single(Rows(rows));
            Assert.True(row.AiReview);
            Assert.Null(row.NaturalLanguageFilters);
            Assert.True(provider.Get(Index).AiReview);
            Assert.False(provider.Get("indexsettings-edit-other").AiReview);
            var reopened = LoadedModel(Page(rows, links, Fields()));
            Assert.True(reopened.AiReview);

            Assert.IsType<NavigateResponse>(await Save(Page(rows, links, Fields()), new IndexSettingsEditModel { LoadedVersion = reopened.LoadedVersion }));

            Assert.Null(Assert.Single(Rows(rows)).AiReview);
            Assert.False(provider.Get(Index).AiReview);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task InvalidTypoValues_AreRefusedUnderTheirField_AndWriteNothing()
    {
        var (rows, links) = Install();
        Cleanup();
        try
        {
            rows.Set(new IndexSettingsInfo { IndexName = Index, IndexSettingsGuid = Guid.NewGuid(), SynonymWeight = 0.5, TypoEnabled = false });
            var cases = new (IndexSettingsEditModel Model, string Field, string Expected)[]
            {
                (new() { TypoMinWordLength = 2 }, nameof(IndexSettingsEditModel.TypoMinWordLength), "Must be between 3 and 20."),
                (new() { TypoMinWordLength = 10 }, nameof(IndexSettingsEditModel.TypoMinWordLength), "Must be at most \"Words this long get two typos\" (site default 8)."),
                (new() { TypoTwoEditMinLength = 3 }, nameof(IndexSettingsEditModel.TypoTwoEditMinLength), "Must be between 4 and 30."),
                (new() { TypoMinWordLength = 6, TypoTwoEditMinLength = 5 }, nameof(IndexSettingsEditModel.TypoTwoEditMinLength), "Must be between 6 and 30."),
                (new() { TypoWeight = 0m }, nameof(IndexSettingsEditModel.TypoWeight), "Must be greater than 0 and at most 1."),
                (new() { TypoEnabled = "maybe" }, nameof(IndexSettingsEditModel.TypoEnabled), IndexSettingsEditMapping.TypoEnabledMessage),
            };

            foreach (var (model, field, expected) in cases)
            {
                var before = Assert.Single(Rows(rows));
                model.SynonymWeight = 0.9m;
                model.LoadedVersion = LoadedModel(Page(rows, links, Fields())).LoadedVersion;
                var items = Items(model);
                var refused = (ICommandResponse<FormSubmissionResult>)await Process(Page(rows, links, Fields()), model, items);

                Assert.Equal((FormSubmissionStatus.ValidationFailure, IndexSettingsEditPage.InvalidMessage), (refused.Result.Status, Messages(refused)));
                Assert.Contains(expected, string.Join(" ", ServerErrors(items, field)), StringComparison.Ordinal);
                var after = Assert.Single(Rows(rows));
                Assert.Equal((before.LastModified, 0.5, (bool?)false, (int?)null), (after.LastModified, after.SynonymWeight, after.TypoEnabled, after.TypoMinWordLength));
            }
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: the ranking method is dropped or overwrites the other settings, an unregistered method is stored, or standard is stored as text.
    [DatabaseFact]
    public async Task RankingMethod_SavesARegisteredMethod_KeepsTheOtherSettings_RefusesAnUnregisteredOne_AndStandardClearsIt()
    {
        var (rows, links) = Install();
        Cleanup();
        try
        {
            rows.Set(new IndexSettingsInfo { IndexName = Index, IndexSettingsGuid = Guid.NewGuid(), SynonymWeight = 0.5, TypoEnabled = true });
            var form = LoadedModel(Page(rows, links, Fields()));
            form.RankingMethod = "Tests.Summary";

            Assert.IsType<NavigateResponse>(await Save(Page(rows, links, Fields()), form));
            var row = Assert.Single(Rows(rows));
            Assert.Equal(("Tests.Summary", (double?)0.5, (bool?)true), (row.RankingMethod, row.SynonymWeight, row.TypoEnabled));

            var reopened = LoadedModel(Page(rows, links, Fields()));
            Assert.Equal("Tests.Summary", reopened.RankingMethod);
            reopened.RankingMethod = "Gone.Method";
            var items = Items(reopened);
            var refused = (ICommandResponse<FormSubmissionResult>)await Process(Page(rows, links, Fields()), reopened, items);
            Assert.Equal(FormSubmissionStatus.ValidationFailure, refused.Result.Status);
            Assert.Contains("Gone.Method", string.Join(" ", ServerErrors(items, nameof(IndexSettingsEditModel.RankingMethod))), StringComparison.Ordinal);
            Assert.Equal("Tests.Summary", Assert.Single(Rows(rows)).RankingMethod);

            reopened.RankingMethod = string.Empty;
            Assert.IsType<NavigateResponse>(await Save(Page(rows, links, Fields()), reopened));
            Assert.Null(Assert.Single(Rows(rows)).RankingMethod);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task SavingOtherSettings_KeepsTheTypoValuesAsLoaded()
    {
        var (rows, links) = Install();
        Cleanup();
        try
        {
            rows.Set(new IndexSettingsInfo { IndexName = Index, IndexSettingsGuid = Guid.NewGuid(), TypoEnabled = true, TypoMinWordLength = 5, TypoTwoEditMinLength = 9, TypoWeight = 0.25 });
            var form = LoadedModel(Page(rows, links, Fields()));
            form.FacetValuesPerDimension = 7;

            Assert.IsType<NavigateResponse>(await Save(Page(rows, links, Fields()), form));

            var row = Assert.Single(Rows(rows));
            Assert.Equal(((int?)7, (bool?)true, (int?)5, (int?)9, (double?)0.25), (row.FacetValuesPerDimension, row.TypoEnabled, row.TypoMinWordLength, row.TypoTwoEditMinLength, row.TypoWeight));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task TypoToleranceOn_ThenBackToSiteDefault_WritesAnEventLogEntryEachTime()
    {
        // Its own index: event-log writes queued by the other tests of this class may land after start.
        const string index = "indexsettings-edit-typolog";
        var (rows, links) = Install();
        int start = Scalar("SELECT ISNULL(MAX(EventID), 0) FROM CMS_EventLog");
        Cleanup(index);
        try
        {
            var opened = LoadedModel(Page(rows, links, Fields(), index: index));
            await Save(Page(rows, links, Fields(), index: index), new IndexSettingsEditModel { TypoEnabled = "on", LoadedVersion = opened.LoadedVersion });
            Assert.Equal(1, EntryCount(start, wait: true, index));

            var reopened = LoadedModel(Page(rows, links, Fields(), index: index));
            await Save(Page(rows, links, Fields(), index: index), new IndexSettingsEditModel { TypoEnabled = "default", LoadedVersion = reopened.LoadedVersion });
            for (int attempt = 0; attempt < 50 && EntryCount(start, wait: false, index) < 2; attempt++)
            {
                Thread.Sleep(100);
            }

            // The entry lists the saved values: the switch while it is on, and no longer once it is back to the site default.
            var descriptions = Descriptions(start, index);
            Assert.Equal(2, descriptions.Count);
            Assert.EndsWith("typo tolerance on", descriptions[0], StringComparison.Ordinal);
            Assert.EndsWith("all defaults", descriptions[1], StringComparison.Ordinal);
        }
        finally
        {
            Cleanup(index);
            Execute($"DELETE FROM CMS_EventLog WHERE Source = '{SuiteChangeLog.Source}' AND EventID > {start} AND EventDescription LIKE '%''{index}''%'");
        }
    }

    [DatabaseFact]
    public void EveryTypoLengthPairTheEditorAccepts_IsReadBackUnchanged()
    {
        _ = KenticoServices.Value;
        int?[] lengths = [null, 2, 3, 4, 5, 7, 8, 9, 10, 12, 20, 21, 30, 31];
        var accepted = 0;
        foreach (var defaults in new[] { new SuiteTyposOptions(), new SuiteTyposOptions { MinWordLength = 6, TwoEditMinLength = 12 } })
        {
            var options = AppsettingsOptions();
            options.Typos.MinWordLength = defaults.MinWordLength;
            options.Typos.TwoEditMinLength = defaults.TwoEditMinLength;
            foreach (int? min in lengths)
            {
                foreach (int? twoEdit in lengths)
                {
                    var model = new IndexSettingsEditModel { TypoMinWordLength = min, TypoTwoEditMinLength = twoEdit };
                    if (IndexSettingsEditMapping.Validate(model, StoredIndexSettings.None, new IndexFieldCatalogResult([], false), defaults).Count > 0)
                    {
                        continue;
                    }

                    accepted++;
                    var row = new IndexSettingsInfo { IndexName = Index };
                    IndexSettingsEditMapping.ToStored(model).CopyTo(row);
                    var (settings, invalid) = IndexSettingsProvider.Merge(row, options, Index);

                    Assert.True(invalid.Count == 0, $"min {min}, two-edit {twoEdit} (defaults {defaults.MinWordLength}/{defaults.TwoEditMinLength}): read back as invalid {string.Join(", ", invalid)}");
                    Assert.Equal((min ?? defaults.MinWordLength, twoEdit ?? defaults.TwoEditMinLength), (settings.Typos.MinWordLength, settings.Typos.TwoEditMinLength));
                }
            }
        }

        // Not vacuous: the grid holds accepted pairs with either field empty and with both set.
        Assert.True(accepted > 40, $"only {accepted} pairs were accepted");
    }

    [DatabaseFact]
    public async Task AnUnreadableIndex_StillOpensTheForm_LogsOneWarning_AndSavesTheNumbers()
    {
        var (rows, links) = Install();
        var logger = new RecordingLogger<IndexFieldCatalog>();
        Cleanup();
        try
        {
            var page = Page(rows, links, searcher: null, logger);
            var loaded = LoadedModel(page);

            Assert.IsType<NavigateResponse>(await Save(page, new IndexSettingsEditModel { SuggestionMinInputLength = 4, LoadedVersion = loaded.LoadedVersion }));
            Assert.Equal((int?)4, Assert.Single(Rows(rows)).SuggestionMinInputLength);
            Assert.Single(logger.Entries, entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
        }
        finally
        {
            Cleanup();
        }
    }

    private static IndexSettingsEditPage Page(IInfoProvider<IndexSettingsInfo> rows, IPageLinkGenerator links, IndexSearcher? searcher, Microsoft.Extensions.Logging.ILogger<IndexFieldCatalog>? logger = null, string index = Index)
    {
        var services = new ServiceCollection()
            .AddSingleton(new IndexFieldCatalog(new FakeLuceneSearch(searcher), logger ?? NullLogger<IndexFieldCatalog>.Instance))
            .AddSingleton(new RankingMethodRegistry([typeof(TestVariantSearchTests).Assembly, typeof(RankingMethodRegistry).Assembly]))
            .BuildServiceProvider();
        return new IndexSettingsEditPage(
            null!,
            null!,
            new SingleIndex(index),
            rows,
            null!,
            links,
            Options.Create(AppsettingsOptions()),
            services)
        { IndexIdentifier = SingleIndex.Id };
    }

    private static IndexSearcher Fields() => TestIndexes.Searcher(("Title", "espresso"), ("Summary", "beans"), ("Content", "grinder"));

    private static SuiteSearchOptions AppsettingsOptions()
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 2f, ["Content"] = 1f };
        return options;
    }

    private static Task<ICommandResponse> Save(IndexSettingsEditPage page, IndexSettingsEditModel model) => Process(page, model, Items(model));

    // What the Reset to site defaults button posts: the open form's values, with the version it loaded.
    private static Task<ICommandResponse> Reset(IndexSettingsEditPage page, string? loadedVersion) =>
        page.ResetToSiteDefaults(new FormSubmissionCommandArguments
        {
            Data = new() { [nameof(IndexSettingsEditModel.LoadedVersion)] = JsonSerializer.SerializeToElement(loadedVersion) },
        });

    // The components Kentico binds the posted values into; validation errors are attached to them.
    private static ICollection<IFormItem> Items(IndexSettingsEditModel model) =>
    [
        Named(new FieldWeightsFormComponent(), nameof(IndexSettingsEditModel.FieldWeights), model.FieldWeights),
        Named(new DecimalNumberInputComponent(Localization()), nameof(IndexSettingsEditModel.SynonymWeight), model.SynonymWeight),
        Named(new NumberInputComponent(Localization()), nameof(IndexSettingsEditModel.SynonymMaxExpansions), model.SynonymMaxExpansions),
        Named(new DecimalNumberInputComponent(Localization()), nameof(IndexSettingsEditModel.RuleMaxBoostFactor), model.RuleMaxBoostFactor),
        Named(new NumberInputComponent(Localization()), nameof(IndexSettingsEditModel.FacetValuesPerDimension), model.FacetValuesPerDimension),
        Named(new NumberInputComponent(Localization()), nameof(IndexSettingsEditModel.SuggestionMaxResults), model.SuggestionMaxResults),
        Named(new NumberInputComponent(Localization()), nameof(IndexSettingsEditModel.SuggestionMinInputLength), model.SuggestionMinInputLength),
        Named(new NumberInputComponent(Localization()), nameof(IndexSettingsEditModel.SuggestionDidYouMeanBelow), model.SuggestionDidYouMeanBelow),
        Named(new RadioGroupComponent(Localization()), nameof(IndexSettingsEditModel.TypoEnabled), model.TypoEnabled),
        Named(new NumberInputComponent(Localization()), nameof(IndexSettingsEditModel.TypoMinWordLength), model.TypoMinWordLength),
        Named(new NumberInputComponent(Localization()), nameof(IndexSettingsEditModel.TypoTwoEditMinLength), model.TypoTwoEditMinLength),
        Named(new DecimalNumberInputComponent(Localization()), nameof(IndexSettingsEditModel.TypoWeight), model.TypoWeight),
        Named(new RankingMethodFormComponent(), nameof(IndexSettingsEditModel.RankingMethod), model.RankingMethod),
        Named(new RuleHiddenFormComponent(), nameof(IndexSettingsEditModel.LoadedVersion), model.LoadedVersion),
    ];

    // The native number inputs take Kentico's localization service, as the form builder gives them at runtime.
    private static CMS.Core.ILocalizationService Localization() => KenticoServices.Value.GetRequiredService<CMS.Core.ILocalizationService>();

    // ProcessFormData is what Kentico's Submit calls after binding the client's values into the model and the items.
    private static Task<ICommandResponse> Process(IndexSettingsEditPage page, IndexSettingsEditModel model, ICollection<IFormItem> items) =>
        (Task<ICommandResponse>)typeof(IndexSettingsEditPage).GetMethod("ProcessFormData", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [model, items])!;

    // What the (re)loaded page binds into the form.
    private static IndexSettingsEditModel LoadedModel(IndexSettingsEditPage page) =>
        (IndexSettingsEditModel)typeof(IndexSettingsEditPage).GetProperty("Model", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.GetValue(page)!;

    // Kentico names components while building the form (IFormComponent.SetName is internal).
    private static IFormComponent Named(IFormComponent component, string name, object? value)
    {
        typeof(IFormComponent).GetMethod("SetName", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, [name]);
        component.SetObjectValue(value);
        return component;
    }

    private static string[] ServerErrors(ICollection<IFormItem> items, string field) =>
        [.. items.OfType<IFormComponent>().Single(item => item.Name == field).ValidationRules.OfType<ServerFailedValidationRule>().Select(rule => rule.Properties.ErrorMessage)];

    private static string Messages(ICommandResponse response) => string.Join(" ", response.Messages.Select(message => message.Message));

    private static string SettingsPath(IPageLinkGenerator links) =>
        links.GetPath<IndexSettingsEditPage>(new PageParameterValues { { typeof(SearchTuningSectionPage), SingleIndex.Id } });

    private static List<IndexSettingsInfo> Rows(IInfoProvider<IndexSettingsInfo> rows, string index = Index) =>
        rows.Get().WhereEquals(nameof(IndexSettingsInfo.IndexName), index).ToList();

    private static int EntryCount(int afterEventId, bool wait, string index = Index)
    {
        // The event log may write through a background queue.
        for (int attempt = 0; ; attempt++)
        {
            using var connection = Open();
            using var command = new SqlCommand(
                "SELECT COUNT(*) FROM CMS_EventLog WHERE Source = @source AND EventID > @start AND EventCode LIKE 'INDEX_SETTINGS_%' AND EventDescription LIKE @index",
                connection);
            command.Parameters.AddWithValue("@source", SuiteChangeLog.Source);
            command.Parameters.AddWithValue("@start", afterEventId);
            command.Parameters.AddWithValue("@index", $"%on index '{index}'%");
            int count = (int)command.ExecuteScalar()!;
            if (!wait || count > 0 || attempt == 50)
            {
                return count;
            }

            Thread.Sleep(100);
        }
    }

    private static List<string> Descriptions(int afterEventId, string index)
    {
        using var connection = Open();
        using var command = new SqlCommand(
            "SELECT EventDescription FROM CMS_EventLog WHERE Source = @source AND EventID > @start AND EventCode LIKE 'INDEX_SETTINGS_%' AND EventDescription LIKE @index ORDER BY EventID",
            connection);
        command.Parameters.AddWithValue("@source", SuiteChangeLog.Source);
        command.Parameters.AddWithValue("@start", afterEventId);
        command.Parameters.AddWithValue("@index", $"%on index '{index}'%");
        using var reader = command.ExecuteReader();
        var descriptions = new List<string>();
        while (reader.Read())
        {
            descriptions.Add(reader.GetString(0));
        }

        return descriptions;
    }

    private static (IInfoProvider<IndexSettingsInfo> Rows, IPageLinkGenerator Links) Install()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        return (services.GetRequiredService<IInfoProvider<IndexSettingsInfo>>(), services.GetRequiredService<IPageLinkGenerator>());
    }

    private static void Cleanup(string index = Index)
    {
        Execute($"DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = '{index}'");
        CacheHelper.TouchKey($"{IndexSettingsInfo.OBJECT_TYPE}|all");
    }

    /// <summary>Forwards every call to the real provider, running a hook just before the first Set: a competing write that wins the race.</summary>
    public class RacingProvider : DispatchProxy
    {
        private IInfoProvider<IndexSettingsInfo> inner = null!;
        private System.Action? beforeSet;

        public static IInfoProvider<IndexSettingsInfo> Wrap(IInfoProvider<IndexSettingsInfo> inner, System.Action beforeSet)
        {
            var proxy = Create<IInfoProvider<IndexSettingsInfo>, RacingProvider>();
            var racing = (RacingProvider)(object)proxy;
            racing.inner = inner;
            racing.beforeSet = beforeSet;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IInfoProvider<IndexSettingsInfo>.Set) && Interlocked.Exchange(ref beforeSet, null) is { } hook)
            {
                hook();
            }

            try
            {
                return targetMethod.Invoke(inner, args);
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }
    }
}
