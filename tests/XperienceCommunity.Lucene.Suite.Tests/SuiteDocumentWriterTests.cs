using System.Globalization;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed class SuiteDocumentWriterTests
{
    internal const string Index = "documents-test";
    internal const string ProductType = "Shop.ProductPage";
    internal const string ArticleType = "Shop.ArticlePage";

    internal static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);

    internal static readonly ProductDocument[] Products =
    [
        new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Body = "Unstored body", Brand = "Hart", Price = 129.99m, Stock = 3, Added = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc), Projects = ["Carving", "Joinery"] },
        new() { ItemGuid = Guid.NewGuid(), Title = "Block plane", Brand = "Anvil", Price = 49.5m, Stock = 0, Added = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), Projects = ["Joinery"] },
        new() { ItemGuid = Guid.NewGuid(), Title = "Mallet", Brand = "Hart", Price = 20m, Stock = 12, Added = new DateTime(2025, 11, 20, 0, 0, 0, DateTimeKind.Utc), Projects = [] },
    ];

    internal static readonly ArticleDocument Article = new() { ItemGuid = Guid.NewGuid(), Title = "Sharpening a chisel", Tags = ["Guide", "Edge"] };

    [Fact]
    public void Properties_MapByConventionAndAttribute()
    {
        var fields = SuiteDocumentMap<ProductDocument>.Fields.ToDictionary(field => field.Name);

        Assert.Equal(
            ["Title", "Body", "Brand", "Price", "Stock", "Added", "Projects", "InStock", "Sku", "Discount", "Code"],
            SuiteDocumentMap<ProductDocument>.Fields.Select(field => field.Name));
        Assert.Equal((SuiteFieldKind.Text, true), (fields["Title"].Kind, fields["Title"].Stored));
        Assert.False(fields["Body"].Stored);
        Assert.Equal((SuiteFieldKind.Keyword, true), (fields["Brand"].Kind, fields["Brand"].Facet));
        Assert.Equal(SuiteFieldKind.Number, fields["Price"].Kind);
        Assert.Equal(SuiteFieldKind.Number, fields["Added"].Kind);
        Assert.Equal((SuiteFieldKind.Keyword, true, true), (fields["Projects"].Kind, fields["Projects"].MultiValued, fields["Projects"].Facet));
        Assert.Equal(SuiteFieldKind.Keyword, fields["InStock"].Kind);
        Assert.Equal(SuiteFieldKind.Keyword, fields["Sku"].Kind);
        Assert.Equal(SuiteFieldKind.Number, fields["Discount"].Kind);
        Assert.Equal(nameof(ProductDocument.Reference), fields["Code"].Property.Name);
    }

    [Theory]
    [InlineData(typeof(UnsupportedType), "Offset: type DateTimeOffset is not supported")]
    [InlineData(typeof(NumberOnString), "Name: kind Number does not fit type String")]
    [InlineData(typeof(FacetOnBool), "Size: Facet needs a string")]
    [InlineData(typeof(DisplayOnBool), "Size: Display needs a stored string")]
    [InlineData(typeof(DisplayUnstored), "Body: Display needs a stored string")]
    [InlineData(typeof(DuplicateName), "Second: field name 'Same' is already used by First")]
    [InlineData(typeof(ReservedItemGuid), "Key: 'ItemGuid' is a field every document gets")]
    [InlineData(typeof(ReservedUrl), "Link: 'Url' is a field every document gets")]
    [InlineData(typeof(ReservedAccess), "Gate: 'LuceneSuiteAccess' is a field every document gets")]
    [InlineData(typeof(EmptyName), "Blank: the field name is empty")]
    [InlineData(typeof(TwoKinds), "Note: give it one kind attribute")]
    [InlineData(typeof(SetCollection), "Labels: type HashSet`1 is not supported")]
    public void InvalidTypes_FailWithTheProblem(Type type, string problem)
    {
        var error = SuiteDocumentMapBuilder.Build(type).Error;

        Assert.NotNull(error);
        Assert.Contains(type.FullName!, error);
        Assert.Contains(problem, error);
    }

    [Fact]
    public void InvalidType_ListsEveryProblem_AndThrowsTheSameErrorEveryTime()
    {
        var first = Assert.Throws<InvalidOperationException>(() => new SuiteDocumentWriter<SeveralProblems>());
        var second = Assert.Throws<InvalidOperationException>(() => new SuiteDocumentWriter<SeveralProblems>());

        Assert.Equal(first.Message, second.Message);
        Assert.Contains("Offset:", first.Message);
        Assert.Contains("Size:", first.Message);
        Assert.Contains("Key:", first.Message);
    }

    [Fact]
    public void Write_ProducesFieldsPerKind()
    {
        var document = new ProductDocument
        {
            Title = "Oak chisel",
            Body = "Long body text",
            Brand = "Hart",
            Price = 129.99m,
            Stock = 3,
            Added = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc),
            Projects = ["Carving", "", null!, "Joinery"],
            InStock = true,
            Sku = Guid.Parse("8A3D5B9C-1E2F-4A6B-9C8D-7E6F5A4B3C2D"),
            Discount = null,
            Reference = "R-1",
            Secret = "hidden",
            Url = "/products/oak-chisel",
        };

        var written = new SuiteDocumentWriter<ProductDocument>().Write(document, Item(ProductType));

        Assert.Equal(NumericType.DOUBLE, ((Field)written.GetField("Price")).FieldType.NumericType);
        Assert.Equal(NumericType.INT32, ((Field)written.GetField("Stock")).FieldType.NumericType);
        Assert.Equal(NumericType.INT64, ((Field)written.GetField("Added")).FieldType.NumericType);
        Assert.Equal(document.Added.Ticks, written.GetField("Added").GetInt64Value());
        Assert.True(((Field)written.GetField("Title")).FieldType.IsTokenized);
        Assert.False(((Field)written.GetField("Body")).FieldType.IsStored);
        Assert.False(((Field)written.GetField("Brand")).FieldType.IsTokenized);
        Assert.Equal(["Carving", "", "Joinery"], written.GetValues("Projects"));
        Assert.Equal("true", written.Get("InStock"));
        Assert.Equal("8a3d5b9c-1e2f-4a6b-9c8d-7e6f5a4b3c2d", written.Get("Sku"));
        Assert.Null(written.GetField("Discount"));
        Assert.Equal("R-1", written.Get("Code"));
        Assert.Null(written.GetField(nameof(ProductDocument.Secret)));
        Assert.Null(written.GetField(nameof(ProductDocument.Display)));
        Assert.Equal("/products/oak-chisel", written.Get(BaseDocumentProperties.URL));
        Assert.Null(written.GetField(BaseDocumentProperties.ITEM_GUID));
        Assert.Null(written.GetField(BaseDocumentProperties.CONTENT_TYPE_NAME));

        // Facet values: Brand once, Projects for each non-empty value, no content type facet by default.
        Assert.Equal(["Brand", "Projects", "Projects"], written.Fields.OfType<FacetField>().Select(facet => facet.Dim));
    }

    [Fact]
    public void Write_RejectsNullArguments()
    {
        var writer = new SuiteDocumentWriter<ArticleDocument>();

        Assert.Throws<ArgumentNullException>(() => writer.Write(null!, Item(ArticleType)));
        Assert.Throws<ArgumentNullException>(() => writer.Write(Article, null!));
    }

    [Fact]
    public void Ranges_SelectByDecimalIntAndDate()
    {
        var index = Build(contentTypeFacet: false);

        Assert.Equal([0, 1], Matches(index, SuiteFilter.DoubleRange("Price", 40, 130)));
        Assert.Equal([0, 2], Matches(index, SuiteFilter.IntRange("Stock", 1, null)));
        Assert.Equal([0, 1], Matches(index, SuiteFilter.LongRange("Added", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks, null)));
    }

    [Fact]
    public void Sort_OrdersByKeywordAndNumber()
    {
        var index = Build(contentTypeFacet: false);
        var products = Request() with { Filters = [SuiteFilter.Exists("Price")] };

        Assert.Equal([1, 0, 2], Order(Search(index, products with { Sort = new Sort(new SortField("Brand", SortFieldType.STRING)) })));
        Assert.Equal([2, 1, 0], Order(Search(index, products with { Sort = new Sort(new SortField("Price", SortFieldType.DOUBLE)) })));
    }

    [Fact]
    public void Facets_CountContentTypesWhenIncluded_AndMultiValuedProjects()
    {
        var included = Search(Build(contentTypeFacet: true), Request());
        var excluded = Search(Build(contentTypeFacet: false), Request());

        Assert.Equal(3, Count(included, BaseDocumentProperties.CONTENT_TYPE_NAME, ProductType));
        Assert.Equal(1, Count(included, BaseDocumentProperties.CONTENT_TYPE_NAME, ArticleType));
        Assert.Equal(2, Count(included, "Projects", "Joinery"));
        Assert.Equal(1, Count(included, "Projects", "Carving"));
        Assert.DoesNotContain(excluded.Facets, facet => facet.Dimension == BaseDocumentProperties.CONTENT_TYPE_NAME);
    }

    [Fact]
    public void StoredNumbers_ReadBackInInvariantFormat()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var hit = Search(Build(contentTypeFacet: false), Request() with { Filters = [SuiteFilter.DoubleRange("Price", 100, null)] }).Hits.Single();

            Assert.Equal(["129.99"], hit.Fields["Price"]);
            Assert.Equal(["3"], hit.Fields["Stock"]);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void FacetsConfig_MarksOnlyMultiValuedFacets()
    {
        var config = new SuiteDocumentWriter<ProductDocument>().CreateFacetsConfig();

        Assert.True(config.GetDimConfig("Projects").IsMultiValued);
        Assert.False(config.GetDimConfig("Brand").IsMultiValued);
    }

    [Fact]
    public void Bind_ReadsEveryStoredFieldBack_PerContentType()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var response = Search(Build(contentTypeFacet: false), Request());
            var products = response.Hits.Where(hit => hit.Fields[BaseDocumentProperties.CONTENT_TYPE_NAME][0] == ProductType).Bind<ProductDocument>();
            var article = response.Hits.Where(hit => hit.Fields[BaseDocumentProperties.CONTENT_TYPE_NAME][0] == ArticleType).Bind<ArticleDocument>().Single();

            Assert.Equal(3, products.Count);
            Assert.Equal(response.Hits.Where(hit => hit.Fields[BaseDocumentProperties.CONTENT_TYPE_NAME][0] == ProductType), products.Select(bound => bound.Hit), ReferenceEqualityComparer.Instance);
            foreach (var bound in products)
            {
                var expected = Products.Single(product => product.ItemGuid == bound.Document.ItemGuid);
                var actual = bound.Document;
                Assert.Equal(
                    (expected.Title, expected.Brand, expected.Price, expected.Stock, expected.Added, expected.InStock, expected.Sku, expected.Discount, expected.Reference),
                    (actual.Title, actual.Brand, actual.Price, actual.Stock, actual.Added, actual.InStock, actual.Sku, actual.Discount, actual.Reference));
                Assert.Equal(DateTimeKind.Utc, actual.Added.Kind);
                Assert.Equal(expected.Projects, actual.Projects);
                Assert.Null(actual.Body);
                Assert.Equal((ProductType, "en", (string?)null), (actual.ContentTypeName, actual.LanguageName, actual.Url));
            }

            Assert.Equal((Article.ItemGuid, Article.Title, ArticleType), (article.Document.ItemGuid, article.Document.Title, article.Document.ContentTypeName));
            Assert.Equal(["Guide", "Edge"], article.Document.Tags);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Bind_KeepsDefaultsForBadValues_AndLogsOncePerField()
    {
        var logger = new RecordingLogger<SuiteDocumentWriterTests>();
        var first = Guid.NewGuid();
        SuiteSearchHit Hit(Guid guid, params (string Name, string Value)[] fields) =>
            new(guid, 1f, fields.ToDictionary(field => field.Name, field => (IReadOnlyList<string>)[field.Value]));
        SuiteSearchHit[] hits =
        [
            Hit(first, ("Title", "Oak chisel"), ("Stock", "many"), ("InStock", "True"), ("Sku", "not-a-guid")),
            Hit(Guid.NewGuid(), ("Stock", "many"), ("Added", "3155378976000000000"), ("Price", "1E+30")),
            Hit(Guid.NewGuid(), ("Stock", "many"), ("Price", "49.5")),
            new(null, 1f, new Dictionary<string, IReadOnlyList<string>> { ["Title"] = ["First", "Second"] }),
        ];

        var bound = hits.Bind<ProductDocument>(logger).Select(hit => hit.Document).ToArray();

        Assert.Equal(("Oak chisel", 0, true, Guid.Empty), (bound[0].Title, bound[0].Stock, bound[0].InStock, bound[0].Sku));
        Assert.Equal((default(DateTime), 0m), (bound[1].Added, bound[1].Price));
        Assert.Equal(49.5m, bound[2].Price);
        Assert.Equal(("First", Guid.Empty), (bound[3].Title, bound[3].ItemGuid));
        Assert.Equal(4, logger.Entries.Count);
        Assert.All(logger.Entries, entry => Assert.Equal(LogLevel.Warning, entry.Level));
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("3 stored value(s) of field Stock as Int32") && entry.Message.Contains(first.ToString()));
        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("many") || entry.Message.Contains("not-a-guid") || entry.Message.Contains("1E+30"));

        // Without a logger the same hits still bind.
        Assert.Equal(4, hits.Bind<ProductDocument>().Count);
        Assert.Throws<ArgumentNullException>(() => ((IEnumerable<SuiteSearchHit>)null!).Bind<ProductDocument>());
    }

    /// <summary>A Kentico item of <paramref name="contentType"/>, as the indexer passes it to the strategy.</summary>
    private static IndexEventReusableItemModel Item(string contentType, Guid? guid = null) =>
        new(1, guid ?? Guid.NewGuid(), "en", contentType, "item", false, 1, 1);

    /// <summary>Indexes the products (as <paramref name="productType"/>) and the article like Kentico does: writer output, base fields, FacetsConfig.Build.</summary>
    internal static (IndexSearcher Searcher, DrillSideways DrillSideways, FacetsConfig Config) Build(bool contentTypeFacet, string productType = ProductType)
    {
        var products = new SuiteDocumentWriter<ProductDocument> { IncludeContentTypeFacet = contentTypeFacet };
        var articles = new SuiteDocumentWriter<ArticleDocument> { IncludeContentTypeFacet = contentTypeFacet };
        var config = products.CreateFacetsConfig();
        var directory = new RAMDirectory();
        var taxonomyDirectory = new RAMDirectory();
        using (var writer = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        using (var taxonomyWriter = new DirectoryTaxonomyWriter(taxonomyDirectory))
        {
            void Add(Document document, string contentType, Guid guid)
            {
                document.Add(new StringField(BaseDocumentProperties.CONTENT_TYPE_NAME, contentType, Field.Store.YES));
                document.Add(new StringField(BaseDocumentProperties.LANGUAGE_NAME, "en", Field.Store.YES));
                document.Add(new StringField(BaseDocumentProperties.ITEM_GUID, guid.ToString(), Field.Store.YES));
                writer.AddDocument(config.Build(taxonomyWriter, document));
            }

            foreach (var product in Products)
            {
                Add(products.Write(product, Item(productType, product.ItemGuid)), productType, product.ItemGuid);
            }

            Add(articles.Write(Article, Item(ArticleType, Article.ItemGuid)), ArticleType, Article.ItemGuid);
        }

        var searcher = new IndexSearcher(DirectoryReader.Open(directory));
        return (searcher, new DrillSideways(searcher, config, new DirectoryTaxonomyReader(taxonomyDirectory)), config);
    }

    internal static SuiteSearchRequest Request() => new() { IndexName = Index, TrackAnalytics = false, PageSize = 20 };

    internal static SuiteSearchResponse Search((IndexSearcher Searcher, DrillSideways DrillSideways, FacetsConfig Config) index, SuiteSearchRequest request) =>
        Service().SearchWithRules(request, executor => executor.Search(request, Analyzer, index.Searcher, index.DrillSideways, index.Config));

    internal static int[] Matches((IndexSearcher Searcher, DrillSideways DrillSideways, FacetsConfig Config) index, SuiteFilter filter) =>
        [.. Order(Search(index, Request() with { Filters = [filter] })).Order()];

    internal static int[] Order(SuiteSearchResponse response) =>
        [.. response.Hits.Select(hit => Array.FindIndex(Products, product => product.ItemGuid == hit.ItemGuid))];

    internal static int Count(SuiteSearchResponse response, string dimension, string label) =>
        response.Facets.Single(facet => facet.Dimension == dimension).Values.SingleOrDefault(value => value.Label == label)?.Count ?? 0;

    internal static SuiteSearchService Service()
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        return new SuiteSearchService(null!, null!, null!, new DefaultSearchQueryFactory(Options.Create(options)), new FixedIndexSettings(options),
            new FixedRules([]), FixedSynonyms.None, FixedStopwords.None, FixedSuggestionLists.None, new Microsoft.AspNetCore.Http.HttpContextAccessor(),
            TimeProvider.System, NullLogger<SuiteSearchService>.Instance);
    }

    public sealed class ProductDocument : SuiteDocument
    {
        [SuiteTextField(Display = true)]
        public string? Title { get; set; }

        [SuiteTextField(Stored = false)]
        public string? Body { get; set; }

        [SuiteKeywordField(Facet = true, Display = true)]
        public string? Brand { get; set; }

        public decimal Price { get; set; }

        public int Stock { get; set; }

        public DateTime Added { get; set; }

        [SuiteKeywordField(Facet = true)]
        public string[] Projects { get; set; } = [];

        public bool InStock { get; set; }

        public Guid Sku { get; set; }

        public decimal? Discount { get; set; }

        [SuiteStoredField("Code", Display = true)]
        public string? Reference { get; set; }

        [SuiteIgnore]
        public string? Secret { get; set; }

        public string Display => $"{Title} ({Brand})";
    }

    public sealed class ArticleDocument : SuiteDocument
    {
        public string? Title { get; init; }

        public List<string> Tags { get; init; } = [];
    }

    public sealed class SetCollection : SuiteDocument
    {
        public HashSet<string> Labels { get; set; } = [];
    }

    public sealed class UnsupportedType : SuiteDocument
    {
        public DateTimeOffset Offset { get; set; }
    }

    public sealed class NumberOnString : SuiteDocument
    {
        [SuiteNumberField]
        public string? Name { get; set; }
    }

    public sealed class DisplayOnBool : SuiteDocument
    {
        [SuiteKeywordField(Display = true)]
        public bool Size { get; set; }
    }

    public sealed class DisplayUnstored : SuiteDocument
    {
        [SuiteTextField(Stored = false, Display = true)]
        public string? Body { get; set; }
    }

    public sealed class FacetOnBool : SuiteDocument
    {
        [SuiteKeywordField(Facet = true)]
        public bool Size { get; set; }
    }

    public sealed class DuplicateName : SuiteDocument
    {
        [SuiteTextField("Same")]
        public string? First { get; set; }

        [SuiteTextField("Same")]
        public string? Second { get; set; }
    }

    public sealed class ReservedItemGuid : SuiteDocument
    {
        [SuiteTextField("ItemGuid")]
        public string? Key { get; set; }
    }

    public sealed class ReservedUrl : SuiteDocument
    {
        [SuiteTextField("Url")]
        public string? Link { get; set; }
    }

    public sealed class ReservedAccess : SuiteDocument
    {
        [SuiteKeywordField("LuceneSuiteAccess")]
        public string? Gate { get; set; }
    }

    public sealed class EmptyName : SuiteDocument
    {
        [SuiteTextField(" ")]
        public string? Blank { get; set; }
    }

    public sealed class TwoKinds : SuiteDocument
    {
        [SuiteTextField]
        [SuiteKeywordField]
        public string? Note { get; set; }
    }

    public sealed class SeveralProblems : SuiteDocument
    {
        public DateTimeOffset Offset { get; set; }

        [SuiteKeywordField(Facet = true)]
        public bool Size { get; set; }

        [SuiteTextField("ItemGuid")]
        public string? Key { get; set; }
    }
}
