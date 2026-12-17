using System.Net;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Widgets;
using XperienceCommunity.Lucene.Suite.Widgets.Search;
using XperienceCommunity.Lucene.Suite.Widgets.Suggestions;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Widgets suggest endpoint on an in-process host over a fake <see cref="ISuiteSuggestions"/>.</summary>
public sealed class SuiteSuggestEndpointTests
{
    private const string Url = "/lucenesuite/suggest";

    [Fact]
    public async Task ListedIndex_Returns200WithAStringArray_AndPublicMaxAge()
    {
        await using var host = await Host.Start();

        var response = await host.Client.GetAsync(Url + "?index=dancinggoatsample&q=coff");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("public, max-age=60", response.Headers.CacheControl?.ToString());
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Equal(["coffee", "coff <b>"], JsonSerializer.Deserialize<string[]>(await response.Content.ReadAsStringAsync())!);
        Assert.Equal(("DancingGoatSample", "coff", (int?)null), Assert.Single(host.Suggestions.Calls));
        Assert.Empty(host.Logger.Calls);
    }

    [Theory]
    [InlineData("?index=Other&q=coff")]
    [InlineData("?q=coff")]
    public async Task UnlistedIndex_Is404(string query)
    {
        await using var host = await Host.Start();

        var response = await host.Client.GetAsync(Url + query);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(host.Suggestions.Calls);
    }

    [Fact]
    public async Task EmptySuggestionIndexes_TurnTheEndpointOff()
    {
        await using var host = await Host.Start(o => o.SuggestionIndexes = []);

        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync(Url + "?index=DancingGoatSample&q=coff")).StatusCode);
    }

    [Fact]
    public async Task QueryOver100Characters_Is400_And100IsAccepted()
    {
        await using var host = await Host.Start();

        var tooLong = await host.Client.GetAsync(Url + "?index=DancingGoatSample&q=" + new string('a', ISuiteSuggestions.MaxInputLength + 1));
        var longest = await host.Client.GetAsync(Url + "?index=DancingGoatSample&q=" + new string('a', ISuiteSuggestions.MaxInputLength));

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.OK), (tooLong.StatusCode, longest.StatusCode));
        Assert.Equal("no-store", tooLong.Headers.CacheControl?.ToString());
        Assert.Single(host.Suggestions.Calls);
    }

    [Theory]
    [InlineData("?index=DancingGoatSample")]
    [InlineData("?index=DancingGoatSample&q=")]
    public async Task MissingQuery_Is200WithAnEmptyArray(string query)
    {
        await using var host = await Host.Start();

        var response = await host.Client.GetAsync(Url + query);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync());
        Assert.Empty(host.Suggestions.Calls);
    }

    [Fact]
    public async Task ZeroMaxAge_SendsNoStore()
    {
        await using var host = await Host.Start(o => o.SuggestionsMaxAgeSeconds = 0);

        var response = await host.Client.GetAsync(Url + "?index=DancingGoatSample&q=coff");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task RateLimit_Is429WithNoStore_SeparateFromEvents_AndLeavesHostOptionsAlone()
    {
        await using var host = await Host.Start(o =>
        {
            o.SuggestionsPerMinute = 2;
            o.EventsPerMinute = 1;
        });

        var responses = new List<HttpResponseMessage>();
        for (int i = 0; i < 3; i++)
        {
            responses.Add(await host.Client.GetAsync(Url + "?index=DancingGoatSample&q=coff"));
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], responses.Select(r => r.StatusCode));
        Assert.Equal("no-store", responses[2].Headers.CacheControl?.ToString());
        Assert.Equal(503, host.App.Services.GetRequiredService<IOptions<RateLimiterOptions>>().Value.RejectionStatusCode);
        Assert.Empty(host.App.Services.GetServices<IConfigureOptions<RateLimiterOptions>>());
    }

    [Fact]
    public async Task ZeroSuggestionsPerMinute_TurnsTheLimitOff()
    {
        await using var host = await Host.Start(o => o.SuggestionsPerMinute = 0);

        for (int i = 0; i < 400; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync(Url + "?index=DancingGoatSample&q=coff")).StatusCode);
        }
    }

    [Theory]
    [InlineData(-1, 60)]
    [InlineData(10_001, 60)]
    [InlineData(300, -1)]
    [InlineData(300, 3601)]
    public async Task SuggestionSettingsOutOfRange_FailAtStartup(int perMinute, int maxAge) =>
        await Assert.ThrowsAsync<OptionsValidationException>(() => Host.Start(o =>
        {
            o.SuggestionsPerMinute = perMinute;
            o.SuggestionsMaxAgeSeconds = maxAge;
        }));

    [Fact]
    public async Task DidYouMean_ReturnsZeroOrOneString_WithTheSuggestionCaching()
    {
        await using var host = await Host.Start();

        var found = await host.Client.GetAsync(Url + "/did-you-mean?index=dancinggoatsample&q=cofee");
        var none = await host.Client.GetAsync(Url + "/did-you-mean?index=DancingGoatSample&q=espresso");
        var empty = await host.Client.GetAsync(Url + "/did-you-mean?index=DancingGoatSample");

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK), (found.StatusCode, none.StatusCode, empty.StatusCode));
        Assert.Equal("[\"coffee\"]", await found.Content.ReadAsStringAsync());
        Assert.Equal("[]", await none.Content.ReadAsStringAsync());
        Assert.Equal("[]", await empty.Content.ReadAsStringAsync());
        Assert.Equal("public, max-age=60", found.Headers.CacheControl?.ToString());
        Assert.Equal("application/json; charset=utf-8", found.Content.Headers.ContentType?.ToString());
        Assert.Equal([("DancingGoatSample", (string?)"cofee"), ("DancingGoatSample", "espresso")], host.Suggestions.DidYouMeanCalls);
        Assert.Empty(host.Suggestions.Calls);
        Assert.Empty(host.Logger.Calls);
    }

    [Fact]
    public async Task DidYouMean_HasTheSuggestionOptInAndInputLimit_AndAnUnknownSegmentIs404()
    {
        await using var host = await Host.Start();
        await using var off = await Host.Start(o => o.SuggestionIndexes = []);

        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync(Url + "/did-you-mean?index=Other&q=cofee")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.Client.GetAsync(Url + "/did-you-mean?index=DancingGoatSample&q=cofee")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync(Url + "/did-you-meen?index=DancingGoatSample&q=cofee")).StatusCode);
        var tooLong = await host.Client.GetAsync(Url + "/did-you-mean?index=DancingGoatSample&q=" + new string('a', ISuiteSuggestions.MaxInputLength + 1));
        Assert.Equal((HttpStatusCode.BadRequest, "no-store"), (tooLong.StatusCode, tooLong.Headers.CacheControl?.ToString()));
        Assert.Empty(host.Suggestions.DidYouMeanCalls);
        Assert.Empty(off.Suggestions.DidYouMeanCalls);
    }

    [Fact]
    public async Task DidYouMean_SharesTheSuggestionRateLimit()
    {
        await using var host = await Host.Start(o => o.SuggestionsPerMinute = 2);

        var suggest = await host.Client.GetAsync(Url + "?index=DancingGoatSample&q=coff");
        var didYouMean = await host.Client.GetAsync(Url + "/did-you-mean?index=DancingGoatSample&q=cofee");
        var limited = await host.Client.GetAsync(Url + "/did-you-mean?index=DancingGoatSample&q=cofee");

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], new[] { suggest, didYouMean, limited }.Select(r => r.StatusCode));
        Assert.Equal("no-store", limited.Headers.CacheControl?.ToString());
        SuiteSearchEndpointTests.AssertRetryAfter(limited, "suggestions");
    }

    [Fact]
    public void SuggestionDefaults_MatchTheDocumentedValues()
    {
        var options = new SuiteWidgetsOptions();

        Assert.Equal((0, 300, 60), (options.SuggestionIndexes.Length, options.SuggestionsPerMinute, options.SuggestionsMaxAgeSeconds));
    }

    private sealed class Host(WebApplication app, FakeSuggestions suggestions, NoInteractions logger) : IAsyncDisposable
    {
        public WebApplication App { get; } = app;

        public HttpClient Client { get; } = app.GetTestClient();

        public FakeSuggestions Suggestions { get; } = suggestions;

        public NoInteractions Logger { get; } = logger;

        public static async Task<Host> Start(Action<SuiteWidgetsOptions>? configure = null)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseTestServer();
            var suggestions = new FakeSuggestions();
            var logger = new NoInteractions();
            builder.Services.AddSingleton<ISearchInteractionLogger>(logger);
            builder.Services.AddSingleton<ISuiteSuggestions>(suggestions);
            builder.Services.AddSingleton<SuiteContactGroupContexts>(new StubGroups(null, []));
            builder.Services.AddSingleton<SuiteStoredSearches>(provider => new FixedStoredSearches(provider, () => []));
            builder.Services.AddLuceneSuiteWidgets(o =>
            {
                o.SuggestionIndexes = ["DancingGoatSample"];
                configure?.Invoke(o);
            });
            var app = builder.Build();
            app.MapLuceneSuiteSuggestions();
            try
            {
                await app.StartAsync();
            }
            catch
            {
                await app.DisposeAsync();
                throw;
            }

            return new Host(app, suggestions, logger);
        }

        public async ValueTask DisposeAsync() => await App.DisposeAsync();
    }

    private sealed class FakeSuggestions : ISuiteSuggestions
    {
        public List<(string IndexName, string? Input, int? MaxResults)> Calls { get; } = [];

        public Task<IReadOnlyList<string>> SuggestAsync(string indexName, string? input, int? maxResults = null, string? languageName = null, CancellationToken cancellationToken = default)
        {
            Calls.Add((indexName, input, maxResults));
            return Task.FromResult<IReadOnlyList<string>>(["coffee", "coff <b>"]);
        }

        public List<(string IndexName, string? QueryText)> DidYouMeanCalls { get; } = [];

        // "cofee" has a correction; anything else has none.
        public Task<SuiteDidYouMean?> DidYouMeanAsync(string indexName, string? queryText, string? languageName = null, CancellationToken cancellationToken = default)
        {
            DidYouMeanCalls.Add((indexName, queryText));
            return Task.FromResult(queryText == "cofee" ? new SuiteDidYouMean("coffee", SuiteDidYouMeanSource.IndexTerms) : null);
        }
    }

    private sealed class NoInteractions : ISearchInteractionLogger
    {
        public List<string> Calls { get; } = [];

        public void LogClick(SearchClick click) => Calls.Add("click");

        public void LogConversion(Guid searchId, int sequence, Guid itemGuid, int? position = null, Guid? eventId = null) => Calls.Add("conversion");
    }
}
