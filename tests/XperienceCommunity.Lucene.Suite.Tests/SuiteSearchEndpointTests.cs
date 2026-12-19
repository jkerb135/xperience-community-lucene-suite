using System.Globalization;
using System.Net;
using System.Text.Json;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Documents;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Segments;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Localization;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

using static XperienceCommunity.Lucene.Suite.Filters.SearchFilterCondition;

using ProductDocument = XperienceCommunity.Lucene.Suite.Tests.SuiteDocumentWriterTests.ProductDocument;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>The managed search endpoint on an in-process host over a real in-memory index, the Suite's search service and its analytics queue.</summary>
public sealed class SuiteSearchEndpointTests
{
    private const string Index = "endpoint-test";
    private const string Tracked = "/api/search";
    private const string Untracked = "/api/untracked";
    private const string AnvilOnly = "/api/anvil";
    private const string Browser = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Firefox/140.0";

    // Sorted by price: Mallet (20, //host link), Block plane (49.5, javascript: link), Carving gouge (75, another site), Oak chisel (129.99, site path).
    private static readonly ProductDocument[] Products =
    [
        new() { ItemGuid = Guid.NewGuid(), Title = "Oak chisel", Brand = "Hart", Price = 129.99m, Stock = 3, Url = "~/tools/oak-chisel" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Block plane", Brand = "Anvil", Price = 49.5m, Stock = 0, Url = "javascript:alert(1)" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Mallet", Brand = "Hart", Price = 20m, Stock = 12, Url = "//evil.example/mallet" },
        new() { ItemGuid = Guid.NewGuid(), Title = "Carving gouge", Brand = "Crown", Price = 75m, Stock = 4, Url = "https://external.example/gouge" },
    ];

    private static readonly IndexSearcher Searcher = Build(Products.Select(product => (product, SuiteDocumentWriterTests.ProductType)));

    private static readonly SuiteSearchDefinition<ProductDocument> Definition = SuiteSearchDefinition<ProductDocument>.Create(Index, b => b
        .Filter<TermFilter>("maker", d => d.Brand)
        .Filter<RangeFilter>("price", d => d.Price)
        .Filter<SortFilter>("sort", new SortFilterProperties().Option("price", nameof(ProductDocument.Price)))
        .AppliesWhen(Is("maker", "Hart"), hart => hart.Filter<RangeFilter>("stock", d => d.Stock)));

    public static TheoryData<string, string> InvalidMappings => new()
    {
        { "definition", "display: ProductDocument.Display is not an indexed field" },
        { "document", "Offset" },
        { "options", "PageSize must be between 1 and 100" },
    };

    [Theory]
    [MemberData(nameof(InvalidMappings))]
    public async Task InvalidMapping_ThrowsAtStartup_NamingTheProblem(string problem, string expected)
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Host.Start(map: app => _ = problem switch
        {
            "definition" => app.MapLuceneSuiteSearch("/bad", SuiteSearchDefinition<ProductDocument>.Create(Index, b => b.Filter<RangeFilter>("display", d => d.Display))),
            "document" => app.MapLuceneSuiteSearch("/bad", SuiteSearchDefinition<SuiteDocumentWriterTests.UnsupportedType>.Create(Index, _ => { })),
            _ => app.MapLuceneSuiteSearch("/bad", Definition, o => o.PageSize = 0),
        }));

        Assert.Contains(expected, error.Message);
    }

    [Theory]
    [InlineData("?colour=zqx", "colour")]
    [InlineData("?price=zqx", "price")]
    [InlineData("?page=0", "page")]
    [InlineData("?page=501", "page")]
    [InlineData("?q=zqx&q=zqy", "q")]
    [InlineData("?sid=zqx&seq=1", "sid")]
    [InlineData("?seq=2", "seq")]
    [InlineData("?sid=8b7e1f6c2a3d4e5f9a1b0c2d3e4f5a6b", "sid")]
    [InlineData("?q=a&submit=zqx", "submit")]
    [InlineData("?dym=00000000-0000-0000-0000-000000000000", "dym")]
    [InlineData("?q=a&nl=zqx", "nl")]
    [InlineData("?relatedTo=zqx", "relatedTo")]
    [InlineData("?relatedTo=00000000-0000-0000-0000-000000000000", "relatedTo")]
    [InlineData("?q=zqx&relatedTo=8b7e1f6c-2a3d-4e5f-9a1b-0c2d3e4f5a6b", "relatedTo")]
    [InlineData("?maker=zqx&maker=b&maker=c&maker=d&maker=e&maker=f&maker=g&maker=h&maker=i&maker=j&maker=k&maker=l&maker=m&maker=n&maker=o&maker=p&maker=q&maker=r&maker=s&maker=t&maker=u", "maker")]
    public async Task InvalidQueryString_Is400_NamingTheKeyWithoutTheValue(string query, string key)
    {
        await using var host = await Host.Start();

        var response = await host.Client.GetAsync(Tracked + query);
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal([key], Errors(body).Keys);
        Assert.DoesNotContain("zq", body);
        Assert.Empty(host.Drain());
    }

    // Bug: relatedTo is dropped, so the endpoint answers notSearched or lists the whole index; or a related request is recorded as a search
    // or answers with a search id for click tracking.
    [Fact]
    public async Task RelatedTo_SearchesTheItemsRelatedToIt_Unrecorded()
    {
        await using var host = await Host.Start();

        var response = await host.Client.GetAsync($"{Tracked}?relatedTo={Products[0].ItemGuid}");

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("ok", json.RootElement.GetProperty("status").GetString());
        Assert.Empty(json.RootElement.GetProperty("hits").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("searchId").ValueKind);
        Assert.Empty(host.Drain());
    }

    [Theory]
    [InlineData("?maker=")]
    [InlineData("?maker=&sort=")]
    [InlineData("?price=")]
    public async Task EmptyFilterValues_AreIgnored_AsIfAbsent(string query)
    {
        await using var host = await Host.Start();

        var empty = await host.Client.GetAsync(Tracked + query);
        var none = await host.Client.GetAsync(Tracked);

        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        using var withEmpty = JsonDocument.Parse(await empty.Content.ReadAsStringAsync());
        using var without = JsonDocument.Parse(await none.Content.ReadAsStringAsync());
        Assert.Equal(Titles(without), Titles(withEmpty));
    }

    private static List<string?> Titles(JsonDocument json) =>
        [.. json.RootElement.GetProperty("hits").EnumerateArray().Select(hit => hit.GetProperty("data").GetProperty("title").GetString())];

    [Fact]
    public async Task OverLongValues_Are400_WithoutEchoingThem()
    {
        await using var host = await Host.Start();
        string value = new('Z', SearchExecutor.MaxTextLength + 1);

        var query = await host.Client.GetAsync(Tracked + "?q=" + value);
        var filter = await host.Client.GetAsync(Tracked + "?maker=" + value);

        Assert.Equal(["q"], Errors(await query.Content.ReadAsStringAsync()).Keys);
        Assert.Equal(["maker"], Errors(await filter.Content.ReadAsStringAsync()).Keys);
        Assert.DoesNotContain("ZZZ", await query.Content.ReadAsStringAsync() + await filter.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ManyUndeclaredKeys_NameAtMostTen_AndCountTheRest()
    {
        await using var host = await Host.Start();
        string keys = string.Join("&", Enumerable.Range(0, 14).Select(i => $"k{i}=1")) + "&" + new string('k', 100) + "=1&page=0";

        var errors = Errors(await (await host.Client.GetAsync(Tracked + "?" + keys)).Content.ReadAsStringAsync());

        Assert.Equal(SuiteSearchEndpoint.MaxErrorKeys, errors.Count);
        Assert.Equal("page", errors.Keys.First());
        Assert.Equal("7 more parameters are not part of this search.", errors[SuiteSearchEndpoint.UnknownKey][0]);
        Assert.DoesNotContain(new string('k', 100), errors.Keys);
    }

    [Fact]
    public async Task ValueOfAnInactiveFilter_IsIgnored_AndSrIsAccepted()
    {
        await using var host = await Host.Start();

        var response = await host.Client.GetAsync(Tracked + "?maker=Anvil&stock=zqx&sr=anything");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ok", json.RootElement.GetProperty("status").GetString());
        Assert.Equal(1, json.RootElement.GetProperty("totalHits").GetInt32());
        var stock = json.RootElement.GetProperty("filters").EnumerateArray().Single(filter => filter.GetProperty("name").GetString() == "stock");
        Assert.False(stock.GetProperty("active").GetBoolean());
    }

    [Fact]
    public async Task Envelope_PagesWithAbsolutePositions_AndSendsOnlySafeLinksAndConfiguredFields()
    {
        await using var host = await Host.Start(map: app => app.MapLuceneSuiteSearch(Tracked, Definition, o => o.PageSize = 2));

        using var first = JsonDocument.Parse(await host.Client.GetStringAsync(Tracked + "?price=..1000&sort=price"));
        using var second = JsonDocument.Parse(await host.Client.GetStringAsync(Tracked + "?price=..1000&sort=price&page=2"));

        var (one, two) = (first.RootElement, second.RootElement);
        Assert.Equal((4, 2, 2, false, true), (one.GetProperty("totalHits").GetInt32(), one.GetProperty("pageSize").GetInt32(), one.GetProperty("totalPages").GetInt32(),
            one.GetProperty("hasPrevious").GetBoolean(), one.GetProperty("hasNext").GetBoolean()));
        Assert.Equal((2, true, false), (two.GetProperty("page").GetInt32(), two.GetProperty("hasPrevious").GetBoolean(), two.GetProperty("hasNext").GetBoolean()));

        var hits = one.GetProperty("hits").EnumerateArray().Concat(two.GetProperty("hits").EnumerateArray()).ToList();
        Assert.Equal([1, 2, 3, 4], hits.Select(hit => hit.GetProperty("position").GetInt32()));
        Assert.Equal(["Mallet", "Block plane", "Carving gouge", "Oak chisel"], hits.Select(hit => hit.GetProperty("data").GetProperty("title").GetString()));
        Assert.Equal([null, null, "https://external.example/gouge", "/tools/oak-chisel"], hits.Select(hit => hit.GetProperty("data").GetProperty("url").GetString()));
        Assert.Equal([Products[2].ItemGuid, Products[1].ItemGuid, Products[3].ItemGuid, Products[0].ItemGuid], hits.Select(hit => hit.GetProperty("itemGuid").GetGuid()));

        // Only the envelope's fields: no stored field (Brand, Price, Stock) leaves the server.
        Assert.All(hits, hit =>
        {
            Assert.Equal(["itemGuid", "position", "sr", "pinnedBy", "type", "data"], hit.EnumerateObject().Select(property => property.Name));
            Assert.Equal(["title", "url", "summary"], hit.GetProperty("data").EnumerateObject().Select(property => property.Name));
        });

        // Only the same-site link carries a result reference, with the search ID and sequence the page was recorded under.
        Guid searchId = two.GetProperty("searchId").GetGuid();
        Assert.Equal([null, null, null, $"{searchId:N}.1.4"], hits.Select(hit => hit.GetProperty("sr").GetString()));
    }

    [Fact]
    public async Task NewSearch_MintsASearchId_AndRecordsSequenceOne()
    {
        await using var host = await Host.Start();

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync(Tracked + "?q=chisel"));

        var recorded = Assert.Single(host.Drain());
        Assert.Equal(json.RootElement.GetProperty("searchId").GetGuid(), recorded.SearchId);
        Assert.Equal((1, 1, true), (json.RootElement.GetProperty("sequence").GetInt32(), recorded.Sequence, recorded.IsSubmit));
        Assert.Equal("chisel", recorded.QueryText);
    }

    [Fact]
    public async Task EachSearch_IsRecordedUnderItsEndpointsName_ElseItsPattern()
    {
        await using var host = await Host.Start(map: app =>
        {
            app.MapLuceneSuiteSearch("/api/store", Definition);
            app.MapLuceneSuiteSearch("/api/ta", Definition).WithName("type-ahead");
        });

        await host.Client.GetStringAsync("/api/store?q=chisel");
        await host.Client.GetStringAsync("/api/ta?q=chisel");

        Assert.Equal(["/api/store", "type-ahead"], host.Drain().Select(recorded => recorded.Endpoint));
    }

    // Bug: the link a custom caller (a chat assistant) builds for a hit names a search, sequence or position other than the one recorded, or an
    // untracked search's id, so a click or conversion through it counts for no search; or a link off the site carries the reference.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HitLink_CarriesTheRecordedSearchSequenceAndPosition_OnlyForATrackedSearchAndAnOnSiteLink(bool track)
    {
        await using var host = await Host.Start(map: app => app.MapGet("/links", async (HttpContext context, ISuiteSearchService search) =>
        {
            var response = await search.SearchAsync(new SuiteSearchRequest { IndexName = Index, TrackAnalytics = track, Source = "Chat" }, context.RequestAborted);
            return response.Hits.Select((hit, index) =>
                SuiteSearchUrl.HitLink(response, hit, index + 1, hit.Fields.GetValueOrDefault(nameof(ProductDocument.Url))?.FirstOrDefault(), context.Request)).ToList();
        }));

        var links = JsonSerializer.Deserialize<List<string?>>(await host.Client.GetStringAsync("/links"))!;

        int position = links.FindIndex(link => link?.StartsWith("/tools/oak-chisel", StringComparison.Ordinal) == true) + 1;
        Assert.Contains("https://external.example/gouge", links);
        Assert.Equal(2, links.Count(link => link is null));
        if (track)
        {
            var recorded = Assert.Single(host.Drain());
            Assert.Equal("Chat", recorded.Endpoint);
            Assert.Equal($"/tools/oak-chisel?sr={recorded.SearchId:N}.{recorded.Sequence}.{position}", links[position - 1]);
        }
        else
        {
            Assert.Empty(host.Drain());
            Assert.Equal("/tools/oak-chisel", links[position - 1]);
        }
    }

    [Theory]
    [InlineData(true, 100, false)]
    [InlineData(true, 101, true)]
    [InlineData(false, 100, false)]
    [InlineData(false, 101, true)]
    public async Task EndpointName_OverOneHundredCharacters_FailsWhenTheEndpointsAreBuilt_NamingIt(bool withName, int length, bool fails)
    {
        // Without a name, the route pattern is the name.
        string name = withName ? new string('n', length) : "/" + new string('p', length - 1);
        await using var host = await Host.Start(map: app =>
        {
            var endpoint = app.MapLuceneSuiteSearch(withName ? "/api/named" : name, Definition);
            if (withName)
            {
                endpoint.WithName(name);
            }
        });

        var build = () => ((IEndpointRouteBuilder)host.App).DataSources.SelectMany(source => source.Endpoints).ToList();

        if (fails)
        {
            Assert.Contains(name, Assert.Throws<InvalidOperationException>(build).Message);
        }
        else
        {
            Assert.Single(build(), endpoint => endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == (withName ? name : null));
        }
    }

    [Theory]
    [InlineData("&submit=1", true)]
    [InlineData("", false)]
    public async Task Continuation_RecordsTheGivenSearchIdAndSequence(string submit, bool isSubmit)
    {
        await using var host = await Host.Start();
        var searchId = Guid.NewGuid();

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync($"{Tracked}?q=chisel&sid={searchId:N}&seq=3{submit}"));

        var recorded = Assert.Single(host.Drain());
        Assert.Equal((searchId, 3, isSubmit), (recorded.SearchId, recorded.Sequence, recorded.IsSubmit));
        Assert.Equal((searchId, 3), (json.RootElement.GetProperty("searchId").GetGuid(), json.RootElement.GetProperty("sequence").GetInt32()));
        Assert.Equal($"{searchId:N}.3.1", json.RootElement.GetProperty("hits")[0].GetProperty("sr").GetString());
    }

    [Fact]
    public async Task ReusedSequence_ForAnotherFilter_AnswersWithTheFreshSequence_InTheEnvelopeAndEveryReference()
    {
        await using var host = await Host.Start();
        var searchId = Guid.NewGuid();
        await host.Client.GetStringAsync($"{Tracked}?price=..1000&sid={searchId:N}&seq=1");
        await host.Client.GetStringAsync($"{Tracked}?maker=Crown&sid={searchId:N}&seq=2");

        // Back, then another option: the page's link carries sequence 2 again.
        using var json = JsonDocument.Parse(await host.Client.GetStringAsync($"{Tracked}?maker=Hart&sid={searchId:N}&seq=2"));

        Assert.Equal([1, 2, 3], host.Drain().Select(recorded => recorded.Sequence));
        Assert.Equal(3, json.RootElement.GetProperty("sequence").GetInt32());
        var references = json.RootElement.GetProperty("hits").EnumerateArray().Select(hit => hit.GetProperty("sr").GetString()).OfType<string>().ToList();
        Assert.NotEmpty(references);
        Assert.All(references, reference => Assert.StartsWith($"{searchId:N}.3.", reference));
    }

    [Theory]
    [InlineData("cross-site")]
    [InlineData("track-off")]
    [InlineData("preview")]
    [InlineData("bot")]
    [InlineData("record-off")]
    public async Task UntrackedRequests_RecordNothing_AndReturnNoSearchIdOrReferences(string kind)
    {
        await using var host = await Host.Start();
        using var request = new HttpRequestMessage(HttpMethod.Get, (kind == "track-off" ? Untracked : Tracked) + $"?q=chisel&sid={Guid.NewGuid():N}&seq=2");
        switch (kind)
        {
            case "cross-site":
                request.Headers.Add("Sec-Fetch-Site", "cross-site");
                break;
            case "preview":
                request.Headers.Add(HeaderPreview.Header, "preview");
                break;
            case "bot":
                request.Headers.UserAgent.Clear();
                request.Headers.UserAgent.ParseAdd("Googlebot/2.1");
                break;
            case "record-off":
                request.Headers.Add(SuiteSearchHttp.RecordHeader, "OFF");
                break;
        }

        using var json = JsonDocument.Parse(await (await host.Client.SendAsync(request)).Content.ReadAsStringAsync());

        Assert.Equal("ok", json.RootElement.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("searchId").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("sequence").ValueKind);
        var hit = Assert.Single(json.RootElement.GetProperty("hits").EnumerateArray());
        Assert.Equal("/tools/oak-chisel", hit.GetProperty("data").GetProperty("url").GetString());
        Assert.Equal(JsonValueKind.Null, hit.GetProperty("sr").ValueKind);
        Assert.Empty(host.Drain());
    }

    [Fact]
    public async Task UseSearch_AppliesItsHooksToThatEndpointOnly_AndIsRecorded()
    {
        await using var host = await Host.Start();

        using var anvil = JsonDocument.Parse(await host.Client.GetStringAsync(AnvilOnly + "?price=..1000"));
        int recordedForAnvil = host.Drain().Count;
        using var site = JsonDocument.Parse(await host.Client.GetStringAsync(Tracked + "?price=..1000"));

        Assert.Equal([Products[1].ItemGuid], anvil.RootElement.GetProperty("hits").EnumerateArray().Select(hit => hit.GetProperty("itemGuid").GetGuid()));
        Assert.Equal(4, site.RootElement.GetProperty("totalHits").GetInt32());
        Assert.Equal(1, recordedForAnvil);
    }

    [Theory]
    [InlineData("/api/gone")]
    [InlineData("/api/throws")]
    public async Task FailingSearch_Is200Unavailable_WithoutHits_AndLogsOncePerMinute_WithoutTheSearchText(string url)
    {
        var logger = new RecordingLogger<SuiteSearchEndpoint>();
        await using var host = await Host.Start(logger: logger);

        var responses = new[] { await host.Client.GetStringAsync(url + "?q=chisel"), await host.Client.GetStringAsync(url + "?q=chisel") };

        Assert.All(responses, body =>
        {
            using var json = JsonDocument.Parse(body);
            Assert.Equal("unavailable", json.RootElement.GetProperty("status").GetString());
            Assert.Empty(json.RootElement.GetProperty("hits").EnumerateArray());
        });
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);

        // The hook's exception quotes the text; only its type may reach the log.
        Assert.DoesNotContain("chisel", entry.Message);
        Assert.Empty(logger.Exceptions);
    }

    [Fact]
    public async Task NoTextAndNoFilter_IsNotSearched_UnlessTheEndpointBrowsesAll()
    {
        await using var host = await Host.Start(map: app =>
        {
            app.MapLuceneSuiteSearch(Tracked, Definition);
            app.MapLuceneSuiteSearch("/api/browse", Definition, o => o.SearchOnEmptyQuery = true);
        });

        using var empty = JsonDocument.Parse(await host.Client.GetStringAsync(Tracked));
        int recordedForEmpty = host.Drain().Count;
        using var browse = JsonDocument.Parse(await host.Client.GetStringAsync("/api/browse"));

        Assert.Equal(("notSearched", 0), (empty.RootElement.GetProperty("status").GetString(), recordedForEmpty));
        Assert.Equal(("ok", 4), (browse.RootElement.GetProperty("status").GetString(), browse.RootElement.GetProperty("totalHits").GetInt32()));
    }

    [Fact]
    public async Task RateLimit_Is429WithNoStore_AndLeavesHostOptionsAlone()
    {
        await using var host = await Host.Start(o => o.SearchesPerMinute = 2);

        var responses = new List<HttpResponseMessage>();
        for (int i = 0; i < 3; i++)
        {
            responses.Add(await host.Client.GetAsync(Tracked + "?q=chisel"));
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], responses.Select(r => r.StatusCode));
        Assert.Equal("no-store", responses[2].Headers.CacheControl?.ToString());
        AssertRetryAfter(responses[2], "searches");
        Assert.Equal(503, host.App.Services.GetRequiredService<IOptions<RateLimiterOptions>>().Value.RejectionStatusCode);
    }

    [Fact]
    public async Task RateLimit_RetryAfter_IsTheWaitForTheNextPermit_NotTheRestOfAMinute()
    {
        await using var host = await Host.Start(o => o.SearchesPerMinute = 60);

        HttpResponseMessage response;
        int accepted = 0;
        while ((response = await host.Client.GetAsync(Untracked + "?q=chisel")).StatusCode == HttpStatusCode.OK && accepted++ < 120)
        {
        }

        // The limiter keeps its own clock, so a slow run may refill a permit or two before the burst is spent; the wait stays about a second.
        AssertRetryAfter(response, "searches");
        Assert.True(response.Headers.RetryAfter!.Delta!.Value.TotalSeconds <= 2, $"Retry-After was {response.Headers.RetryAfter.Delta}.");
    }

    [Fact]
    public async Task ZeroSearchesPerMinute_TurnsTheLimitOff()
    {
        await using var host = await Host.Start(o => o.SearchesPerMinute = 0);

        for (int i = 0; i < 130; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync(Untracked + "?q=chisel")).StatusCode);
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10_001)]
    public async Task SearchesPerMinuteOutOfRange_FailsAtStartup(int perMinute) =>
        await Assert.ThrowsAsync<OptionsValidationException>(() => Host.Start(o => o.SearchesPerMinute = perMinute));

    [Fact]
    public async Task DidYouMean_SendsTheTextAndANewSearchMarkedWithTheSearchId()
    {
        await using var host = await Host.Start(map: app => app.MapLuceneSuiteSearch(Tracked, Definition, o => o.UseSearch<SuggestingSearch>()));

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync(Tracked + "?q=chisle"));

        var didYouMean = json.RootElement.GetProperty("didYouMean");
        Guid searchId = json.RootElement.GetProperty("searchId").GetGuid();
        Assert.Equal("oak chisel", didYouMean.GetProperty("text").GetString());
        Assert.Equal($"?q=oak%20chisel&dym={searchId:D}", didYouMean.GetProperty("query").GetString());
    }

    [Fact]
    public async Task DidYouMean_OfARecordOffRequest_CarriesNoSearchId()
    {
        await using var host = await Host.Start(map: app => app.MapLuceneSuiteSearch(Tracked, Definition, o => o.UseSearch<SuggestingSearch>()));
        using var request = new HttpRequestMessage(HttpMethod.Get, Tracked + "?q=chisle");
        request.Headers.Add(SuiteSearchHttp.RecordHeader, "off");

        using var json = JsonDocument.Parse(await (await host.Client.SendAsync(request)).Content.ReadAsStringAsync());

        Assert.Equal("?q=oak%20chisel", json.RootElement.GetProperty("didYouMean").GetProperty("query").GetString());
        Assert.Empty(host.Drain());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rules_ListDistinctSynonymsAndStopwords_AndRuleDataOnlyWithIncludeRuleData(bool includeRuleData)
    {
        await using var host = await Host.Start(map: app => app.MapLuceneSuiteSearch(Tracked, Definition, o =>
        {
            o.UseSearch<RuledSearch>();
            o.IncludeRuleData = includeRuleData;
        }));

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync(Tracked + "?q=the+chisel"));

        var rules = json.RootElement.GetProperty("rules");
        Assert.Equal(["Gouge", "plane"], rules.GetProperty("synonyms").EnumerateArray().Select(word => word.GetString()));
        Assert.Equal(["the"], rules.GetProperty("stopwords").EnumerateArray().Select(word => word.GetString()));
        var data = rules.GetProperty("data").EnumerateArray().Select(item => (item.GetProperty("ruleId").GetInt32(), item.GetProperty("data").GetRawText()));
        Assert.Equal(includeRuleData ? [(12, "{\"banner\":\"Free sharpening\"}"), (5, "[1]")] : [], data);
    }

    [Theory]
    [InlineData("/api/search")]
    [InlineData("/api/throws?q=chisel")]
    public async Task Rules_AreNull_WhenTheSearchDidNotRunOrFailed(string url)
    {
        await using var host = await Host.Start(map: app =>
        {
            app.MapLuceneSuiteSearch(Tracked, Definition, o => o.IncludeRuleData = true);
            app.MapLuceneSuiteSearch("/api/throws", Definition, o => o.UseSearch<ThrowingSearch>().IncludeRuleData = true);
        });

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync(url));

        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("rules").ValueKind);
    }

    [Fact]
    public async Task HostOutputCache_StoresNoResponse_SoEverySearchRunsAndIsRecorded()
    {
        await using var host = await Host.Start(
            map: app =>
            {
                app.UseOutputCache();
                app.MapLuceneSuiteSearch(Tracked, Definition);
            },
            services: services => services.AddOutputCache(cache => cache.AddBasePolicy(policy => policy.Cache())));

        string first = await host.Client.GetStringAsync(Tracked + "?q=chisel");
        string second = await host.Client.GetStringAsync(Tracked + "?q=chisel");

        Assert.Equal(2, host.Drain().Count);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task Filters_CarryTheirLabelAndOptions_AndInactiveOrOptionlessFiltersSendNull()
    {
        var labeled = SuiteSearchDefinition<ProductDocument>.Create(Index, b => b
            .Filter<TermFilter>("maker", d => d.Brand)
            .Filter<SortFilter>("sort", new SortFilterProperties { RelevanceLabel = "Best match" }.Option("price", nameof(ProductDocument.Price), label: "Price: low to high"))
            .Label("sort", "Sort")
            .AppliesWhen(Is("maker", "Hart"), hart => hart.Filter<RangeFilter>("stock", d => d.Stock)));
        await using var host = await Host.Start(map: app => app.MapLuceneSuiteSearch(Tracked, labeled));

        using var json = JsonDocument.Parse(await host.Client.GetStringAsync(Tracked + "?q=chisel&sort=price"));

        var filters = json.RootElement.GetProperty("filters").EnumerateArray().ToDictionary(filter => filter.GetProperty("name").GetString()!);
        Assert.Equal(("Sort", "maker", "stock"), (filters["sort"].GetProperty("label").GetString(), filters["maker"].GetProperty("label").GetString(),
            filters["stock"].GetProperty("label").GetString()));
        Assert.Equal(
            [new SuiteFilterOption("", "Best match", null, false), new SuiteFilterOption("price", "Price: low to high", null, true)],
            filters["sort"].GetProperty("options").Deserialize<SuiteFilterOption[]>(JsonSerializerOptions.Web)!);
        Assert.Equal(JsonValueKind.Null, filters["maker"].GetProperty("options").ValueKind);
        Assert.Equal(JsonValueKind.Null, filters["stock"].GetProperty("options").ValueKind);
    }

    /// <summary>Asserts a 429 says when to retry (whole seconds, at least 1) and which budget ran out.</summary>
    internal static void AssertRetryAfter(HttpResponseMessage response, string budget)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.RetryAfter?.Delta?.TotalSeconds >= 1, "Retry-After must be at least one second.");
        Assert.Equal([budget], response.Headers.GetValues("Lucene-Suite-Limit"));
    }

    /// <summary>The problem details' errors, by key.</summary>
    private static Dictionary<string, string[]> Errors(string body) =>
        JsonDocument.Parse(body).RootElement.GetProperty("errors").Deserialize<Dictionary<string, string[]>>()!;

    /// <summary>Indexes <paramref name="documents"/> as the index writer and Kentico would, each as an item of its content type.</summary>
    internal static IndexSearcher Build(IEnumerable<(ProductDocument Document, string ContentType)> documents)
    {
        var writer = new SuiteDocumentWriter<ProductDocument>();
        var config = writer.CreateFacetsConfig();
        var directory = new RAMDirectory();
        using (var index = new IndexWriter(directory, new IndexWriterConfig(LuceneVersion.LUCENE_48, SuiteDocumentWriterTests.Analyzer)))
        using (var taxonomy = new DirectoryTaxonomyWriter(new RAMDirectory()))
        {
            foreach (var (product, contentType) in documents)
            {
                var document = writer.Write(product, new IndexEventReusableItemModel(1, product.ItemGuid, "en", contentType, "item", false, 1, 1));
                document.Add(new StringField(BaseDocumentProperties.CONTENT_TYPE_NAME, contentType, Field.Store.YES));
                document.Add(new StringField(BaseDocumentProperties.ITEM_GUID, product.ItemGuid.ToString(), Field.Store.YES));
                index.AddDocument(config.Build(taxonomy, document));
            }
        }

        return new IndexSearcher(DirectoryReader.Open(directory));
    }

    /// <summary>A host with AddLuceneSuite and AddLuceneSuiteWidgets over fakes of Kentico's services; the endpoints under test are mapped on it.</summary>
    internal sealed class Host(WebApplication app) : IAsyncDisposable
    {
        public WebApplication App { get; } = app;

        public HttpClient Client { get; } = Browse(app.GetTestClient());

        /// <summary>Starts a host over one in-memory index.</summary>
        /// <param name="configure">Sets the widgets options.</param>
        /// <param name="map">Maps the endpoints; null maps the default set over <see cref="Index"/>.</param>
        /// <param name="logger">Receives the endpoint's log entries.</param>
        /// <param name="index">The index name the host resolves; any other does not exist.</param>
        /// <param name="searcher">The index's searcher; null for <see cref="Products"/>.</param>
        /// <param name="services">Adds services of the test, such as projectors.</param>
        public static async Task<Host> Start(Action<SuiteWidgetsOptions>? configure = null, Action<WebApplication>? map = null, RecordingLogger<SuiteSearchEndpoint>? logger = null,
            string index = Index, IndexSearcher? searcher = null, Action<IServiceCollection>? services = null)
        {
            // Set here, so the machine's ASPNETCORE_ENVIRONMENT cannot add the developer exception page.
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
            builder.WebHost.UseTestServer();

            // Reports, the installer and the rollup need Kentico's info providers; nothing here resolves them, so only scopes are validated.
            builder.Host.UseDefaultServiceProvider(provider => (provider.ValidateOnBuild, provider.ValidateScopes) = (false, true));
            var options = new SuiteSearchOptions();
            options.SearchFields[index] = new() { ["Title"] = 1f };
            // The default endpoints' indexes have fields too, whichever index the host resolves: a mapped search over an index without them fails.
            options.SearchFields.TryAdd(Index, new() { ["Title"] = 1f });
            options.SearchFields.TryAdd("gone", new() { ["Title"] = 1f });
            var collection = builder.Services;
            collection.AddSingleton<TimeProvider>(new ManualClock(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)));
            collection.AddSingleton<ILuceneIndexManager>(new KnownIndex(index));
            collection.AddSingleton<DefaultLuceneIndexingStrategy>();
            collection.AddSingleton<ILuceneSearchService>(new CountingSearch(searcher ?? Searcher));
            collection.AddSingleton<ISearchQueryFactory>(new DefaultSearchQueryFactory(Microsoft.Extensions.Options.Options.Create(options)));
            collection.AddSingleton<IndexSettingsProvider>(new FixedIndexSettings(options));
            collection.AddSingleton<RuleProvider>(new FixedRules([]));
            collection.AddSingleton<SegmentEvaluator>(StubSegments.None);
            // No member is signed in unless a test registers its own reader.
            collection.AddSingleton<MemberRoleReader>(new StubMember([], null));
            collection.AddSingleton<SynonymProvider>(FixedSynonyms.None);
            collection.AddSingleton<StopwordProvider>(FixedStopwords.None);
            collection.AddSingleton<SuggestionSource>(FixedSuggestionLists.None);
            collection.AddSingleton(new SearchFilterRegistry([typeof(SearchFilterRegistry).Assembly]));
            collection.AddSingleton(ReadOnly.Writable);
            collection.AddSingleton(new CustomerDataPlatformGuard(false));
            collection.AddSingleton(provider => SearchActivityLoggerTests.CreateLogger(provider.GetRequiredService<IHttpContextAccessor>()));
            collection.AddSingleton<ISuitePreviewState>(new HeaderPreview());
            collection.AddSingleton<ISuiteLanguageCultures>(new HeaderCultures());
            if (logger is not null)
            {
                collection.AddSingleton<ILogger<SuiteSearchEndpoint>>(logger);
            }

            // No stored searches unless the test adds its own.
            collection.AddSingleton<SuiteStoredSearches>(provider => new FixedStoredSearches(provider, () => []));
            collection.AddLuceneSuite();
            collection.AddLuceneSuiteWidgets(configure);
            services?.Invoke(collection);

            // The database writer and the rollup job need Kentico; the queue they drain is what the tests read.
            foreach (var hosted in collection.Where(d => d.ImplementationType == typeof(SearchEventWriter) || d.ImplementationType == typeof(AnalyticsRollupJob)).ToList())
            {
                collection.Remove(hosted);
            }

            var app = builder.Build();
            try
            {
                if (map is null)
                {
                    app.MapLuceneSuiteSearch(Tracked, Definition);
                    app.MapLuceneSuiteSearch(Untracked, Definition, o => o.Track = false);
                    app.MapLuceneSuiteSearch(AnvilOnly, Definition, o => o.UseSearch<AnvilSearch>());
                    app.MapLuceneSuiteSearch("/api/gone", SuiteSearchDefinition<ProductDocument>.Create("gone", _ => { }));
                    app.MapLuceneSuiteSearch("/api/throws", Definition, o => o.UseSearch<ThrowingSearch>());
                }
                else
                {
                    map(app);
                }

                await app.StartAsync();
            }
            catch
            {
                await app.DisposeAsync();
                throw;
            }

            return new Host(app);
        }

        /// <summary>The searches recorded so far, removed from the queue.</summary>
        public List<SearchEvent> Drain()
        {
            var queue = App.Services.GetRequiredService<SearchEventQueue>();
            var events = new List<SearchEvent>();
            while (queue.Reader.TryRead(out var item))
            {
                events.Add((SearchEvent)item);
            }

            return events;
        }

        public async ValueTask DisposeAsync() => await App.DisposeAsync();

        /// <summary>Sends a browser User-Agent: a request without one counts as a bot.</summary>
        private static HttpClient Browse(HttpClient client)
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd(Browser);
            return client;
        }
    }

    /// <summary>Resolves the test index only; any other index does not exist.</summary>
    /// <param name="name">The test index's name.</param>
    private sealed class KnownIndex(string name) : ILuceneIndexManager
    {
        private readonly LuceneIndex index = TestIndexes.Named(name, typeof(DefaultLuceneIndexingStrategy), SuiteDocumentWriterTests.Analyzer);

        public LuceneIndex? GetIndex(string indexName) => string.Equals(indexName, name, StringComparison.OrdinalIgnoreCase) ? index : null;

        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }

    /// <summary>Preview state from a test header: "preview", or none.</summary>
    internal sealed class HeaderPreview : ISuitePreviewState
    {
        public const string Header = "X-Test-Preview";

        public SuitePreview Get(HttpContext context) => new(context.Request.Headers[Header] == "preview", false);
    }

    /// <summary>
    /// The page language's cultures from the test header <c>X-Test-Culture: request[;site default]</c>, as Kentico's language lookup reports
    /// them; en-US without a site default when the header is absent, so no test depends on the machine's culture.
    /// </summary>
    internal sealed class HeaderCultures : ISuiteLanguageCultures
    {
        public const string Header = "X-Test-Culture";

        public SuiteCultures Get(HttpContext context)
        {
            string[] names = context.Request.Headers[Header].ToString().Split(';');
            return new(CultureInfo.GetCultureInfo(names[0] is { Length: > 0 } request ? request : "en-US"), names.Length > 1 ? CultureInfo.GetCultureInfo(names[1]) : null);
        }
    }

    /// <summary>A per-endpoint search that only finds Anvil products.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    private sealed class AnvilSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) =>
            request with { Filters = [.. request.Filters, SuiteFilter.Equal("Brand", "Anvil")] };
    }

    /// <summary>A per-endpoint search that always proposes "oak chisel", as Did you mean would for a misspelled query.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    private sealed class SuggestingSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchResponse OnSearched(SuiteSearchRequest request, SuiteSearchResponse response) =>
            response with { DidYouMean = new SuiteDidYouMean("oak chisel", SuiteDidYouMeanSource.IndexTerms) };
    }

    /// <summary>A per-endpoint search that reports two rules' custom data, repeated synonym replacements and a repeated stopword.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    private sealed class RuledSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchResponse OnSearched(SuiteSearchRequest request, SuiteSearchResponse response) => response with
        {
            AppliedSynonyms = [new SuiteAppliedSynonym(1, "chisel", "Gouge"), new SuiteAppliedSynonym(2, "chisel", "gouge"), new SuiteAppliedSynonym(3, "chisel", "plane")],
            RemovedStopwords = ["the", "THE"],
            UserData = [new SuiteRuleUserData(12, JsonDocument.Parse("{\"banner\":\"Free sharpening\"}").RootElement), new SuiteRuleUserData(5, JsonDocument.Parse("[1]").RootElement)],
        };
    }

    /// <summary>A per-endpoint search whose hook fails.</summary>
    /// <param name="dependencies">The Suite's services.</param>
    private sealed class ThrowingSearch(SuiteSearchServiceDependencies dependencies) : SuiteSearchService(dependencies)
    {
        /// <inheritdoc/>
        protected override SuiteSearchRequest OnSearching(SuiteSearchRequest request) => throw new InvalidOperationException($"member lookup failed for '{request.Query}'");
    }
}
