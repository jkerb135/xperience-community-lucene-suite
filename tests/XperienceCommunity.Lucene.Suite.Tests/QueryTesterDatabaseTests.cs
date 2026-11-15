using CMS.ContactManagement;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Stopwords;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class QueryTesterDatabaseTests
{
    private const string Prefix = "LuceneSuiteQt";

    [DatabaseFact]
    public void ContactGroups_ExcludeRecipientLists_AndAreOrderedByDisplayName()
    {
        var groups = KenticoServices.Value.GetRequiredService<IInfoProvider<ContactGroupInfo>>();
        Cleanup();
        try
        {
            groups.Set(Group("Zeta", "Zeta buyers", recipientList: false));
            groups.Set(Group("Alpha", "Alpha buyers", recipientList: false));
            groups.Set(Group("News", "Alpha newsletter", recipientList: true));

            var ours = ContactGroupAccess.Load(groups).Where(group => group.Name.StartsWith(Prefix, StringComparison.Ordinal)).ToList();

            Assert.Equal(
                [new QueryTesterContactGroup($"{Prefix}Alpha", "Alpha buyers"), new QueryTesterContactGroup($"{Prefix}Zeta", "Zeta buyers")],
                ours);
        }
        finally
        {
            Cleanup();
        }
    }

    [DatabaseFact]
    public void ApplyStopwords_RemovesTheIndexsStoredStopwords_AndOffSearchesTheFullText()
    {
        const string index = "querytester-stopwords";
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        var sets = services.GetRequiredService<IInfoProvider<StopwordSetInfo>>();
        var options = new SuiteSearchOptions();
        options.SearchFields[index] = new() { ["Title"] = 1f };
        var stopwords = new StopwordProvider(sets, services.GetRequiredService<IProgressiveCache>(), Options.Create(options), TimeProvider.System, NullLogger<StopwordProvider>.Instance);
        var service = new SuiteSearchService(
            null!, null!, null!, new DefaultSearchQueryFactory(Options.Create(options)), Options.Create(options), new FixedRules([]), FixedSynonyms.None, stopwords, TimeProvider.System, NullLogger<SuiteSearchService>.Instance);
        var analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);
        var searcher = Searcher(analyzer, "matrix film", "buy tickets");
        void StopwordCleanup()
        {
            Execute($"DELETE FROM LuceneSuite_StopwordSet WHERE IndexName = '{index}'");
            CacheHelper.TouchKey($"{StopwordSetInfo.OBJECT_TYPE}|all");
        }

        StopwordCleanup();
        try
        {
            sets.Set(new StopwordSetInfo { IndexName = index, Name = "Shopping", Words = """["buy","cheap"]""", Enabled = true });
            SuiteSearchResponse Run(bool applyStopwords)
            {
                var request = QueryTesterPage.Request(new QueryTesterArguments { Query = "Buy cheap matrix", ApplyStopwords = applyStopwords }, index);
                return service.SearchWithRules(request, executor => executor.Search(request, analyzer, searcher));
            }

            var on = Run(applyStopwords: true);
            var off = Run(applyStopwords: false);

            Assert.True(QueryTesterPage.Request(new QueryTesterArguments(), index).ApplyStopwords);
            Assert.Equal(["Buy", "cheap"], on.RemovedStopwords);
            Assert.Equal(1, on.TotalHits);
            Assert.False(on.StopwordsFailed);
            Assert.Empty(off.RemovedStopwords);
            Assert.Equal(2, off.TotalHits);
        }
        finally
        {
            StopwordCleanup();
        }
    }

    private static IndexSearcher Searcher(Analyzer analyzer, params string[] titles)
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, analyzer)))
        {
            foreach (string title in titles)
            {
                writer.AddDocument(
                [
                    new StringField(BaseDocumentProperties.ITEM_GUID, Guid.NewGuid().ToString(), Field.Store.YES),
                    new TextField("Title", title, Field.Store.YES),
                ]);
            }
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    private static ContactGroupInfo Group(string name, string displayName, bool recipientList) => new()
    {
        ContactGroupName = Prefix + name,
        ContactGroupDisplayName = displayName,
        ContactGroupIsRecipientList = recipientList,
        ContactGroupEnabled = true,
    };

    private static void Cleanup() => Execute($"DELETE FROM OM_ContactGroup WHERE ContactGroupName LIKE '{Prefix}%'");
}
