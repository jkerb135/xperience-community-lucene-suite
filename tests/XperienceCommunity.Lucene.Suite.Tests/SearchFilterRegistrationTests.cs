using System.Reflection;
using System.Reflection.Emit;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Index;
using Lucene.Net.Search;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

using XperienceCommunity.Lucene.Suite.ContentTypes;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Tests;

using static XperienceCommunity.Lucene.Suite.Filters.SearchFilterCondition;
using static XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests;

using W = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests;

[assembly: RegisterSearchFilter(SearchFilterRegistrationTests.ThrowingFilter.Identifier, typeof(SearchFilterRegistrationTests.ThrowingFilter), "Throwing")]
[assembly: RegisterSearchFilter(SearchFilterRegistrationTests.PrefixFilter.Identifier, typeof(SearchFilterRegistrationTests.PrefixFilter), "Prefix")]

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class SearchFilterRegistrationTests
{
    private static readonly SuiteSearchDefinition<ProductDocument> Products = SuiteSearchDefinition<ProductDocument>.Create(W.Index, b => b
        .Filter<FacetFilter>("brand", d => d.Brand)
        .Filter<TermFilter>("maker", d => d.Brand)
        .Filter<RangeFilter>("price", d => d.Price)
        .Filter<RangeFilter>("capped", d => d.Price, new RangeFilterProperties { Min = 0, Max = 100 })
        .Filter<RangeFilter>("stock", d => d.Stock)
        .Filter<RangeFilter>("added", d => d.Added)
        .Filter<BooleanFilter>("instock", d => d.InStock)
        .Filter<SortFilter>("sort", new SortFilterProperties().Option("price", nameof(ProductDocument.Price)).Option("brand", nameof(ProductDocument.Brand), descending: true))
        .Filter<PrefixFilter>("prefix", d => d.Brand)
        .Filter<ThrowingFilter>("broken"));

    [Fact]
    public void Registry_ListsTheShippedTypes()
    {
        var registry = Registry();

        Assert.Equal(
            [BooleanFilter.Identifier, CustomFilter.Identifier, FacetFilter.Identifier, RangeFilter.Identifier, SortFilter.Identifier, TermFilter.Identifier],
            registry.Registrations.Select(registration => registration.Identifier).Where(id => id.StartsWith("XperienceCommunity.", StringComparison.Ordinal)).Order());
        Assert.Equal("Range", registry.Find(typeof(RangeFilter))!.DisplayName);
    }

    [Fact]
    public void Registry_RejectsDuplicatesAndNonFilterTypes()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Registrations"), AssemblyBuilderAccess.Run);
        var constructor = typeof(RegisterSearchFilterAttribute).GetConstructors()[0];
        assembly.SetCustomAttribute(new CustomAttributeBuilder(constructor, ["Acme.Same", typeof(FacetFilter), "A"]));
        assembly.SetCustomAttribute(new CustomAttributeBuilder(constructor, ["Acme.Same", typeof(TermFilter), "B"]));
        assembly.SetCustomAttribute(new CustomAttributeBuilder(constructor, ["Acme.Text", typeof(string), "C"]));

        var error = Assert.Throws<InvalidOperationException>(() => new SearchFilterRegistry([assembly])).Message;

        Assert.Contains("Acme.Same: registered for both", error);
        Assert.Contains("Acme.Text: System.String is not a concrete SearchFilterType", error);
    }

    [Fact]
    public void Declaration_ExposesTheFieldInfo()
    {
        var price = Products.Filters.Single(filter => filter.Name == "price");

        Assert.Equal(new SuiteFieldInfo("Price", "Price", SuiteFieldKind.Number, SuiteValueType.Decimal, true, false, false), price.Field);
        Assert.Equal(typeof(RangeFilter), price.FilterType);
        Assert.Equal(100m, ((SearchFilterDeclaration<RangeFilterProperties>)Products.Filters.Single(filter => filter.Name == "capped")).Properties.Max);
    }

    [Fact]
    public void InvalidDefinition_ListsEveryProblem_TheSameEachTime()
    {
        var definition = SuiteSearchDefinition<ProductDocument>.Create(W.Index, b => b
            .Filter<RangeFilter>("computed", d => d.Price + 1)
            .Filter<RangeFilter>("display", d => d.Display)
            .Filter<FacetFilter>("Bad Name", d => d.Brand)
            .Filter<FacetFilter>("q", d => d.Brand)
            .Filter<FacetFilter>("lang", d => d.Brand)
            .Filter<FacetFilter>("twice", d => d.Brand)
            .Filter<FacetFilter>("twice", d => d.Brand)
            .Filter<RangeFilter>("text", d => d.Title)
            .Filter<FacetFilter>("count", d => d.Stock)
            .Filter<SortFilter>("order", new SortFilterProperties().Option("projects", nameof(ProductDocument.Projects)))
            .Filter<RangeFilter>("settings", d => d.Price, new SortFilterProperties())
            .Filter<RangeFilter>("toolarge", d => d.Stock, new RangeFilterProperties { Max = 99999999999 })
            .Filter<Unregistered>("unknown"));
        var binder = Binder();

        var first = Assert.Throws<InvalidOperationException>(() => binder.Bind(definition, Values()));
        var second = Assert.Throws<InvalidOperationException>(() => binder.Bind(definition, Values()));

        Assert.Equal(first.Message, second.Message);
        Assert.Contains("computed: the field must be a property", first.Message);
        Assert.Contains("display: ProductDocument.Display is not an indexed field", first.Message);
        Assert.Contains("Bad Name: filter names are lowercase", first.Message);
        Assert.Contains("q: the name is used by the Suite's page search", first.Message);
        Assert.Contains("lang: the name is used by the Suite's page search", first.Message);
        Assert.Contains("twice: the name is declared twice", first.Message);
        Assert.Contains("text: Range needs a Number field", first.Message);
        Assert.Contains("count: Facet needs a field marked", first.Message);
        Assert.Contains("order: Sort option 'projects' needs a single-valued", first.Message);
        Assert.Contains("settings: RangeFilter takes settings of type RangeFilterProperties, not SortFilterProperties", first.Message);
        Assert.Contains("toolarge: Range's Min and Max must be whole numbers the field can hold", first.Message);
        Assert.Contains("unknown: Unregistered is not registered", first.Message);
    }

    [Fact]
    public void Bind_BuildsAnOrdinaryRequest_ThatSearchesCorrectly()
    {
        var baseRequest = Request() with { Query = "", Page = 1, AccessFilter = new MatchAllDocsQuery() };

        var bound = Binder().Bind(Products, Values(("Brand", "Hart"), ("price", "40..130"), ("instock", "false"), ("sort", "price"), ("unknown", "x")), baseRequest);
        var request = bound.Request;

        Assert.Same(baseRequest.AccessFilter, request.AccessFilter);
        Assert.Empty(bound.Rejected);
        Assert.Equal(["Hart"], request.Facets["Brand"]);
        Assert.Equal(2, request.Filters.Count);
        Assert.IsType<SuiteRangeFilter<double>>(request.Filters[0]);
        Assert.Equal(("Price", SortFieldType.DOUBLE, false), (request.Sort!.GetSort()[0].Field, request.Sort.GetSort()[0].Type, request.Sort.GetSort()[0].IsReverse));

        var response = W.Search(Build(contentTypeFacet: false), request);

        Assert.Equal([0], Order(response));
        // Drill sideways: the Brand counts ignore the Brand selection but respect the price range.
        Assert.Equal((1, 1), (Count(response, "Brand", "Hart"), Count(response, "Brand", "Anvil")));
    }

    [Fact]
    public void ShippedTypes_FilterAndSort()
    {
        var index = Build(contentTypeFacet: false);
        int[] Hits(params (string Key, string Value)[] values) => Order(W.Search(index, Binder().Bind(Products, Values(values), Request()).Request));

        Assert.Equal([0, 1, 2], Hits(("maker", "Hart"), ("maker", "Anvil"), ("sort", "price")).Order());
        Assert.Equal([1], Hits(("maker", "Anvil")));
        Assert.Equal([2, 1, 0], Hits(("price", "..200"), ("sort", "price")));
        Assert.Equal([1, 0], Hits(("added", "2026-01-01.."), ("sort", "price")));
        Assert.Equal([1], Hits(("capped", "40..500")));
        Assert.Equal([0, 2], Hits(("stock", "1.."), ("sort", "price")).Order());
        Assert.Equal(1, Hits(("maker", "Hart"), ("maker", "Anvil"), ("sort", "brand")).Last());
        Assert.Empty(Hits(("instock", "TRUE")));
    }

    [Theory]
    [InlineData("40..", new[] { 1 })]
    [InlineData("..500", new[] { 1 })]
    public void Range_WithOneSide_StaysInsideTheDeclaredLimits_AndKeepsTheOtherSideOpen(string value, int[] expected)
    {
        var definition = SuiteSearchDefinition<ProductDocument>.Create(W.Index, b => b
            .Filter<RangeFilter>("limited", d => d.Price, new RangeFilterProperties { Min = 40, Max = 100 }));

        var bound = Binder().Bind(definition, Values(("limited", value)), Request());

        Assert.Equal(expected, Order(W.Search(Build(contentTypeFacet: false), bound.Request)));
        var range = Assert.IsType<RangeFilterValue>(bound.Filters.Single().Value);
        Assert.Equal((value.StartsWith("..", StringComparison.Ordinal), value.EndsWith("..", StringComparison.Ordinal)), (range.Min is null, range.Max is null));
    }

    [Theory]
    [InlineData("price", "NaN..")]
    [InlineData("price", "Infinity..")]
    [InlineData("price", "200..10")]
    [InlineData("price", "..")]
    [InlineData("price", "12")]
    [InlineData("stock", "1.5..")]
    [InlineData("stock", "..99999999999")]
    [InlineData("added", "yesterday..")]
    [InlineData("instock", "maybe")]
    [InlineData("sort", "nope")]
    [InlineData("broken", "anything")]
    public void ValuesThatDoNotBind_AddNothing_AndAreLoggedWithoutTheValue(string name, string value)
    {
        var logger = new RecordingLogger<SuiteSearchBinder>();

        var bound = Binder(logger).Bind(Products, Values((name, value), ("brand", "Hart")), Request());

        Assert.Equal(["Hart"], bound.Request.Facets["Brand"]);
        Assert.Empty(bound.Request.Filters);
        Assert.Null(bound.Request.Sort);
        Assert.Null(bound.Request.FilterQuery);
        Assert.Null(bound.Filters.Single(filter => filter.Name == name).Value);
        Assert.Equal([name], bound.Rejected);
        var warning = Assert.Single(logger.Entries);
        Assert.Contains(name, warning.Message);
        Assert.DoesNotContain(value, warning.Message);
    }

    [Theory]
    [InlineData(21, 0)]
    [InlineData(2, 257)]
    public void RawValues_AreCappedBeforeTheFilterType_AndTheFilterIsListedAsRejected(int count, int longValue)
    {
        var values = Enumerable.Range(0, count).Select(i => ("brand", $"B{i}")).Concat(longValue > 0 ? [("brand", new string('x', longValue))] : []).ToArray();

        var bound = Binder().Bind(Products, Values(values), Request());

        // A page still searches what fits; a strict caller sees the filter in Rejected.
        Assert.Equal(Math.Min(count, 20), bound.Request.Facets["Brand"].Count);
        Assert.DoesNotContain(new string('x', 257), bound.Request.Facets["Brand"]);
        Assert.Equal(["brand"], bound.Rejected);
        Assert.Equal(Math.Min(count, 20), bound.State["brand"].Count);
    }

    [Fact]
    public void FailOpenWarnings_AreWrittenOncePerFilterEveryFiveMinutes()
    {
        var logger = new RecordingLogger<SuiteSearchBinder>();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        var binder = Binder(logger, clock: clock);

        for (int i = 0; i < 3; i++)
        {
            binder.Bind(Products, Values(("price", "abc"), ("stock", "1.5..")), Request());
        }

        Assert.Equal(2, logger.Entries.Count);
        clock.Now += TimeSpan.FromMinutes(5);
        binder.Bind(Products, Values(("price", "abc")), Request());
        Assert.Equal(3, logger.Entries.Count);
    }

    [Fact]
    public void CustomFilter_ReceivesTheApplicationClockAndServices()
    {
        CustomFilterContext? seen = null;
        var definition = SuiteSearchDefinition<ProductDocument>.Create(W.Index, b => b.Filter<CustomFilter>("recent", new CustomFilterProperties
        {
            Apply = context =>
            {
                seen = context;
                long cutoff = context.TimeProvider.GetUtcNow().UtcDateTime.AddDays(-60).Ticks;
                return new() { Filters = [SuiteFilter.LongRange(nameof(ProductDocument.Added), cutoff, null)] };
            },
        }));
        var index = Build(contentTypeFacet: false);
        int[] Recent(DateTimeOffset now) =>
            [.. Order(W.Search(index, Binder(clock: new ManualClock(now)).Bind(definition, Values(("recent", "1")), Request()).Request)).Order()];

        Assert.Equal([0, 1], Recent(new DateTimeOffset(2026, 3, 2, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal([1], Recent(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal(["1"], seen!.Values);
        Assert.Equal("*", seen.Services.GetRequiredService<PrefixMarker>().Suffix);
    }

    [Fact]
    public void Contribution_OverTheFilterLimit_IsLeftOut()
    {
        var logger = new RecordingLogger<SuiteSearchBinder>();
        var full = Request() with { Filters = [.. Enumerable.Range(0, 20).Select(i => SuiteFilter.Exists($"F{i}"))] };

        var bound = Binder(logger).Bind(Products, Values(("price", "1..2"), ("brand", "Hart")), full);

        Assert.Equal(20, bound.Request.Filters.Count);
        Assert.Equal(["price"], bound.Rejected);
        Assert.Equal(["Hart"], bound.Request.Facets["Brand"]);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("exceed 20 filters"));
    }

    [Fact]
    public void Manifest_DescribesEveryDeclaredFilter()
    {
        var bound = Binder().Bind(Products, Values(("capped", "10..20"), ("prefix", "Ha")), Request());

        Assert.Equal(Products.Filters.Select(filter => filter.Name), bound.Filters.Select(entry => entry.Name));
        var capped = bound.Filters.Single(entry => entry.Name == "capped");
        Assert.Equal((RangeFilter.Identifier, "Range", "Price"), (capped.Identifier, capped.DisplayName, capped.Field));
        Assert.Equal(new RangeFilterValue(10, 20), capped.Value);
        Assert.Equal(new RangeFilterValue(0, 100), capped.Data);
        Assert.Equal(["price", "brand"], (string[])bound.Filters.Single(entry => entry.Name == "sort").Data!);
        Assert.Null(bound.Filters.Single(entry => entry.Name == "price").Value);
        // A third-party type with a DI dependency binds like the shipped ones.
        Assert.Equal("Ha*", bound.Filters.Single(entry => entry.Name == "prefix").Value);
        Assert.IsType<PrefixQuery>(bound.Request.FilterQuery);
    }

    private static readonly SuiteSearchDefinition<ProductDocument> Scoped = SuiteSearchDefinition<ProductDocument>.Create(W.Index, b => b
        .Filter<TermFilter>("maker", d => d.Brand)
        .ForContentTypes([ProductType], products => products
            .Filter<RangeFilter>("price", d => d.Price)
            .Filter<FacetFilter>("brand", d => d.Brand)
            .Filter<TermFilter>("make", d => d.Brand)
            .Filter<CustomFilter>("custom", new CustomFilterProperties { Apply = context => new() { Query = new TermQuery(new Term("Brand", context.Values[0])) } }))
        .Filter<SortFilter>("sort", new SortFilterProperties()
            .Option("price", nameof(ProductDocument.Price))
            .Option("price-desc", nameof(ProductDocument.Price), descending: true)
            .Option("brand-desc", nameof(ProductDocument.Brand), descending: true)));

    [Fact]
    public void Groups_ScopeTheirDeclarations()
    {
        Assert.Empty(Scoped.Filters.Single(filter => filter.Name == "maker").ContentTypes);
        Assert.Equal([ProductType], Scoped.Filters.Single(filter => filter.Name == "price").ContentTypes);
        Assert.Equal(["maker", "price", "brand", "make", "custom", "sort"], Scoped.Filters.Select(filter => filter.Name));
    }

    [Fact]
    public void InvalidGroups_AreListedWithTheOtherProblems()
    {
        var definition = SuiteSearchDefinition<ProductDocument>.Create(W.Index, b => b
            .Filter<FacetFilter>("dup", d => d.Brand)
            .ForContentTypes([], g => g.Filter<FacetFilter>("a", d => d.Brand))
            .ForContentTypes([" "], g => g.Filter<FacetFilter>("b", d => d.Brand))
            .ForContentTypes(["Shop.A", "shop.a"], g => g.Filter<FacetFilter>("c", d => d.Brand))
            .ForContentTypes(["Shop.Empty"], g => { })
            .ForContentTypes(["Shop.Outer"], g => g.ForContentTypes(["Shop.Inner"], inner => inner.Filter<FacetFilter>("d", d => d.Brand)))
            .ForContentTypes(["Shop.B"], g => g.Filter<FacetFilter>("dup", d => d.Brand)));

        var error = Assert.Throws<InvalidOperationException>(() => Binder().Bind(definition, Values())).Message;

        Assert.Contains("ForContentTypes(): list at least one content type", error);
        Assert.Contains("ForContentTypes( ): list at least one content type", error);
        Assert.Contains("ForContentTypes(Shop.A, shop.a): a content type is listed twice", error);
        Assert.Contains("ForContentTypes(Shop.Empty): the group declares no filters", error);
        Assert.Contains("ForContentTypes(Shop.Inner): content type groups do not nest", error);
        Assert.Contains("dup: the name is declared twice", error);
    }

    [Fact]
    public void ScopedFilters_LetOtherContentTypesThrough()
    {
        var index = Build(contentTypeFacet: false);
        int[] Hits(SuiteSearchDefinition<ProductDocument> definition, params (string Key, string Value)[] values) =>
            [.. Order(W.Search(index, Binder().Bind(definition, Values(values), Request()).Request)).Order()];

        // -1 is the article, which has no price or brand.
        Assert.Equal([-1, 0, 1], Hits(Scoped, ("price", "40..130")));
        Assert.Equal([0, 1], Hits(Products, ("price", "40..130")));
        Assert.Equal([-1, 1], Hits(Scoped, ("make", "Anvil")));
        Assert.Equal([-1, 0, 2], Hits(Scoped, ("custom", "Hart")));
        Assert.Equal([1], Hits(Scoped, ("maker", "Anvil")));

        var bound = Binder().Bind(Scoped, Values(("price", "40..130"), ("make", "Hart")), Request());
        Assert.Empty(bound.Request.Filters);
        Assert.NotNull(bound.Request.FilterQuery);

        // A scoped facet selection narrows to documents with the value, and keeps the other values' counts.
        var faceted = W.Search(index, Binder().Bind(Scoped, Values(("brand", "Hart")), Request()).Request);
        Assert.Equal([0, 2], Order(faceted).Order());
        Assert.Equal(1, Count(faceted, "Brand", "Anvil"));
    }

    [Theory]
    [InlineData("price", new[] { 2, 1, 0, -1 })]
    [InlineData("price-desc", new[] { 0, 1, 2, -1 })]
    public void Sort_PutsDocumentsWithoutTheFieldLast(string option, int[] expected)
    {
        Assert.Equal(expected, Order(W.Search(Build(contentTypeFacet: false), Binder().Bind(Scoped, Values(("sort", option)), Request()).Request)));
    }

    [Fact]
    public void Sort_PutsDocumentsWithoutAStringFieldLast()
    {
        var hits = Order(W.Search(Build(contentTypeFacet: false), Binder().Bind(Scoped, Values(("sort", "brand-desc")), Request()).Request));

        Assert.Equal((1, -1), (hits[2], hits[3]));
    }

    [Fact]
    public void Describe_ShowsScopedFilters_WhileTheirTypesAreInTheResults()
    {
        var index = Build(contentTypeFacet: true);
        var articlesOnly = Request() with { Filters = [SuiteFilter.Equal(BaseDocumentProperties.CONTENT_TYPE_NAME, ArticleType)] };
        bool Visible(string name, SuiteSearchRequest request, params (string Key, string Value)[] values)
        {
            var binder = Binder();
            var bound = binder.Bind(Scoped, Values(values), request);
            return binder.Describe(bound, W.Search(index, bound.Request)).Single(entry => entry.Name == name).Visible;
        }

        Assert.True(Visible("price", Request()));
        Assert.False(Visible("price", articlesOnly));
        Assert.True(Visible("maker", articlesOnly));

        // A filter the visitor set stays visible, so it can be cleared, even when nothing of its types is left.
        Assert.True(Visible("price", articlesOnly, ("price", "1..2")));

        // The visitor's own content type selection decides; drill sideways would still count the products.
        var selected = Request() with { Facets = new Dictionary<string, IReadOnlyList<string>> { [BaseDocumentProperties.CONTENT_TYPE_NAME] = [ArticleType] } };
        Assert.False(Visible("price", selected));
        Assert.True(Visible("price", selected with { Facets = new Dictionary<string, IReadOnlyList<string>> { [BaseDocumentProperties.CONTENT_TYPE_NAME] = [ProductType.ToUpperInvariant()] } }));
    }

    [Fact]
    public void Describe_ShowsScopedFilters_WhenTheTypesCannotBeTold()
    {
        var logger = new RecordingLogger<SuiteSearchBinder>();
        var binder = Binder(logger);
        var bound = binder.Bind(Scoped, Values(), Request() with { Filters = [SuiteFilter.Equal(BaseDocumentProperties.CONTENT_TYPE_NAME, ArticleType)] });
        var response = W.Search(Build(contentTypeFacet: false), bound.Request);

        Assert.True(binder.Describe(bound, response).Single(entry => entry.Name == "price").Visible);
        Assert.True(binder.Describe(bound, response).Single(entry => entry.Name == "price").Visible);
        Assert.Contains("IncludeContentTypeFacet", Assert.Single(logger.Entries).Message);
        Assert.False(binder.Describe(bound, response with { TotalHits = 0 }).Single(entry => entry.Name == "price").Visible);

        // A content type facet as long as the index's limit may be cut short, so a missing type is unknown, not absent.
        var full = response with { Facets = [new SuiteFacet(BaseDocumentProperties.CONTENT_TYPE_NAME, [new SuiteFacetValue(ArticleType, 1)])] };
        Assert.True(Binder(facetValues: 1).Describe(bound, full).Single(entry => entry.Name == "price").Visible);
        Assert.False(Binder(facetValues: 2).Describe(bound, full).Single(entry => entry.Name == "price").Visible);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ForSchema_ScopesExactlyLikeForContentTypesWithTheSchemasTypes(bool bySchema)
    {
        void Declare(SuiteSearchDefinitionBuilder<ProductDocument> group) => group
            .Filter<RangeFilter>("price", d => d.Price)
            .Filter<FacetFilter>("brand", d => d.Brand);
        var definition = SuiteSearchDefinition<ProductDocument>.Create(W.Index, b => _ = bySchema
            ? b.ForSchema(SchemaModels.PricedSchema.ToUpperInvariant(), Declare)
            : b.ForContentTypes([SchemaModels.ProductType], Declare));
        var index = Build(contentTypeFacet: false, productType: SchemaModels.ProductType);
        var binder = Binder(schemas: SchemaModels.Map());
        int[] Hits(params (string Key, string Value)[] values) => [.. Order(W.Search(index, binder.Bind(definition, Values(values), Request()).Request)).Order()];

        // -1 is the article, outside the schema: a range passes it through, a facet selection narrows to documents with the value.
        Assert.Equal([-1, 0, 1], Hits(("price", "40..130")));
        Assert.Equal([0, 2], Hits(("brand", "Hart")));
        Assert.All(binder.Bind(definition, Values(), Request()).Filters, entry => Assert.Equal([SchemaModels.ProductType], entry.ContentTypes));
    }

    [Fact]
    public void ForSchema_OfAnUnknownSchema_FailsAtFirstBindNamingItAndTheCodeGenerator_AndFollowsTheNestingRules()
    {
        var definition = SuiteSearchDefinition<ProductDocument>.Create(W.Index, b => b
            .ForSchema("LuceneSuiteTests.Missing", g => g.Filter<FacetFilter>("a", d => d.Brand))
            .ForSchema(" ", g => g.Filter<FacetFilter>("b", d => d.Brand))
            .ForSchema(SchemaModels.PricedSchema, g => g.ForContentTypes(["Shop.Inner"], inner => inner.Filter<FacetFilter>("c", d => d.Brand)))
            .ForContentTypes(["Shop.Outer"], g => g.ForSchema(SchemaModels.ListingCardSchema, inner => inner.Filter<FacetFilter>("d", d => d.Brand)))
            .ForSchema(SchemaModels.PricedSchema, g => g.ForSchema("LuceneSuiteTests.Nested", inner => inner.Filter<FacetFilter>("e", d => d.Brand)))
            .ForSchema(SchemaModels.ListingCardSchema, g => { }));

        var error = Assert.Throws<InvalidOperationException>(() => Binder(schemas: SchemaModels.Map()).Bind(definition, Values())).Message;

        Assert.Contains("ForSchema(LuceneSuiteTests.Missing): no generated content type class uses the reusable field schema LuceneSuiteTests.Missing", error);
        Assert.Contains("Kentico's code generator", error);
        Assert.Contains("ForSchema( ): name a reusable field schema code name", error);
        Assert.Contains("ForContentTypes(Shop.Inner): content type groups do not nest", error);
        Assert.Contains($"ForSchema({SchemaModels.ListingCardSchema}): content type groups do not nest", error);
        Assert.Contains("ForSchema(LuceneSuiteTests.Nested): content type groups do not nest", error);
        Assert.Contains($"ForSchema({SchemaModels.ListingCardSchema}): the group declares no filters", error);

        // Conditions combine with a schema group from either side.
        var conditional = SuiteSearchDefinition<ProductDocument>.Create(W.Index, b => b
            .Filter<FacetFilter>("brand", d => d.Brand)
            .AppliesWhen(HasValue("brand"), g => g.ForSchema(SchemaModels.PricedSchema, inner => inner.Filter<RangeFilter>("price", d => d.Price)))
            .ForSchema(SchemaModels.PricedSchema, g => g.AppliesWhen(HasValue("brand"), inner => inner.Filter<RangeFilter>("stock", d => d.Stock))));
        var entries = Binder(schemas: SchemaModels.Map()).Bind(conditional, Values()).Filters;
        Assert.All(entries.Skip(1), entry =>
        {
            Assert.Equal([SchemaModels.ProductType], entry.ContentTypes);
            Assert.False(entry.Active);
        });
    }

    private static readonly SuiteSearchDefinition<ProductDocument> Dependent = SuiteSearchDefinition<ProductDocument>.Create(W.Index, b => b
        .AppliesWhen(Is("brand", "Hart"), hart => hart.Filter<FacetFilter>("project", d => d.Projects))
        .Filter<FacetFilter>("brand", d => d.Brand)
        .AppliesWhen(HasValue("project"), g => g.Filter<RangeFilter>("price", d => d.Price))
        .AppliesWhen(AnyOf("brand", "Anvil", "Other"), g => g.Filter<RangeFilter>("stock", d => d.Stock))
        .AppliesWhen(All(Is("brand", "Hart"), HasValue("price")), g => g.Filter<BooleanFilter>("instock", d => d.InStock))
        .AppliesWhen(Any(Is("brand", "Nope"), HasValue("stock")), g => g.Filter<TermFilter>("maker", d => d.Brand))
        .ForContentTypes([ProductType], products => products.AppliesWhen(HasValue("brand"), g => g.Filter<RangeFilter>("scoped", d => d.Price))));

    [Fact]
    public void AppliesWhen_GivesTheGroupsDeclarationsACondition()
    {
        Assert.Equal("Is(brand, Shoes)", Is("brand", "Shoes").ToString());
        Assert.NotNull(Dependent.Filters.Single(filter => filter.Name == "project").Condition);
        Assert.Null(Dependent.Filters.Single(filter => filter.Name == "brand").Condition);
        var scoped = Dependent.Filters.Single(filter => filter.Name == "scoped");
        Assert.Equal([ProductType], scoped.ContentTypes);
        Assert.NotNull(scoped.Condition);
    }

    [Fact]
    public void InvalidConditions_AreListedWithTheOtherProblems_TheSameEachTime()
    {
        var definition = SuiteSearchDefinition<ProductDocument>.Create(W.Index, b => b
            .AppliesWhen(HasValue("missing"), g => g.Filter<FacetFilter>("orphan", d => d.Brand))
            .AppliesWhen(HasValue("self"), g => g.Filter<FacetFilter>("self", d => d.Brand))
            .AppliesWhen(HasValue("b"), g => g.Filter<FacetFilter>("a", d => d.Brand))
            .AppliesWhen(Is("a", "x"), g => g.Filter<RangeFilter>("b", d => d.Price))
            .AppliesWhen(HasValue("a"), g => g.AppliesWhen(HasValue("b"), inner => inner.Filter<RangeFilter>("nested", d => d.Price)))
            .AppliesWhen(null!, g => g.Filter<RangeFilter>("null", d => d.Price))
            .AppliesWhen(All(), g => g.Filter<RangeFilter>("empty", d => d.Price))
            .AppliesWhen(AnyOf("a"), g => g.Filter<RangeFilter>("novalues", d => d.Price))
            .AppliesWhen(Is("a", " "), g => g.Filter<RangeFilter>("blankvalue", d => d.Price))
            .AppliesWhen(Is(" ", "x"), g => g.Filter<RangeFilter>("blankname", d => d.Price)));

        var first = Assert.Throws<InvalidOperationException>(() => Binder().Bind(definition, Values())).Message;
        var second = Assert.Throws<InvalidOperationException>(() => Binder().Bind(definition, Values())).Message;

        Assert.Equal(first, second);
        Assert.Contains("orphan: its condition names missing, which is not declared", first);
        Assert.Contains("self: the conditions depend on each other in a loop: self -> self", first);
        Assert.Contains("a: the conditions depend on each other in a loop: a -> b -> a", first);
        Assert.Contains("AppliesWhen(HasValue(b)): AppliesWhen groups do not nest", first);
        Assert.Contains("AppliesWhen(): the condition is null", first);
        Assert.Contains("AppliesWhen(All()): All: give at least one condition", first);
        Assert.Contains("AppliesWhen(AnyOf(a)): AnyOf(a): give at least one value", first);
        Assert.Contains("AppliesWhen(Is(a,  )): Is(a,  ): give at least one value, none blank", first);
        Assert.Contains("AppliesWhen(Is( , x)): Is: the filter name is blank", first);
    }

    [Theory]
    [InlineData("set", "STOCK", "5..9", "project=Joinery&brand=Hart&price=1..200&stock=5..9")]
    [InlineData("set", "price", null, "project=Joinery&brand=Hart")]
    [InlineData("toggle", "brand", "Crown", "project=Joinery&brand=Hart&brand=Crown&price=1..200")]
    [InlineData("toggle", "Brand", "Hart", "project=Joinery&price=1..200")]
    public void StateLinks_ChangeOneFilter_KeepTheOthersInDeclarationOrder(string change, string name, string? value, string expected)
    {
        var bound = Binder().Bind(Dependent, Values(("price", "1..200"), ("brand", "Hart"), ("project", "Joinery")), Request());

        var pairs = change == "set" ? bound.StateWith(name, value is null ? null : [value]) : bound.StateToggled(name, value!);

        Assert.Equal(expected, string.Join("&", pairs.Select(pair => $"{pair.Key}={pair.Value}")));
        Assert.Equal(["Hart"], bound.State["brand"]);
    }

    [Fact]
    public void StateLinks_RejectAnUndeclaredFilter()
    {
        var bound = Binder().Bind(Dependent, Values(("brand", "Hart")), Request());

        Assert.Throws<ArgumentException>(() => bound.StateWith("colour", ["red"]).ToList());
    }

    [Fact]
    public void ActiveFilters_ApplyAndAppearInState()
    {
        var bound = Binder().Bind(Dependent, Values(("price", "1..200"), ("brand", "Hart"), ("project", "Joinery"), ("unknown", "x")), Request());

        Assert.Equal(["project", "brand", "price"], bound.State.Keys);
        Assert.Equal(["Joinery"], bound.State["PROJECT"]);
        Assert.All(bound.Filters.Where(entry => entry.Name is "project" or "brand" or "price"), entry => Assert.True(entry.Active && entry.Visible));
        Assert.Equal([0], Order(W.Search(Build(contentTypeFacet: false), bound.Request)));
    }

    [Fact]
    public void InactiveFilters_AddNothing_AndDependentsFollow()
    {
        var baseRequest = Request() with { Facets = new Dictionary<string, IReadOnlyList<string>> { ["Projects"] = ["Carving"] } };

        var bound = Binder().Bind(Dependent, Values(("brand", "Anvil"), ("project", "Joinery"), ("price", "1..200")), baseRequest);

        Assert.Equal(["brand"], bound.State.Keys);
        Assert.Empty(bound.Request.Filters);

        // Values of inactive filters are ignored, not rejected: whether a filter is active depends on the other values.
        Assert.Empty(bound.Rejected);
        Assert.Equal(["Carving"], bound.Request.Facets["Projects"]);
        foreach (var name in new[] { "project", "price", "instock", "maker" })
        {
            var entry = bound.Filters.Single(entry => entry.Name == name);
            Assert.Equal((false, false, null, null), (entry.Active, entry.Visible, entry.Value, entry.Data));
        }

        Assert.True(bound.Filters.Single(entry => entry.Name == "stock").Active);
        Assert.False(Binder().Bind(Dependent, Values(("project", "Joinery")), Request()).Filters.Single(entry => entry.Name == "project").Active);
    }

    [Fact]
    public void Conditions_Combine()
    {
        bool Active(string name, params (string Key, string Value)[] values) =>
            Binder().Bind(Dependent, Values(values), Request()).Filters.Single(entry => entry.Name == name).Active;

        Assert.True(Active("instock", ("brand", "Hart"), ("project", "Joinery"), ("price", "1..200")));
        Assert.False(Active("instock", ("brand", "Hart"), ("project", "Joinery")));
        Assert.True(Active("maker", ("brand", "Anvil"), ("stock", "0..5")));
        Assert.False(Active("maker", ("brand", "Anvil")));
        Assert.False(Active("stock", ("brand", "Hart")));
    }

    [Fact]
    public void FiltersThatDidNotTakeEffect_HaveNoValue()
    {
        var unbound = Binder().Bind(Dependent, Values(("brand", "Hart"), ("project", "Joinery"), ("price", "abc"), ("instock", "false")), Request());
        Assert.False(unbound.Filters.Single(entry => entry.Name == "instock").Active);
        Assert.False(unbound.State.ContainsKey("price"));

        var full = Request() with { Filters = [.. Enumerable.Range(0, 20).Select(i => SuiteFilter.Exists($"F{i}"))] };
        var limited = Binder().Bind(Dependent, Values(("brand", "Hart"), ("project", "Joinery"), ("price", "1..200"), ("instock", "false")), full);
        Assert.False(limited.Filters.Single(entry => entry.Name == "instock").Active);
        Assert.Equal(["project", "brand"], limited.State.Keys);
    }

    [Fact]
    public void Describe_KeepsInactiveFiltersHidden()
    {
        var binder = Binder();
        var bound = binder.Bind(Dependent, Values(("brand", "Anvil")), Request());

        var described = binder.Describe(bound, W.Search(Build(contentTypeFacet: true), bound.Request));

        Assert.False(described.Single(entry => entry.Name == "project").Visible);
        Assert.True(described.Single(entry => entry.Name == "scoped").Visible);
        Assert.False(binder.Describe(binder.Bind(Dependent, Values(), Request()), W.Search(Build(contentTypeFacet: true), Request())).Single(entry => entry.Name == "scoped").Visible);
    }

    [Theory]
    [InlineData("undeclared", "colour: Label names a filter that is not declared")]
    [InlineData("blank", "brand: the label is blank")]
    [InlineData("twice", "brand: the filter is labeled twice")]
    [InlineData("sort-label", "sort: Sort option 'price' has a blank label")]
    [InlineData("relevance-label", "sort: Sort's RelevanceLabel is blank")]
    public void InvalidLabels_FailTheDefinitionAtFirstBind_NamingTheFilter(string problem, string expected)
    {
        var definition = SuiteSearchDefinition<ProductDocument>.Create(W.Index, b =>
        {
            b.Filter<FacetFilter>("brand", d => d.Brand);
            _ = problem switch
            {
                "undeclared" => b.Label("colour", "Colour"),
                "blank" => b.Label("brand", " "),
                "twice" => b.Label("brand", "Brand").Label("brand", "Make"),
                "sort-label" => b.Filter<SortFilter>("sort", new SortFilterProperties().Option("price", nameof(ProductDocument.Price), label: " ")),
                _ => b.Filter<SortFilter>("sort", new SortFilterProperties { RelevanceLabel = "" }.Option("price", nameof(ProductDocument.Price))),
            };
        });

        var error = Assert.Throws<InvalidOperationException>(() => Binder().Bind(definition, Values())).Message;

        Assert.Contains(expected, error);
    }

    // Labels may come before their filter and from inside a group; no filter is scoped to content types, so Describe has no visibility to compute.
    private static readonly SuiteSearchDefinition<ProductDocument> Labeled = SuiteSearchDefinition<ProductDocument>.Create(W.Index, b => b
        .Label("brand", "Brand")
        .Filter<FacetFilter>("brand", d => d.Brand)
        .Filter<TermFilter>("maker", d => d.Brand)
        .Filter<RangeFilter>("price", d => d.Price)
        .Filter<BooleanFilter>("instock", d => d.InStock)
        .Filter<CustomFilter>("custom", new CustomFilterProperties { Apply = _ => SearchFilterContribution.None })
        .Filter<SortFilter>("sort", new SortFilterProperties { RelevanceLabel = "Best match" }
            .Option("price", nameof(ProductDocument.Price), label: "Price: low to high")
            .Option("brand", nameof(ProductDocument.Brand), descending: true))
        .AppliesWhen(Is("maker", "Anvil"), anvil => anvil
            .Filter<FacetFilter>("project", d => d.Projects)
            .Label("instock", "In stock")));

    [Fact]
    public void Describe_GivesActiveFiltersTheirLabelsAndOptions()
    {
        var binder = Binder();
        var index = Build(contentTypeFacet: false);
        var bound = binder.Bind(Labeled, Values(("brand", "Hart"), ("brand", "Nowhere"), ("sort", "price"), ("custom", "x")), Request());

        var described = binder.Describe(bound, W.Search(index, bound.Request)).ToDictionary(entry => entry.Name);

        // Bind has no response yet, so it carries labels but no options.
        Assert.All(bound.Filters, entry => Assert.Null(entry.Options));
        Assert.Equal(["Brand", "maker", "price", "In stock", "custom", "sort", "project"], bound.Filters.Select(entry => entry.Label));
        Assert.Equal(["Brand", "maker", "price", "In stock", "custom", "sort", "project"], described.Values.Select(entry => entry.Label));

        // Facet counts drill sideways; a selected value the facet does not list stays, with count 0, so it can be cleared.
        Assert.Equal(
            [new SuiteFilterOption("Hart", "Hart", 2, true), new SuiteFilterOption("Anvil", "Anvil", 1, false), new SuiteFilterOption("Nowhere", "Nowhere", 0, true)],
            described["brand"].Options!);
        Assert.Equal(
            [new SuiteFilterOption("", "Best match", null, false), new SuiteFilterOption("price", "Price: low to high", null, true), new SuiteFilterOption("brand", "brand", null, false)],
            described["sort"].Options!);
        Assert.Equal([new SuiteFilterOption("true", "In stock", null, false)], described["instock"].Options!);
        Assert.All(new[] { "maker", "price", "custom", "project" }, name => Assert.Null(described[name].Options));
        Assert.False(described["project"].Active);

        var other = binder.Bind(Labeled, Values(("instock", "true")), Request());
        var otherDescribed = binder.Describe(other, W.Search(index, other.Request)).ToDictionary(entry => entry.Name);
        Assert.True(otherDescribed["instock"].Options!.Single().Selected);
        Assert.Equal([true, false, false], otherDescribed["sort"].Options!.Select(option => option.Selected));
    }

    private static Dictionary<string, StringValues> Values(params (string Key, string Value)[] values) =>
        values.GroupBy(value => value.Key).ToDictionary(group => group.Key, group => new StringValues([.. group.Select(value => value.Value)]));

    private static SearchFilterRegistry Registry() => new([typeof(SearchFilterRegistry).Assembly, typeof(SearchFilterRegistrationTests).Assembly]);

    private static SuiteSearchBinder Binder(RecordingLogger<SuiteSearchBinder>? logger = null, int facetValues = 10, TimeProvider? clock = null, ReusableSchemaMap? schemas = null)
    {
        // Filter types get the clock from the application's services, the binder's own throttle from its constructor: in an application both are the one registered TimeProvider.
        clock ??= TimeProvider.System;
        return new(Registry(), new ServiceCollection().AddSingleton(new PrefixMarker("*")).AddSingleton(clock).BuildServiceProvider(),
            new FixedIndexSettings(new SuiteSearchOptions { FacetValuesPerDimension = facetValues }), schemas ?? new ReusableSchemaMap([]), clock, logger ?? new RecordingLogger<SuiteSearchBinder>());
    }

    public sealed record PrefixMarker(string Suffix);

    public sealed class PrefixFilter(PrefixMarker marker) : SearchFilterType<string, NoFilterProperties>
    {
        public const string Identifier = "Tests.Prefix";

        public override bool TryBind(SearchFilterDeclaration<NoFilterProperties> declaration, IReadOnlyList<string> raw, out string value)
        {
            value = raw[0] + marker.Suffix;
            return true;
        }

        public override SearchFilterContribution Apply(SearchFilterDeclaration<NoFilterProperties> declaration, string value) =>
            new() { Query = new PrefixQuery(new Term(declaration.Field!.Name, value.TrimEnd('*'))) };
    }

    public sealed class ThrowingFilter : SearchFilterType<string, NoFilterProperties>
    {
        public const string Identifier = "Tests.Throwing";

        public override bool TryBind(SearchFilterDeclaration<NoFilterProperties> declaration, IReadOnlyList<string> raw, out string value)
        {
            value = raw[0];
            return true;
        }

        public override SearchFilterContribution Apply(SearchFilterDeclaration<NoFilterProperties> declaration, string value) =>
            throw new InvalidOperationException("boom");
    }

    public sealed class Unregistered : SearchFilterType<string, NoFilterProperties>
    {
        public override bool TryBind(SearchFilterDeclaration<NoFilterProperties> declaration, IReadOnlyList<string> raw, out string value)
        {
            value = raw[0];
            return true;
        }

        public override SearchFilterContribution Apply(SearchFilterDeclaration<NoFilterProperties> declaration, string value) => SearchFilterContribution.None;
    }
}
