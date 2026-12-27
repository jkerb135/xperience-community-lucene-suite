using System.Security.Claims;

using CMS.Websites.Routing;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Facet;
using Lucene.Net.Index;
using Lucene.Net.Search;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

using static XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests;

using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The filters a chat bot may set, read through <see cref="SuiteSearchPages.FilterVocabularyAsync"/> over a faceted in-memory index.</summary>
public sealed class FilterVocabularyTests
{
    private const string Index = "vocabulary-test";
    private const string Name = "Shop";

    private static readonly (ProductDocument Product, string Language)[] Products =
    [
        (new() { ItemGuid = Guid.NewGuid(), Title = "Hart mallet", Brand = "Hart", Price = 20m }, "en"),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Hart heavy mallet", Brand = "Hart", Price = 80m }, "en"),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Anvil mallet", Brand = "Anvil", Price = 15m }, "en"),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Crown chisel", Brand = "Crown", Price = 30m }, "en"),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Vault mallet", Brand = "Vault", Price = 10m, Access = SuiteAccess.Roles(["HR"]) }, "en"),
        (new() { ItemGuid = Guid.NewGuid(), Title = "Maillet Lune", Brand = "Lune", Price = 25m }, "fr"),
    ];

    private static readonly (IndexSearcher Searcher, DrillSideways DrillSideways) Parts = NaturalLanguageFiltersTests.Build(Products);

    private static readonly SuiteSearchDefinition<ProductDocument> Definition = SuiteSearchDefinition<ProductDocument>.Create(Index, b => b
        .Filter<TermFilter>("maker", d => d.Brand)
        .Filter<FacetFilter>("brand", d => d.Brand)
        .Label("brand", "Brand")
        .Filter<BooleanFilter>("instock", d => d.InStock)
        .Filter<CustomFilter>("custom", new CustomFilterProperties { Apply = context => new() { Query = new TermQuery(new Term("Brand", context.Values[0])) } })
        .Filter<RangeFilter>("price", d => d.Price)
        .Label("price", "Price")
        .Filter<RangeFilter>("added", d => d.Added)
        .Filter<SortFilter>("sort", new SortFilterProperties()
            .Option("cheap", nameof(ProductDocument.Price), label: "Price: low to high")
            .Option("new", nameof(ProductDocument.Added), descending: true)));

    // Bug: a filter whose value format cannot be described (Term, Custom) is offered, a filter is missing, or the order or labels differ from the
    // declaration.
    [Fact]
    public async Task OnlyFacetBooleanRangeAndSortFilters_AreListed_InDeclarationOrder()
    {
        await using var host = await Start();

        var entries = await Vocabulary(host);

        Assert.Equal(
            [("brand", "Brand", SuiteFilterKind.Facet), ("instock", "instock", SuiteFilterKind.Boolean), ("price", "Price", SuiteFilterKind.Range),
                ("added", "added", SuiteFilterKind.Range), ("sort", "sort", SuiteFilterKind.Sort)],
            entries.Select(entry => (entry.Name, entry.Label, entry.Kind)));
    }

    // Bug: the first visitor's facet values are kept for ten minutes and listed to a visitor the site's access filter shows other documents.
    [Fact]
    public async Task FacetValues_AreNotSharedBetweenVisitorsTheSitesRuleTellsApart()
    {
        string brand = "Hart";
        await using var host = await Start(access: access => access.Field("Brand", brand));

        var first = await Vocabulary(host);
        brand = "Anvil";
        var second = await Vocabulary(host);

        Assert.Equal(["Hart"], first[0].Values!.Select(value => value.Value));
        Assert.Equal(["Anvil"], second[0].Values!.Select(value => value.Value));
    }

    // Bug: the facet values follow the caller's access, so a value held only by a members-only document reaches a chat bot when a member asks.
    [Fact]
    public async Task FacetValues_NeverIncludeValuesOfRestrictedDocuments_EvenForAMember()
    {
        await using var host = await Start(member: true);

        var brand = (await Vocabulary(host, "en")).Single(entry => entry.Name == "brand");

        Assert.Equal(["Anvil", "Crown", "Hart"], brand.Values!.Select(value => value.Value).Order());
    }

    // Bug: the facet values a chat bot gets hold documents a filter hides on every website channel but opens for when the channel is missing,
    // because the request that asks has none.
    [Fact]
    public async Task FacetValues_AreNone_WhenTheFilterAsksForAChannelTheRequestLacks()
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var channel = TestAccess.KenticoChannel(accessor);
        await using var host = await Start(
            access: access => _ = string.IsNullOrEmpty(channel.WebsiteChannelName) ? access.Everything() : access.AnyOf(_ => { }),
            more: services => services.AddSingleton<IHttpContextAccessor>(accessor).AddSingleton(channel));

        var brand = (await Vocabulary(host, "en")).Single(entry => entry.Name == "brand");

        Assert.Empty(brand.Values!);
    }

    // Bug: the facet values are not capped, so a large facet floods a chat bot's context, or one cap is ignored.
    [Theory]
    [InlineData(2, 10, 2)]
    [InlineData(50, 1, 1)]
    public async Task FacetValues_AreCappedByMaxFilterValues_AndTheIndexsValuesPerFilter(int maxFilterValues, int valuesPerFilter, int expected)
    {
        await using var host = await Start(maxFilterValues: maxFilterValues, valuesPerFilter: valuesPerFilter);

        var brand = (await Vocabulary(host, "en")).Single(entry => entry.Name == "brand");

        Assert.Equal(expected, brand.Values!.Count);
    }

    // Bug: a sort lists labels as values or loses its labels, a Boolean filter offers a value it cannot bind, or a range lists values or does not
    // say whether it takes numbers or dates.
    [Fact]
    public async Task SortBooleanAndRange_DescribeTheirValues()
    {
        await using var host = await Start();

        var entries = (await Vocabulary(host)).ToDictionary(entry => entry.Name);

        Assert.Equal([new("cheap", "Price: low to high"), new SuiteFilterVocabularyValue("new", "new")], entries["sort"].Values!);
        Assert.Equal([new SuiteFilterVocabularyValue("true", "true")], entries["instock"].Values!);
        Assert.Equal((null, SuiteValueType.Decimal), (entries["price"].Values, entries["price"].RangeType));
        Assert.Equal((null, SuiteValueType.DateTime), (entries["added"].Values, entries["added"].RangeType));
        Assert.Null(entries["sort"].RangeType);
    }

    // Bug: the language is ignored, so a chat bot is offered facet values no document in the visitor's language has.
    [Theory]
    [InlineData("en", new[] { "Anvil", "Crown", "Hart" })]
    [InlineData("fr", new[] { "Lune" })]
    public async Task FacetValues_AreNarrowedToTheLanguage(string language, string[] expected)
    {
        await using var host = await Start();

        var brand = (await Vocabulary(host, language)).Single(entry => entry.Name == "brand");

        Assert.Equal(expected, brand.Values!.Select(value => value.Value).Order());
    }

    // Bug: a language the index does not list is searched and cached, so a caller passing request values grows the cache without bound (or
    // lists values from no document).
    [Fact]
    public async Task ALanguageTheIndexDoesNotList_Throws_AndAListedOneMatchesIgnoringCase()
    {
        await using var host = await Start();

        await Assert.ThrowsAsync<ArgumentException>(() => Vocabulary(host, "/evil.example"));

        Assert.Equal(["Lune"], (await Vocabulary(host, "FR")).Single(entry => entry.Name == "brand").Values!.Select(value => value.Value));
    }

    // Bug: an unknown name returns an empty list, so a misspelled search silently offers a chat bot nothing, or the error does not say which name.
    [Fact]
    public async Task AnUnknownName_Throws_NamingIt()
    {
        await using var host = await Start();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Vocabulary(host, name: "Nope"));

        Assert.Contains("'Nope'", error.Message);
    }

    /// <summary>Reads the vocabulary of a search as a request would.</summary>
    /// <param name="host">The host.</param>
    /// <param name="language">The language name; null for every language.</param>
    /// <param name="name">The search's name.</param>
    /// <returns>The entries.</returns>
    private static Task<IReadOnlyList<SuiteFilterVocabularyEntry>> Vocabulary(Host host, string? language = null, string name = Name) =>
        host.App.Services.GetRequiredService<SuiteSearchPages>().FilterVocabularyAsync(new DefaultHttpContext { RequestServices = host.App.Services }, name, language);

    /// <summary>Starts a host over the faceted index with <see cref="Definition"/> declared as <see cref="Name"/>.</summary>
    /// <param name="maxFilterValues">The most values per filter.</param>
    /// <param name="valuesPerFilter">The index's facet values per filter.</param>
    /// <param name="member">Whether an HR member, who may see the restricted product, is signed in.</param>
    /// <param name="access">The rule of the site's access filter; null registers none.</param>
    /// <param name="more">Registers more services, after the others.</param>
    /// <returns>The started host.</returns>
    private static Task<Host> Start(
        int maxFilterValues = 50, int valuesPerFilter = 10, bool member = false, Action<SuiteAccessFilterBuilder>? access = null, Action<IServiceCollection>? more = null) =>
        Host.Start(index: Index, searcher: Parts.Searcher, services: services =>
        {
            var options = new SuiteSearchOptions();
            options.SearchFields[Index] = new() { ["Title"] = 1f };
            services.AddSingleton<NaturalLanguageFiltersTests.ProductStrategy>();
            services.AddSingleton<ILuceneIndexManager>(new NamedIndexes(["en", "fr"], (Index, typeof(NaturalLanguageFiltersTests.ProductStrategy))));
            services.AddSingleton<ILuceneSearchService>(new NaturalLanguageFiltersTests.FacetedSearch(Parts));
            services.AddSingleton<IndexSettingsProvider>(new FixedIndexSettings(options, EffectiveIndexSettings.Defaults(options, Index) with { FacetValuesPerDimension = valuesPerFilter }));
            services.Configure<SuiteSearchOptions>(o => o.Chat.MaxFilterValues = maxFilterValues);
            services.AddLuceneSuiteSearch(Name, Definition);
            if (access is not null)
            {
                services.AddSingleton(new SiteAccessFilterTests.RuleBox((builder, _) => access(builder)))
                    .AddSiteAccess(new RegisterAccessFilterAttribute(typeof(SiteAccessFilterTests.BoxedRule)));
            }

            if (member)
            {
                var context = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "jane")], "Identity.Application")),
                    RequestServices = new ServiceCollection().BuildServiceProvider(),
                };
                services.AddSingleton<MemberRoleReader>(new StubMember(["HR"], context));
            }

            more?.Invoke(services);
        });
}
