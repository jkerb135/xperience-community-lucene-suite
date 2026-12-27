using CMS.Base;
using CMS.DataEngine;
using CMS.Modules;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Searches;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class ChangeLogDatabaseTests
{
    private const string Index = "changelog-test";

    [DatabaseFact]
    public void EveryChange_WritesOneEntry_ExceptUnderLogEventsOff()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        var rules = services.GetRequiredService<IInfoProvider<RuleInfo>>();
        var synonyms = services.GetRequiredService<IInfoProvider<SynonymInfo>>();
        var blocks = services.GetRequiredService<IInfoProvider<BlockedSuggestionInfo>>();
        var stopwords = services.GetRequiredService<IInfoProvider<StopwordSetInfo>>();
        var curatedSuggestions = services.GetRequiredService<IInfoProvider<CuratedSuggestionInfo>>();
        var indexSettings = services.GetRequiredService<IInfoProvider<IndexSettingsInfo>>();
        int start = Scalar("SELECT ISNULL(MAX(EventID), 0) FROM CMS_EventLog");
        Cleanup(start);
        try
        {
            var rule = new RuleInfo { IndexName = Index, DisplayName = "Audit rule", PublishedFromUtc = DateTime.UnixEpoch, Priority = 1, Conditions = "[]", Actions = """{"hides":[]}""" };
            rules.Set(rule);
            rule.DisplayName = "Audit rule renamed";
            rules.Set(rule);
            rules.Delete(rule);

            var synonym = new SynonymInfo { IndexName = Index, Kind = SynonymSerializer.TwoWay, Terms = """["grinder","mill"]""", PublishedFromUtc = DateTime.UnixEpoch };
            synonyms.Set(synonym);
            synonym.PublishedFromUtc = null;
            synonyms.Set(synonym);
            synonyms.Delete(synonym);

            var block = new BlockedSuggestionInfo { IndexName = Index, Text = "Coffee", MatchKey = "coffee", MatchMode = BlockedSuggestionInfo.MatchModeExact };
            blocks.Set(block);
            block.MatchMode = BlockedSuggestionInfo.MatchModeWord;
            blocks.Set(block);
            blocks.Delete(block);

            var curated = new CuratedSuggestionInfo { IndexName = Index, Text = "Gift cards", MatchKey = "gift cards", PublishedFromUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), SortOrder = 1 };
            curatedSuggestions.Set(curated);
            curated.LanguageName = "de";
            curated.PublishedFromUtc = null;
            curatedSuggestions.Set(curated);
            curatedSuggestions.Delete(curated);

            var muted = new RuleInfo { IndexName = Index, DisplayName = "Muted rule", PublishedFromUtc = DateTime.UnixEpoch, Priority = 2, Conditions = "[]", Actions = """{"hides":[]}""" };
            using (new CMSActionContext { LogEvents = false })
            {
                rules.Set(muted);
                rules.Delete(muted);
            }

            string longTerms = $"[{string.Join(",", Enumerable.Range(0, 20).Select(i => $"\"{new string((char)('a' + i), 100)}\""))}]";
            var longSynonym = new SynonymInfo { IndexName = Index, Kind = SynonymSerializer.TwoWay, Terms = longTerms, PublishedFromUtc = DateTime.UnixEpoch };
            synonyms.Set(longSynonym);

            var set = new StopwordSetInfo { IndexName = Index, Name = "Shopping", Words = """["buy","cheap"]""", PublishedFromUtc = DateTime.UnixEpoch };
            stopwords.Set(set);
            set.Words = """["buy","cheap","shoes"]""";
            stopwords.Set(set);
            stopwords.Delete(set);

            var broken = new StopwordSetInfo { IndexName = Index, Name = "Broken", Words = "[\"buy\",", PublishedFromUtc = DateTime.UnixEpoch };
            stopwords.Set(broken);

            string manyWords = $"[{string.Join(",", Enumerable.Range(0, 200).Select(i => $"\"word{i}\""))}]";
            var longSet = new StopwordSetInfo { IndexName = Index, Name = "Long", Words = manyWords, PublishedFromUtc = DateTime.UnixEpoch };
            stopwords.Set(longSet);

            var settings = new IndexSettingsInfo { IndexName = Index, SynonymWeight = 0.5 };
            indexSettings.Set(settings);
            settings.FieldWeights = """{"Title":3,"Summary":1.5}""";
            settings.SynonymMaxExpansions = 4;
            settings.RuleMaxBoostFactor = 25.5;
            settings.FacetValuesPerDimension = 15;
            settings.SuggestionMaxResults = 5;
            settings.SuggestionMinInputLength = 3;
            settings.SuggestionDidYouMeanBelow = 0;
            settings.TypoEnabled = true;
            settings.TypoMinWordLength = 5;
            settings.TypoTwoEditMinLength = 9;
            settings.TypoWeight = 0.25;
            indexSettings.Set(settings);
            indexSettings.Delete(settings);

            var defaults = new IndexSettingsInfo { IndexName = Index };
            indexSettings.Set(defaults);

            // The event log may write through a background queue; the last change arriving means every earlier one has.
            var entries = WaitFor(start, $"Index settings {defaults.IndexSettingsID} ");

            Assert.Equal(["RULE_CREATE", "RULE_UPDATE", "RULE_DELETE"], Codes(entries, $"Rule {rule.RuleID} "));
            Assert.Equal(["SYNONYM_CREATE", "SYNONYM_UPDATE", "SYNONYM_DELETE"], Codes(entries, $"Synonym {synonym.SynonymID} "));
            Assert.Equal(["BLOCKED_SUGGESTION_CREATE", "BLOCKED_SUGGESTION_UPDATE", "BLOCKED_SUGGESTION_DELETE"], Codes(entries, $"Blocked suggestion {block.BlockedSuggestionID} "));
            Assert.Equal(["CURATED_SUGGESTION_CREATE", "CURATED_SUGGESTION_UPDATE", "CURATED_SUGGESTION_DELETE"], Codes(entries, $"Curated suggestion {curated.CuratedSuggestionID} "));
            Assert.Contains(entries, entry => entry.Code == "CURATED_SUGGESTION_CREATE" && entry.Description == $"Curated suggestion {curated.CuratedSuggestionID} 'Gift cards' (every language, published from 2026-01-01 00:00:00Z, order 1) on index '{Index}'.");
            Assert.Contains(entries, entry => entry.Code == "CURATED_SUGGESTION_UPDATE" && entry.Description == $"Curated suggestion {curated.CuratedSuggestionID} 'Gift cards' (de, draft, order 1) on index '{Index}'.");
            Assert.Empty(Codes(entries, $"Rule {muted.RuleID} "));
            Assert.Contains(entries, entry => entry.Description == $"Rule {rule.RuleID} 'Audit rule renamed' on index '{Index}'.");
            Assert.Contains(entries, entry => entry.Description == $"Blocked suggestion {block.BlockedSuggestionID} 'Coffee' (word) on index '{Index}'.");

            string description = Assert.Single(entries, entry => entry.Description.StartsWith($"Synonym {longSynonym.SynonymID} ", StringComparison.Ordinal)).Description;
            Assert.Equal(SuiteChangeLog.DescriptionMaxLength, description.Length);
            Assert.EndsWith("…", description);
            Assert.DoesNotContain('\n', description);

            Assert.Equal(["STOPWORD_SET_CREATE", "STOPWORD_SET_UPDATE", "STOPWORD_SET_DELETE"], Codes(entries, $"Stopword set {set.StopwordSetID} "));
            Assert.Contains(entries, entry => entry.Code == "STOPWORD_SET_UPDATE" && entry.Description == $"Stopword set {set.StopwordSetID} 'Shopping' on index '{Index}' (3 words): buy, cheap, shoes");
            Assert.Contains(entries, entry => entry.Description == $"Stopword set {broken.StopwordSetID} 'Broken' on index '{Index}' (invalid words): [\"buy\",");

            string setDescription = Assert.Single(entries, entry => entry.Description.StartsWith($"Stopword set {longSet.StopwordSetID} ", StringComparison.Ordinal)).Description;
            Assert.Equal(SuiteChangeLog.DescriptionMaxLength, setDescription.Length);
            Assert.StartsWith($"Stopword set {longSet.StopwordSetID} 'Long' on index '{Index}' (200 words): word0, word1,", setDescription);
            Assert.EndsWith("…", setDescription);

            Assert.Equal(["INDEX_SETTINGS_CREATE", "INDEX_SETTINGS_UPDATE", "INDEX_SETTINGS_DELETE"], Codes(entries, $"Index settings {settings.IndexSettingsID} "));
            Assert.Contains(entries, entry => entry.Code == "INDEX_SETTINGS_CREATE" && entry.Description == $"Index settings {settings.IndexSettingsID} on index '{Index}': synonym weight 0.5");
            string full = $$"""Index settings {{settings.IndexSettingsID}} on index '{{Index}}': field weights {"Title":3,"Summary":1.5}; synonym weight 0.5; synonym max expansions 4; rule max boost factor 25.5; facet values per dimension 15; suggestion max results 5; suggestion min input length 3; did you mean below 0; typo tolerance on; typo min word length 5; typo two-edit min length 9; typo weight 0.25""";
            Assert.Contains(entries, entry => entry.Code == "INDEX_SETTINGS_UPDATE" && entry.Description == full);
            Assert.Contains(entries, entry => entry.Code == "INDEX_SETTINGS_DELETE" && entry.Description == full);
            Assert.Contains(entries, entry => entry.Code == "INDEX_SETTINGS_CREATE" && entry.Description == $"Index settings {defaults.IndexSettingsID} on index '{Index}': all defaults");
        }
        finally
        {
            Cleanup(start);
        }
    }

    // Bug: a change to a visitor-facing search leaves no trace, or a long definition clips away what the search may show.
    [DatabaseFact]
    public void StoredSearchChanges_WriteOneEntryEach_ListingTheShowOnlyRestrictionFirst()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        var searches = services.GetRequiredService<IInfoProvider<SearchDefinitionInfo>>();
        int start = Scalar("SELECT ISNULL(MAX(EventID), 0) FROM CMS_EventLog");
        Cleanup(start);
        try
        {
            string filters = string.Join(',', Enumerable.Range(0, 8).Select(i => $$"""{"key":"f{{i}}","field":"Price","kind":"range","label":"{{new string('l', 100)}}"}"""));
            var search = new SearchDefinitionInfo
            {
                IndexName = Index,
                SearchName = "AuditJournal",
                Definition = $$"""{"v":1,"filters":[{{filters}}],"showOnly":[{"field":"ContentTypeName","values":["Shop.Article","Shop.Note"]}]}""",
            };
            searches.Set(search);
            search.Definition = """{"v":1}""";
            searches.Set(search);
            search.Definition = "{";
            searches.Set(search);
            searches.Delete(search);

            // The event log may write through a background queue; the delete arriving means every earlier change has.
            List<(string Code, string Description)> entries = [];
            for (int attempt = 0; attempt < 50 && entries.All(entry => entry.Code != "SEARCH_DEFINITION_DELETE"); attempt++)
            {
                Thread.Sleep(attempt == 0 ? 0 : 100);
                entries = [.. Entries(start).Where(entry => entry.Description.StartsWith($"Search {search.SearchDefinitionID} ", StringComparison.Ordinal))];
            }

            string prefix = $"Search {search.SearchDefinitionID} 'AuditJournal' on index '{Index}', show only: ";
            Assert.Equal(["SEARCH_DEFINITION_CREATE", "SEARCH_DEFINITION_UPDATE", "SEARCH_DEFINITION_UPDATE", "SEARCH_DEFINITION_DELETE"], entries.Select(entry => entry.Code));
            Assert.StartsWith(prefix + "ContentTypeName is any of Shop.Article, Shop.Note; definition: {", entries[0].Description);
            Assert.Equal(SuiteChangeLog.DescriptionMaxLength, entries[0].Description.Length);
            Assert.Equal(prefix + """all documents; definition: {"v":1}""", entries[1].Description);
            Assert.Equal(prefix + "unreadable; definition: {", entries[2].Description);
        }
        finally
        {
            Cleanup(start);
        }
    }

    private static string[] Codes(List<(string Code, string Description)> entries, string prefix) =>
        entries.Where(entry => entry.Description.StartsWith(prefix, StringComparison.Ordinal)).Select(entry => entry.Code).ToArray();

    private static List<(string Code, string Description)> WaitFor(int afterEventId, string lastPrefix)
    {
        for (int attempt = 0; ; attempt++)
        {
            var entries = Entries(afterEventId);
            if (entries.Any(entry => entry.Description.StartsWith(lastPrefix, StringComparison.Ordinal)) || attempt == 50)
            {
                return entries;
            }

            Thread.Sleep(100);
        }
    }

    private static List<(string Code, string Description)> Entries(int afterEventId)
    {
        using var connection = Open();
        using var command = new SqlCommand("SELECT EventCode, EventDescription FROM CMS_EventLog WHERE Source = @source AND EventID > @start ORDER BY EventID", connection);
        command.Parameters.AddWithValue("@source", SuiteChangeLog.Source);
        command.Parameters.AddWithValue("@start", afterEventId);
        using var reader = command.ExecuteReader();
        var entries = new List<(string, string)>();
        while (reader.Read())
        {
            entries.Add((reader.GetString(0), reader.IsDBNull(1) ? string.Empty : reader.GetString(1)));
        }

        return entries;
    }

    private static void Cleanup(int afterEventId)
    {
        Execute($"DELETE FROM LuceneSuite_Rule WHERE IndexName = '{Index}'");
        Execute($"DELETE FROM LuceneSuite_Synonym WHERE IndexName = '{Index}'");
        Execute($"DELETE FROM LuceneSuite_BlockedSuggestion WHERE IndexName = '{Index}'");
        Execute($"DELETE FROM LuceneSuite_CuratedSuggestion WHERE IndexName = '{Index}'");
        Execute($"DELETE FROM LuceneSuite_StopwordSet WHERE IndexName = '{Index}'");
        Execute($"DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = '{Index}'");
        Execute($"DELETE FROM LuceneSuite_SearchDefinition WHERE IndexName = '{Index}'");
        Execute($"DELETE FROM CMS_EventLog WHERE Source = '{SuiteChangeLog.Source}' AND EventID > {afterEventId} AND EventDescription LIKE '%''{Index}''%'");
    }
}
