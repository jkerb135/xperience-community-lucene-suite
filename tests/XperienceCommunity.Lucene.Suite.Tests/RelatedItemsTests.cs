using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Index;
using Lucene.Net.Search;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;

using static XperienceCommunity.Lucene.Suite.Tests.HybridSearchTests;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Related items: a search for the items nearest to one item, by its embedding or, without one, by its words.</summary>
public sealed class RelatedItemsTests
{
    private const string Standard = "LuceneSuite.Standard";

    // Vectors along three axes of meaning; the source is [1, 0, 0]. Its German version shares its ItemGuid.
    private static readonly Item Source = new("bowl-gouge", "bowl gouge", [1, 0, 0]);
    private static readonly Item SourceGerman = Source with { Language = "de" };
    private static readonly Item Spindle = new("spindle-gouge", "spindle gouge", [0.9f, 0.436f, 0]);
    private static readonly Item Lathe = new("lathe", "midi lathe", [0.7f, 0.714f, 0]) { Kind = "machines" };
    private static readonly Item Skew = new("skew", "skew chisel", [0.6f, 0.8f, 0]);
    private static readonly Item Oil = new("oil", "walnut oil", [0, 0, 1]);

    // Closer to the source than any of the above, but the visitor may not see them or the search excludes them.
    private static readonly Item Secret = new("secret", "staff gouge", [0.99f, 0.141f, 0]) { Access = SuiteAccess.Roles(["HR"]) };
    private static readonly Item Toy = new("toy", "toy gouge", [0.98f, 0.199f, 0]) { Kind = "toys" };
    private static readonly Item Hidden = new("hidden", "old gouge", [0.97f, 0.243f, 0]);

    // Indexed out of similarity order, so the order of the results comes from their scores.
    private static readonly Item[] Catalog = [Source, SourceGerman, Skew, Oil, Lathe, Spindle];

    // Bug: related items come back in another order than their similarity, include the source or its other language version, or include an
    // item below the similarity floor.
    [Fact]
    public async Task WithEmbeddings_ReturnsTheNearestItems_BySimilarity_WithoutTheSource()
    {
        var index = await IndexAsync(Catalog);

        var response = await Service(index, Standard, null).SearchAsync(Related(Source));

        Assert.Equal(["spindle-gouge", "lathe", "skew"], Names(response));
    }

    // Bug: after a switch to another model, the source's old embedding is compared with other old ones, or embeddings of the current model are
    // ignored; another model's embeddings must fall back to shared words until the index is rebuilt.
    [Theory]
    [InlineData("model-a", new[] { "spindle-gouge", "lathe", "skew" })]
    [InlineData("model-b", new[] { "spindle-gouge" })]
    public async Task WithEmbeddings_ComparesOnlyThoseOfTheCurrentModel(string current, string[] expected)
    {
        var index = await IndexAsync(Catalog, model: "model-a");

        var response = await Service(index, Standard, new FakeEmbeddings(_ => [1, 0, 0], model: current)).SearchAsync(Related(Source));

        Assert.Equal(expected, Names(response));
    }

    // Bug: without embeddings nothing is related, an item sharing no word comes back, or the source is among its own related items.
    [Fact]
    public async Task WithoutEmbeddings_ReturnsTheItemsSharingTheSourcesWords()
    {
        Item source = new("walnut-blank", "walnut bowl blank", null);
        var index = await IndexAsync([source, new("pen-blank", "walnut pen blank", null), new("maple-bowl", "maple bowl", null), new("chuck", "lathe chuck", null)]);

        var response = await Service(index, Standard, null).SearchAsync(Related(source));

        Assert.Equal(["maple-bowl", "pen-blank"], Names(response).Order());
    }

    // Bug: an unknown item, or one that exists only in another language than the requested one, throws, returns everything or relates to the
    // other language's version; or a related request loads Did you mean's suggestion lists.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnknownSourceOrOnlyInAnotherLanguage_ReturnsNothing(bool otherLanguage)
    {
        var index = await IndexAsync([Source with { Language = "de" }, Spindle, Skew]);
        var suggestions = FixedSuggestionLists.None;

        var response = await Service(index, Standard, null, suggestions: suggestions)
            .SearchAsync(Related(otherLanguage ? Source : new Item("unknown", "unknown", null)) with { LanguageName = "en" });

        Assert.Empty(response.Hits);
        Assert.Equal(0, response.TotalHits);
        Assert.Null(response.DidYouMean);
        Assert.Equal(0, suggestions.Loads);
    }

    // Bug: a visitor who may not see the source learns its topic from its related items, or sees a related item they may not see, one outside
    // the search's show-only conditions or one a rule hides, because it is nearest.
    [Fact]
    public async Task AccessShowOnlyAndHides_ApplyToTheSourceAndTheRelatedItems()
    {
        Item securedSource = Source with { Name = "secured-source", ItemGuid = Guid.NewGuid(), Access = SuiteAccess.Roles(["HR"]) };
        var index = await IndexAsync([.. Catalog, Secret, Toy, Hidden, securedSource]);
        RuleDefinition[] rules = [new(1, HybridSearchTests.Index, 1, Publication.Always, [], new RuleActions([], [Hidden.ItemGuid], [], null))];
        var service = Service(index, Standard, null, rules: rules);
        var tools = new TermQuery(new Term("Kind", "tools"));

        var visible = await service.SearchAsync(Related(Source) with { ShowOnly = tools });
        var secured = await service.SearchAsync(Related(securedSource));

        Assert.Equal(["spindle-gouge", "skew"], Names(visible));
        Assert.Empty(secured.Hits);
    }

    // Bug: query text alongside RelatedTo is silently ignored or searched, or an empty GUID is looked up.
    [Theory]
    [InlineData("gouge", false)]
    [InlineData(null, true)]
    public async Task RelatedTo_WithQueryTextOrAnEmptyGuid_IsRejected(string? query, bool emptyGuid)
    {
        var index = await IndexAsync(Catalog);

        await Assert.ThrowsAsync<ArgumentException>(() => Service(index, Standard, null)
            .SearchAsync(Related(Source) with { Query = query, RelatedTo = emptyGuid ? Guid.Empty : Source.ItemGuid }));
    }

    // Bug: facet counts or totals count the whole index instead of the related items, or paging skips or repeats a related item.
    [Fact]
    public async Task FacetsTotalsAndPaging_AreThoseOfTheRelatedItems()
    {
        var index = await IndexAsync(Catalog);

        var response = await Service(index, Standard, null).SearchAsync(Related(Source) with { Page = 2, PageSize = 1 });

        Assert.Equal(["lathe"], Names(response));
        Assert.Equal(3, response.TotalHits);
        var kind = Assert.Single(response.Facets, facet => facet.Dimension == "Kind");
        Assert.Equal([("tools", 2), ("machines", 1)], kind.Values.Select(value => (value.Label, value.Count)));
    }

    /// <summary>A related-items request for <paramref name="source"/>, untracked.</summary>
    private static SuiteSearchRequest Related(Item source) => new() { IndexName = HybridSearchTests.Index, RelatedTo = source.ItemGuid, TrackAnalytics = false, PageSize = 20 };

    /// <summary>The names of the hits, in order.</summary>
    private static string[] Names(SuiteSearchResponse response) => [.. response.Hits.Select(hit => hit.Fields["Name"][0])];

    /// <summary>
    /// Indexes <paramref name="items"/>, each with its embedding (secured ones included) when it has a vector, from a generator reporting
    /// <paramref name="model"/>.
    /// </summary>
    private static Task<IndexParts> IndexAsync(Item[] items, string? model = null)
    {
        var vectors = items.Where(item => item.Vector is not null).DistinctBy(item => item.Title).ToDictionary(item => item.Title, item => item.Vector!);
        // Secured items are embedded too, so the access test sees them as candidates by meaning.
        var writer = new SuiteDocumentWriter<HybridDocument>
        {
            Embeddings = vectors.Count > 0
                ? TestAccess.Embeddings(new FakeEmbeddings(text => vectors[text], model: model), new SuiteSemanticOptions { EmbedSecuredDocuments = true })
                : null,
        };
        return HybridSearchTests.IndexAsync(writer, items.Select(item => (
            new HybridDocument { Title = item.Title, Name = item.Name, Kind = item.Kind, Access = item.Access },
            (IIndexEventItemModel)new IndexEventReusableItemModel(1, item.ItemGuid, item.Language, "Shop.Product", item.Name, item.Access != SuiteAccess.Public, 1, 1))));
    }

    /// <summary>An item to index: its name, title, embedding (null for none), facet value, access and language.</summary>
    private sealed record Item(string Name, string Title, float[]? Vector)
    {
        public Guid ItemGuid { get; init; } = Guid.NewGuid();

        public string Kind { get; init; } = "tools";

        public SuiteAccess Access { get; init; } = SuiteAccess.Public;

        public string Language { get; init; } = "en";
    }
}
