using System.ComponentModel;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Search;

using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The typed document registered per indexing strategy and the field catalog searches set up in the admin read.</summary>
public sealed class SuiteDocumentCatalogTests
{
    private const string Registered = "products";
    private const string Unregistered = "plain";

    public static TheoryData<string, SuiteFieldKind, string, bool> Fields => new()
    {
        // Text, even unstored: no filter. Keyword facet: values and sort. Number: range and sort. bool: yes/no and sort.
        { nameof(ProductDocument.Title), SuiteFieldKind.Text, "None", false },
        { nameof(ProductDocument.Body), SuiteFieldKind.Text, "None", false },
        { nameof(ProductDocument.Brand), SuiteFieldKind.Keyword, "Values, Sort", true },
        { nameof(ProductDocument.Price), SuiteFieldKind.Number, "Range, Sort", false },
        { nameof(ProductDocument.Added), SuiteFieldKind.Number, "Range, Sort", false },
        { nameof(ProductDocument.InStock), SuiteFieldKind.Keyword, "YesNo, Sort", false },
        { nameof(ProductDocument.Sku), SuiteFieldKind.Keyword, "Sort", false },
        // A multi-valued facet cannot be sorted on; a stored-only field takes no filter.
        { nameof(ProductDocument.Projects), SuiteFieldKind.Keyword, "Values", true },
        { "Code", SuiteFieldKind.StoredOnly, "None", false },
        // Kentico's content type: a stored keyword on every document, usable for show-only, but not a guaranteed facet, and outside the
        // document map a search definition's filters see, so it takes no filter.
        { BaseDocumentProperties.CONTENT_TYPE_NAME, SuiteFieldKind.Keyword, "None", true },
    };

    [Theory]
    [MemberData(nameof(Fields))]
    public void Catalog_OffersOnlyTheFiltersTheFilterTypesAccept(string name, SuiteFieldKind kind, string allowed, bool showOnly)
    {
        var field = SuiteDocumentCatalog<ProductDocument>.Instance.Field(name);

        Assert.NotNull(field);
        Assert.Equal((kind, allowed, showOnly), (field.Field.Kind, field.Allowed.ToString(), field.ShowOnly));
    }

    [Fact]
    public void Catalog_ListsTheDocumentFieldsThenContentTypeName_WithTheirFlags_AndNoIgnoredField()
    {
        var fields = SuiteDocumentCatalog<ProductDocument>.Instance.Fields;

        Assert.Equal(
            ["Title", "Body", "Brand", "Price", "Stock", "Added", "Projects", "InStock", "Sku", "Discount", "Code", BaseDocumentProperties.CONTENT_TYPE_NAME],
            fields.Select(field => field.Field.Name));
        Assert.Equal((false, false), (fields[1].Field.Stored, fields[1].Field.Facet));
        Assert.Equal((true, true), (fields[2].Field.Stored, fields[2].Field.Facet));
        Assert.Equal((true, false), (fields[^1].Field.Stored, fields[^1].Field.Facet));
    }

    [Theory]
    [InlineData(nameof(Named.Weight), "Shipping weight")]
    [InlineData(nameof(Named.InStock), "In stock")]
    [InlineData(nameof(Named.PriceUSD), "Price USD")]
    [InlineData(nameof(Named.Blank), "Blank")]
    [InlineData(nameof(Named.added_on), "Added on")]
    [InlineData(BaseDocumentProperties.CONTENT_TYPE_NAME, "Content type name")]
    public void DisplayName_IsTheDisplayNameAttribute_ElseThePropertyNameInWords(string field, string expected) =>
        Assert.Equal(expected, SuiteDocumentCatalog<Named>.Instance.Field(field)!.DisplayName);

    [Fact]
    public void AnIndex_GetsTheCatalogOfItsStrategysDocument_TheFallbackWithoutARegistration_AndNoneWhenMissing()
    {
        var catalogs = Provider(services => services.AddLuceneSuiteStrategyDocument<ProductStrategy, ProductDocument>()).GetRequiredService<SuiteDocumentCatalogs>();

        var catalog = catalogs.ForIndex(Registered.ToUpperInvariant());

        Assert.NotNull(catalog);
        Assert.Equal(nameof(ProductDocument), catalog.Invoke(new TypeName()));
        Assert.Same(SuiteDocumentCatalog.Fallback, catalogs.ForIndex(Unregistered));
        Assert.Null(catalogs.ForIndex("missing"));

        // A search on an unregistered index is built over a document type with no fields of its own.
        Assert.Equal([BaseDocumentProperties.CONTENT_TYPE_NAME], SuiteDocumentCatalog.Fallback.Fields.Select(field => field.Field.Name));
    }

    [Fact]
    public void ASecondDocument_ForOneStrategy_FailsNamingTheStrategy_WhileAnotherStrategyMayShareTheDocument()
    {
        var services = new ServiceCollection().AddLuceneSuiteStrategyDocument<ProductStrategy, ProductDocument>();

        var error = Assert.Throws<ArgumentException>(() => services.AddLuceneSuiteStrategyDocument<ProductStrategy, Named>());

        Assert.Contains(typeof(ProductStrategy).FullName!, error.Message);
        services.AddLuceneSuiteStrategyDocument<DefaultLuceneIndexingStrategy, ProductDocument>();
    }

    [Fact]
    public void AnInvalidDocument_FailsWhenRegistered() =>
        Assert.Contains("Offset", Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddLuceneSuiteStrategyDocument<ProductStrategy, SuiteDocumentWriterTests.UnsupportedType>()).Message);

    // Bug: a search service that can never be created is accepted, and every search created in the admin on the strategy silently stops.
    [Fact]
    public void AnAbstractSearchService_FailsWhenRegistered_NamingIt() =>
        Assert.Contains(typeof(AbstractSearch).FullName!, Assert.Throws<ArgumentException>(() =>
            new ServiceCollection().AddLuceneSuiteStrategyDocument<ProductStrategy, ProductDocument>(o => o.UseSearch<AbstractSearch>())).Message);

    /// <summary>A search service that cannot be created.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    private abstract class AbstractSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies);

    /// <summary>The services of AddLuceneSuite over two indexes: one built with <see cref="ProductStrategy"/>, one with Kentico's default strategy.</summary>
    private static ServiceProvider Provider(Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILuceneIndexManager>(new Indexes());
        services.AddLuceneSuite();
        register(services);
        return services.BuildServiceProvider();
    }

    /// <summary>A strategy of its own, standing in for a site's indexing strategy.</summary>
    private sealed class ProductStrategy : DefaultLuceneIndexingStrategy;

    /// <summary>Names its document type.</summary>
    private sealed class TypeName : ISuiteDocumentFunc<string>
    {
        public string Invoke<TDocument>()
            where TDocument : SuiteDocument, new() => typeof(TDocument).Name;
    }

    /// <summary>Two indexes: <see cref="Registered"/> built with <see cref="ProductStrategy"/> and <see cref="Unregistered"/> with the default strategy.</summary>
    private sealed class Indexes : ILuceneIndexManager
    {
        private readonly LuceneIndex[] indexes = [TestIndexes.Named(Registered, typeof(ProductStrategy)), TestIndexes.Named(Unregistered, typeof(DefaultLuceneIndexingStrategy))];

        public LuceneIndex? GetIndex(string indexName) => indexes.FirstOrDefault(index => string.Equals(index.IndexName, indexName, StringComparison.OrdinalIgnoreCase));

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => indexes;

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }

#pragma warning disable IDE1006 // A snake_case property name is the case under test.
    /// <summary>Properties named every way the display name rule handles.</summary>
    private sealed class Named : SuiteDocument
    {
        [DisplayName("Shipping weight")]
        public decimal Weight { get; set; }

        public bool InStock { get; set; }

        public decimal PriceUSD { get; set; }

        [DisplayName(" ")]
        public string? Blank { get; set; }

        public DateTime added_on { get; set; }
    }
#pragma warning restore IDE1006
}
