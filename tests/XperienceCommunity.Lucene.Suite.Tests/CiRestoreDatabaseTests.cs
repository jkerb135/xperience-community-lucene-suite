using CMS.Base;
using CMS.DataEngine;
using CMS.Modules;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class CiRestoreDatabaseTests
{
    private const string Index = "ci-restore-test";

    // A CI restore saves through the generalized info with system fields off, and repository files never carry LastModified.
    [DatabaseFact]
    public void InsertWithoutTimestamp_AsCiRestoreDoes_StoresEveryTuningType()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        Cleanup();
        try
        {
            using (new CMSActionContext { UpdateSystemFields = false })
            {
                new RuleInfo { RuleGuid = Guid.NewGuid(), IndexName = Index, DisplayName = "Restored", PublishedFromUtc = DateTime.UnixEpoch, Priority = 1, Conditions = "[]", Actions = """{"hides":[]}""" }.Generalized.SetObject();
                new SynonymInfo { SynonymGuid = Guid.NewGuid(), IndexName = Index, Kind = SynonymSerializer.TwoWay, Terms = """["blank","billet"]""", PublishedFromUtc = DateTime.UnixEpoch }.Generalized.SetObject();
                new StopwordSetInfo { StopwordSetGuid = Guid.NewGuid(), IndexName = Index, Name = "Restored", Words = """["the"]""", PublishedFromUtc = DateTime.UnixEpoch }.Generalized.SetObject();
                new BlockedSuggestionInfo { BlockedSuggestionGuid = Guid.NewGuid(), IndexName = Index, Text = "Restored", MatchKey = "restored", MatchMode = BlockedSuggestionInfo.MatchModeExact }.Generalized.SetObject();
                new CuratedSuggestionInfo { CuratedSuggestionGuid = Guid.NewGuid(), IndexName = Index, Text = "Restored", MatchKey = "restored", PublishedFromUtc = DateTime.UnixEpoch, SortOrder = 1 }.Generalized.SetObject();
                new IndexSettingsInfo { IndexSettingsGuid = IndexSettingsInfo.GuidFor(Index), IndexName = Index }.Generalized.SetObject();
            }

            foreach (string table in Tables)
            {
                Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM {table} WHERE IndexName = '{Index}' AND LastModified > DATEADD(day, -1, GETDATE())"));
            }
        }
        finally
        {
            Cleanup();
        }
    }

    private static readonly string[] Tables = ["LuceneSuite_Rule", "LuceneSuite_Synonym", "LuceneSuite_StopwordSet", "LuceneSuite_BlockedSuggestion", "LuceneSuite_CuratedSuggestion", "LuceneSuite_IndexSettings"];

    /// <summary>Deletes this test's rows from every tuning table.</summary>
    private static void Cleanup()
    {
        foreach (string table in Tables)
        {
            Execute($"DELETE FROM {table} WHERE IndexName = '{Index}'");
        }
    }
}
