using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using CMS.ContentEngine;
using CMS.Websites;
using CMS.Websites.Routing;

using Heartwood.Features.Burl;
using Heartwood.Features.Pages;
using Heartwood.Features.Search.Setup;
using Heartwood.Indexing;
using Heartwood.Models;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Facet;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Widgets;

using static XperienceCommunity.Lucene.Suite.Tests.SuiteSearchEndpointTests;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Heartwood's Burl endpoint over an in-memory store index, with a scripted chat client as the model.</summary>
public sealed class BurlTests
{
    private const string Question = "a Hart gouge under $60";

    /// <summary>The declared store search's name.</summary>
    private const string Store = "Store";

    /// <summary>The test header whose value becomes the request's client address.</summary>
    private const string ClientAddressHeader = "X-Test-Client-Address";

    private static readonly HybridSearchTests.IndexParts Parts = HybridSearchTests.IndexAsync(new SuiteDocumentWriter<HeartwoodDocument> { IncludeContentTypeFacet = true }, [
        Product("Hart bowl gouge", "Hart", 45m),
        Product("Hart spindle gouge", "Hart", 85m),
        Product("Crown bowl gouge", "Crown", 40m),
        Product("Hart members gouge", "Hart", 30m, SuiteAccess.Roles(["Woodturners"])),
        (new HeartwoodDocument { Title = "Choosing your first lathe", Summary = "What to look for.", Url = "/journal/first-lathe", Type = HeartwoodIndexingStrategy.ArticleType, Published = new DateTime(2025, 3, 1, 0, 0, 0, DateTimeKind.Utc) },
            new IndexEventReusableItemModel(1, Guid.NewGuid(), "en", ArticlePage.CONTENT_TYPE_NAME, "lathe", false, 1, 1)),
    ]).GetAwaiter().GetResult();

    // Bug: the model's filters, sent as top-level string arguments as small local models send them, are not bound as URL values (so the brand
    // or price range is ignored), the hits returned are not the filtered search's, or the search page link loses the text or a filter.
    [Fact]
    public async Task ASearchWithBrandAndPrice_ReturnsItsHits_AndASearchUrlWithTheSameValues()
    {
        // Parsed from JSON, as a chat client hands the model's arguments over.
        var arguments = JsonSerializer.Deserialize<Dictionary<string, object?>>("""{"text":"gouge","brand":"Hart","price":"..60"}""")!;
        var chat = new ScriptedChat(sent => sent[^1].Contents.OfType<FunctionResultContent>().Any()
            ? Say("Here is what I found.")
            : new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", BurlAssistant.ToolName, arguments)])));
        await using var host = await Start(chat);

        var answer = await Ask(host, Conversation(Question));

        Assert.Equal((BurlStatus.Answer, "Here is what I found."), (answer.Status, answer.Text));
        Assert.Equal(["Hart bowl gouge"], answer.Hits.Select(hit => hit.Title));
        Assert.Equal(("/shop/hart-bowl-gouge", "Turning Tools"), (new Uri(new Uri("http://store.test"), answer.Hits[0].Url).AbsolutePath, answer.Hits[0].Category));
        var link = new Uri(new Uri("http://store.test"), answer.SearchUrl);
        var query = QueryHelpers.ParseQuery(link.Query);
        Assert.Equal(("/search", "gouge", "Hart", "..60"), (link.AbsolutePath, query["q"].ToString(), query["brand"].ToString(), query["price"].ToString()));
    }

    // Bug: the tool's schema uses nullable types, defaults, enums or a nested filters object, which small local models (qwen2.5:7b on Ollama)
    // answer without calling or fill wrongly, so Burl never searches with the filters the question names.
    [Fact]
    public async Task TheToolSchema_HasAPlainStringParameterPerVocabularyFilter_AndNoNullableTypesOrDefaults()
    {
        var chat = new ScriptedChat(SearchThenSay("gouge"));
        await using var host = await Start(chat);

        await Ask(host, Conversation(Question));

        var schema = Assert.Single(chat.Options[0]!.Tools!.OfType<AIFunctionDeclaration>()).JsonSchema;
        var properties = schema.GetProperty("properties").EnumerateObject().ToList();
        Assert.Superset(new HashSet<string> { "text", "brand", "price" }, properties.Select(property => property.Name).ToHashSet());
        Assert.All(properties, property =>
        {
            Assert.Equal("string", property.Value.GetProperty("type").GetString());
            Assert.False(property.Value.TryGetProperty("default", out _), property.Name);
            Assert.False(property.Value.TryGetProperty("enum", out _), property.Name);
        });
        Assert.False(schema.TryGetProperty("required", out _));
    }

    // Bug: Burl's search is recorded with the model's keywords instead of the visitor's question, under no source (so Search reports mix it
    // with page searches), or without the masking the search box gets; or its rows link without the result reference, so their clicks count
    // for no search.
    [Fact]
    public async Task ASearch_IsRecordedUnderBurl_WithTheVisitorsMaskedQuestion_AndItsRowsCarryTheResultReference()
    {
        await using var host = await Start(new ScriptedChat(SearchThenSay("gouge", new() { ["brand"] = ["Hart"], ["price"] = ["..60"] })));

        var answer = await Ask(host, Conversation("A Hart gouge under $60? Mail jane@example.com"));

        var recorded = Assert.Single(host.Drain());
        Assert.Equal((BurlAssistant.Source, "a hart gouge under $60? mail {email}"), (recorded.Endpoint, recorded.QueryText));
        var row = Assert.Single(answer.Hits);
        Assert.Equal($"/shop/hart-bowl-gouge?sr={recorded.SearchId:N}.{recorded.Sequence}.1", row.Url);
        Assert.NotNull(row.ItemGuid);
    }

    // Bug: a value or filter the vocabulary does not list reaches the search (a made-up brand finds nothing, a hidden filter such as the SKU
    // narrows it), or the search fails instead of running with the rest; or the model is not told what was dropped.
    [Fact]
    public async Task ValuesOutsideTheVocabulary_AreNotApplied_AndTheSearchRunsWithTheRest()
    {
        var chat = new ScriptedChat(SearchThenSay("gouge", new() { ["brand"] = ["hart", "Zebra"], ["price"] = ["..60"], ["sku"] = ["HW-1"] }));
        await using var host = await Start(chat);

        var answer = await Ask(host, Conversation(Question));

        Assert.Equal(["Hart bowl gouge"], answer.Hits.Select(hit => hit.Title));
        Assert.Equal("Hart", QueryHelpers.ParseQuery(new Uri(new Uri("http://store.test"), answer.SearchUrl).Query)["brand"].ToString());
        string toolResult = JsonSerializer.Serialize(chat.Calls[^1].SelectMany(message => message.Contents).OfType<FunctionResultContent>().Single().Result);
        Assert.Contains("brand=Zebra", toolResult);
        Assert.Contains("\"sku\"", toolResult);
    }

    // Bug: the rows under an answer list results the answer leaves out (a spindle gouge under "the Hart bowl gouge"), or an answer that names
    // no result loses its rows.
    [Theory]
    [InlineData("The Hart bowl gouge fits.", new[] { "Hart bowl gouge" })]
    [InlineData("Two gouges match.", new[] { "Hart bowl gouge", "Hart spindle gouge" })]
    public async Task TheRows_AreTheHitsTheAnswerNames_OrEveryHitWhenItNamesNone(string said, string[] rows)
    {
        var chat = new ScriptedChat(sent => sent[^1].Contents.OfType<FunctionResultContent>().Any()
            ? Say(said)
            : SearchThenSay("gouge", new() { ["brand"] = ["Hart"] })(sent));
        await using var host = await Start(chat);

        var answer = await Ask(host, Conversation(Question));

        Assert.Equal(rows, answer.Hits.Select(hit => hit.Title).Order());
        Assert.Equal(2, answer.Total);
    }

    // Bug: an answer the model wrote without searching is shown, so it can name products the store does not sell, with no rows.
    [Fact]
    public async Task AnAnswerWithoutASearch_IsNeverShown_AndTheQuestionIsSearchedOnceInstead()
    {
        var chat = new ScriptedChat(_ => Say("Try the Burlwood Works Bowl Gouge."));
        await using var host = await Start(chat);

        var answer = await Ask(host, Conversation("bowl gouge"));

        Assert.Equal((BurlStatus.Answer, BurlAssistant.SearchedDirectly), (answer.Status, answer.Text));
        Assert.Equal(["Crown bowl gouge", "Hart bowl gouge", "Hart spindle gouge"], answer.Hits.Select(hit => hit.Title).Order());
        var recorded = Assert.Single(host.Drain());
        Assert.Equal((BurlAssistant.Source, "bowl gouge"), (recorded.Endpoint, recorded.QueryText));
    }

    // Bug: an empty search is reported as an answer, or carries hits, so the panel shows rows for a search that found nothing.
    [Fact]
    public async Task ASearchWithNoHits_ReturnsNoResults_WithoutHits()
    {
        await using var host = await Start(new ScriptedChat(SearchThenSay("chainsaw")));

        var answer = await Ask(host, Conversation("do you sell chainsaws"));

        Assert.Equal((BurlStatus.NoResults, 0), (answer.Status, answer.Total));
        Assert.Empty(answer.Hits);
    }

    // Bug: a visitor over the turn limit still costs a model call, or gets an error instead of the turn limit answer.
    [Fact]
    public async Task MoreVisitorMessagesThanMaxTurns_ReturnsTurnLimit_WithoutCallingTheModel()
    {
        var chat = new ScriptedChat(SearchThenSay("gouge"));
        await using var host = await Start(chat);
        var messages = Enumerable.Range(0, 10).SelectMany(turn => new[] { new BurlMessage("user", $"question {turn}"), new BurlMessage("assistant", "answer") })
            .Append(new BurlMessage("user", "one more"));

        var answer = await Ask(host, new BurlRequest([.. messages], "en"));

        Assert.Equal(BurlStatus.TurnLimit, answer.Status);
        Assert.Empty(chat.Calls);
    }

    // Bug: an oversized message or a body that is not JSON (a cross-site form post) reaches the model.
    [Theory]
    [InlineData("application/json", "long")]
    [InlineData("text/plain", "valid")]
    [InlineData("application/x-www-form-urlencoded", "valid")]
    [InlineData("application/json", "{not json")]
    public async Task ALongMessageOrANonJsonBody_Returns400_WithoutCallingTheModel(string contentType, string body)
    {
        var chat = new ScriptedChat(SearchThenSay("gouge"));
        await using var host = await Start(chat);
        string json = body switch
        {
            "long" => JsonSerializer.Serialize(Conversation(new string('a', 501)), JsonSerializerOptions.Web),
            "valid" => JsonSerializer.Serialize(Conversation(Question), JsonSerializerOptions.Web),
            _ => body,
        };

        using var response = await host.Client.PostAsync(BurlEndpoints.Path, new StringContent(json, Encoding.UTF8, contentType));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(chat.Calls);
    }

    // Bug: the hourly limit is not enforced, so one address can run up the model's costs, or the 429 does not say when it resets.
    [Fact]
    public async Task The21stRequestInAnHour_Returns429RateLimited_WithResetsAt()
    {
        await using var host = await Start(new ScriptedChat(_ => Say("Hello.")));
        for (int i = 0; i < 20; i++)
        {
            using var allowed = await Post(host, Conversation(Question));
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var rejected = await Post(host, Conversation(Question));
        var answer = await rejected.Content.ReadFromJsonAsync<BurlAnswer>();

        Assert.Equal((HttpStatusCode.TooManyRequests, BurlStatus.RateLimited), (rejected.StatusCode, answer!.Status));
        Assert.True(answer.ResetsAt > host.App.Services.GetRequiredService<TimeProvider>().GetUtcNow());
    }

    // Bug: the hourly limit counts each address alone, so a client with many addresses runs up the model's costs without bound.
    [Fact]
    public async Task TheSiteWideLimit_Returns429_OnceReached_AcrossDifferentAddresses()
    {
        await using var host = await Start(new ScriptedChat(_ => Say("Hello.")), configure: options => options.SiteMessagesPerHour = 3);
        foreach (string address in new[] { "203.0.113.1", "203.0.113.2", "203.0.113.3" })
        {
            using var allowed = await Post(host, Conversation(Question), address);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var rejected = await Post(host, Conversation(Question), "203.0.113.4");

        Assert.Equal((HttpStatusCode.TooManyRequests, BurlStatus.RateLimited), (rejected.StatusCode, (await rejected.Content.ReadFromJsonAsync<BurlAnswer>())!.Status));
    }

    // Bug: IPv6 clients are counted per address, so one subscriber's /64 network gives a fresh hourly window to each of its addresses.
    [Fact]
    public async Task TwoIPv6AddressesInOne64_ShareAWindow_AndAnother64HasItsOwn()
    {
        await using var host = await Start(new ScriptedChat(_ => Say("Hello.")), configure: options => options.MessagesPerHour = 1);

        using var first = await Post(host, Conversation(Question), "2001:db8:1:2::1");
        using var sameNetwork = await Post(host, Conversation(Question), "2001:db8:1:2:ffff::9");
        using var otherNetwork = await Post(host, Conversation(Question), "2001:db8:1:3::1");

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.TooManyRequests, HttpStatusCode.OK), (first.StatusCode, sameNetwork.StatusCode, otherNetwork.StatusCode));
    }

    // Bug: every tool call of one response runs and records a search, so one question inflates Burl's searches, and the rows are the last
    // search's rather than the first's.
    [Fact]
    public async Task TwoToolCallsInOneResponse_RunOneRecordedSearch_AndTheRowsAreTheFirstSearchs()
    {
        var chat = new ScriptedChat(sent => sent[^1].Contents.OfType<FunctionResultContent>().Any()
            ? Say("Here is what I found.")
            : new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call-1", BurlAssistant.ToolName, new Dictionary<string, object?> { ["text"] = "gouge", ["brand"] = "Crown" }),
                new FunctionCallContent("call-2", BurlAssistant.ToolName, new Dictionary<string, object?> { ["text"] = "lathe" }),
            ])));
        await using var host = await Start(chat);

        var answer = await Ask(host, Conversation(Question));

        Assert.Single(host.Drain());
        Assert.Equal(["Crown bowl gouge"], answer.Hits.Select(hit => hit.Title));
        var results = chat.Calls[^1].SelectMany(message => message.Contents).OfType<FunctionResultContent>().ToList();
        Assert.Equal(BurlAssistant.AlreadySearched, results.Single(result => result.CallId == "call-2").Result?.ToString());
    }

    // Bug: a language the store's index does not list reaches the model and the vocabulary (a cache entry per made-up value), or builds the
    // search page link from it, which "/evil.example" turns into an off-site address.
    [Theory]
    [InlineData("/evil.example")]
    [InlineData("en-GB")]
    [InlineData("fr")]
    public async Task ALanguageTheIndexDoesNotList_Returns400_WithoutCallingTheModel(string language)
    {
        var chat = new ScriptedChat(SearchThenSay("gouge"));
        await using var host = await Start(chat);

        using var response = await Post(host, new BurlRequest([new BurlMessage("user", Question)], language));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(chat.Calls);
    }

    // Bug: AddBurl needs a chat client to build the container, so a site with no chat model configured fails at startup instead of running
    // without Burl.
    [Fact]
    public async Task WithoutAChatClient_TheHostBuilds_AndBurlIsNotMapped()
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = Microsoft.Extensions.Hosting.Environments.Production });
        builder.WebHost.UseTestServer();
        Microsoft.Extensions.Hosting.HostingHostBuilderExtensions.UseDefaultServiceProvider(builder.Host, provider => (provider.ValidateOnBuild, provider.ValidateScopes) = (true, true));
        // The site's clock, which Kentico registers.
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddBurl();
        await using var app = builder.Build();
        app.UseRateLimiter();
        app.MapBurl(Store, HeartwoodSearches.Store);
        await app.StartAsync();

        using var response = await app.GetTestClient().PostAsJsonAsync(BurlEndpoints.Path, Conversation(Question));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // Bug: a failing or timed-out model call fails the request with an error page, or its log entry quotes the visitor's message (through the
    // exception's message, which a provider may fill with the request).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChatClientThatThrowsOrTimesOut_ReturnsUnavailable_AndLogsNoMessageText(bool timesOut)
    {
        var logger = new RecordingLogger<BurlAssistant>();
        await using var host = await Start(new ScriptedChat(sent => throw (timesOut
            ? new TaskCanceledException($"Timed out: {sent[^1].Text}")
            : new InvalidOperationException($"Provider refused: {sent[^1].Text}"))), logger);

        using var response = await Post(host, Conversation("my secret workshop question"));
        var answer = await response.Content.ReadFromJsonAsync<BurlAnswer>();

        Assert.Equal(BurlStatus.Unavailable, answer!.Status);
        Assert.NotEmpty(logger.Entries);
        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("secret", StringComparison.Ordinal));
        Assert.Empty(logger.Exceptions);
    }

    // Bug: Burl's search skips the visitor's access, so a members-only product is named to an anonymous visitor.
    [Fact]
    public async Task AMembersOnlyDocument_IsNeverAHit_ForAnAnonymousRequest()
    {
        await using var host = await Start(new ScriptedChat(SearchThenSay("gouge")));

        var answer = await Ask(host, Conversation("gouges"));

        Assert.Equal(["Crown bowl gouge", "Hart bowl gouge", "Hart spindle gouge"], answer.Hits.Select(hit => hit.Title).Order());
        Assert.Equal(3, answer.Total);
    }

    /// <summary>A product page document with its item.</summary>
    private static (HeartwoodDocument Document, IIndexEventItemModel Item) Product(string title, string brand, decimal price, SuiteAccess? access = null) =>
        (new HeartwoodDocument
        {
            Title = title,
            Brand = brand,
            Price = price,
            CurrencySymbol = "$",
            Category = ["Turning Tools"],
            Type = HeartwoodIndexingStrategy.ProductType,
            Url = "/shop/" + title.ToLowerInvariant().Replace(' ', '-'),
            Access = access,
        }, new IndexEventReusableItemModel(1, Guid.NewGuid(), "en", ProductPage.CONTENT_TYPE_NAME, title, access is not null, 1, 1));

    /// <summary>A conversation of one English visitor message.</summary>
    private static BurlRequest Conversation(string text) => new([new BurlMessage("user", text)], "en");

    /// <summary>Posts <paramref name="request"/> to Burl as JSON, from <paramref name="address"/> when given.</summary>
    private static Task<HttpResponseMessage> Post(Host host, BurlRequest request, string? address = null)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, BurlEndpoints.Path) { Content = JsonContent.Create(request) };
        if (address is not null)
        {
            message.Headers.Add(ClientAddressHeader, address);
        }

        return host.Client.SendAsync(message);
    }

    /// <summary>Posts <paramref name="request"/>, expecting 200, and reads the answer.</summary>
    private static async Task<BurlAnswer> Ask(Host host, BurlRequest request)
    {
        using var response = await Post(host, request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BurlAnswer>())!;
    }

    /// <summary>
    /// The model's answers: a <c>search_store</c> call with <paramref name="text"/> and each of <paramref name="filters"/> as an array argument,
    /// then a fixed text once the result is back.
    /// </summary>
    private static Func<IList<ChatMessage>, ChatResponse> SearchThenSay(string text, Dictionary<string, string[]>? filters = null) => sent =>
        sent[^1].Contents.OfType<FunctionResultContent>().Any()
            ? Say("Here is what I found.")
            : new ChatResponse(new ChatMessage(ChatRole.Assistant,
                [new FunctionCallContent("call-1", BurlAssistant.ToolName, new Dictionary<string, object?>((filters ?? []).Select(filter => KeyValuePair.Create(filter.Key, (object?)filter.Value))) { ["text"] = text })]));

    /// <summary>A plain-text answer of the model.</summary>
    private static ChatResponse Say(string text) => new(new ChatMessage(ChatRole.Assistant, text));

    /// <summary>
    /// Starts a host over <see cref="Parts"/> as Heartwood's <c>Heartwood</c> index, with the store search declared as <c>Store</c> and Burl
    /// mapped over it, answering with <paramref name="chat"/>. The index lists English only; a request's <see cref="ClientAddressHeader"/> sets
    /// its client address.
    /// </summary>
    private static Task<Host> Start(ScriptedChat chat, ILogger<BurlAssistant>? logger = null, Action<BurlOptions>? configure = null) =>
        Host.Start(index: HeartwoodIndexingStrategy.IndexName, searcher: Parts.Searcher, map: app =>
        {
            app.Use((context, next) =>
            {
                if (context.Request.Headers.TryGetValue(ClientAddressHeader, out var address))
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse(address.ToString());
                }

                return next(context);
            });
            app.UseRateLimiter();
            app.MapBurl(Store, HeartwoodSearches.Store);
        }, services: services =>
        {
            services.AddSingleton<StoreStrategy>();
            services.AddSingleton<ILuceneIndexManager>(new NamedIndexes(["en"], (HeartwoodIndexingStrategy.IndexName, typeof(StoreStrategy))));
            services.AddSingleton<ILuceneSearchService>(new NaturalLanguageFiltersTests.FacetedSearch((Parts.Searcher, Parts.DrillSideways)));
            // The store search uses Heartwood's year filter, registered in this assembly.
            services.AddSingleton(new SearchFilterRegistry([typeof(SearchFilterRegistry).Assembly, typeof(YearFilter).Assembly]));
            services.AddLuceneSuiteSearch(Store, HeartwoodSearches.Store);
            services.AddSingleton<IChatClient>(chat);
            // Outside a website channel every language has an empty prefix; the channel's settings are never read.
            services.AddSingleton(new PageLanguage(null!, new NoChannel(), new SearchActivityLoggerTests.UnreachableInfos<WebsiteChannelInfo>(),
                new SearchActivityLoggerTests.UnreachableInfos<ContentLanguageInfo>()));
            services.AddBurl();
            if (configure is not null)
            {
                services.Configure(configure);
            }

            if (logger is not null)
            {
                services.AddSingleton(logger);
            }
        });

    /// <summary>The index's strategy, which gives Heartwood documents' facets.</summary>
    private sealed class StoreStrategy : DefaultLuceneIndexingStrategy
    {
        /// <inheritdoc/>
        public override FacetsConfig FacetsConfigFactory() => new SuiteDocumentWriter<HeartwoodDocument> { IncludeContentTypeFacet = true }.CreateFacetsConfig();
    }

    /// <summary>A request outside any website channel.</summary>
    private sealed class NoChannel : IWebsiteChannelContext
    {
        public int WebsiteChannelID => 0;

        public string WebsiteChannelName => string.Empty;

        public bool IsPreview => false;
    }

    /// <summary>A chat client that answers each call with <paramref name="answer"/> of the messages sent, and records them.</summary>
    /// <param name="answer">The answer to the sent messages; it may throw.</param>
    private sealed class ScriptedChat(Func<IList<ChatMessage>, ChatResponse> answer) : IChatClient
    {
        public List<List<ChatMessage>> Calls { get; } = [];

        /// <summary>The options of each call, in the order of <see cref="Calls"/>.</summary>
        public List<ChatOptions?> Options { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var sent = messages.ToList();
            Calls.Add(sent);
            Options.Add(options);
            return Task.FromResult(answer(sent));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
