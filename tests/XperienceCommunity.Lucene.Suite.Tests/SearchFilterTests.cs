using System.Diagnostics;
using System.Text.Json;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit.Abstractions;

using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Stopwords;

namespace XperienceCommunity.Lucene.Suite.Tests;

[Collection(PerformanceCollection.Name)]
public sealed class SearchFilterTests(ITestOutputHelper output)
{
    private const string Index = "filters-test";
    private const string Category = "Category";
    private static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);

    // Ten products: i = 0..9; Kind alternates tools/toys; Stock = i; Price = 5 * i; Ticks = i * 10^12; Weight = i / 2; Summary on even i;
    // Added = "2026-01-0{i}"; Category facet: Coffee for i < 6, Tea otherwise; one "en" document each.
    private static readonly Product[] Products = [.. Enumerable.Range(0, 10).Select(i => new Product(Guid.NewGuid(), i))];

    [Fact]
    public void TypedFilters_NarrowHitsTotalsAndFacetCounts()
    {
        var index = Build(Products);
        var request = Request("product") with
        {
            Filters = [SuiteFilter.Equal("Kind", "tools"), SuiteFilter.DoubleRange("Price", 10, 35), SuiteFilter.Exists("Summary")],
        };

        var response = Search(index, request);

        // tools = even i; price 10..35 = i 2..7; summary = even i → i 2, 4, 6.
        Assert.Equal(Guids(2, 4, 6).Order(), response.Hits.Select(hit => hit.ItemGuid!.Value).Order());
        Assert.Equal(3, response.TotalHits);
        Assert.Equal(2, FacetCount(response, "Coffee"));
        Assert.Equal(1, FacetCount(response, "Tea"));
    }

    [Fact]
    public void Ranges_HonorInclusivityOpenEndsAndTheirFieldType()
    {
        var index = Build(Products);

        Assert.Equal(Ids(3, 4, 5), Matches(index, SuiteFilter.IntRange("Stock", 3, 5)));
        Assert.Equal(Ids(4), Matches(index, SuiteFilter.IntRange("Stock", 3, 5, minInclusive: false, maxInclusive: false)));
        Assert.Equal(Ids(8, 9), Matches(index, SuiteFilter.IntRange("Stock", 8, null)));
        Assert.Equal(Ids(0, 1), Matches(index, SuiteFilter.IntRange("Stock", null, 1)));
        Assert.Equal(Ids(2, 3), Matches(index, SuiteFilter.LongRange("Ticks", 2_000_000_000_000, 3_000_000_000_000)));
        Assert.Equal(Ids(2, 3), Matches(index, SuiteFilter.FloatRange("Weight", 1f, 1.5f)));
        Assert.Equal(Ids(1, 2), Matches(index, SuiteFilter.DoubleRange("Price", 5, 10)));
        Assert.Equal(Ids(3, 4, 5), Matches(index, SuiteFilter.TextRange("Added", "2026-01-03", "2026-01-05")));
        Assert.Equal(Ids(7, 8, 9), Matches(index, SuiteFilter.TextRange("Added", "2026-01-06", null, minInclusive: false)));

        // Lucene stores no numeric type: a range of the wrong type matches nothing, which is why the caller names the type.
        Assert.Empty(Matches(index, SuiteFilter.IntRange("Price", 0, 100)));
    }

    [Fact]
    public void FilterQuery_IntersectsWithoutChangingScores()
    {
        var index = Build(Products);
        var unfiltered = Search(index, Request("product"));

        var response = Search(index, Request("product") with { FilterQuery = new TermQuery(new Term("Kind", "toys")) });

        Assert.Equal(Guids(1, 3, 5, 7, 9).Order(), response.Hits.Select(hit => hit.ItemGuid!.Value).Order());
        Assert.All(response.Hits, hit => Assert.Equal(unfiltered.Hits.Single(other => other.ItemGuid == hit.ItemGuid).Score, hit.Score));
    }

    [Fact]
    public void PinOutsideFilters_IsDroppedWhenItsRuleRespectsFilters_AndShownWhenNot()
    {
        var index = Build(Products);
        var request = Request("product") with { Filters = [SuiteFilter.Equal("Kind", "tools")] };
        var toy = Products[3].Guid;

        var respecting = Search(index, request, Rule(pin: toy, respectFilters: true));
        var ignoring = Search(index, request, Rule(pin: toy, respectFilters: false));
        var raw = Search(index, Request("product") with { FilterQuery = new TermQuery(new Term("Kind", "tools")) }, Rule(pin: toy, respectFilters: true));

        Assert.DoesNotContain(respecting.Hits, hit => hit.ItemGuid == toy);
        Assert.Equal(5, respecting.TotalHits);
        Assert.DoesNotContain(raw.Hits, hit => hit.ItemGuid == toy);
        Assert.Equal(toy, ignoring.Hits[0].ItemGuid);
        Assert.Equal(6, ignoring.TotalHits);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void VisitorAccess_BindsEveryPin_WhateverTheRuleOption(bool respectFilters)
    {
        // P exists only in Czech; Q in English and Czech. Visitors may see English documents only.
        var p = Guid.NewGuid();
        var q = Guid.NewGuid();
        var index = Build([.. Products, new Product(p, 1, "cs"), new Product(q, 2, "cs"), new Product(q, 2, "en")]);
        var request = Request("product") with { VisitorAccess = TestAccess.Only(new TermQuery(new Term("LanguageName", "en"))) };

        var response = Search(index, request, Rule(pin: p, respectFilters: respectFilters), Rule(pin: q, respectFilters: respectFilters, id: 2, position: 2));

        Assert.DoesNotContain(response.Hits, hit => hit.ItemGuid == p);
        var pinned = Assert.Single(response.Hits, hit => hit.ItemGuid == q);
        Assert.Equal(["en"], pinned.Fields["LanguageName"]);
        Assert.Equal(11, response.TotalHits);
        Assert.Equal(11, FacetCount(response, "Coffee") + FacetCount(response, "Tea"));
        Assert.All(response.Hits, hit => Assert.Equal(["en"], hit.Fields["LanguageName"]));
    }

    [Fact]
    public void Sort_OrdersOrganicHitsAcrossPages_PinsKeepTheirPositions_AndScoresStayFilled()
    {
        var index = Build(Products);
        var sort = new Sort(new SortField("Price", SortFieldType.DOUBLE, reverse: true));
        var pin = Products[0].Guid;
        var unsorted = Search(index, Request("product"));

        var pages = Enumerable.Range(1, 4)
            .SelectMany(page => Search(index, Request("product") with { Sort = sort, Page = page, PageSize = 3 }, Rule(pin: pin, position: 2)).Hits)
            .ToList();
        var faceted = Search(index, Request("product") with { Sort = sort, Facets = new Dictionary<string, IReadOnlyList<string>> { [Category] = ["Coffee"] } });
        var plain = SearchPlain(index.Searcher, Request("product") with { Sort = sort });

        Assert.Equal(pin, pages[1].ItemGuid);
        Assert.Equal(Guids(9, 8, 7, 6, 5, 4, 3, 2, 1), pages.Where(hit => hit.ItemGuid != pin).Select(hit => hit.ItemGuid!.Value));
        Assert.Equal(Guids(5, 4, 3, 2, 1, 0), faceted.Hits.Select(hit => hit.ItemGuid!.Value));
        Assert.Equal(unsorted.TotalHits, plain.TotalHits);
        Assert.Equal(Guids(9, 8, 7, 6, 5, 4, 3, 2, 1, 0), plain.Hits.Select(hit => hit.ItemGuid!.Value));
        Assert.All(plain.Hits, hit => Assert.True(hit.Score > 0));
    }

    [Theory]
    [InlineData("unknownFilterField")]
    [InlineData("unknownSortField")]
    [InlineData("storedOnlyField")]
    [InlineData("nullFilter")]
    [InlineData("filtersNull")]
    public void InvalidFiltersAndSorts_ThrowArgumentException_NamingTheProblem(string scenario)
    {
        var index = Build(Products);
        var request = Request("product");
        request = scenario switch
        {
            "unknownFilterField" => request with { Filters = [SuiteFilter.Equal("Colour", "red")] },
            "unknownSortField" => request with { Sort = new Sort(new SortField("Colour", SortFieldType.STRING)) },
            "storedOnlyField" => request with { Filters = [SuiteFilter.Exists("Note")] },
            "nullFilter" => request with { Filters = [null!] },
            "filtersNull" => request with { Filters = null! },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };

        var exception = Assert.ThrowsAny<ArgumentException>(() => Search(index, request));

        if (scenario.StartsWith("unknown", StringComparison.Ordinal))
        {
            Assert.Contains("Colour", exception.Message);
        }
    }

    [Fact]
    public void TooManyFilters_AndBadFilterValues_AreRejected()
    {
        var index = Build(Products);

        Assert.Throws<ArgumentOutOfRangeException>(() => Search(index, Request("product") with { Filters = [.. Enumerable.Repeat(SuiteFilter.Exists("Kind"), 21)] }));
        Assert.Throws<ArgumentOutOfRangeException>(() => SuiteFilter.Equal("Kind", new string('x', 257)));
        Assert.Throws<ArgumentOutOfRangeException>(() => SuiteFilter.TextRange("Added", null, new string('x', 257)));
        Assert.Throws<ArgumentException>(() => SuiteFilter.IntRange("Stock", 5, 3));
        Assert.Throws<ArgumentException>(() => SuiteFilter.TextRange("Added", "b", "a"));
        Assert.ThrowsAny<ArgumentException>(() => SuiteFilter.Exists(" "));
        Assert.ThrowsAny<ArgumentException>(() => SuiteFilter.Equal("Kind", ""));
    }

    [Fact]
    public void FailingFilterQuery_Throws_NeverSearchesUnfiltered()
    {
        var index = Build(Products);

        Assert.ThrowsAny<Exception>(() => Search(index, Request("product") with { FilterQuery = new ThrowingQuery() }, Rule(pin: Products[0].Guid)));
        Assert.ThrowsAny<Exception>(() => Search(index, Request("product") with { VisitorAccess = TestAccess.Only(new ThrowingQuery()) }));
    }

    [Fact]
    public void RuleHidesAndBoosts_ApplyInsideTheFilteredSet()
    {
        var index = Build(Products);
        var request = Request("product") with { Filters = [SuiteFilter.Equal("Kind", "tools")] };
        var hidden = Products[2].Guid;
        var rule = new RuleDefinition(1, Index, 1, Publication.Always, [],
            new RuleActions([], [hidden], [new RuleBoost("Title", "8", 100)], null, true));

        var response = Search(index, request, rule);

        Assert.Equal(4, response.TotalHits);
        Assert.DoesNotContain(response.Hits, hit => hit.ItemGuid == hidden);
        Assert.Equal(Products[8].Guid, response.Hits[0].ItemGuid);
    }

    [Fact]
    public void DidYouMeanCheck_CountsOnlyDocumentsTheRestrictionAllows()
    {
        // "coffee" matches two Czech documents, "tea" one English document.
        var directory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        {
            foreach (var (title, language) in new[] { ("coffee", "cs"), ("coffee", "cs"), ("tea", "en") })
            {
                writer.AddDocument(new Document { new TextField("Title", title, Field.Store.YES), new StringField("LanguageName", language, Field.Store.YES) });
            }
        }

        var searcher = new IndexSearcher(DirectoryReader.Open(directory));
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        var factory = new DefaultSearchQueryFactory(Options.Create(options));

        var open = SearchExecutor.FindsMore(factory, Index, Analyzer, searcher, StopwordSet.Empty, "tea");
        var limited = SearchExecutor.FindsMore(factory, Index, Analyzer, searcher, StopwordSet.Empty, "tea", new TermQuery(new Term("LanguageName", "en")));

        Assert.True(open("coffee"));
        Assert.False(limited("coffee"));
    }

    [Fact]
    public void FiltersAndSort_StayFast()
    {
        var products = Enumerable.Range(0, 5000).Select(i => new Product(Guid.NewGuid(), i % 10)).ToArray();
        var index = Build(products);
        var request = Request("product") with
        {
            Filters = [SuiteFilter.Equal("Kind", "tools"), SuiteFilter.DoubleRange("Price", 10, 40), SuiteFilter.Exists("Summary")],
            Sort = new Sort(new SortField("Price", SortFieldType.DOUBLE)),
            Facets = new Dictionary<string, IReadOnlyList<string>> { [Category] = ["Coffee"] },
        };
        var rule = Rule(pin: products[1].Guid);
        Search(index, request, rule);

        var timings = Enumerable.Range(0, 50).Select(_ =>
        {
            long start = Stopwatch.GetTimestamp();
            Search(index, request, rule);
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }).Order().ToArray();

        double p95 = timings[(int)(timings.Length * 0.95) - 1];
        output.WriteLine($"5,000 documents, 3 filters + sort + facet + pin: p95 {p95:F2} ms");
        Assert.True(p95 < 50, $"p95 {p95:F2} ms");
    }

    private sealed record Product(Guid Guid, int I, string Language = "en");

    private static Guid[] Guids(params int[] ids) => [.. ids.Select(i => Products[i].Guid)];

    private static int[] Ids(params int[] ids) => ids;

    private static int[] Matches((IndexSearcher Searcher, DrillSideways DrillSideways, FacetsConfig Config) index, SuiteFilter filter) =>
        [.. Search(index, Request(null) with { Filters = [filter], PageSize = 20 }).Hits
            .Select(hit => Array.FindIndex(Products, product => product.Guid == hit.ItemGuid))
            .Order()];

    private static (IndexSearcher Searcher, DrillSideways DrillSideways, FacetsConfig Config) Build(IEnumerable<Product> products)
    {
        var config = new FacetsConfig();
        var directory = new RAMDirectory();
        var taxonomyDirectory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        using (var taxonomyWriter = new DirectoryTaxonomyWriter(taxonomyDirectory))
        {
            foreach (var (guid, i, language) in products)
            {
                var document = new Document
                {
                    new StringField(BaseDocumentProperties.ITEM_GUID, guid.ToString(), Field.Store.YES),
                    new TextField("Title", $"product {i}", Field.Store.YES),
                    new StringField("Kind", i % 2 == 0 ? "tools" : "toys", Field.Store.YES),
                    new Int32Field("Stock", i, Field.Store.YES),
                    new DoubleField("Price", 5.0 * i, Field.Store.YES),
                    new Int64Field("Ticks", i * 1_000_000_000_000L, Field.Store.YES),
                    new SingleField("Weight", i / 2f, Field.Store.YES),
                    new StringField("Added", $"2026-01-0{i}", Field.Store.YES),
                    new StringField("LanguageName", language, Field.Store.YES),
                    new StoredField("Note", "stored only"),
                    new FacetField(Category, i < 6 ? "Coffee" : "Tea"),
                };
                if (i % 2 == 0)
                {
                    document.Add(new TextField("Summary", "has a summary", Field.Store.NO));
                }

                writer.AddDocument(config.Build(taxonomyWriter, document));
            }
        }

        var searcher = new IndexSearcher(DirectoryReader.Open(directory));
        return (searcher, new DrillSideways(searcher, config, new DirectoryTaxonomyReader(taxonomyDirectory)), config);
    }

    private static SuiteSearchService Service(RuleDefinition[] rules)
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        return new SuiteSearchService(null!, null!, null!, new DefaultSearchQueryFactory(Options.Create(options)), new FixedIndexSettings(options),
            new FixedRules(rules), FixedSynonyms.None, FixedStopwords.None, FixedSuggestionLists.None, new Microsoft.AspNetCore.Http.HttpContextAccessor(),
            TimeProvider.System, NullLogger<SuiteSearchService>.Instance);
    }

    private static SuiteSearchResponse Search((IndexSearcher Searcher, DrillSideways DrillSideways, FacetsConfig Config) index, SuiteSearchRequest request, params RuleDefinition[] rules) =>
        Service(rules).SearchWithRules(request, executor => executor.Search(request, Analyzer, index.Searcher, index.DrillSideways, index.Config));

    private static SuiteSearchResponse SearchPlain(IndexSearcher searcher, SuiteSearchRequest request) =>
        Service([]).SearchWithRules(request, executor => executor.Search(request, Analyzer, searcher));

    private static SuiteSearchRequest Request(string? query) => new() { IndexName = Index, Query = query, TrackAnalytics = false, PageSize = 20 };

    private static RuleDefinition Rule(Guid pin, bool respectFilters = true, int id = 1, int position = 1) =>
        new(id, Index, id, Publication.Always, [], new RuleActions([new RulePin(pin, position)], [], [], null, respectFilters));

    private static int FacetCount(SuiteSearchResponse response, string label) =>
        response.Facets.Single(facet => facet.Dimension == Category).Values.SingleOrDefault(value => value.Label == label)?.Count ?? 0;

    /// <summary>A query whose scorer fails, standing in for a broken developer filter.</summary>
    private sealed class ThrowingQuery : Query
    {
        /// <inheritdoc/>
        public override Weight CreateWeight(IndexSearcher searcher) => throw new InvalidOperationException("filter failed");

        /// <inheritdoc/>
        public override string ToString(string field) => "throwing";
    }
}
