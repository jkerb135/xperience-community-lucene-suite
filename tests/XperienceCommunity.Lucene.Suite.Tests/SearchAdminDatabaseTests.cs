using System.Reflection;

using CMS.DataEngine;
using CMS.Helpers;
using CMS.Modules;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Admin.Rules;
using XperienceCommunity.Lucene.Suite.Admin.Searches;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Searches;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

using IndexById = XperienceCommunity.Lucene.Suite.Tests.SearchAdminTests.IndexById;
using NoEventLog = XperienceCommunity.Lucene.Suite.Tests.SearchAdminTests.NoEventLog;
using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Drives the Searches admin pages' listing, save and delete paths against the database, as an open page does.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class SearchAdminDatabaseTests
{
    private const string Index = SearchAdminTests.Index;
    private const string OtherIndex = "search-admin-other";
    private const string Journal = "DbAdminJournal";

    // Bug: the listing's derived columns are blank or all show the first row, because they are not database columns.
    [DatabaseFact]
    public async Task Listing_BuildsEveryDerivedColumnFromEachRowsDefinition_WithANamedDeleteConfirmation()
    {
        await LeaveTestContext();
        var (searches, _) = Install();
        Cleanup();
        try
        {
            Execute(Insert(Journal, """{"v":1,"pageSize":5,"showOnly":[{"field":"Brand","values":["Hart"]}],"filters":[{"key":"maker","field":"Brand","kind":"values","label":"Maker"}],"sorts":[{"key":"p","field":"Price","direction":"ascending"}]}"""));
            Execute(Insert("DbAdminBroken", """{"v":1,"pageSize":10,"filters":[{"key":"gone","field":"Gone","kind":"values"}]}"""));
            Execute(Insert("DbAdminForeign", """{"v":1}""", OtherIndex));

            var listing = new SearchListingPage(new IndexById(), searches, new Permission(true), Services(searches)) { IndexIdentifier = SearchAdminTests.IndexId };
            listing.PageConfiguration.Caption = "Searches";
            await listing.ConfigurePage();
            var data = (await listing.LoadData(new LoadDataCommandArguments { CurrentPage = 1, PageSize = 25 }, CancellationToken.None)).Result;

            string[] columns = ["SearchName", "Definition", "Status"];
            var texts = data.Rows
                .Select(row => columns.Select(column => row.Cells.OfType<StringCell>().ElementAt(Array.IndexOf(columns, column)).Value).ToArray())
                .OrderBy(row => row[0], StringComparer.Ordinal)
                .ToList();
            Assert.Equal(2, data.TotalCount);
            Assert.Equal(["DbAdminBroken", "All documents", "Needs attention"], texts[0]);
            Assert.Equal([Journal, "Hart", "Active"], texts[1]);

            var delete = data.Rows.SelectMany(row => row.Cells).OfType<ActionCell>().SelectMany(cell => cell.Actions).Select(action => action.ConfirmationDialog?.Title).OfType<string>().Order(StringComparer.Ordinal);
            Assert.Equal(["Delete search \"DbAdminBroken\"?", $"Delete search \"{Journal}\"?"], delete);
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a save lands in the wrong place, loses an open form's competing edit, or a newer build's definition is overwritten by this one.
    [DatabaseFact]
    public async Task Create_ThenEdit_StoresTheDefinition_AStaleSaveIsRefused_AndAnUnreadableSearchOpensReadOnly()
    {
        var (searches, links) = Install();
        Cleanup();
        try
        {
            var created = Assert.IsType<NavigateResponse>(await Save(Create(searches, links), Form(Journal, pageSize: 5)));
            var stored = Assert.Single(Rows(searches, Index));
            Assert.Equal((EditPath(links, stored.SearchDefinitionID), false, "Search created."), (created.NavigationUrl, created.RefetchAll, Messages(created)));
            Assert.Equal((Journal, 5), (stored.SearchName, StoredSearch.Read(stored.Definition).Model!.PageSize));

            var edit = Edit(searches, links, stored.SearchDefinitionID);
            var loaded = LoadedModel(edit);
            Assert.Equal((Journal, 5, """[{"field":"Brand","values":["Hart"]}]"""), (loaded.Name, loaded.PageSize, loaded.ShowOnly));
            var saved = Assert.IsType<NavigateResponse>(await Save(edit, Form(Journal, pageSize: 7, version: loaded.LoadedVersion)));
            Assert.Equal((EditPath(links, stored.SearchDefinitionID), true, "Search saved."), (saved.NavigationUrl, saved.RefetchAll, Messages(saved)));
            Assert.Equal(7, StoredSearch.Read(Row(searches, stored.SearchDefinitionID).Definition).Model!.PageSize);

            // Another editor saved since this form loaded.
            Execute($"UPDATE LuceneSuite_SearchDefinition SET LastModified = DATEADD(second, 1, LastModified) WHERE SearchDefinitionID = {stored.SearchDefinitionID}");
            var status = new SearchStatusFormComponent();
            var stale = (ICommandResponse<FormSubmissionResult>)await Save(Edit(searches, links, stored.SearchDefinitionID), Form(Journal, pageSize: 9, version: LoadedModel(edit).LoadedVersion), status);
            Assert.Equal((FormSubmissionStatus.ValidationFailure, SearchEditPageBase.ConcurrencyMessage, true), (stale.Result.Status, Messages(stale), status.Conflict));
            Assert.Equal(7, StoredSearch.Read(Row(searches, stored.SearchDefinitionID).Definition).Model!.PageSize);

            // A definition this build can't read opens read-only and is never overwritten.
            Execute($"UPDATE LuceneSuite_SearchDefinition SET Definition = '{{\"v\":2,\"pageSize\":3}}' WHERE SearchDefinitionID = {stored.SearchDefinitionID}");
            var future = Edit(searches, links, stored.SearchDefinitionID);
            var unreadable = LoadedModel(future);
            Assert.Equal((Journal, (int?)null), (unreadable.Name, unreadable.PageSize));
            var notice = Assert.Single(SearchEditPageBase.Notices(Journal, StoredSearch.Read("""{"v":2,"pageSize":3}"""), null, SuiteCodeSearchNames.None));
            Assert.Equal("error", notice.Type);
            Assert.StartsWith("This search can't be read, so it opens read-only: ", notice.Text, StringComparison.Ordinal);
            var refused = (ICommandResponse<FormSubmissionResult>)await Save(future, Form(Journal, pageSize: 4, version: unreadable.LoadedVersion));
            Assert.Equal((FormSubmissionStatus.ValidationFailure, SearchEditPageBase.UnreadableSaveMessage), (refused.Result.Status, Messages(refused)));
            Assert.Equal("""{"v":2,"pageSize":3}""", Row(searches, stored.SearchDefinitionID).Definition);

            // Delete still removes it.
            var listing = new SearchListingPage(new IndexById(), searches, new Permission(true), Services(searches)) { IndexIdentifier = SearchAdminTests.IndexId };
            await listing.Delete(stored.SearchDefinitionID);
            Assert.Empty(Rows(searches, Index));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a crafted identifier opens, overwrites or deletes another index's search.
    [DatabaseFact]
    public async Task ASearchOfAnotherIndex_CannotBeOpenedSavedOrDeleted()
    {
        var (searches, links) = Install();
        Cleanup();
        try
        {
            var foreign = new SearchDefinitionInfo { IndexName = OtherIndex, SearchName = "DbAdminForeign", Definition = """{"v":1}""" };
            searches.Set(foreign);

            var edit = Edit(searches, links, foreign.SearchDefinitionID);
            var validation = await edit.ValidatePage();
            Assert.Equal((false, SearchTuningSectionPage.IndexMissingMessageKey), (validation.IsValid, validation.ErrorMessageKey));

            var refused = (ICommandResponse<FormSubmissionResult>)await Save(edit, Form("DbAdminMine", pageSize: 5, version: "x"));
            Assert.Equal((FormSubmissionStatus.ValidationFailure, SearchEditPageBase.MissingMessage), (refused.Result.Status, Messages(refused)));

            var listing = new SearchListingPage(new IndexById(), searches, new Permission(true), Services(searches)) { IndexIdentifier = SearchAdminTests.IndexId };
            Assert.Equal(SearchListingPage.NotInIndexMessage, Messages(await listing.Delete(foreign.SearchDefinitionID)));
            Assert.Equal(("DbAdminForeign", """{"v":1}"""), (Row(searches, foreign.SearchDefinitionID).SearchName, Row(searches, foreign.SearchDefinitionID).Definition));
        }
        finally
        {
            Cleanup();
        }
    }

    // Bug: a name race the unique index wins is a 500, or the name check lets a taken, code-declared or malformed name through.
    [DatabaseFact]
    public async Task Names_TakenByCodeOrAnotherSearch_OrWonByARacingSave_AreNameErrors()
    {
        var (searches, links) = Install();
        Cleanup();
        try
        {
            Execute(Insert(Journal, """{"v":1}"""));
            var page = Create(searches, links);

            async Task<string?> Check(string name) => (await page.CheckName(new SearchNameArguments { Name = name })).Result.Errors.SingleOrDefault()?.Message;
            Assert.Equal($"Another search is already named \"{Journal.ToUpperInvariant()}\".", await Check(Journal.ToUpperInvariant()));
            Assert.Contains("site's code", await Check("dbadmincode"), StringComparison.Ordinal);
            Assert.StartsWith("Must be 1–", await Check("1 bad"), StringComparison.Ordinal);
            Assert.Null(await Check("DbAdminFree"));

            // The racing save inserts the same name after this save's name check.
            var name = new TextInputComponent(KenticoServices.Value.GetRequiredService<CMS.Core.ILocalizationService>());
            var racing = Create(Racing.Over(searches, () => Execute(Insert("DbAdminRace", """{"v":1}"""))), links);
            var lost = (ICommandResponse<FormSubmissionResult>)await Save(racing, Form("DbAdminRace", pageSize: 5), Named(name, nameof(SearchEditModel.Name), "DbAdminRace"));
            Assert.Equal((FormSubmissionStatus.ValidationFailure, SearchEditPageBase.InvalidMessage), (lost.Result.Status, Messages(lost)));
            Assert.Equal(["Another search is already named \"DbAdminRace\"."], name.ValidationRules.OfType<ServerFailedValidationRule>().Select(rule => rule.Properties.ErrorMessage));
            Assert.Equal(2, Rows(searches, Index).Count);
        }
        finally
        {
            Cleanup();
        }
    }

    /// <summary>The form values of a Hart-only search with the default result fields.</summary>
    private static SearchEditModel Form(string name, int pageSize, string? version = null) => new()
    {
        Name = name,
        PageSize = pageSize,
        Track = true,
        TitleField = "Title",
        UrlField = "Url",
        ShowOnly = """[{"field":"Brand","values":["Hart"]}]""",
        Filters = "[]",
        Sorts = "[]",
        LoadedVersion = version,
    };

    private static SearchCreatePage Create(IInfoProvider<SearchDefinitionInfo> searches, IPageLinkGenerator links) =>
        new(null!, null!, new IndexById(), searches, new Permission(true), links, null!, null!, new NoEventLog(), Services(searches)) { IndexIdentifier = SearchAdminTests.IndexId };

    private static SearchEditPage Edit(IInfoProvider<SearchDefinitionInfo> searches, IPageLinkGenerator links, int id) =>
        new(null!, null!, new IndexById(), searches, new Permission(true), links, null!, null!, new NoEventLog(), Services(searches))
        {
            IndexIdentifier = SearchAdminTests.IndexId,
            SearchDefinitionId = id,
        };

    /// <summary>The Suite services the pages resolve: the product document on the test index, and "DbAdminCode" declared in code.</summary>
    private static ServiceProvider Services(IInfoProvider<SearchDefinitionInfo> searches)
    {
        var code = new SuiteCodeSearchNames(["DbAdminCode"]);
        return new ServiceCollection()
            .AddSingleton<ILuceneIndexManager>(new IndexById())
            .AddLuceneSuiteStrategyDocument<DefaultLuceneIndexingStrategy, ProductDocument>()
            .AddSingleton<SuiteDocumentCatalogs>()
            .AddSingleton(code)
            .AddSingleton(new SuiteSearchNameCheck(code, searches))
            .BuildServiceProvider();
    }

    // ProcessFormData is what Kentico's Submit calls after binding the client's values into the model and the items.
    private static Task<ICommandResponse> Save(SearchEditPageBase page, SearchEditModel model, params IFormItem[] items)
    {
        var method = typeof(SearchEditPageBase).GetMethod("ProcessFormData", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (Task<ICommandResponse>)method.Invoke(page, [model, items.ToList()])!;
    }

    // What the (re)loaded edit page binds into the form.
    private static SearchEditModel LoadedModel(SearchEditPageBase page) =>
        (SearchEditModel)typeof(SearchEditPageBase).GetProperty("Model", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.GetValue(page)!;

    // Kentico names components while building the form (IFormComponent.SetName is internal).
    private static IFormComponent Named(IFormComponent component, string name, string? value)
    {
        typeof(IFormComponent).GetMethod("SetName", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, [name]);
        component.SetObjectValue(value);
        return component;
    }

    private static string Messages(ICommandResponse response) => string.Join(" ", response.Messages.Select(message => message.Message));

    private static string EditPath(IPageLinkGenerator links, int id) =>
        links.GetPath<SearchEditPage>(new PageParameterValues { { typeof(SearchTuningSectionPage), SearchAdminTests.IndexId }, { typeof(SearchEditPage), id } });

    private static List<SearchDefinitionInfo> Rows(IInfoProvider<SearchDefinitionInfo> searches, string index) =>
        searches.Get().WhereEquals(nameof(SearchDefinitionInfo.IndexName), index).ToList();

    private static SearchDefinitionInfo Row(IInfoProvider<SearchDefinitionInfo> searches, int id) =>
        searches.Get().WhereEquals(nameof(SearchDefinitionInfo.SearchDefinitionID), id).First();

    /// <summary>A raw insert, bypassing Kentico's checks, of a stored search.</summary>
    private static string Insert(string name, string json, string index = Index) =>
        $"""
        INSERT INTO LuceneSuite_SearchDefinition (SearchDefinitionGuid, IndexName, SearchName, Definition, LastModified)
        VALUES (NEWID(), '{index}', '{name}', '{json.Replace("'", "''")}', SYSUTCDATETIME())
        """;

    private static (IInfoProvider<SearchDefinitionInfo> Searches, IPageLinkGenerator Links) Install()
    {
        var services = KenticoServices.Value;
        new AnalyticsModuleInstaller(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(false),
            ReadOnly.Writable,
            NullLogger<AnalyticsModuleInstaller>.Instance).Install();
        return (services.GetRequiredService<IInfoProvider<SearchDefinitionInfo>>(), services.GetRequiredService<IPageLinkGenerator>());
    }

    private static void Cleanup()
    {
        Execute($"IF OBJECT_ID('LuceneSuite_SearchDefinition') IS NOT NULL DELETE FROM LuceneSuite_SearchDefinition WHERE IndexName IN ('{Index}', '{OtherIndex}')");
        CacheHelper.TouchKey($"{SearchDefinitionInfo.OBJECT_TYPE}|all");
    }

    /// <summary>Grants or denies every permission.</summary>
    private sealed class Permission(bool granted) : IUIPermissionEvaluator
    {
        public Task<UIPermissionEvaluationResult> Evaluate(string permission) => Task.FromResult(new UIPermissionEvaluationResult(granted));
    }

    /// <summary>A provider that runs a competing write just before each save, then saves through the real provider.</summary>
    public class Racing : DispatchProxy
    {
        private IInfoProvider<SearchDefinitionInfo> inner = null!;
        private System.Action race = null!;

        /// <summary>Wraps <paramref name="inner"/>.</summary>
        public static IInfoProvider<SearchDefinitionInfo> Over(IInfoProvider<SearchDefinitionInfo> inner, System.Action race)
        {
            var proxy = Create<IInfoProvider<SearchDefinitionInfo>, Racing>();
            ((Racing)(object)proxy).inner = inner;
            ((Racing)(object)proxy).race = race;
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IInfoProvider<SearchDefinitionInfo>.Set))
            {
                race();
            }

            try
            {
                return targetMethod.Invoke(inner, args);
            }
            catch (TargetInvocationException exception)
            {
                throw exception.InnerException!;
            }
        }
    }
}
