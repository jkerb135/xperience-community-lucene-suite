using System.Net.Http.Json;
using System.Text.Json;

using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Search;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Searches;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

using Host = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.Host;
using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Searches stored in the admin on a real database: uniqueness, the editor's name check, cache invalidation and a missing or broken table.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class SearchDefinitionDatabaseTests
{
    private const string Index = "searchdefinition-test";
    private const string Store = "DbStore";
    private const string Journal = "DbJournal";

    private static readonly IndexSearcher Searcher = SuiteSearchEndpointTests.Build(
    [
        (new ProductDocument { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Brand = "Hart", Price = 129.99m }, SuiteDocumentWriterTests.ProductType),
        (new ProductDocument { ItemGuid = Guid.NewGuid(), Title = "Mallet", Brand = "Hart", Price = 20m }, SuiteDocumentWriterTests.ProductType),
        (new ProductDocument { ItemGuid = Guid.NewGuid(), Title = "Carving gouge", Brand = "Crown", Price = 75m }, SuiteDocumentWriterTests.ProductType),
    ]);

    // Bug: two concurrent saves create two searches with one name, so widgets pick either.
    [DatabaseFact]
    public void TheDatabase_RefusesASecondName_ThatDiffersOnlyInCase()
    {
        Install();
        Cleanup();
        try
        {
            Execute(Insert("DbUnique", """{"v":1}"""));

            Assert.Throws<SqlException>(() => Execute(Insert("dbunique", """{"v":1}""")));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: the editor saves a name code already uses, another stored search's name in other case, or a name outside the rule.
    [DatabaseFact]
    public void NameCheck_RefusesBadNames_CodeNames_AndAnotherStoredSearchsName_IgnoringCase()
    {
        Install();
        var infos = KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDefinitionInfo>>();
        var check = new SuiteSearchNameCheck(new SuiteCodeSearchNames(["Store"]), infos);
        Cleanup();
        try
        {
            var journal = new SearchDefinitionInfo { IndexName = Index, SearchName = Journal, Definition = """{"v":1}""" };
            infos.Set(journal);

            Assert.Contains("Another search", check.Check(Journal.ToUpperInvariant(), 0)?.Message);
            Assert.Null(check.Check(Journal.ToLowerInvariant(), journal.SearchDefinitionID));
            Assert.Contains("site's code", check.Check("store", 0)?.Message);
            Assert.All(
                new[] { "", "1abc", "a.b", new string('a', 101), " Journal", "Journal ", "Journal  finder", "1 Journal", "Journal\n", "Journal\tfinder", "Journal " + new string('a', 93) },
                name => Assert.Equal("name", check.Check(name, 0)?.Path));
            Assert.All(new[] { "Db_journal-2", "A" + new string('a', 99), "Journal finder", "Journal-finder", "Db journal 2 x" }, name => Assert.Null(check.Check(name, 0)));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a saved, edited or deleted search stays stale until a restart, or one web-farm node keeps serving the old one.
    [DatabaseFact]
    public async Task SavedEditedAndDeletedSearches_ReachTheNextRequest()
    {
        Install();
        var infos = KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDefinitionInfo>>();
        Cleanup();
        try
        {
            await using var host = await Start(new RecordingLogger<SuiteStoredSearches>());
            var pages = host.App.Services.GetRequiredService<SuiteSearchPages>();
            var journal = new SearchDefinitionInfo { IndexName = Index, SearchName = Journal, Definition = """{"v":1,"pageSize":1}""" };

            infos.Set(journal);
            Assert.Equal(1, (await GetPage(host, Journal)).PageSize);

            journal.Definition = """{"v":1,"pageSize":2}""";
            infos.Set(journal);
            Assert.Equal(2, (await GetPage(host, Journal)).PageSize);

            infos.Delete(journal);
            Assert.DoesNotContain(Journal, pages.Names);
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a fresh database (no table yet) or a row broken by hand or by CI/CD stops the site or every search page.
    [DatabaseFact]
    public async Task MissingTable_AndBrokenRow_LeaveTheSiteServingItsCodeSearches()
    {
        Install();
        Cleanup();
        try
        {
            Execute(Insert("DbBroken", "{"));
            CacheHelper.TouchKey($"{SearchDefinitionInfo.OBJECT_TYPE}|all");
            var broken = new RecordingLogger<SuiteStoredSearches>();
            await using (var host = await Start(broken))
            {
                Assert.Equal("Ok", (await GetPage(host, Store)).Status);
                Assert.Equal([Store], host.App.Services.GetRequiredService<SuiteSearchPages>().Names);
                Assert.Contains("DbBroken", Assert.Single(broken.Entries).Message);
            }

            Execute($"DROP TABLE IF EXISTS [LuceneSuite_SearchDefinition]; DELETE FROM CMS_Class WHERE ClassName = '{SearchDefinitionInfo.CLASS_NAME}';");
            ClassStructureInfo.Remove(SearchDefinitionInfo.CLASS_NAME, false);
            ProviderHelper.ClearHashtables(DataClassInfo.OBJECT_TYPE, false);
            CacheHelper.TouchKey($"{SearchDefinitionInfo.OBJECT_TYPE}|all");
            var missing = new RecordingLogger<SuiteStoredSearches>();
            await using (var host = await Start(missing))
            {
                Assert.Equal("Ok", (await GetPage(host, Store)).Status);
                Assert.Equal([Store], host.App.Services.GetRequiredService<SuiteSearchPages>().Names);
                Assert.Contains("could not read", Assert.Single(missing.Entries).Message);
            }
        }
        finally
        {
            Install();
            Cleanup();
        }
    }

    /// <summary>Installs the Suite's classes; idempotent.</summary>
    private static void Install()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
    }

    /// <summary>A raw insert, bypassing Kentico's checks and cache touches, of a stored search on <see cref="Index"/>.</summary>
    private static string Insert(string name, string json) =>
        $"""
        INSERT INTO LuceneSuite_SearchDefinition (SearchDefinitionGuid, IndexName, SearchName, Definition, LastModified)
        VALUES (NEWID(), '{Index}', '{name}', '{json.Replace("'", "''")}', SYSUTCDATETIME())
        """;

    /// <summary>Deletes the test's stored searches and drops the cached snapshot.</summary>
    private static void Cleanup()
    {
        Execute($"IF OBJECT_ID('LuceneSuite_SearchDefinition') IS NOT NULL DELETE FROM LuceneSuite_SearchDefinition WHERE IndexName = '{Index}'");
        CacheHelper.TouchKey($"{SearchDefinitionInfo.OBJECT_TYPE}|all");
    }

    /// <summary>Starts a host that declares <see cref="Store"/> in code and reads stored searches from the database through Kentico's cache.</summary>
    private static Task<Host> Start(ILogger<SuiteStoredSearches> logger) =>
        Host.Start(
            map: app => app.MapGet("/page/{name}", async (HttpContext context, string name) =>
            {
                var page = await context.RequestServices.GetRequiredService<SuiteSearchPages>().GetAsync(context, name);
                return Results.Json(new PageView(page.Status.ToString(), page.PageSize));
            }),
            index: Index,
            searcher: Searcher,
            services: collection => collection
                .AddLuceneSuiteStrategyDocument<DefaultLuceneIndexingStrategy, ProductDocument>()
                .AddLuceneSuiteSearch(Store, SuiteSearchDefinition<ProductDocument>.Create(Index, _ => { }))
                .AddSingleton(provider => new SuiteStoredSearches(
                    provider,
                    KenticoServices.Value.GetRequiredService<IInfoProvider<SearchDefinitionInfo>>(),
                    KenticoServices.Value.GetRequiredService<IProgressiveCache>(),
                    provider.GetRequiredService<SuiteDocumentCatalogs>(),
                    provider.GetRequiredService<SuiteCodeSearchNames>(),
                    TimeProvider.System,
                    logger)));

    /// <summary>The page of <paramref name="name"/> for a search for "chisel".</summary>
    private static async Task<PageView> GetPage(Host host, string name) =>
        (await host.Client.GetFromJsonAsync<PageView>($"/page/{name}?q=chisel", JsonSerializerOptions.Web))!;

    /// <summary>The page model as the test page writes it.</summary>
    private sealed record PageView(string Status, int PageSize);
}
