using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Admin.UIPages;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class QueryTesterFilterTests
{
    private const string Index = "tester-filters";
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);

    // i = 0..9: Kind tools (even) / toys (odd); Stock = i; Price = 5 * i; Ticks = i * 10^12; Weight = i / 2; Added = 2026-01-0i;
    // Summary on even i; Audience public for i < 5, members otherwise.
    private static readonly IndexSearcher Searcher = Build();

    [Fact]
    public void Rows_MapToFiltersAccessFilterAndSort_ThatSearchAsTheSiteWould()
    {
        var arguments = new QueryTesterArguments
        {
            PageSize = 20,
            Filters =
            [
                Row("equals", value: "tools", field: "Kind"),
                Row("exists", field: "Summary"),
                Row("between", "int32", from: "2", field: "Stock"),
                Row("between", "double", from: "0", to: "40.5", field: "Price"),
                Row("between", "text", from: "2026-01-00", to: "2026-01-09", field: "Added"),
                Row("between", "int64", to: "8000000000000", field: "Ticks"),
                Row("between", "single", from: "1", field: "Weight"),
                Row("equals", value: "public", field: "Audience", access: true),
            ],
            Sort = new QueryTesterSort { Field = "Price", Type = "double", Descending = true },
        };

        var request = QueryTesterPage.Request(arguments, Index);
        var response = Search(request);

        // tools ∧ summary ∧ stock ≥ 2 ∧ price ≤ 40.5 ∧ weight ≥ 1 → 2, 4, 6, 8; access (public: i < 5) → 2, 4; price descending.
        Assert.Equal([4, 2], Ids(response));
        Assert.Equal(7, request.Filters.Count);
        Assert.NotNull(request.AccessFilter);
    }

    [Fact]
    public void NoAccessRow_LeavesAccessFilterNull_AndBlankSortField_SortsByRelevance()
    {
        var request = QueryTesterPage.Request(new QueryTesterArguments { Filters = [Row("exists", field: "Kind")], Sort = new QueryTesterSort { Field = " ", Type = "int32" } }, Index);

        Assert.Null(request.AccessFilter);
        Assert.Null(request.Sort);
        Assert.Single(request.Filters);
        Assert.Empty(QueryTesterPage.Request(new QueryTesterArguments(), Index).Filters);
    }

    [Theory]
    [InlineData("blankField", null)]
    [InlineData("longField", null)]
    [InlineData("badCondition", "Kind")]
    [InlineData("badType", "Stock")]
    [InlineData("notANumber", "Stock")]
    [InlineData("decimalInt", "Stock")]
    [InlineData("overflow", "Stock")]
    [InlineData("nan", "Price")]
    [InlineData("infinity", "Price")]
    [InlineData("fromAfterTo", "Stock")]
    [InlineData("noBounds", "Stock")]
    [InlineData("equalsWithoutValue", "Kind")]
    [InlineData("nullRow", null)]
    [InlineData("tooMany", null)]
    [InlineData("sortType", "Price")]
    public void InvalidRows_AreRejectedNamingTheField(string scenario, string? field)
    {
        var arguments = scenario switch
        {
            "blankField" => With(Row("exists", field: " ")),
            "longField" => With(Row("exists", field: new string('f', 101))),
            "badCondition" => With(Row("contains", value: "x", field: "Kind")),
            "badType" => With(Row("between", "decimal", from: "1", field: "Stock")),
            "notANumber" => With(Row("between", "int32", from: "ten", field: "Stock")),
            "decimalInt" => With(Row("between", "int32", from: "1.5", field: "Stock")),
            "overflow" => With(Row("between", "int32", to: "3000000000", field: "Stock")),
            "nan" => With(Row("between", "double", from: "NaN", field: "Price")),
            "infinity" => With(Row("between", "double", to: "Infinity", field: "Price")),
            "fromAfterTo" => With(Row("between", "int32", from: "5", to: "3", field: "Stock")),
            "noBounds" => With(Row("between", "int32", from: " ", to: "", field: "Stock")),
            "equalsWithoutValue" => With(Row("equals", value: "", field: "Kind")),
            "nullRow" => new QueryTesterArguments { Filters = [null] },
            "tooMany" => new QueryTesterArguments { Filters = [.. Enumerable.Range(0, 21).Select(_ => Row("exists", field: "Kind"))] },
            "sortType" => new QueryTesterArguments { Sort = new QueryTesterSort { Field = "Price", Type = "number" } },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };

        var exception = Assert.ThrowsAny<ArgumentException>(() => QueryTesterPage.Request(arguments, Index));

        if (field is not null)
        {
            Assert.Contains(field, QueryTesterPage.ValidationMessage(exception));
        }
    }

    [Fact]
    public async Task SearchCommand_ReturnsTheErrorMessage_ForInvalidRowsAndUnknownFields()
    {
        var invalid = await Tester(new FailingWhenCalled()).Search(With(Row("between", "int32", from: "ten", field: "Stock")));
        var unknown = await Tester(new SearchingService()).Search(With(Row("exists", field: "Colour")));

        Assert.Contains("Stock", invalid.Result.Error);
        Assert.Contains("Colour", unknown.Result.Error);
    }

    private static QueryTesterFilter Row(string condition, string? type = null, string? value = null, string? from = null, string? to = null, string field = "Kind", bool access = false) =>
        new() { Field = field, Condition = condition, Type = type, Value = value, From = from, To = to, Access = access };

    private static QueryTesterArguments With(QueryTesterFilter row) => new() { Filters = [row] };

    private static int[] Ids(SuiteSearchResponse response) => [.. response.Hits.Select(hit => int.Parse(hit.Fields["Id"][0]))];

    private static SuiteSearchResponse Search(SuiteSearchRequest request)
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        return new SearchExecutor(new DefaultSearchQueryFactory(Options.Create(options)), EffectiveIndexSettings.Defaults(options, Index))
            .Search(request, Analyzer, Searcher);
    }

    private static QueryTesterPage Tester(ISuiteSearchService search) =>
        new(new SingleIndex(), new ServiceCollection().BuildServiceProvider(), search, null!, null!, null!, null!, null!, null!, null!, null!) { IndexIdentifier = SingleIndex.Id };

    private static IndexSearcher Build()
    {
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            for (int i = 0; i < 10; i++)
            {
                var document = new Document
                {
                    new StringField(BaseDocumentProperties.ITEM_GUID, Guid.NewGuid().ToString(), Field.Store.YES),
                    new StoredField("Id", i),
                    new TextField("Title", $"product number {i}", Field.Store.YES),
                    new StringField("Kind", i % 2 == 0 ? "tools" : "toys", Field.Store.YES),
                    new StringField("Audience", i < 5 ? "public" : "members", Field.Store.YES),
                    new Int32Field("Stock", i, Field.Store.YES),
                    new DoubleField("Price", 5.0 * i, Field.Store.YES),
                    new Int64Field("Ticks", i * 1_000_000_000_000L, Field.Store.YES),
                    new SingleField("Weight", i / 2f, Field.Store.YES),
                    new StringField("Added", $"2026-01-0{i}", Field.Store.YES),
                };
                if (i % 2 == 0)
                {
                    document.Add(new TextField("Summary", "has a summary", Field.Store.NO));
                }

                writer.AddDocument(document);
            }
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    /// <summary>Fails the test when the tester searches; invalid rows must be refused before any search.</summary>
    private sealed class FailingWhenCalled : ISuiteSearchService
    {
        /// <inheritdoc/>
        public Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request, CancellationToken cancellationToken = default) => throw new Xunit.Sdk.XunitException("The tester searched with invalid rows.");
    }

    /// <summary>Searches the in-memory index, as the Suite would with no rules.</summary>
    private sealed class SearchingService : ISuiteSearchService
    {
        /// <inheritdoc/>
        public Task<SuiteSearchResponse> SearchAsync(SuiteSearchRequest request, CancellationToken cancellationToken = default) => Task.FromResult(QueryTesterFilterTests.Search(request));
    }
}
