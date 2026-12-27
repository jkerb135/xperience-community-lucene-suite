using System.Security.Claims;
using System.Text.Json;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Searches show each visitor only the documents Kentico's page check lets them see.</summary>
public sealed class MemberAccessSearchTests
{
    internal const string Index = "access-test";
    internal static readonly Analyzer Analyzer = new StandardAnalyzer(LuceneVersion.LUCENE_48);

    // One document per kind of access, named after it; every title is "report".
    private static readonly AccessEntry[] Documents =
    [
        new("public", SuiteAccess.Public, "report"),
        new("members", SuiteAccess.Members, "report"),
        new("hr", SuiteAccess.Roles(["HR"]), "report"),
        new("billing", SuiteAccess.Roles(["Billing"]), "report"),
        new("none", SuiteAccess.Nobody, "report"),
    ];

    private static readonly IndexParts WithAccess = Build(Documents, writeAccess: true);
    private static readonly IndexParts WithoutAccess = Build(Documents, writeAccess: false);

    public static TheoryData<string?, string[], string[]> Visitors => new()
    {
        { null, [], ["public"] },
        { "jane", [], ["members", "public"] },
        { "jane", ["HR"], ["hr", "members", "public"] },
    };

    // Bug: a visitor finds secured documents Kentico would not show them: members-only documents anonymously, another role's documents, or none.
    [Theory]
    [MemberData(nameof(Visitors))]
    public async Task Visitor_SeesOnlyTheDocumentsTheirMembershipAllows(string? member, string[] roles, string[] expected)
    {
        var response = await Service(member, roles).SearchAsync(Request());

        Assert.Equal(expected, Names(response));
        Assert.Equal(expected.Length, response.TotalHits);
    }

    // Bug: a pin, the total or a facet count reveals a document the visitor may not see.
    [Fact]
    public async Task PinsTotalsAndFacetCounts_LeaveOutWhatTheVisitorMayNotSee()
    {
        var billing = Documents.Single(document => document.Name == "billing").ItemGuid;
        var pin = new RuleDefinition(1, Index, 1, Publication.Always, [new RuleQueryCondition(RuleAnchoring.Is, "report", [], null)],
            new RuleActions([new RulePin(billing, 1)], [], [], null, false));

        var response = await Service("jane", ["HR"], rules: [pin]).SearchAsync(Request());

        Assert.DoesNotContain(response.Hits, hit => hit.ItemGuid == billing);
        Assert.Equal(3, response.TotalHits);
        Assert.Equal(3, response.Facets.Single(facet => facet.Dimension == "Kind").Values.Single().Count);
    }

    // Bug: an index built before the access field shows secured documents once secured items are indexed, or hides everything while they are not.
    [Fact]
    public async Task IndexWithoutTheAccessField_IsUnfilteredWhileSecuredItemsAreOff_AndEmptyWithOneWarningWhileOn_InEitherOfKenticosReadings()
    {
        var logger = new RecordingLogger<SuiteSearchService>();
        var off = Service(null, [], index: WithoutAccess, securedItems: false);
        var on = Service(null, [], index: WithoutAccess, securedItems: true, logger: logger);

        Assert.Equal(5, (await off.SearchAsync(Request())).TotalHits);
        Assert.Equal(0, (await on.SearchAsync(Request())).TotalHits);
        Assert.Equal(0, (await on.SearchAsync(Request())).TotalHits);
        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains(Index, message);

        // Kentico's publish events read the app setting even when the host binds no options, so the setting alone also fails closed.
        var configured = Service(null, [], index: WithoutAccess, securedItems: false, configuration: new ConfigurationBuilder()
            .AddInMemoryCollection([new("CMSLuceneSearch:IncludeSecuredItems", "true")]).Build());
        Assert.Equal(0, (await configured.SearchAsync(Request())).TotalHits);
    }

    // Bug: the admin's searches show secured documents, the query tester's assumed member does not see what that member would, or a visitor's
    // request carrying assumed conditions gets their access.
    [Fact]
    public async Task AdminSearch_IsPublicOnly_UnlessTheQueryTesterAssumesAMember()
    {
        using var settings = JsonDocument.Parse("""{"memberRoles":["HR"]}""");
        RuleTypedEntry[] assumed = [new(RulePresets.MemberRole, settings.RootElement.Clone())];
        var service = Service("jane", ["Billing"]);

        Assert.Equal(["public"], Names(await service.SearchAsync(Request() with { IsAdminSearch = true })));
        Assert.Equal(["hr", "members", "public"], Names(await service.SearchAsync(Request() with { IsAdminSearch = true, AssumedConditions = assumed })));
        Assert.Equal(["public"], Names(await Service(null, []).SearchAsync(Request() with { AssumedConditions = assumed })));
    }

    // Bug: Kentico's preview, which a shareable preview link opens for anyone without signing in, shows every secured document the page's
    // search returns.
    [Fact]
    public async Task KenticoPreview_ShowsPublicDocumentsOnly_WhoeverIsSignedIn()
    {
        Assert.Equal(["public"], Names(await Service(null, [], preview: true).SearchAsync(Request())));
        Assert.Equal(["public"], Names(await Service("jane", ["Billing"], preview: true).SearchAsync(Request())));
        Assert.Equal(["public"], Names(await Service(null, [], preview: true).SearchAsync(Request() with { IsAdminSearch = true })));
    }

    private static SuiteSearchRequest Request() => new() { IndexName = Index, Query = "report", TrackAnalytics = false, PageSize = 20 };

    /// <summary>The names of the hits, sorted.</summary>
    private static string[] Names(SuiteSearchResponse response) => [.. response.Hits.Select(hit => hit.Fields["Name"][0]).Order(StringComparer.Ordinal)];

    /// <summary>The search service over <paramref name="index"/>, for a visitor signed in as <paramref name="member"/> (null: anonymous).</summary>
    internal static SuiteSearchService Service(
        string? member,
        string[] roles,
        Func<SuiteSearchRequest, SuiteSearchRequest>? searching = null,
        RuleDefinition[]? rules = null,
        IndexParts? index = null,
        bool securedItems = true,
        bool preview = false,
        ILogger<SuiteSearchService>? logger = null,
        IConfiguration? configuration = null,
        SuiteSearchOptions? options = null,
        SuggestionLists? lists = null,
        Action<IServiceCollection>? access = null)
    {
        var (context, provider) = Visitor(member, roles, preview, securedItems, configuration, access);
        options ??= Options();
        return new HookedSearch(
            new SuiteSearchServiceDependencies(
                new SingleIndex(TestIndexes.Named(Index, typeof(AccessStrategy), Analyzer)),
                new FacetedSearch(index ?? WithAccess),
                provider,
                new DefaultSearchQueryFactory(Microsoft.Extensions.Options.Options.Create(options)),
                new FixedIndexSettings(options),
                new FixedRules(rules ?? []),
                FixedSynonyms.None,
                FixedStopwords.None,
                new FixedSuggestionLists(lists ?? SuggestionLists.Empty),
                new FixedHttpContext(context),
                TimeProvider.System,
                logger ?? NullLogger<SuiteSearchService>.Instance),
            searching);
    }

    /// <summary>The suggestion source over <paramref name="index"/>, for a visitor signed in as <paramref name="member"/> (null: anonymous).</summary>
    internal static FixedSuggestionLists SuggestionsFor(
        string? member, string[] roles, IndexParts index, SuggestionLists lists, IReadOnlyList<CuratedSuggestion>? curated = null, bool securedItems = true,
        SuiteSearchOptions? options = null, ISearchQueryFactory? queryFactory = null, Action<IServiceCollection>? access = null)
    {
        var (_, provider) = Visitor(member, roles, securedItems: securedItems, access: access);
        options ??= Options();
        return new FixedSuggestionLists(
            lists,
            indexManager: new SingleIndex(TestIndexes.Named(Index, typeof(AccessStrategy), Analyzer)),
            searchService: new FacetedSearch(index),
            indexSettings: new FixedIndexSettings(options),
            queryFactory: queryFactory ?? new DefaultSearchQueryFactory(Microsoft.Extensions.Options.Options.Create(options)),
            services: provider,
            curated: curated);
    }

    /// <summary>Settings searching the Title field of the index.</summary>
    internal static SuiteSearchOptions Options()
    {
        var options = new SuiteSearchOptions();
        options.SearchFields[Index] = new() { ["Title"] = 1f };
        return options;
    }

    /// <summary>A request as Kentico signs in members, and the services that read its member and Kentico Lucene's secured items setting.</summary>
    /// <param name="access">Registers the site's access filters; null registers none.</param>
    private static (HttpContext Context, IServiceProvider Services) Visitor(
        string? member, string[] roles, bool preview = false, bool securedItems = true, IConfiguration? configuration = null, Action<IServiceCollection>? access = null)
    {
        var context = RuleSearchTests.PreviewContext(preview);
        context.User = member is null
            ? new ClaimsPrincipal(new ClaimsIdentity())
            : new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, member)], "Identity.Application"));
        var services = new ServiceCollection()
            .AddSingleton<AccessStrategy>()
            .AddSingleton<MemberRoleReader>(new StubMember(roles, context))
            .AddSingleton(Microsoft.Extensions.Options.Options.Create(new LuceneSearchOptions { IncludeSecuredItems = securedItems }))
            .AddSingleton(configuration ?? new ConfigurationBuilder().Build());
        (access ?? (none => none.AddSiteAccess()))(services);
        return (context, services.BuildServiceProvider());
    }

    /// <summary>Indexes the documents as Kentico does: writer output, base fields, facets; without the access field when <paramref name="writeAccess"/> is false.</summary>
    internal static IndexParts Build(IEnumerable<AccessEntry> documents, bool writeAccess = true)
    {
        var writer = new SuiteDocumentWriter<AccessDocument>();
        var config = writer.CreateFacetsConfig();
        var directory = new RAMDirectory();
        var taxonomy = new RAMDirectory();
        using (var index = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, Analyzer)))
        using (var taxonomyWriter = new DirectoryTaxonomyWriter(taxonomy))
        {
            foreach (var (name, access, title, guid, published) in documents)
            {
                var item = new IndexEventReusableItemModel(1, guid, "en", "Test.Report", name, access != SuiteAccess.Public, 1, 1);
                var document = writer.Write(new AccessDocument { Title = title, Name = name, Kind = "report", Published = published, Access = access }, item);
                if (!writeAccess)
                {
                    document.RemoveFields(SuiteAccess.FieldName);
                }

                document.Add(new StringField(BaseDocumentProperties.ITEM_GUID, guid.ToString(), Field.Store.YES));
                index.AddDocument(config.Build(taxonomyWriter, document));
            }
        }

        var searcher = new IndexSearcher(DirectoryReader.Open(directory));
        return new IndexParts(searcher, new DrillSideways(searcher, config, new DirectoryTaxonomyReader(taxonomy)));
    }

    /// <summary>A searcher with its drill-sideways counter.</summary>
    internal sealed record IndexParts(IndexSearcher Searcher, DrillSideways DrillSideways);

    /// <summary>A document to index: its name, who may see it and its title.</summary>
    /// <param name="Name">The document's name.</param>
    /// <param name="Access">Who may see it.</param>
    /// <param name="Title">Its title.</param>
    /// <param name="Published">Its date, or null.</param>
    internal sealed record AccessEntry(string Name, SuiteAccess Access, string Title, DateTime? Published = null)
    {
        public Guid ItemGuid { get; } = Guid.NewGuid();

        public void Deconstruct(out string name, out SuiteAccess access, out string title, out Guid itemGuid, out DateTime? published) =>
            (name, access, title, itemGuid, published) = (Name, Access, Title, ItemGuid, Published);
    }

    /// <summary>A report: its title, its name (the access it has) and a facet every report shares.</summary>
    public sealed class AccessDocument : SuiteDocument
    {
        [SuiteTextField]
        public string? Title { get; init; }

        [SuiteKeywordField]
        public string? Name { get; init; }

        [SuiteKeywordField(Facet = true)]
        public string? Kind { get; init; }

        public DateTime? Published { get; init; }
    }

    /// <summary>The index's strategy, which gives the facet configuration.</summary>
    private sealed class AccessStrategy : DefaultLuceneIndexingStrategy
    {
        /// <inheritdoc/>
        public override FacetsConfig FacetsConfigFactory() => new SuiteDocumentWriter<AccessDocument>().CreateFacetsConfig();
    }

    /// <summary>Lends the fixed searcher and its drill-sideways counter.</summary>
    private sealed class FacetedSearch(IndexParts parts) : ILuceneSearchService
    {
        public TResult UseSearcher<TResult>(LuceneIndex index, Func<IndexSearcher, TResult> useIndexSearcher) => useIndexSearcher(parts.Searcher);

        public TResult UseSearcherWithFacets<TResult>(LuceneIndex index, Query query, int n, Func<IndexSearcher, MultiFacets, TResult> useIndexSearcher) =>
            throw new NotSupportedException();

        public TResult UseSearcherWithDrillSideways<TResult>(LuceneIndex index, Func<IndexSearcher, DrillSideways, TResult> useIndexSearcher) =>
            useIndexSearcher(parts.Searcher, parts.DrillSideways);
    }

    /// <summary>Resolves the one index by name.</summary>
    private sealed class SingleIndex(LuceneIndex index) : ILuceneIndexManager
    {
        public LuceneIndex? GetIndex(string indexName) => string.Equals(indexName, index.IndexName, StringComparison.OrdinalIgnoreCase) ? index : null;

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }

    /// <summary>A search service whose OnSearching runs the given hook.</summary>
    private sealed class HookedSearch(SuiteSearchServiceDependencies dependencies, Func<SuiteSearchRequest, SuiteSearchRequest>? searching)
        : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) => searching?.Invoke(request) ?? request;
    }
}
