using System.Security.Claims;

using CMS.Websites.Routing;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Index;
using Lucene.Net.Search;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

using static XperienceCommunity.Lucene.Suite.Tests.MemberAccessSearchTests;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// The access filters a site registers: they bind searches, suggestions, Did you mean and corrections alike, only ever hide documents, and show
/// nothing when they cannot be applied.
/// </summary>
public sealed class SiteAccessFilterTests
{
    private const string IndexName = MemberAccessSearchTests.Index;
    private static readonly DateTime Today = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    // "quarterly", "lodger" and "invoice" are only in the document named "acme"; everything is public to Kentico except "staff".
    private static readonly AccessEntry[] Documents =
    [
        new("globex", SuiteAccess.Public, "annual report ledger", Today),
        new("acme", SuiteAccess.Public, "invoice lodger quarterly report", Today.AddDays(1)),
        new("staff", SuiteAccess.Members, "staff report"),
    ];

    private static readonly IndexParts Indexed = MemberAccessSearchTests.Build(Documents);
    private static readonly IndexParts WithoutAccessField = MemberAccessSearchTests.Build(Documents, writeAccess: false);

    /// <summary>Rules that cannot be applied.</summary>
    private static readonly Dictionary<string, Action<SuiteAccessFilterBuilder>> Broken = new()
    {
        ["throws"] = _ => throw new FormatException("tenant secret-tenant not found"),
        ["adds nothing"] = _ => { },
        ["blank value"] = access => access.AnyOf(any => any.Field("Name", "globex").Field("Name", " ")),
        ["null value"] = access => access.Field("Name", null!),
        ["unknown field"] = access => access.Field("Tenant", "globex"),
        ["unknown field beside a known one"] = access => access.AnyOf(any => any.Field("Name", "globex").Field("Tenant", "globex")),
        ["field in the wrong case"] = access => access.Field("name", "globex"),
        ["no values"] = access => access.AnyOf(_ => { }),
        ["no values among others"] = access => access.Field("Name", "globex").AnyOf(_ => { }),
        ["too many values"] = access => access.AnyOf(any => Enumerable.Range(0, 2000).ToList().ForEach(i => any.Field("Name", i == 0 ? "globex" : $"t{i}"))),
        ["range without bounds"] = access => access.Range("Published", null, null),
        ["word of a tokenized field"] = access => access.Field("Title", "ledger"),
        ["async group"] = access => access.AllOf(async all =>
        {
            all.Field("Kind", "report");
            await Task.Yield();
            all.Field("Name", "globex");
        }),
        ["range from after to"] = access => access.Range("Published", Today, Today.AddDays(-1)),
    };

    public static TheoryData<string> BrokenRules => [.. Broken.Keys];

    // Bug: a document the site's rule hides shows as a hit or pin, or in the total or a facet count, where rules may otherwise ignore filters.
    [Fact]
    public async Task HitsPinsTotalAndFacetCounts_LeaveOutWhatTheRuleHides()
    {
        var acme = Documents[1].ItemGuid;
        var pin = new RuleDefinition(1, IndexName, 1, Publication.Always, [new RuleQueryCondition(RuleAnchoring.Is, "report", [], null)],
            new RuleActions([new RulePin(acme, 1)], [], [], null, false));

        var open = await Service(null, [], rules: [pin], index: Indexed).SearchAsync(Request("report"));
        var response = await Service(null, [], rules: [pin], index: Indexed, access: Rule(access => access.Field("Name", "globex"))).SearchAsync(Request("report"));

        Assert.Equal(acme, open.Hits[0].ItemGuid);
        Assert.Equal(["globex"], Names(response));
        Assert.Equal(1, response.TotalHits);
        Assert.Equal(1, response.Facets.Single(facet => facet.Dimension == "Kind").Values.Single().Count);
    }

    // Bug: the words of a document the site's rule hides come out through a suggestion, Did you mean (asked on its own or in a search) or a typo
    // correction, or such a word counts as spelled right; on an index with or without the member access field.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SuggestionsDidYouMeanAndCorrections_RevealNoWordOnlyHiddenDocumentsHold(bool accessField)
    {
        var index = accessField ? Indexed : WithoutAccessField;
        var globex = await Words(index, accessField, Rule(access => access.Field("Name", "globex")));
        var both = await Words(index, accessField, Rule(access => access.AnyOf(any => any.Field("Name", "globex").Field("Name", "acme"))));

        Assert.Equal(new SeenWords("annual ledger|annual report", "", "annual quartrly", "annual quartrly", "", "ledger"), globex);
        Assert.Equal(new SeenWords("annual quarterly|annual ledger|annual report", "invoice lodger", "annual quarterly", "annual quarterly", "quarterly", ""), both);
    }

    // Bug: a filter that fails, is empty or names a field the index does not have lets everything through in one of the places it applies to.
    [Theory]
    [MemberData(nameof(BrokenRules))]
    public async Task AFilterThatCannotBeApplied_ShowsAndSuggestsNothing(string rule)
    {
        var access = Rule(Broken[rule]);

        var response = await Service(null, [], index: Indexed, access: access).SearchAsync(Request("report"));

        Assert.Empty(response.Hits);
        Assert.Equal(0, response.TotalHits);
        Assert.Equal(new SeenWords("", "", null, null, "", ""), await Words(Indexed, true, access));
    }

    // Bug: a filter in an assembly without Kentico's AssemblyDiscoverable mark, as this one, is never read, so everything it hides is shown.
    [Fact]
    public void AnAssemblyWithoutKenticosMark_IsReadForFiltersToo()
    {
        Assert.Empty(typeof(SiteAccessFilterTests).Assembly.GetCustomAttributes(typeof(CMS.AssemblyDiscoverableAttribute), false));
        Assert.Contains(typeof(SiteAccessFilterTests).Assembly, SiteAccessFilters.ReferencingAssemblies());
    }

    // Bug: the log does not say why a site's search went empty, repeats it for every search, or holds what the filter threw, which may name a visitor.
    [Theory]
    [InlineData("throws", "failed")]
    [InlineData("adds nothing", "Everything()")]
    [InlineData("unknown field", "Tenant")]
    public async Task AFilterThatCannotBeApplied_IsLoggedOnceWithoutItsMessage(string rule, string reason)
    {
        var logger = new RecordingLogger<SiteAccessFilters>();
        var service = Service(null, [], index: Indexed, access: services => services.AddSingleton(new RuleBox((access, _) => Broken[rule](access)))
            .AddSiteAccess(null, logger, new RegisterAccessFilterAttribute(typeof(BoxedRule))));

        await service.SearchAsync(Request("report"));
        await service.SearchAsync(Request("report"));

        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, level);
        Assert.Contains(nameof(BoxedRule), message);
        Assert.Contains(reason, message);
        Assert.DoesNotContain("secret-tenant", message);
        Assert.Empty(logger.Exceptions);
    }

    // Bug: one of several registered filters replaces the others, or a filter shows what Kentico's member access hides.
    [Fact]
    public async Task Filters_AllApply_AndNeverWidenMemberAccess()
    {
        Action<IServiceCollection> everything = Rule(access => access.Everything());
        Action<IServiceCollection> two = services => services.AddSingleton(new RuleBox((access, _) => access.AnyOf(any => any.Field("Name", "globex").Field("Name", "acme"))))
            .AddSiteAccess(new RegisterAccessFilterAttribute(typeof(BoxedRule)), new RegisterAccessFilterAttribute(typeof(AcmeOrStaff)));

        Assert.Equal(["acme"], Names(await Service("jane", [], index: Indexed, access: two).SearchAsync(Request("report"))));
        Assert.Equal(["acme", "globex"], Names(await Service(null, [], index: Indexed, access: everything).SearchAsync(Request("report"))));
        Assert.Equal(["acme", "globex", "staff"], Names(await Service("jane", [], index: Indexed, access: everything).SearchAsync(Request("report"))));
        Assert.Empty((await Service(null, [], index: Indexed, access: Rule(access => access.Field("Name", "staff"))).SearchAsync(Request("report"))).Hits);
    }

    // Bug: Everything() beside a condition, or inside an "all of" group, switches the condition off.
    [Fact]
    public async Task Everything_DoesNotSwitchOffAConditionBesideIt()
    {
        var beside = Rule(access => access.Everything().Field("Name", "globex"));
        var inside = Rule(access => access.AllOf(all => all.Field("Name", "globex").Everything()));

        Assert.Equal(["globex"], Names(await Service(null, [], index: Indexed, access: beside).SearchAsync(Request("report"))));
        Assert.Equal(["globex"], Names(await Service(null, [], index: Indexed, access: inside).SearchAsync(Request("report"))));
    }

    // Bug: a host's OnSearching drops the site's rule by returning a request of its own.
    [Fact]
    public async Task OnSearching_CannotRemoveTheRule()
    {
        var service = Service(null, [], index: Indexed, access: Rule(access => access.Field("Name", "globex")),
            searching: request => new SuiteSearchRequest { IndexName = request.IndexName, Query = request.Query, TrackAnalytics = false });

        Assert.Equal(["globex"], Names(await service.SearchAsync(Request("report"))));
    }

    // Bug: a filter for one index hides documents of another, or a difference in case leaves its index unprotected.
    [Theory]
    [InlineData(null, 1)]
    [InlineData("ACCESS-TEST", 1)]
    [InlineData("other", 2)]
    public async Task IndexName_LimitsTheFilterToThatIndex(string? indexName, int expected)
    {
        var service = Service(null, [], index: Indexed, access: services => services.AddSingleton(new RuleBox((access, _) => access.Field("Name", "globex")))
            .AddSiteAccess(new RegisterAccessFilterAttribute(typeof(BoxedRule)) { IndexName = indexName }));

        Assert.Equal(expected, (await service.SearchAsync(Request("report"))).TotalHits);
    }

    // Bug: a date bound leaves out documents of the bound itself, or lets through documents without a date.
    [Fact]
    public async Task Range_IncludesItsBounds_AndLeavesOutDocumentsWithoutADate()
    {
        Assert.Equal(["globex"], Names(await Service("jane", [], index: Indexed, access: Rule(access => access.Range("Published", null, Today))).SearchAsync(Request("report"))));
        Assert.Equal(["acme"], Names(await Service("jane", [], index: Indexed, access: Rule(access => access.Range("Published", Today.AddDays(1), null))).SearchAsync(Request("report"))));
        Assert.Equal(["acme", "globex"], Names(await Service("jane", [], index: Indexed, access: Rule(access => access.Range("Published", Today, Today.AddDays(1)))).SearchAsync(Request("report"))));
    }

    // Bug: a bound in the server's local time is compared as if it were UTC, so documents show hours early or late.
    [Fact]
    public async Task Range_TakesALocalBoundAsTheSameInstant()
    {
        Assert.Equal(["globex"], Names(await Service("jane", [], index: Indexed, access: Rule(access => access.Range("Published", null, Today.ToLocalTime()))).SearchAsync(Request("report"))));
        Assert.Equal(["acme"], Names(await Service("jane", [], index: Indexed, access: Rule(access => access.Range("Published", Today.AddDays(1).ToLocalTime(), null))).SearchAsync(Request("report"))));
    }

    // Bug: what is sent to an AI service, or shown in the admin as an anonymous visitor's results, holds what the signed-in user of the request
    // may see, or what the request's query string opens; or asking for an anonymous visitor takes the request away from the code that runs after it.
    [Fact]
    public async Task PublicTextAndAdminSearches_AskTheFilterForAnAnonymousVisitor_AndLeaveTheRequestAlone()
    {
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("tenant", "acme")], "Admin")) };
        (context.Request.Host, context.Request.QueryString, context.Request.Headers.Cookie) = (new HostString("shop.test"), new QueryString("?tenant=acme"), "tenant=acme");
        var accessor = new HttpContextAccessor { HttpContext = context };
        Action<IServiceCollection> access = services => services.AddSingleton<IHttpContextAccessor>(accessor).AddSiteAccess(new RegisterAccessFilterAttribute(typeof(TenantRule)));
        var service = Service(null, [], index: Indexed, access: access);
        var services = new ServiceCollection().AddSingleton(Microsoft.Extensions.Options.Options.Create(new LuceneSearchOptions { IncludeSecuredItems = true }));
        access(services);

        var sent = Indexed.Searcher.Search(SuiteVisitorAccess.Public(IndexName, services.BuildServiceProvider()).Filter(Indexed.Searcher.IndexReader)!, 10);
        var admin = await service.SearchAsync(Request("report") with { IsAdminSearch = true });

        Assert.Empty(sent.ScoreDocs);
        Assert.Equal(["globex"], Names(admin));
        Assert.Same(context, accessor.HttpContext);
        Assert.Equal(["acme", "globex"], Names(await service.SearchAsync(Request("report"))));
    }

    // Bug: asked for an anonymous visitor, a filter by website channel or path opens because the channel is lost, or the preview or admin path is
    // not. Uses Kentico's own channel service, so a Kentico version that keeps the channel elsewhere fails here.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAnonymousAdminSearch_KeepsTheWebsiteChannel_ButNotItsPreviewOrThePath(bool preview)
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        accessor.HttpContext.Request.Path = "/admin/search";
        var channel = TestAccess.KenticoChannel(accessor);
        TestAccess.SetChannel(channel, 7, "Shop", preview);
        (string Name, bool Preview, string? Path) seen = default;
        var services = new ServiceCollection().AddSingleton<IHttpContextAccessor>(accessor).AddSingleton(channel)
            .AddSingleton(new RuleBox((access, _) =>
            {
                seen = (channel.WebsiteChannelName, channel.IsPreview, accessor.HttpContext!.Request.Path.Value);
                access.Everything();
            }))
            .AddSiteAccess(new RegisterAccessFilterAttribute(typeof(BoxedRule))).BuildServiceProvider();

        SuiteVisitorAccess.Public(IndexName, services, shownInAdminOnly: true).Filter(Indexed.Searcher.IndexReader);

        Assert.Equal(("Shop", false, ""), (seen.Name, seen.Preview, seen.Path ?? ""));
        Assert.Equal((7, preview), (channel.WebsiteChannelID, channel.IsPreview));
    }

    // Bug: text sent to an AI service from a scheduled task, outside every web request, holds documents of the one host a filter restricts, because
    // the missing host passes for another one.
    [Fact]
    public void PublicText_OutsideAWebRequest_HasNothing_WhenTheFilterAsksForTheHost()
    {
        var accessor = new HttpContextAccessor();
        var services = new ServiceCollection().AddSingleton<IHttpContextAccessor>(accessor)
            .AddSingleton(new RuleBox((access, context) =>
                _ = accessor.HttpContext?.Request.Host.Host == "acme.test" ? access.Field("Name", "globex") : access.Everything()))
            .AddSiteAccess(new RegisterAccessFilterAttribute(typeof(BoxedRule))).BuildServiceProvider();

        var filter = SuiteVisitorAccess.Public(IndexName, services).Filter(Indexed.Searcher.IndexReader)!;

        Assert.Equal(0, Indexed.Searcher.Search(filter, 10).TotalHits);
    }

    // Bug: text the admin sends to an AI service holds the documents of the one channel a filter hides from anonymous visitors, because the admin
    // has no website channel and the filter opens when there is none; or the query tester, which sends nothing, shows nothing for such a filter.
    [Theory]
    [InlineData(null, true, 0)]
    [InlineData(null, false, 2)]
    [InlineData("Intranet", true, 0)]
    [InlineData("Shop", true, 2)]
    public async Task TextForAnAiService_HasNoDocumentsOfAHiddenChannel_WhenTheRequestHasNoChannel(string? requestChannel, bool forAi, int found)
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        accessor.HttpContext.Request.Path = "/admin/api";
        var channel = TestAccess.KenticoChannel(accessor);
        if (requestChannel is not null)
        {
            TestAccess.SetChannel(channel, requestChannel == "Intranet" ? 1 : 2, requestChannel);
        }

        Action<IServiceCollection> access = services => services.AddSingleton<IHttpContextAccessor>(accessor).AddSingleton(channel)
            .AddSingleton(new RuleBox((access, context) => _ = channel.WebsiteChannelName is "Intranet" or "" ? access.Field("Name", "nobody") : access.Everything()))
            .AddSiteAccess(new RegisterAccessFilterAttribute(typeof(BoxedRule)));
        var provider = new ServiceCollection();
        access(provider);

        var sent = SuiteVisitorAccess.Public(IndexName, provider.BuildServiceProvider(), shownInAdminOnly: !forAi).Filter(Indexed.Searcher.IndexReader);
        // A hook that returns a request of its own keeps neither flag; the search for an AI service needs no admin flag of its own.
        var searched = await Service(null, [], index: Indexed, access: access, searching: request => new SuiteSearchRequest { IndexName = request.IndexName, Query = request.Query, TrackAnalytics = false })
            .SearchAsync(Request("report") with { IsAdminSearch = !forAi, IsForAiService = forAi });

        Assert.Equal(found, sent is null ? Indexed.Searcher.IndexReader.NumDocs : Indexed.Searcher.Search(sent, 10).TotalHits);
        Assert.Equal(found, Names(searched).Count());
    }

    // Bug: a search whose results go to an AI service, run while a member is signed in, holds documents only members may see.
    [Fact]
    public async Task ASearchForAnAiService_NeverHoldsMembersOnlyDocuments_WhoeverIsSignedIn()
    {
        var service = Service("jane", [], index: Indexed, access: Rule(access => access.Everything()));

        Assert.Equal(["acme", "globex"], Names(await service.SearchAsync(Request("report") with { IsForAiService = true })));
    }

    // Bug: text the admin sends to an AI service holds an intranet's documents because the admin is opened on the intranet's host, which a filter
    // takes for a visitor's; or on the site, where the channel is known, a filter by host sends nothing.
    [Theory]
    [InlineData("Shop", 2)]
    [InlineData(null, 0)]
    public void TextForAnAiService_KnowsTheHost_OnlyWithAWebsiteChannel(string? requestChannel, int found)
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        accessor.HttpContext.Request.Host = new HostString("intranet.test");
        var channel = TestAccess.KenticoChannel(accessor);
        if (requestChannel is not null)
        {
            TestAccess.SetChannel(channel, 2, requestChannel);
        }

        var services = new ServiceCollection().AddSingleton<IHttpContextAccessor>(accessor).AddSingleton(channel)
            .AddSingleton(new RuleBox((access, context) =>
                _ = accessor.HttpContext!.Request.Host.Host == "intranet.test" ? access.Everything() : access.Field("Name", "nobody")))
            .AddSiteAccess(new RegisterAccessFilterAttribute(typeof(BoxedRule))).BuildServiceProvider();

        var sent = SuiteVisitorAccess.Public(IndexName, services).Filter(Indexed.Searcher.IndexReader);

        Assert.Equal(found, sent is null ? Indexed.Searcher.IndexReader.NumDocs : Indexed.Searcher.Search(sent, 10).TotalHits);
    }

    // Bug: the filter is kept between visitors, gets services another request still uses, is never disposed, or is told the wrong index or language.
    [Fact]
    public async Task EachCall_CreatesTheFilterInAScopeOfItsOwn_AndTellsItWhatIsSearched()
    {
        var seen = new List<(ScopedService Service, string Index, string? Language, bool HasName, bool HasTenant)>();
        Action<IServiceCollection> access = services => services.AddSingleton(seen).AddScoped<ScopedService>()
            .AddSiteAccess(new RegisterAccessFilterAttribute(typeof(ScopedRule)));

        await Service(null, [], index: Indexed, access: access).SearchAsync(Request("report") with { LanguageName = "en" });
        await Service(null, [], index: Indexed, access: access).SearchAsync(Request("report"));

        Assert.Equal([(IndexName, "en", true, false), (IndexName, null, true, false)], seen.Select(call => (call.Index, call.Language, call.HasName, call.HasTenant)));
        Assert.NotSame(seen[0].Service, seen[1].Service);
        Assert.All(seen, call => Assert.True(call.Service.Disposed));
    }

    // Bug: titles and words sent off the site, such as to an AI service, include documents the site's rule hides.
    [Fact]
    public void PublicAccess_ForWhatLeavesTheSite_FollowsTheRule()
    {
        var services = new ServiceCollection();
        Rule(access => access.Field("Name", "globex"))(services);
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new LuceneSearchOptions { IncludeSecuredItems = true }));

        var filter = SuiteVisitorAccess.Public(IndexName, services.BuildServiceProvider()).Filter(MultiFields.GetMergedFieldInfos(Indexed.Searcher.IndexReader));

        Assert.Equal(1, Indexed.Searcher.Search(filter!, 10).TotalHits);
    }

    // Bug: the query tester's assumed values do not change what it shows, show more than the assumed member may see, or apply to a visitor's search.
    [Fact]
    public async Task AssumedValues_ReplaceTheRulesOwn_InAnAdminSearchOnly()
    {
        var rule = Rule(access => access.AnyOf(any => any.Field("Name", "globex").Range("Published", null, Today)));
        var service = Service(null, [], index: Indexed, access: rule);
        var acme = Request("report") with { AssumedAccess = [new AssumedAccess("Name", ["acme", "staff"], null, null)] };
        var tomorrow = Request("report") with { IsAdminSearch = true, AssumedAccess = [new AssumedAccess("Published", [], null, Today.AddDays(1))] };

        Assert.Equal(["globex"], Names(await service.SearchAsync(acme)));
        Assert.Equal(["acme", "globex"], Names(await service.SearchAsync(acme with { IsAdminSearch = true })));
        Assert.Equal(["globex"], Names(await service.SearchAsync(Request("report") with { IsAdminSearch = true })));
        Assert.Equal(["acme", "globex"], Names(await service.SearchAsync(tomorrow)));
    }

    // Bug: a registration that can never work is dropped and its index left open, instead of stopping the site with its name.
    [Theory]
    [InlineData(typeof(string), null, "ISuiteAccessFilter")]
    [InlineData(typeof(AbstractRule), null, "concrete")]
    [InlineData(typeof(OpenRule<>), null, "concrete")]
    [InlineData(typeof(AsyncRule), null, "async")]
    [InlineData(typeof(BoxedRule), " ", "blank")]
    public void AnInvalidRegistration_Throws_NamingTheType(Type type, string? indexName, string problem)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Filters(NullLogger<SiteAccessFilters>.Instance, new RegisterAccessFilterAttribute(type) { IndexName = indexName }));

        Assert.Contains(type.FullName!, exception.Message);
        Assert.Contains(problem, exception.Message);
    }

    // Bug: the same filter registered twice for an index goes unnoticed, or registering it for two indexes is refused.
    [Fact]
    public void OneFilter_CanServeSeveralIndexes_ButNotOneTwice()
    {
        RegisterAccessFilterAttribute For(string index) => new(typeof(BoxedRule)) { IndexName = index };

        var filters = Filters(NullLogger<SiteAccessFilters>.Instance, For("a"), For("b"));

        Assert.Equal((true, true, false), (filters.Any("A"), filters.Any("b"), filters.Any("c")));
        Assert.Throws<InvalidOperationException>(() => Filters(NullLogger<SiteAccessFilters>.Instance, For("a"), For("A")));
    }

    // Bug: a misspelled index name leaves the index it was meant for open, and nothing says so.
    [Fact]
    public void AnIndexNameNoIndexHas_IsLoggedOnce()
    {
        var logger = new RecordingLogger<SiteAccessFilters>();
        var filters = new ServiceCollection().AddSiteAccess(new NoIndexes(), logger, new RegisterAccessFilterAttribute(typeof(BoxedRule)) { IndexName = "Heartwod" })
            .BuildServiceProvider().GetRequiredService<SiteAccessFilters>();
        var fields = MultiFields.GetMergedFieldInfos(Indexed.Searcher.IndexReader);

        filters.Decide(IndexName, null, fields, null, anonymous: false);
        filters.Decide(IndexName, null, fields, null, anonymous: false);

        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, level);
        Assert.Contains("Heartwod", message);
    }

    /// <summary>What suggestions, Did you mean and corrections reveal, each as text; null for no proposal, empty for none.</summary>
    /// <param name="Suggested">Suggestions for "annu".</param>
    /// <param name="Curated">Suggestions for "invo", which only a curated one answers.</param>
    /// <param name="Standalone">Did you mean asked on its own for "anual quartrly".</param>
    /// <param name="InSearch">A search's Did you mean for the same text.</param>
    /// <param name="Corrected">The typo correction of "quartrly".</param>
    /// <param name="Respelled">The typo correction of "lodger", spelled right only in the hidden document.</param>
    private sealed record SeenWords(string Suggested, string Curated, string? Standalone, string? InSearch, string Corrected, string Respelled);

    /// <summary>Asks every word feature for an anonymous visitor.</summary>
    private static async Task<SeenWords> Words(IndexParts index, bool securedItems, Action<IServiceCollection> access)
    {
        var lists = new SuggestionLists([Candidate("annual quarterly", 10), Candidate("annual ledger", 5), Candidate("annual report", 2)], []);
        CuratedSuggestion[] curated = [new("invoice lodger", SynonymEngine.MatchKey("invoice lodger"))];
        var typos = Options();
        typos.Typos.Enabled = true;
        var suggestions = SuggestionsFor(null, [], index, lists, curated, securedItems, access: access);
        var plain = SuggestionsFor(null, [], index, SuggestionLists.Empty, securedItems: securedItems, access: access);
        var searching = Service(null, [], index: index, securedItems: securedItems, lists: lists, access: access);
        var correcting = Service(null, [], index: index, securedItems: securedItems, options: typos, access: access);

        async Task<string> Corrected(string query) => string.Join("|", (await correcting.SearchAsync(Request(query))).AppliedCorrections.Select(correction => correction.Correction));

        return new SeenWords(
            string.Join("|", await suggestions.SuggestAsync(IndexName, "annu")),
            string.Join("|", await suggestions.SuggestAsync(IndexName, "invo")),
            (await plain.DidYouMeanAsync(IndexName, "anual quartrly"))?.Text,
            (await searching.SearchAsync(Request("anual quartrly") with { ApplyTypoTolerance = false })).DidYouMean?.Text,
            await Corrected("quartrly"),
            await Corrected("lodger"));
    }

    private static SuiteSearchRequest Request(string query) => new() { IndexName = IndexName, Query = query, TrackAnalytics = false };

    private static SuggestionCandidate Candidate(string text, long searches) => new(text, SynonymEngine.MatchKey(text), searches);

    private static string[] Names(SuiteSearchResponse response) => [.. response.Hits.Select(hit => hit.Fields["Name"][0]).Order(StringComparer.Ordinal)];

    /// <summary>Registers one filter for every index, building <paramref name="rule"/>.</summary>
    private static Action<IServiceCollection> Rule(Action<SuiteAccessFilterBuilder> rule) => services => services
        .AddSingleton(new RuleBox((access, _) => rule(access)))
        .AddSiteAccess(new RegisterAccessFilterAttribute(typeof(BoxedRule)));

    /// <summary>The registered filters of a site whose assemblies register <paramref name="filters"/>.</summary>
    private static SiteAccessFilters Filters(ILogger<SiteAccessFilters> logger, params RegisterAccessFilterAttribute[] filters) =>
        new ServiceCollection().AddSiteAccess(null, logger, filters).BuildServiceProvider().GetRequiredService<SiteAccessFilters>();

    /// <summary>The rule a test gives to <see cref="BoxedRule"/>.</summary>
    internal sealed record RuleBox(Action<SuiteAccessFilterBuilder, SuiteAccessContext> Build);

    /// <summary>A filter whose rule the test chooses.</summary>
    internal sealed class BoxedRule(RuleBox box) : ISuiteAccessFilter
    {
        /// <inheritdoc/>
        public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context) => box.Build(access, context);
    }

    /// <summary>A second filter, showing two documents.</summary>
    private sealed class AcmeOrStaff : ISuiteAccessFilter
    {
        /// <inheritdoc/>
        public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context) => access.AnyOf(any => any.Field("Name", "acme").Field("Name", "staff"));
    }

    /// <summary>Shows the shop's shared document, and a tenant's own to whoever the request says is of that tenant.</summary>
    private sealed class TenantRule(IHttpContextAccessor accessor) : ISuiteAccessFilter
    {
        /// <inheritdoc/>
        public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context)
        {
            var request = accessor.HttpContext!.Request;
            access.AnyOf(any =>
            {
                if (request.Host.Host == "shop.test")
                {
                    any.Field("Name", "globex");
                }

                foreach (string? tenant in new string?[] { accessor.HttpContext.User.FindFirst("tenant")?.Value, request.Query["tenant"], request.Cookies["tenant"] }.OfType<string>())
                {
                    any.Field("Name", tenant);
                }
            });
        }
    }

    /// <summary>A filter that records what it was created with and told.</summary>
    private sealed class ScopedRule(ScopedService service, List<(ScopedService, string, string?, bool, bool)> seen) : ISuiteAccessFilter
    {
        /// <inheritdoc/>
        public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context)
        {
            seen.Add((service, context.IndexName, context.LanguageName, context.Fields.Contains("Name"), context.Fields.Contains("Tenant")));
            access.Everything();
        }
    }

    /// <summary>A service with the lifetime of a scope.</summary>
    private sealed class ScopedService : IDisposable
    {
        public bool Disposed { get; private set; }

        /// <inheritdoc/>
        public void Dispose() => Disposed = true;
    }

    /// <summary>A filter that cannot be created.</summary>
    private abstract class AbstractRule : ISuiteAccessFilter
    {
        /// <inheritdoc/>
        public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context) => access.Everything();
    }

    /// <summary>A filter without its type argument.</summary>
    private sealed class OpenRule<T> : ISuiteAccessFilter
    {
        /// <inheritdoc/>
        public void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context) => access.Field("Name", typeof(T).Name);
    }

    /// <summary>A filter that adds its condition after the search no longer waits for it.</summary>
    private sealed class AsyncRule : ISuiteAccessFilter
    {
        /// <inheritdoc/>
        public async void Build(SuiteAccessFilterBuilder access, SuiteAccessContext context)
        {
            access.Everything();
            await Task.Yield();
            access.Field("Name", "globex");
        }
    }

    /// <summary>A site without indexes.</summary>
    private sealed class NoIndexes : ILuceneIndexManager
    {
        /// <inheritdoc/>
        public LuceneIndex? GetIndex(string indexName) => null;

        /// <inheritdoc/>
        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        /// <inheritdoc/>
        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        /// <inheritdoc/>
        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }
}
