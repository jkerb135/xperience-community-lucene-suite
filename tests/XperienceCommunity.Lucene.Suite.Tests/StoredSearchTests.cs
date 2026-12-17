using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Searches;

using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Reading and checking the JSON of searches stored in the admin, the errors by path the editor shows and the runtime acts on.</summary>
public sealed class StoredSearchTests
{
    private static readonly SuiteDocumentCatalog Products = SuiteDocumentCatalog<ProductDocument>.Instance;

    public static TheoryData<string, string> Unreadable => new()
    {
        { """{"pageSize":5}""", "v" },
        { """{"v":"1"}""", "v" },
        { """{"v":2}""", "v" },
        { """{"v":1,"colour":"red"}""", "colour" },
        { """{"v":1,"filters":[{"key":"maker","field":"Brand","kind":"values","extra":true}]}""", "filters[0].extra" },
        { """{"v":1,"filters":[{"key":"maker","field":"Brand","kind":1}]}""", "filters[0].kind" },
        { """[1]""", "definition" },
        { """{"v":1,""", "definition" },
    };

    // Bug: a row from a newer package, or with a member this build does not know, is read leniently and served wider than it was set up.
    [Theory]
    [MemberData(nameof(Unreadable))]
    public void Read_RefusesNoVersion_AnotherVersion_UnknownMembers_IntegerEnums_AndOversizedJson_ByPath(string json, string path)
    {
        var read = StoredSearch.Read(json);

        Assert.Null(read.Model);
        Assert.Equal(path, Assert.Single(read.Errors).Path);
    }

    // Bug: a huge row is parsed on every cache load.
    [Fact]
    public void Read_RefusesJsonOver64KB_ForItsSize_BeforeParsingIt() =>
        Assert.Contains("64 KB", Assert.Single(StoredSearch.Read("{" + new string('x', 64 * 1024)).Errors).Message);

    [Fact]
    public void Read_ReportsANewerVersionAsNewer_SoTheEditorCanSayWhy() =>
        Assert.Contains("newer", Assert.Single(StoredSearch.Read("""{"v":2,"future":true}""").Errors).Message);

    public static TheoryData<bool, string, string?> HitMappings => new()
    {
        { true, """{"title":"Brand","url":"Url","summary":"Code"}""", null },
        { true, """{"title":"Url"}""", null },
        { true, """{"title":"Body"}""", "hits.title" },
        { true, """{"title":"Price"}""", "hits.title" },
        { true, """{"title":"Secret"}""", "hits.title" },
        { true, """{"summary":"Sku"}""", "hits.summary" },
        // Stored text the developer never marked for display: a tag list and Kentico's content type.
        { true, """{"summary":"Projects"}""", "hits.summary" },
        { true, """{"title":"ContentTypeName"}""", "hits.title" },
        { true, """{"url":""}""", "hits.url" },
        { false, """{"title":"Title","url":"Url"}""", null },
        { false, """{"title":"Brand"}""", "hits.title" },
        { false, """{"summary":"Body"}""", "hits.summary" },
    };

    // Bug: an admin shows a field the developer never marked for display (or any field on an unregistered index) to visitors.
    [Theory]
    [MemberData(nameof(HitMappings))]
    public void HitMapping_IsLimitedToDisplayTextFieldsOfTheRegisteredDocument_OrUrl_AndToTheDefaultsWithoutARegistration(bool registered, string hits, string? error)
    {
        var check = Check($$"""{"v":1,"hits":{{hits}}}""", registered ? Products : SuiteDocumentCatalog.Fallback);

        Assert.Equal(error, check.Errors.SingleOrDefault()?.Path);
        Assert.Equal(error is null, check.Servable);
    }

    public static TheoryData<bool, string, string> BrokenShowOnly => new()
    {
        { true, """[{"field":"Gone","values":["a"]}]""", "showOnly[0]" },
        { true, """[{"field":"Title","values":["a"]}]""", "showOnly[0]" },
        { true, """[{"field":"Brand","values":[]}]""", "showOnly[0]" },
        { true, """[{"field":"Brand"}]""", "showOnly[0]" },
        { true, """[null]""", "showOnly[0]" },
        { false, """[{"field":"ContentTypeName","values":["Shop.Product"]}]""", "showOnly" },
    };

    // Bug: a restriction that cannot be applied (missing field, text field, no registration after a CI/CD restore) is dropped and the search leaks every document.
    [Theory]
    [MemberData(nameof(BrokenShowOnly))]
    public void ShowOnly_ThatCannotBeApplied_MakesTheWholeSearchUnservable(bool registered, string showOnly, string path)
    {
        var check = Check($$"""{"v":1,"showOnly":{{showOnly}}}""", registered ? Products : SuiteDocumentCatalog.Fallback);

        Assert.False(check.Servable);
        Assert.Equal(path, Assert.Single(check.Errors).Path);
    }

    [Fact]
    public void ShowOnly_OnAKeywordField_OrContentTypeName_IsServable() =>
        Assert.True(Check("""{"v":1,"showOnly":[{"field":"Brand","values":["Hart"]},{"field":"ContentTypeName","values":["Shop.Product"]}]}""", Products).Servable);

    public static TheoryData<string, string> BrokenFilterRows => new()
    {
        { """{"key":"Brand","field":"Brand","kind":"values"}""", "filters[1].key" },
        { """{"key":"q","field":"Brand","kind":"values"}""", "filters[1].key" },
        { """{"key":"lang","field":"Brand","kind":"values"}""", "filters[1].key" },
        { """{"key":"sort","field":"Brand","kind":"values"}""", "filters[1].key" },
        { """{"key":"maker","field":"Projects","kind":"values"}""", "filters[1].key" },
        { """{"key":"brand-range","field":"Brand","kind":"range"}""", "filters[1].kind" },
        { """{"key":"both","field":"Brand","kind":"values, range"}""", "filters[1].kind" },
        { """{"key":"gone","field":"Gone","kind":"values"}""", "filters[1].field" },
        { $$"""{"key":"long","field":"Brand","kind":"values","label":"{{new string('l', 101)}}"}""", "filters[1].label" },
        { """{"key":"control","field":"Brand","kind":"values","label":"Ma\u0007ker"}""", "filters[1].label" },
        { """{"key":"price","field":"Price","kind":"range","min":10,"max":5}""", "filters[1].min" },
        { """{"key":"stock","field":"InStock","kind":"yesNo","min":1}""", "filters[1].min" },
        { "null", "filters[1]" },
    };

    // Bug: a CamelCase key, a reserved or repeated key, a kind the field refuses or a missing field breaks the whole search, or reaches the
    // definition and stops every page that uses it.
    [Theory]
    [MemberData(nameof(BrokenFilterRows))]
    public void ABrokenFilterRow_IsAnErrorAtItsPath_LeftOutOfTheServedSearch_WhichStaysServable(string row, string path)
    {
        var check = Check($$"""{"v":1,"filters":[{"key":"maker","field":"Brand","kind":"values","label":"Maker"},{{row}}]}""", Products);

        Assert.True(check.Servable);
        Assert.Equal(path, Assert.Single(check.Errors).Path);
        Assert.Equal(["maker"], check.Filters.Select(filter => filter.Key));
    }

    // Bug: a 9th filter is served, slowing every request and breaking the editor's layout.
    [Fact]
    public void FiltersBeyondEight_AreErrorsAndLeftOut()
    {
        string filters = string.Join(',', Enumerable.Range(0, 9).Select(i => $$"""{"key":"f{{i}}","field":"Price","kind":"range"}"""));

        var check = Check($$"""{"v":1,"filters":[{{filters}}]}""", Products);

        Assert.Equal("filters[8]", Assert.Single(check.Errors).Path);
        Assert.Equal(8, check.Filters.Count);
    }

    // Bug: a key, kind or label problem in one sort option drops the whole sort control, or a 7th option is served.
    [Fact]
    public void BrokenSortOptions_AreErrorsByPath_AndLeftOut()
    {
        string sorts = string.Join(',',
            """{"key":"price","field":"Price","direction":"descending","label":"Priciest"}""",
            """{"key":"title","field":"Title"}""",
            """{"key":"price","field":"Stock"}""",
            """{"key":"Newest","field":"Added"}""",
            """{"key":"projects","field":"Projects"}""",
            """{"key":"stock","field":"Stock"}""",
            """{"key":"added","field":"Added"}""");

        var check = Check($$"""{"v":1,"sorts":[{{sorts}}]}""", Products);

        Assert.True(check.Servable);
        Assert.Equal(["sorts[1].field", "sorts[2].key", "sorts[3].key", "sorts[4].field", "sorts[6]"], check.Errors.Select(error => error.Path));
        Assert.Equal(["price", "stock"], check.Sorts.Select(sort => sort.Key));
    }

    public static TheoryData<string, string, string?> RangeBounds => new()
    {
        { "Count", "\"min\":3000000000", "filters[0].min" },
        { "Count", "\"max\":1.5", "filters[0].max" },
        { "Views", "\"min\":10000000000000000000", "filters[0].min" },
        { "Published", "\"max\":-10000000000000000000", "filters[0].max" },
        { "Published", "\"min\":0.5", "filters[0].min" },
        { "Count", "\"min\":-2147483648,\"max\":2147483647", null },
        { "Views", "\"min\":-9223372036854775808,\"max\":9223372036854775807", null },
        { "Rating", "\"min\":1.5,\"max\":79228162514264337593543950335", null },
        { "Weight", "\"min\":-0.25,\"max\":1.5", null },
    };

    // Bug: a bound the field's type cannot hold is saved, then every visitor value clamped to it fails while the search still reads Active.
    [Theory]
    [MemberData(nameof(RangeBounds))]
    public void RangeBounds_MustFitTheFieldsValueType(string field, string bounds, string? path)
    {
        var check = Check($$"""{"v":1,"hits":{"title":"Url"},"filters":[{"key":"r","field":"{{field}}","kind":"range",{{bounds}}}]}""", SuiteDocumentCatalog<Measures>.Instance);

        Assert.Equal(path, check.Errors.SingleOrDefault()?.Path);
        Assert.Equal(path is null ? 1 : 0, check.Filters.Count);
    }

    [Fact]
    public void PageSize_OutsideOneToOneHundred_MakesTheSearchUnservable() =>
        Assert.Equal("pageSize", Assert.Single(Check("""{"v":1,"pageSize":101}""", Products).Errors).Path);

    /// <summary>Reads <paramref name="json"/>, which must be readable, and checks it against <paramref name="catalog"/>.</summary>
    private static StoredSearchCheck Check(string json, SuiteDocumentCatalog catalog)
    {
        var read = StoredSearch.Read(json);
        Assert.Empty(read.Errors);
        return StoredSearch.Check(read.Model!, catalog);
    }

    /// <summary>One field of each number type a range filter takes.</summary>
    public sealed class Measures : SuiteDocument
    {
        public int Count { get; set; }

        public long Views { get; set; }

        public DateTime Published { get; set; }

        public float Rating { get; set; }

        public double Weight { get; set; }
    }
}
