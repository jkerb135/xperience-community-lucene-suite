using System.Net.Http.Json;
using System.Text.Json;

using CMS.Core;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Search;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Admin.Searches;
using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Searches;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

using Host = XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests.Host;
using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The admin Searches editor's commands and mapping over a real in-memory index; only the database is left out.</summary>
public sealed class SearchAdminTests
{
    internal const string Index = "search-admin-test";
    internal const int IndexId = 7;

    // Hart: Oak chisel (site link) and Mallet (script link); Crown: Carving gouge (another host, protocol-relative).
    private static readonly ProductDocument[] Products =
    [
        new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Brand = "Hart", Price = 129.99m, Reference = "OC-1", Url = "~/tools/oak-chisel" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Mallet", Brand = "Hart", Price = 20m, Reference = "M-2", Url = "javascript:alert(1)" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Carving gouge", Brand = "Crown", Price = 75m, Reference = "CG-3", Url = "//evil.example/gouge" },
    ];

    internal static readonly IndexSearcher Searcher = SuiteSearchEndpointTests.Build(Products.Select(product => (product, SuiteDocumentWriterTests.ProductType)));

    // Bug: an edit silently drops a filter, a sort or the show-only rows, or a newer member sneaks into the stored JSON.
    [Fact]
    public void Writer_RoundTripsWithRead_ForEveryRowKind_AlwaysAtVersion1_WithoutNullRows()
    {
        var model = new StoredSearchModel
        {
            Version = 0,
            PageSize = 12,
            Track = false,
            Hits = new StoredSearchHits { Title = "Code", Url = "Url", Summary = "Title" },
            ShowOnly = [new SuiteShowOnlyRow("Brand", ["Hart", "Crown"]), null],
            Filters =
            [
                new StoredSearchFilter("maker", "Brand", SuiteFilterKinds.Values, "Maker", null, null),
                null,
                new StoredSearchFilter("price", "Price", SuiteFilterKinds.Range, null, 1.5m, 200m),
                new StoredSearchFilter("in-stock", "InStock", SuiteFilterKinds.YesNo, "In stock", null, null),
            ],
            Sorts = [new StoredSearchSort("cheap", "Price", StoredSortDirection.Ascending, "Cheapest"), new StoredSearchSort("new", "Added", StoredSortDirection.Descending, null)],
        };

        string json = StoredSearch.Write(model).Json!;
        var read = StoredSearch.Read(json);

        Assert.Empty(read.Errors);
        Assert.Equal(json, StoredSearch.Write(read.Model!).Json);
        Assert.Equal(1, read.Model!.Version);
        Assert.Equal((12, false, "Code", "Url", "Title"), (read.Model.PageSize, read.Model.Track, read.Model.Hits!.Title, read.Model.Hits.Url, read.Model.Hits.Summary));
        Assert.Equal(["Brand:Hart,Crown"], read.Model.ShowOnly!.Select(row => $"{row!.Field}:{string.Join(",", row.Values)}"));
        Assert.Equal(model.Filters.OfType<StoredSearchFilter>(), read.Model.Filters!);
        Assert.Equal(model.Sorts, read.Model.Sorts!);
        Assert.DoesNotContain("null", json, StringComparison.Ordinal);
        Assert.Empty(StoredSearch.Check(read.Model, SuiteDocumentCatalog<ProductDocument>.Instance).Errors);
    }

    // Bug: a definition within every row limit but over 64 KB is saved, then refused by the reader, so the search silently disappears.
    [Fact]
    public void ADraftOver64KB_IsRefusedAtDefinition_BeforeItCanBeSaved()
    {
        // 5 fields × 20 values × 256 characters is within the show-only limits; written JSON escapes "é" as é.
        var rows = Enumerable.Range(0, SuiteShowOnly.MaxFields)
            .Select(i => new SuiteShowOnlyRow($"F{i}", [.. Enumerable.Range(0, SuiteShowOnly.MaxValues).Select(_ => new string('é', SuiteShowOnly.MaxValueLength))]))
            .ToList();
        var draft = Journal();
        draft.ShowOnly = JsonSerializer.Serialize(rows, JsonSerializerOptions.Web);

        var written = StoredSearch.Write(new StoredSearchModel { ShowOnly = rows });
        var prepared = SearchEditMapping.Prepare(draft, null, SuiteDocumentCatalog<ProductDocument>.Instance);

        Assert.Null(written.Json);
        Assert.Equal(("definition", "Is larger than 64 KB."), (written.Errors[0].Path, written.Errors[0].Message));
        Assert.Null(prepared.Json);
        Assert.Equal("definition", Assert.Single(prepared.Errors).Path);
    }

    // Bug: a reserved or duplicate key blocks the save, or bookmarked filter URLs break when an admin edits a label or reorders rows.
    [Fact]
    public void Keys_AreDerivedFromTheField_AvoidReservedAndTakenKeys_AndAreKeptWhileTheFieldIsUnchanged()
    {
        var catalog = SuiteDocumentCatalog<ProductDocument>.Instance;
        var first = Journal();
        first.Filters = """[{"field":"Brand","kind":"values"},{"field":"Price","kind":"range"},{"field":"Brand","kind":"values","key":"chosen"}]""";
        first.Sorts = """[{"field":"Price","direction":"ascending"},{"field":"Price","direction":"descending"}]""";
        var stored = SearchEditMapping.Prepare(first, null, catalog).Model!;

        // Reordered, one label edited, one field changed, and a key the client invented.
        var edited = Journal();
        edited.Filters = """[{"field":"Price","kind":"range","key":"price"},{"field":"Brand","kind":"values","key":"brand","label":"Maker"},{"field":"InStock","kind":"yesNo","key":"brand-2"}]""";
        edited.Sorts = """[{"field":"Price","direction":"descending","key":"price-2"},{"field":"Price","direction":"ascending","key":"price"}]""";
        var keyed = SearchEditMapping.Prepare(edited, stored, catalog);

        Assert.Equal(["brand", "price", "brand-2"], stored.Filters!.Select(row => row!.Key));
        Assert.Equal(["price", "price-2"], stored.Sorts!.Select(row => row!.Key));
        Assert.Empty(keyed.Errors);
        Assert.Equal(["price", "brand", "instock"], keyed.Model!.Filters!.Select(row => row!.Key));
        Assert.Equal(["price-2", "price"], keyed.Model.Sorts!.Select(row => row!.Key));

        HashSet<string> none = [];
        Assert.Equal("page-2", SearchEditMapping.DeriveKey("Page", none));
        Assert.Equal("sort-2", SearchEditMapping.DeriveKey("Sort", none));
        Assert.Equal("q-2", SearchEditMapping.DeriveKey("Q", none));
        Assert.Equal("f-2024-year", SearchEditMapping.DeriveKey("2024 Year", none));
        Assert.Equal("f", SearchEditMapping.DeriveKey("__", none));
        Assert.Equal("gr-e", SearchEditMapping.DeriveKey("Größe", none));
        Assert.Equal(new string('a', 40), SearchEditMapping.DeriveKey(new string('A', 60), none));
        Assert.Equal(new string('a', 38) + "-2", SearchEditMapping.DeriveKey(new string('A', 60), new HashSet<string> { new('a', 40) }));
        Assert.Equal("price-3", SearchEditMapping.DeriveKey("Price", new HashSet<string> { "price", "price-2" }));
    }

    // Bug: an index without a registered document exposes an internal stored field to visitors through the result mapping.
    [Fact]
    public void WithoutARegisteredDocument_OnlyTheDefaultMappingIsAccepted()
    {
        var fallback = SuiteDocumentCatalog.Fallback;
        var custom = Journal();
        custom.ShowOnly = "[]";
        custom.Filters = "[]";
        custom.Sorts = "[]";
        custom.TitleField = "Code";
        var plain = Journal();
        plain.ShowOnly = "[]";
        plain.Filters = "[]";
        plain.Sorts = "[]";
        plain.TitleField = "Title";

        var refused = SearchEditMapping.Prepare(custom, null, fallback);

        Assert.Equal(["hits.title"], refused.Errors.Select(error => error.Path));
        Assert.Equal(("Title", "Url", (string?)null), SearchEditMapping.HitFields(refused));
        Assert.Empty(SearchEditMapping.Prepare(plain, null, fallback).Errors);
    }

    // Bug: the admin is told visitors still get a search the runtime skips, or a bad row breaks the listing.
    [Fact]
    public void Status_SaysWhatVisitorsGet_ByPrecedence_AndTheListingNeverThrowsOnABadRow()
    {
        var catalog = SuiteDocumentCatalog<ProductDocument>.Instance;
        var code = new SuiteCodeSearchNames(["Store"]);
        const string Valid = """{"v":1,"pageSize":10,"showOnly":[{"field":"Brand","values":["Hart"]}],"filters":[{"key":"maker","field":"Brand","kind":"values","label":"Maker"}],"sorts":[{"key":"p","field":"Price","direction":"ascending"}]}""";
        const string BrokenShowOnly = """{"v":1,"pageSize":10,"showOnly":[{"field":"Gone","values":["x"]}]}""";
        const string BrokenFilter = """{"v":1,"pageSize":10,"filters":[{"key":"gone","field":"Gone","kind":"values"}]}""";

        Assert.Equal(new SearchSummary("Hart", "Active"), SearchEditMapping.Summarize("Journal", Valid, catalog, code));
        Assert.Equal("Not served", SearchEditMapping.Summarize("Journal", BrokenShowOnly, catalog, code).Status);
        Assert.Equal(new SearchSummary("All documents", "Needs attention"), SearchEditMapping.Summarize("Journal", BrokenFilter, catalog, code));
        Assert.Equal("Shadowed by code", SearchEditMapping.Summarize("store", BrokenShowOnly, catalog, code).Status);
        // The last: a result field its developer no longer marks for display, as after a CI/CD restore.
        foreach (string? broken in new[] { "{", """{"v":2}""", """{"v":1,"filters":[null,{"kind":"values"}],"showOnly":[{"field":"Brand"}]}""", null, "[]", """{"v":1,"hits":{"summary":"Projects"}}""" })
        {
            Assert.Equal("Not served", SearchEditMapping.Summarize("Journal", broken, catalog, code).Status);
        }
    }

    // Bug: the editor offers fields the developer never marked for display, or a stored search refused for one opens without saying where.
    [Fact]
    public void ResultFields_OfferOnlyFieldsMarkedForDisplay_AndAStoredRefusalIsExplainedUnderItsField()
    {
        var catalog = SuiteDocumentCatalog<ProductDocument>.Instance;
        var check = StoredSearch.Check(StoredSearch.Read("""{"v":1,"hits":{"summary":"Projects"}}""").Model!, catalog);

        Assert.Equal(["Title", "Brand", "Code", "Url"], SearchEditPageBase.ResultFieldOptions(catalog, true, nameof(SearchEditModel.TitleField)).Select(option => option.Value));
        Assert.Equal(["", "Title", "Brand", "Code", "Url"], SearchEditPageBase.ResultFieldOptions(catalog, true, nameof(SearchEditModel.SummaryField)).Select(option => option.Value));
        Assert.Contains("Projects", SearchEditPageBase.ResultFieldProblem(check, nameof(SearchEditModel.SummaryField)), StringComparison.Ordinal);
        Assert.Null(SearchEditPageBase.ResultFieldProblem(check, nameof(SearchEditModel.TitleField)));
    }

    // Bug: the highest date drops its own day, or documents of the next day slip in.
    [Fact]
    public void DateBounds_SaveAsTheFirstTickOfTheLowestDay_AndTheLastTickOfTheHighest()
    {
        var draft = Journal();
        draft.Filters = """[{"field":"Added","kind":"range","min":"2026-01-01","max":"2026-06-30"}]""";

        var saved = SearchEditMapping.Prepare(draft, null, SuiteDocumentCatalog<ProductDocument>.Instance);

        Assert.Empty(saved.Errors);
        var bounds = Assert.Single(saved.Model!.Filters!)!;
        Assert.Equal(new DateTime(2026, 1, 1).Ticks, bounds.Min);
        Assert.Equal(new DateTime(2026, 7, 1).Ticks - 1, bounds.Max);
    }

    // Bug: date limits drift by a day each time a search is opened and saved, or ticks reach the browser, which rounds them into the next day.
    [Fact]
    public void StoredDateBounds_LoadAsIsoDates_AndSaveBackAsTheSameJson()
    {
        var catalog = SuiteDocumentCatalog<ProductDocument>.Instance;
        string json = StoredSearch.Write(new StoredSearchModel
        {
            PageSize = 10,
            Hits = new StoredSearchHits(),
            ShowOnly = [],
            Filters = [new StoredSearchFilter("added", "Added", SuiteFilterKinds.Range, null, new DateTime(2026, 1, 1).Ticks, new DateTime(2026, 7, 1).Ticks - 1)],
            Sorts = [],
        }).Json!;

        var form = Load(json);

        using var filters = JsonDocument.Parse(form.Filters);
        Assert.Equal(("2026-01-01", "2026-06-30"), (filters.RootElement[0].GetProperty("min").GetString(), filters.RootElement[0].GetProperty("max").GetString()));
        Assert.Equal(json, SearchEditMapping.Prepare(SearchEditMapping.ToArguments(form), StoredSearch.Read(json).Model, catalog).Json);

        // No date has these ticks: the search still opens, and the bound is refused instead of replaced.
        var outside = Load("""{"v":1,"pageSize":10,"filters":[{"key":"added","field":"Added","kind":"range","max":9000000000000000000}]}""");
        Assert.Equal(["filters[0].max"], SearchEditMapping.Prepare(SearchEditMapping.ToArguments(outside), null, catalog).Errors.Select(error => error.Path));

        SearchEditModel Load(string definition) => SearchEditMapping.FromStored(new StoredSearchRow(1, "Journal", definition, DateTime.UnixEpoch), StoredSearch.Read(definition), catalog);
    }

    // Bug: a half-typed year becomes the limit, and the filter finds nothing.
    [Theory]
    [InlineData("min", "0002-06-30", false)]
    [InlineData("max", "0026-06-30", false)]
    [InlineData("max", "0999-12-31", false)]
    [InlineData("min", "1000-01-01", true)]
    public void ADateBoundBeforeTheYear1000_IsRefusedAtItsOwnPath(string side, string value, bool accepted)
    {
        var draft = Journal();
        draft.Filters = $$"""[{"field":"Brand","kind":"values"},{"field":"Added","kind":"range","{{side}}":"{{value}}"}]""";

        var prepared = SearchEditMapping.Prepare(draft, null, SuiteDocumentCatalog<ProductDocument>.Instance);

        Assert.Equal(accepted, prepared.Json is not null);
        Assert.Equal(accepted ? [] : [($"filters[1].{side}", "Enter the year with four digits.")], prepared.Errors.Select(error => (error.Path, error.Message)));
    }

    // Bug: a row that repeats a JSON member crashes the save instead of being refused.
    [Fact]
    public void AFilterRowWithARepeatedMember_IsRefusedAtTheList()
    {
        var draft = Journal();
        draft.Filters = """[{"field":"Brand","field":"Price","kind":"values"}]""";

        var refused = SearchEditMapping.Prepare(draft, null, SuiteDocumentCatalog<ProductDocument>.Instance);

        Assert.Null(refused.Json);
        Assert.Equal("filters", Assert.Single(refused.Errors).Path);
    }

    // The date picker sends only whole dates; these values come from a changed request or a stored definition no date fits.
    // Bug: a date limit that is no date is saved as no limit, or crashes the save.
    [Theory]
    [InlineData("min", "\"soon\"")]
    [InlineData("max", "\"2026-02-30\"")]
    [InlineData("max", "\"06/30/2026\"")]
    [InlineData("min", "638000000000000000")]
    public void ADateBoundThatIsNoIsoDate_IsRefusedAtItsOwnPath(string side, string value)
    {
        var draft = Journal();
        draft.Filters = $$"""[{"field":"Brand","kind":"values"},{"field":"Added","kind":"range","{{side}}":{{value}}}]""";

        var refused = SearchEditMapping.Prepare(draft, null, SuiteDocumentCatalog<ProductDocument>.Instance);

        Assert.Null(refused.Json);
        Assert.Equal($"filters[1].{side}", Assert.Single(refused.Errors).Path);
    }

    // Bug: the date conversion also changes or refuses the bounds of number fields.
    [Fact]
    public void NumberBounds_LoadAndSaveUnchanged()
    {
        var catalog = SuiteDocumentCatalog<ProductDocument>.Instance;
        var draft = Journal();
        draft.Filters = """[{"field":"Price","kind":"range","min":1.5,"max":2026},{"field":"Stock","kind":"range","min":3}]""";

        var saved = SearchEditMapping.Prepare(draft, null, catalog);
        var form = SearchEditMapping.FromStored(new StoredSearchRow(1, "Journal", saved.Json!, DateTime.UnixEpoch), StoredSearch.Read(saved.Json), catalog);

        Assert.Equal([(1.5m, 2026m), (3m, null)], saved.Model!.Filters!.Select(row => (row!.Min, row.Max)));
        using var filters = JsonDocument.Parse(form.Filters);
        Assert.Equal((1.5m, 2026m), (filters.RootElement[0].GetProperty("min").GetDecimal(), filters.RootElement[0].GetProperty("max").GetDecimal()));
        Assert.Equal(saved.Json, SearchEditMapping.Prepare(SearchEditMapping.ToArguments(form), saved.Model, catalog).Json);
    }

    // Bug: a marketer reads a JSON path instead of the name of the field to fix.
    [Theory]
    [InlineData("name", "Name: ")]
    [InlineData("pageSize", "Results per page: ")]
    [InlineData("track", "Record searches in Search reports: ")]
    [InlineData("hits.title", "Title field: ")]
    [InlineData("hits.url", "Link field: ")]
    [InlineData("hits.summary", "Summary field: ")]
    [InlineData("showOnly", "Show only: ")]
    [InlineData("showOnly[0].values", "Show only, condition 1: ")]
    [InlineData("showOnly[0].values[1]", "Show only, condition 1: ")]
    [InlineData("filters", "Filters for visitors: ")]
    [InlineData("filters[1].min", "Filters for visitors, filter 2: ")]
    [InlineData("filters[9]", "Filters for visitors, filter 10: ")]
    [InlineData("sorts", "Sort: ")]
    [InlineData("sorts[0].label", "Sort, option 1: ")]
    [InlineData("definition", "")]
    [InlineData("v", "")]
    [InlineData("filtersOld[0]", "")]
    public void ProblemMessages_NameTheFieldAsTheFormDoes_NeverAJsonPath(string path, string label)
    {
        RuleError[] errors = [new(path, "Broken.")];

        string notice = Assert.Single(SearchEditPageBase.Notices("Journal", new StoredSearchRead(null, errors), null, new SuiteCodeSearchNames([]))).Text;
        string save = SearchEditPageBase.ShowUnderFields([], errors);

        Assert.Contains($": {label}Broken. ", notice, StringComparison.Ordinal);
        Assert.Equal($"{SearchEditPageBase.InvalidMessage} {label}Broken.", save);
    }

    /// <summary>A journal draft: Hart only, Title and Url, a Maker filter on Brand and a cheapest-first sort.</summary>
    internal static SearchDraftArguments Journal() => new()
    {
        Name = "Journal",
        PageSize = 10,
        Track = true,
        TitleField = "Title",
        UrlField = "Url",
        ShowOnly = """[{"field":"Brand","values":["Hart"]}]""",
        Filters = """[{"field":"Brand","kind":"values","label":"Maker"}]""",
        Sorts = """[{"field":"Price","direction":"ascending","label":"Cheapest"}]""",
    };

    /// <summary>The Preview arguments of a draft and a query.</summary>
    internal static SearchPreviewArguments Previewing(SearchDraftArguments draft, string query) => new()
    {
        Name = draft.Name,
        PageSize = draft.PageSize,
        Track = draft.Track,
        TitleField = draft.TitleField,
        UrlField = draft.UrlField,
        SummaryField = draft.SummaryField,
        ShowOnly = draft.ShowOnly,
        Filters = draft.Filters,
        Sorts = draft.Sorts,
        Query = query,
    };

    /// <summary>The create page of <see cref="IndexId"/> over the host's services; it reads no database.</summary>
    /// <param name="host">The host whose search services the page uses.</param>
    /// <param name="languages">The languages the page's index lists; none when null.</param>
    internal static SearchCreatePage Page(Host host, IEnumerable<string>? languages = null) => new(
        null!, null!, new IndexById(languages), null!, null!, null!,
        host.App.Services.GetRequiredService<ISuiteSearchService>(),
        host.App.Services.GetRequiredService<ISuiteSearchBinder>(),
        new NoEventLog(),
        host.App.Services)
    { IndexIdentifier = IndexId };

    /// <summary>A host over <see cref="Products"/> with the product document registered, serving the given stored searches at <c>/titles/{name}</c>.</summary>
    /// <param name="rows">The stored rows.</param>
    /// <param name="strategy">Sets the registration's options, such as its search service.</param>
    /// <param name="services">Adds the test's services.</param>
    internal static Task<Host> Start(Func<IEnumerable<SuiteStoredSearchRow>> rows, Action<SuiteStrategyDocumentOptions>? strategy = null, Action<IServiceCollection>? services = null) =>
        Host.Start(
            map: app => app.MapGet("/titles/{name}", async (HttpContext context, string name) =>
                Results.Json((await context.RequestServices.GetRequiredService<SuiteSearchPages>().GetAsync(context, name)).Hits.Select(hit => hit.Title).ToList())),
            index: Index,
            searcher: Searcher,
            services: collection =>
            {
                collection
                    .AddLuceneSuiteStrategyDocument<DefaultLuceneIndexingStrategy, ProductDocument>(strategy)
                    .AddSingleton<SuiteStoredSearches>(provider => new FixedStoredSearches(provider, rows));
                services?.Invoke(collection);
            });

    /// <summary>Resolves <see cref="IndexId"/> and <see cref="Index"/> only, listing <paramref name="languages"/> when given.</summary>
    internal sealed class IndexById(IEnumerable<string>? languages = null) : ILuceneIndexManager
    {
        private readonly LuceneIndex index = TestIndexes.Named(Index, typeof(DefaultLuceneIndexingStrategy), SuiteDocumentWriterTests.Analyzer, languages);

        public LuceneIndex? GetIndex(int identifier) => identifier == IndexId ? index : null;

        public LuceneIndex? GetIndex(string indexName) => indexName == Index ? index : null;

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }

    /// <summary>Discards event log entries.</summary>
    internal sealed class NoEventLog : IEventLogService
    {
        public void LogEvent(EventLogData eventLogData)
        {
        }
    }
}

/// <summary>
/// The admin Searches editor's commands over a real in-memory index. The edit pages need Kentico's container, so these run with the database
/// tests; they read and write no rows.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class SearchAdminCommandTests
{
    /// <summary>Starts Kentico, whose container the edit pages resolve form services from.</summary>
    public SearchAdminCommandTests() => _ = DatabaseTestHost.KenticoServices.Value;

    // Bug: Preview shows documents the show-only rows exclude, differs from what visitors get, or records admin previews in Search reports.
    [DatabaseFact]
    public async Task Preview_RunsTheDraftAsVisitorsGetIt_WithShowOnly_AndSamplePreviewAndValuesRecordNothing()
    {
        var rows = new List<SuiteStoredSearchRow>();
        await using var host = await SearchAdminTests.Start(() => rows);
        var page = SearchAdminTests.Page(host);
        var draft = SearchAdminTests.Journal();

        var preview = (await page.Preview(SearchAdminTests.Previewing(draft, "chisel mallet gouge"))).Result;
        await page.SampleDocuments(draft);
        await page.FieldValues(new SearchFieldValuesArguments { Field = "Brand" });

        Assert.Null(preview.Error);
        Assert.Equal(["Mallet", "Oak chisel"], preview.Hits.Select(hit => hit.Title).Order());
        var brand = Assert.Single(preview.Filters, filter => filter.Kind == "values");
        Assert.Equal(("brand", "Maker"), (brand.Name, brand.Label));
        Assert.Contains(Assert.Single(preview.Filters, filter => filter.Kind == "sort").Options!, option => (option.Value, option.Label) == ("price", "Cheapest"));
        Assert.Empty(host.Drain());

        // The same draft saved and served to a visitor gives the same results; the visitor's search is recorded, so recording works in this host.
        rows.Add(new SuiteStoredSearchRow(1, "Journal", SearchAdminTests.Index, SearchEditMapping.Prepare(draft, null, SuiteDocumentCatalog<ProductDocument>.Instance).Json!));
        var served = await host.Client.GetFromJsonAsync<List<string?>>("/titles/Journal?q=chisel%20mallet%20gouge", JsonSerializerOptions.Web);
        Assert.Equal(preview.Hits.Select(hit => hit.Title), served!);
        Assert.Single(host.Drain());
    }

    // Bug: the admin previews documents the strategy's access filter hides from visitors, or a preview through that service is recorded.
    [DatabaseFact]
    public async Task PreviewAndSample_OnAStrategyWithItsOwnSearchService_RunThroughIt_AndRecordNothing()
    {
        await using var host = await SearchAdminTests.Start(() => [], o => o.UseSearch<SuiteStoredSearchTests.CrownOnlySearch>());
        var page = SearchAdminTests.Page(host);
        var draft = SearchAdminTests.Journal();
        draft.ShowOnly = "[]";

        var preview = (await page.Preview(SearchAdminTests.Previewing(draft, "chisel mallet gouge"))).Result;
        var sample = (await page.SampleDocuments(draft)).Result;

        Assert.Null(preview.Error);
        Assert.Equal(["Carving gouge"], preview.Hits.Select(hit => hit.Title));
        Assert.Equal(["Carving gouge"], sample.Hits.Select(hit => hit.Title));
        Assert.Empty(host.Drain());
    }

    // Bug: every Preview or sample leaks one instance of a strategy search service that holds resources.
    [DatabaseFact]
    public async Task PreviewAndSample_DisposeTheStrategySearchServiceTheyCreate()
    {
        await using var host = await SearchAdminTests.Start(() => [], o => o.UseSearch<SuiteStoredSearchTests.DisposableSearch>(),
            services => services.AddSingleton<SuiteStoredSearchTests.DisposableSearch.Log>());
        var page = SearchAdminTests.Page(host);
        var draft = SearchAdminTests.Journal();

        await page.Preview(SearchAdminTests.Previewing(draft, "chisel"));
        await page.SampleDocuments(draft);

        var created = host.App.Services.GetRequiredService<SuiteStoredSearchTests.DisposableSearch.Log>().Created;
        Assert.NotEmpty(created);
        Assert.All(created, search => Assert.True(search.Disposed));
    }

    // Bug: Preview ignores its language and shows every language's documents, or searches a language the index does not list as every language.
    [DatabaseFact]
    public async Task Preview_SearchesTheChosenLanguage_AndRefusesOneTheIndexDoesNotList()
    {
        await using var host = await SearchAdminTests.Start(() => []);
        var page = SearchAdminTests.Page(host, ["en", "de"]);
        var index = (CountingSearch)host.App.Services.GetRequiredService<ILuceneSearchService>();
        async Task<SearchPreviewResult> Preview(string? language)
        {
            var arguments = SearchAdminTests.Previewing(SearchAdminTests.Journal(), "chisel mallet gouge");
            arguments.LanguageName = language;
            return (await page.Preview(arguments)).Result;
        }

        var every = await Preview(null);
        // The host's documents carry no language, so a search limited to one finds none.
        var german = await Preview("DE");
        int before = index.Calls;
        var unknown = await Preview("fr");

        Assert.NotEmpty(every.Hits);
        Assert.Null(german.Error);
        Assert.Empty(german.Hits);
        Assert.Equal("This index does not hold the language \"fr\".", unknown.Error);
        Assert.Equal(before, index.Calls);
    }

    // Bug: Preview runs a search the runtime skips, or an over-long query throws instead of answering.
    [DatabaseFact]
    public async Task Preview_OfADraftThatCantBeServed_OrOfAnOverLongQuery_RunsNothing()
    {
        await using var host = await SearchAdminTests.Start(() => []);
        var page = SearchAdminTests.Page(host);
        var index = (CountingSearch)host.App.Services.GetRequiredService<ILuceneSearchService>();
        int before = index.Calls;

        var unservable = SearchAdminTests.Journal();
        unservable.ShowOnly = """[{"field":"Title","values":["Mallet"]}]""";
        var refused = (await page.Preview(SearchAdminTests.Previewing(unservable, "mallet"))).Result;
        var tooLong = (await page.Preview(SearchAdminTests.Previewing(SearchAdminTests.Journal(), new string('a', 257)))).Result;

        Assert.StartsWith("This search can't be served: Show only, condition 1: ", refused.Error, StringComparison.Ordinal);
        Assert.Contains(refused.Errors, error => error.Path == "showOnly[0]");
        Assert.Empty(refused.Hits);
        Assert.Equal(SearchEditPageBase.QueryTooLongMessage, tooLong.Error);
        Assert.Equal(before, index.Calls);
    }

    // Bug: the sample shows documents the search can't return, most of all while the conditions are incomplete.
    [DatabaseFact]
    public async Task Sample_ShowsOnlyDocumentsThatMatchShowOnly_AndANoteInsteadOfTheWholeIndex()
    {
        await using var host = await SearchAdminTests.Start(() => []);
        var page = SearchAdminTests.Page(host);

        async Task<SearchSampleResult> Sample(string showOnly, string filters = "[]")
        {
            var draft = SearchAdminTests.Journal();
            draft.ShowOnly = showOnly;
            draft.Filters = filters;
            return (await page.SampleDocuments(draft)).Result;
        }

        const string Hart = """[{"field":"Brand","values":["Hart"]}]""";
        // The second: a problem elsewhere in the form doesn't stop the sample.
        foreach (string filters in new[] { "[]", """[{"field":"Added","kind":"range","min":"soon"}]""" })
        {
            var sample = await Sample(Hart, filters);
            Assert.Equal(["Mallet", "Oak chisel"], sample.Hits.Select(hit => hit.Title).Order());
            Assert.Null(sample.Note);
        }

        foreach (string invalid in new[] { """[{"field":"Brand","values":[]}]""", """[{"field":"","values":[]}]""", """[{"field":"Gone","values":["x"]}]""", """[{"field":"Brand","values":"Hart"}]""", "{}", "[" })
        {
            var sample = await Sample(invalid);
            Assert.Equal((0, SearchEditPageBase.SampleIncompleteMessage, (string?)null), (sample.Hits.Count, sample.Note, sample.Error));
        }

        var none = await Sample("""[{"field":"Brand","values":["Nobody"]}]""");
        Assert.Equal((0, SearchEditPageBase.SampleEmptyMessage), (none.Hits.Count, none.Note));
        Assert.Empty(host.Drain());
    }

    // Bug: on an index without a document definition the editor is sent to conditions that are not on screen.
    [DatabaseFact]
    public async Task Sample_OnAnIndexWithoutADocumentDefinition_NamesThatCause()
    {
        await using var host = await Host.Start(index: SearchAdminTests.Index, searcher: SearchAdminTests.Searcher);

        var sample = (await SearchAdminTests.Page(host).SampleDocuments(SearchAdminTests.Journal())).Result;

        Assert.Empty(sample.Hits);
        Assert.Contains("document definition", sample.Note, StringComparison.Ordinal);
        Assert.Contains(nameof(DefaultLuceneIndexingStrategy), sample.Note, StringComparison.Ordinal);
    }

    // Bug: script or another site's address runs from the admin, or a field outside the draft's checked mapping reaches the admin.
    [DatabaseFact]
    public async Task SampleAndPreview_ReturnOnlyTheCheckedMapping_AndOnlySafeLinks()
    {
        await using var host = await SearchAdminTests.Start(() => []);
        var page = SearchAdminTests.Page(host);
        var mapped = SearchAdminTests.Journal();
        mapped.TitleField = "Code";
        mapped.ShowOnly = "[]";

        var sample = (await page.SampleDocuments(mapped)).Result;
        var preview = (await page.Preview(SearchAdminTests.Previewing(mapped, "chisel"))).Result;
        var unmapped = SearchAdminTests.Journal();
        unmapped.TitleField = "Secret";
        unmapped.ShowOnly = "[]";
        var fallback = (await page.SampleDocuments(unmapped)).Result;

        Assert.Equal(
            [("OC-1", "/tools/oak-chisel"), ("M-2", null), ("CG-3", null)],
            sample.Hits.Select(hit => (hit.Title, hit.Url)).OrderBy(hit => hit.Title == "OC-1" ? 0 : hit.Title == "M-2" ? 1 : 2));
        Assert.Equal(("OC-1", "/tools/oak-chisel"), (Assert.Single(preview.Hits).Title, preview.Hits[0].Url));
        Assert.Equal(["Carving gouge", "Mallet", "Oak chisel"], fallback.Hits.Select(hit => hit.Title).Order());
        Assert.All(new[] { "javascript:alert(1)", "//evil.example", "/\\evil.example", " /x", "/x\n", "ftp://host/x", "data:text/html,x" }, link => Assert.Null(SearchEditMapping.SafeLink(link)));
        Assert.Equal(["/a", "https://site.example/b", "/c"], new[] { "/a", "https://site.example/b", "~/c" }.Select(SearchEditMapping.SafeLink));
    }

    // Bug: the value picker reads an internal or analyzed field, or returns more than it should.
    [DatabaseFact]
    public async Task FieldValues_ReadOnlyListFieldsOfTheCatalog_TopByCount_AndSearchAllValues()
    {
        await using var host = await SearchAdminTests.Start(() => []);
        var page = SearchAdminTests.Page(host);

        async Task<SearchFieldValuesResult> Values(string field, string? search = null) =>
            (await page.FieldValues(new SearchFieldValuesArguments { Field = field, Search = search })).Result;

        Assert.Equal([("Hart", 2), ("Crown", 1)], (await Values("Brand")).Values.Select(value => (value.Value, value.Count)));
        Assert.Equal([("Crown", 1)], (await Values("Brand", "ROW")).Values.Select(value => (value.Value, value.Count)));
        Assert.Equal([(SuiteDocumentWriterTests.ProductType, 3)], (await Values(nameof(SuiteDocument.ContentTypeName))).Values.Select(value => (value.Value, value.Count)));
        foreach (string field in new[] { "Title", "Secret", "Price", "Nope", "" })
        {
            var refused = await Values(field);
            Assert.Equal((SearchEditPageBase.UnknownFieldMessage, 0), (refused.Error, refused.Values.Count));
        }

        var tooLong = await Values("Brand", new string('a', 257));
        Assert.Equal((SearchEditPageBase.ValueSearchTooLongMessage, 0), (tooLong.Error, tooLong.Values.Count));
    }

    // Bug: the value picker warns about a value it just doesn't list, or a request makes the server look up any number of values.
    [DatabaseFact]
    public async Task FieldValues_NameTheCheckedValuesNoDocumentHas_AndLookUpNoMoreThanAConditionCanUse()
    {
        await using var host = await SearchAdminTests.Start(() => []);
        var page = SearchAdminTests.Page(host);

        async Task<SearchFieldValuesResult> Check(string field, params string[] values) =>
            (await page.FieldValues(new SearchFieldValuesArguments { Field = field, Search = "row", Check = values })).Result;

        var result = await Check("Brand", "Hart", "hart", "Workshop");
        Assert.Equal(["Crown"], result.Values.Select(value => value.Value));
        Assert.Equal(["hart", "Workshop"], result.Missing);

        Assert.Equal(["Workshop"], (await Check("Brand", new string('a', SuiteShowOnly.MaxValueLength + 1), "", null!, "Workshop")).Missing);
        string[] many = [.. Enumerable.Range(0, 100).Select(i => $"Value {i}")];
        Assert.Equal(many.Take(SuiteShowOnly.MaxValues + 1), (await Check("Brand", many)).Missing);

        var refused = await Check("Secret", "Workshop");
        Assert.Equal((SearchEditPageBase.UnknownFieldMessage, 0), (refused.Error, refused.Missing.Count));
    }

}
