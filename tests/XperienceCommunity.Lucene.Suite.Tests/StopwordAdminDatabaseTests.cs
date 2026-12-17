using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Analysis.De;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.Stopwords;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Stopwords;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Drives the stopword admin pages' save and delete paths against the database, as an open form does.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class StopwordAdminDatabaseTests
{
    private const string Index = "stopword-admin-test";
    private const string OtherIndex = "stopword-admin-other";
    private const int IndexId = 43;

    [DatabaseFact]
    public async Task Create_ThenEdit_StoresNormalizedWords_NavigatesToEdit_AndAStaleEditIsRefused()
    {
        var (sets, links) = Install();
        var provider = new StopwordProvider(sets, KenticoServices.Value.GetRequiredService<IProgressiveCache>(), Options.Create(new SuiteSearchOptions()), TimeProvider.System, NullLogger<StopwordProvider>.Instance);
        Cleanup();
        try
        {
            Assert.False(provider.GetStopwords(Index).Contains("buy"));

            var create = new StopwordSetCreatePage(null!, null!, new OneIndex(), sets, null!, links) { IndexIdentifier = IndexId };
            var created = Assert.IsType<NavigateResponse>(await Save(create, new StopwordSetEditModel { Name = " Shop words ", Words = """["Buy","cheap!"]""", Enabled = true }));

            var stored = Assert.Single(Rows(sets, Index));
            Assert.Equal((EditPath(links, stored.StopwordSetID), false, "Stopword set created."), (created.NavigationUrl, created.RefetchAll, Messages(created)));
            Assert.Equal(("Shop words", """["buy","cheap"]""", true), (stored.Name, stored.Words, stored.Enabled));

            // The save touched the cache dependency, so the next search sees the words.
            Assert.True(provider.GetStopwords(Index).Contains("buy"));

            var edit = new StopwordSetEditPage(null!, null!, new OneIndex(), sets, null!, links) { IndexIdentifier = IndexId, StopwordSetId = stored.StopwordSetID };
            string? token = LoadedModel(edit).LoadedVersion;
            var saved = Assert.IsType<NavigateResponse>(await Save(edit, new StopwordSetEditModel { Name = "Shop words", Words = """["buy","sale"]""", Enabled = false, LoadedVersion = token }));

            Assert.Equal((EditPath(links, stored.StopwordSetID), true, "Stopword set saved."), (saved.NavigationUrl, saved.RefetchAll, Messages(saved)));
            Assert.Equal(("""["buy","sale"]""", false), (Row(sets, stored.StopwordSetID).Words, Row(sets, stored.StopwordSetID).Enabled));
            Assert.False(provider.GetStopwords(Index).Contains("buy"));

            // Another editor saves: the open form's token is stale and nothing changes.
            string? stale = new StopwordSetEditPage(null!, null!, new OneIndex(), sets, null!, links) { IndexIdentifier = IndexId, StopwordSetId = stored.StopwordSetID } is var reloaded
                ? LoadedModel(reloaded).LoadedVersion
                : null;
            Execute($"UPDATE LuceneSuite_StopwordSet SET LastModified = DATEADD(second, 1, LastModified) WHERE StopwordSetID = {stored.StopwordSetID}");
            var refused = (ICommandResponse<FormSubmissionResult>)await Save(edit, new StopwordSetEditModel { Name = "Mine", Words = """["mine"]""", Enabled = true, LoadedVersion = stale });

            Assert.Equal((FormSubmissionStatus.ValidationFailure, StopwordSetEditPageBase.ConcurrencyMessage), (refused.Result.Status, Messages(refused)));
            Assert.Equal(("Shop words", """["buy","sale"]"""), (Row(sets, stored.StopwordSetID).Name, Row(sets, stored.StopwordSetID).Words));

            // Invalid words are refused at save too, whatever the client sent.
            string? fresh = LoadedModel(new StopwordSetEditPage(null!, null!, new OneIndex(), sets, null!, links) { IndexIdentifier = IndexId, StopwordSetId = stored.StopwordSetID }).LoadedVersion;
            var invalid = (ICommandResponse<FormSubmissionResult>)await Save(edit, new StopwordSetEditModel { Name = "Shop words", Words = """["buy now"]""", Enabled = true, LoadedVersion = fresh });
            Assert.Equal(FormSubmissionStatus.ValidationFailure, invalid.Result.Status);
            Assert.Contains("words[0]: One word only.", Messages(invalid), StringComparison.Ordinal);
            Assert.Equal("""["buy","sale"]""", Row(sets, stored.StopwordSetID).Words);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task ASetOfAnotherIndex_CannotBeOpenedSavedOrDeleted()
    {
        var (sets, links) = Install();
        Cleanup();
        try
        {
            var foreign = new StopwordSetInfo { IndexName = OtherIndex, Name = "Other", Words = """["matrix"]""", Enabled = true };
            sets.Set(foreign);

            var edit = new StopwordSetEditPage(null!, null!, new OneIndex(), sets, null!, links) { IndexIdentifier = IndexId, StopwordSetId = foreign.StopwordSetID };
            var validation = await edit.ValidatePage();
            Assert.Equal((false, SearchTuningSectionPage.IndexMissingMessageKey), (validation.IsValid, validation.ErrorMessageKey));

            var refused = (ICommandResponse<FormSubmissionResult>)await Save(edit, new StopwordSetEditModel { Name = "Mine", Words = """["mine"]""", Enabled = true, LoadedVersion = "x" });
            Assert.Equal((FormSubmissionStatus.ValidationFailure, StopwordSetEditPageBase.MissingMessage), (refused.Result.Status, Messages(refused)));

            var listing = new StopwordSetListingPage(new OneIndex(), sets, null!) { IndexIdentifier = IndexId };
            var delete = await listing.Delete(foreign.StopwordSetID);
            Assert.Equal(StopwordSetListingPage.NotInIndexMessage, Messages(delete));

            Assert.Equal(("Other", """["matrix"]"""), (Row(sets, foreign.StopwordSetID).Name, Row(sets, foreign.StopwordSetID).Words));
            Assert.Null(StopwordSetOwnership.Find(sets, foreign.StopwordSetID, Index));
            Assert.NotNull(StopwordSetOwnership.Find(sets, foreign.StopwordSetID, OtherIndex.ToUpperInvariant()));
            Assert.Null(StopwordSetOwnership.Find(sets, foreign.StopwordSetID, string.Empty));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task Delete_RemovesTheSet_AndWritesOneEventLogEntry()
    {
        var (sets, _) = Install();
        int start = Scalar("SELECT ISNULL(MAX(EventID), 0) FROM CMS_EventLog");
        Cleanup();
        try
        {
            var set = new StopwordSetInfo { IndexName = Index, Name = "Doomed", Words = """["buy"]""", Enabled = true };
            sets.Set(set);

            var listing = new StopwordSetListingPage(new OneIndex(), sets, null!) { IndexIdentifier = IndexId };
            await listing.Delete(set.StopwordSetID);

            Assert.Empty(Rows(sets, Index));
            Assert.Equal(1, WaitForDeleteEntries(start, set.StopwordSetID));
        }
        finally
        {
            Cleanup();
            Execute($"DELETE FROM CMS_EventLog WHERE Source = '{SuiteChangeLog.Source}' AND EventID > {start} AND EventDescription LIKE '%''{Index}''%'");
        }
    }

    [DatabaseFact]
    public async Task Create_FromAPreset_StoresItsWordsAndNamesItAfterTheLanguage_AndRefusesAnUnknownLanguageOrAMissingName()
    {
        var (sets, links) = Install();
        Cleanup();
        try
        {
            var create = new StopwordSetCreatePage(null!, null!, new OneIndex(), sets, null!, links) { IndexIdentifier = IndexId };

            var unknown = (ICommandResponse<FormSubmissionResult>)await Save(create, new StopwordSetEditModel { StartFrom = StopwordSetEditModel.FromPreset, Language = "xx", PresetName = "Bogus" });
            Assert.Equal((FormSubmissionStatus.ValidationFailure, StopwordPresetValidationRule.UnknownMessage), (unknown.Result.Status, Messages(unknown)));

            var unnamed = (ICommandResponse<FormSubmissionResult>)await Save(create, new StopwordSetEditModel { StartFrom = StopwordSetEditModel.FromEmpty, Words = """["buy"]""" });
            Assert.Equal((FormSubmissionStatus.ValidationFailure, "name: Enter a name."), (unnamed.Result.Status, Messages(unnamed)));
            Assert.Empty(Rows(sets, Index));

            // Words posted beside a preset (the hidden Words field keeps its value) are ignored.
            var response = Assert.IsType<NavigateResponse>(await Save(create, new StopwordSetEditModel
            {
                StartFrom = StopwordSetEditModel.FromPreset,
                Language = "de",
                PresetName = " ",
                Name = "Typed before choosing the preset",
                Words = """["posted"]""",
                Enabled = false,
            }));

            var stored = Assert.Single(Rows(sets, Index));
            Assert.Equal((EditPath(links, stored.StopwordSetID), "Stopword set created."), (response.NavigationUrl, Messages(response)));
            Assert.Equal(("German stopwords", false), (stored.Name, stored.Enabled));
            string[] words = [.. StopwordSerializer.ReadWords(stored.Words)!.Select(word => word!)];
            Assert.Equal(GermanAnalyzer.DefaultStopSet.Count, words.Length);
            Assert.Equal(words.Order(StringComparer.Ordinal), words);
            Assert.All(words, word => Assert.True(GermanAnalyzer.DefaultStopSet.Contains(word), word));

            var named = Assert.IsType<NavigateResponse>(await Save(create, new StopwordSetEditModel { StartFrom = StopwordSetEditModel.FromPreset, Language = "en", PresetName = "Shop English", Enabled = true }));
            Assert.Equal("Stopword set created.", Messages(named));
            Assert.Contains(Rows(sets, Index), set => set.Name == "Shop English");

            // The edit page opens the copied words as chips, and an edit never starts over from a preset, whatever is posted.
            var edit = new StopwordSetEditPage(null!, null!, new OneIndex(), sets, null!, links) { IndexIdentifier = IndexId, StopwordSetId = stored.StopwordSetID };
            var loaded = LoadedModel(edit);
            Assert.Equal(stored.Words, loaded.Words);
            Assert.IsType<NavigateResponse>(await Save(edit, new StopwordSetEditModel
            {
                StartFrom = StopwordSetEditModel.FromPreset,
                Language = "en",
                Name = "German stopwords",
                Words = """["buy"]""",
                Enabled = true,
                LoadedVersion = loaded.LoadedVersion,
            }));
            Assert.Equal(("German stopwords", """["buy"]"""), (Row(sets, stored.StopwordSetID).Name, Row(sets, stored.StopwordSetID).Words));
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public async Task TheCreateForm_ShowsLanguageAndAnOptionalNameForAPreset_AndTheEditFormOnlyNameWordsAndEnabled()
    {
        var (sets, links) = Install();
        var services = KenticoServices.Value;
        var create = new StopwordSetCreatePage(services.GetRequiredService<IFormItemCollectionProvider>(), services.GetRequiredService<IFormDataBinder>(), new OneIndex(), sets, null!, links) { IndexIdentifier = IndexId };

        Assert.Equal(["StartFrom", "Name", "Words", "Enabled"], await VisibleFields(create, StopwordSetEditModel.FromEmpty));
        Assert.Equal(["StartFrom", "Language", "PresetName", "Enabled"], await VisibleFields(create, StopwordSetEditModel.FromPreset));

        // The edit form carries the loaded version, which hides the start choice, so Name and Words stay whatever start is posted.
        Assert.Equal(["Name", "Words", "Enabled"], await VisibleFields(create, StopwordSetEditModel.FromEmpty, loadedVersion: "2026-01-01T00:00:00.0000000"));
    }

    // The fields a form change shows, as the browser renders them (hidden carrier fields excluded).
    private static async Task<string[]> VisibleFields(StopwordSetEditPageBase page, string startFrom, string? loadedVersion = null)
    {
        var data = new Dictionary<string, JsonElement>
        {
            [nameof(StopwordSetEditModel.StartFrom)] = JsonSerializer.SerializeToElement(startFrom),
            [nameof(StopwordSetEditModel.LoadedVersion)] = JsonSerializer.SerializeToElement(loadedVersion),
        };
        var result = await page.Change(new FormChangeCommandArguments { Data = data, ChangedFieldName = nameof(StopwordSetEditModel.StartFrom) });
        Assert.Empty(result.Messages);
        return [.. result.Result.Items.OfType<IFormComponentClientProperties>().Where(item => !item.ComponentName.EndsWith("/RuleHidden", StringComparison.Ordinal)).Select(item => item.Name)];
    }

    [DatabaseFact]
    public async Task UnreadableStoredWords_ShowInTheListingAndForm_AndStayUntilAValidSave()
    {
        var (sets, links) = Install();
        Cleanup();
        try
        {
            const string raw = """{"buy":true}""";
            Execute(
                $"""
                INSERT INTO LuceneSuite_StopwordSet (StopwordSetGuid, IndexName, Name, Words, Enabled, LastModified)
                VALUES (NEWID(), '{Index}', '<b>Legacy</b>', '{raw}', 1, SYSUTCDATETIME())
                """);
            var row = Assert.Single(Rows(sets, Index));

            Assert.Equal(StopwordSetListingPage.InvalidWordsSummary, StopwordSetListingPage.Summary(row.Words));

            var edit = new StopwordSetEditPage(null!, null!, new OneIndex(), sets, null!, links) { IndexIdentifier = IndexId, StopwordSetId = row.StopwordSetID };
            var model = LoadedModel(edit);
            Assert.Equal((string.Empty, raw, "<b>Legacy</b>"), (model.Words, model.UnreadableWords, model.Name));

            // An empty save is refused and leaves the stored text alone.
            var empty = (ICommandResponse<FormSubmissionResult>)await Save(edit, new StopwordSetEditModel { Name = model.Name, Words = model.Words, Enabled = true, LoadedVersion = model.LoadedVersion, UnreadableWords = model.UnreadableWords });
            Assert.Equal(FormSubmissionStatus.ValidationFailure, empty.Result.Status);
            Assert.Equal(raw, Row(sets, row.StopwordSetID).Words);

            var saved = Assert.IsType<NavigateResponse>(await Save(edit, new StopwordSetEditModel { Name = model.Name, Words = """["buy"]""", Enabled = true, LoadedVersion = model.LoadedVersion, UnreadableWords = model.UnreadableWords }));
            Assert.Equal("Stopword set saved.", Messages(saved));
            Assert.Equal(("""["buy"]""", "<b>Legacy</b>"), (Row(sets, row.StopwordSetID).Words, Row(sets, row.StopwordSetID).Name));
        }
        finally
        {
            Cleanup();
        }
    }

    private static Task<ICommandResponse> Save(StopwordSetEditPageBase page, StopwordSetEditModel model) =>
        Process(page, model, [Named(new RuleHiddenFormComponent(), nameof(StopwordSetEditModel.LoadedVersion), model.LoadedVersion)]);

    // ProcessFormData is what Kentico's Submit calls after binding the client's values into the model and the items.
    private static Task<ICommandResponse> Process(object page, object model, ICollection<IFormItem> items)
    {
        var method = page.GetType().GetMethod("ProcessFormData", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? page.GetType().BaseType!.GetMethod("ProcessFormData", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (Task<ICommandResponse>)method.Invoke(page, [model, items])!;
    }

    // What the (re)loaded edit page binds into the form.
    private static StopwordSetEditModel LoadedModel(StopwordSetEditPageBase page) =>
        (StopwordSetEditModel)typeof(StopwordSetEditPageBase).GetProperty("Model", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.GetValue(page)!;

    // Kentico names components while building the form (IFormComponent.SetName is internal).
    private static IFormComponent Named(IFormComponent component, string name, string? value)
    {
        typeof(IFormComponent).GetMethod("SetName", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, [name]);
        component.SetObjectValue(value);
        return component;
    }

    private static string Messages(ICommandResponse response) => string.Join(" ", response.Messages.Select(message => message.Message));

    private static string EditPath(IPageLinkGenerator links, int setId) =>
        links.GetPath<StopwordSetEditPage>(new PageParameterValues { { typeof(SearchTuningSectionPage), IndexId }, { typeof(StopwordSetEditPage), setId } });

    private static List<StopwordSetInfo> Rows(IInfoProvider<StopwordSetInfo> sets, string index) =>
        sets.Get().WhereEquals(nameof(StopwordSetInfo.IndexName), index).ToList();

    private static StopwordSetInfo Row(IInfoProvider<StopwordSetInfo> sets, int id) =>
        sets.Get().WhereEquals(nameof(StopwordSetInfo.StopwordSetID), id).First();

    private static int WaitForDeleteEntries(int afterEventId, int setId)
    {
        // The event log may write through a background queue.
        for (int attempt = 0; ; attempt++)
        {
            using var connection = Open();
            using var command = new SqlCommand(
                "SELECT COUNT(*) FROM CMS_EventLog WHERE Source = @source AND EventID > @start AND EventCode = 'STOPWORD_SET_DELETE' AND EventDescription LIKE @prefix",
                connection);
            command.Parameters.AddWithValue("@source", SuiteChangeLog.Source);
            command.Parameters.AddWithValue("@start", afterEventId);
            command.Parameters.AddWithValue("@prefix", $"Stopword set {setId} %");
            int count = (int)command.ExecuteScalar()!;
            if (count > 0 || attempt == 50)
            {
                return count;
            }

            Thread.Sleep(100);
        }
    }

    private static (IInfoProvider<StopwordSetInfo> Sets, IPageLinkGenerator Links) Install()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        return (services.GetRequiredService<IInfoProvider<StopwordSetInfo>>(), services.GetRequiredService<IPageLinkGenerator>());
    }

    private static void Cleanup()
    {
        Execute($"DELETE FROM LuceneSuite_StopwordSet WHERE IndexName IN ('{Index}', '{OtherIndex}')");
        CacheHelper.TouchKey($"{StopwordSetInfo.OBJECT_TYPE}|all");
    }

    /// <summary>Resolves only <see cref="IndexId"/>, named <see cref="Index"/>.</summary>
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
