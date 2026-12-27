using System.Net;
using System.Security.Claims;
using System.Text.Json;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Documents;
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

    public static TheoryData<string, string, string> LanguageRequests => new()
    {
        { "&lang=de-DE", "en", "de" },
        { "&lang=DE-ch", "en", "de" },
        { "&lang=en-US", "de", "en" },
        { "", "de", "de" },
        { "", "en", "en" },
    };

    [Theory]
    [MemberData(nameof(LanguageRequests))]
    public async Task OnAnIndexWithSeveralLanguages_SuggestionsAndDidYouMean_ComeFromTheLanguageLangNames_ElseThePreferredLanguage(string lang, string preferred, string expected)
    {
        await using var host = await Host.Start(languages: ["en", "de"]);

        var suggest = await Get(host, Url + "?index=DancingGoatSample&q=coff" + lang, preferred);
        var didYouMean = await Get(host, Url + "/did-you-mean?index=DancingGoatSample&q=cofee" + lang, preferred);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (suggest.StatusCode, didYouMean.StatusCode));
        Assert.Equal([expected, expected], host.Suggestions.Languages);
    }

    // Without lang the language is Kentico's preferred one, which comes from the URL alone (its route's language, else the host's channel),
    // so the answer stays publicly cacheable.
    [Fact]
    public async Task WithoutLang_TheAnswerIsPubliclyCacheable_OnAnIndexWithSeveralLanguages()
    {
        await using var host = await Host.Start(languages: ["en", "de"]);

        var response = await Get(host, Url + "?index=DancingGoatSample&q=coff", "de");

        Assert.Equal((HttpStatusCode.OK, "public, max-age=60"), (response.StatusCode, response.Headers.CacheControl?.ToString()));
        Assert.Equal(["de"], host.Suggestions.Languages);
    }

    public static TheoryData<string> MalformedLanguages => ["&lang=de_DE", "&lang=" + new string('z', 36), "&lang=", "&lang=de-DE&lang=de"];

    [Theory]
    [MemberData(nameof(MalformedLanguages))]
    public async Task AMalformedLang_Is400NamingLang_WithoutTheValue_AndAsksNothing(string lang)
    {
        await using var host = await Host.Start(languages: ["en", "de"]);

        foreach (string path in new[] { Url, Url + "/did-you-mean" })
        {
            var response = await Get(host, path + "?index=DancingGoatSample&q=coff" + lang, "en");
            string body = await response.Content.ReadAsStringAsync();

            Assert.Equal((HttpStatusCode.BadRequest, "no-store"), (response.StatusCode, response.Headers.CacheControl?.ToString()));
            Assert.Equal(["lang"], JsonDocument.Parse(body).RootElement.GetProperty("errors").EnumerateObject().Select(error => error.Name));
            Assert.DoesNotContain("de_DE", body);
            Assert.DoesNotContain("zzz", body);
        }

        Assert.Empty(host.Suggestions.Languages);
    }

    [Theory]
    [InlineData(new[] { "en" }, true)]
    [InlineData(new[] { "en", "de" }, false)]
    public async Task OnAnIndexWithOneLanguage_OrWithTheScopeOff_EverySearchIsSuggested_AndLangIsIgnored(string[] languages, bool scope)
    {
        await using var host = await Host.Start(o => o.ScopeToLanguage = scope, languages);

        var tagged = await Get(host, Url + "?index=DancingGoatSample&q=coff&lang=de_DE", "de");
        var untagged = await Get(host, Url + "/did-you-mean?index=DancingGoatSample&q=cofee", "de");

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (tagged.StatusCode, untagged.StatusCode));
        Assert.Equal([null, null], host.Suggestions.Languages);
    }

    // Bug: a signed-in member's suggestions or correction, which may hold words only their roles' documents contain, are kept by a shared cache
    // and served to other visitors.
    [Fact]
    public async Task ASignedInVisitorsAnswers_AreNeverStored_AnAnonymousVisitorsArePublic()
    {
        await using var anonymous = await Host.Start();
        await using var signedIn = await Host.Start(signedIn: true);

        foreach (string path in new[] { Url, Url + "/did-you-mean" })
        {
            var shared = await anonymous.Client.GetAsync(path + "?index=DancingGoatSample&q=coff");
            var own = await signedIn.Client.GetAsync(path + "?index=DancingGoatSample&q=coff");

            Assert.Equal((HttpStatusCode.OK, "public, max-age=60"), (shared.StatusCode, shared.Headers.CacheControl?.ToString()));
            Assert.Equal((HttpStatusCode.OK, "no-store, private"), (own.StatusCode, own.Headers.CacheControl?.ToString()));
        }
    }

    // Bug: an index whose registered access filter tells anonymous visitors apart, such as by region, sends answers a shared cache serves to all.
    [Fact]
    public async Task AnswersOfAnIndexWithAnAccessFilter_AreNeverStored_OtherIndexesKeepTheirs()
    {
        foreach (var (index, expected) in new[] { ("dancinggoatsample", "no-store, private"), ("other", "public, max-age=60") })
        {
            await using var host = await Host.Start(access: new RegisterAccessFilterAttribute(typeof(SiteAccessFilterTests.BoxedRule)) { IndexName = index });
            foreach (string path in new[] { Url, Url + "/did-you-mean" })
            {
                var response = await host.Client.GetAsync(path + "?index=DancingGoatSample&q=coff");

                Assert.Equal((HttpStatusCode.OK, expected), (response.StatusCode, response.Headers.CacheControl?.ToString()));
            }
        }
    }

    // Bug: the did-you-mean endpoint answers from every document, so it proposes a word only a role's documents contain.
    [Fact]
    public async Task DidYouMean_ProposesOnlyWordsTheVisitorMaySee()
    {
        var index = MemberAccessSearchTests.Build([
            new("public", SuiteAccess.Public, "annual report"),
            new("billing", SuiteAccess.Roles(["Billing"]), "quarterly invoice"),
        ]);
        await using var anonymous = await Host.Start(index: MemberAccessSearchTests.Index,
            source: MemberAccessSearchTests.SuggestionsFor(null, [], index, SuggestionLists.Empty));
        await using var billing = await Host.Start(index: MemberAccessSearchTests.Index,
            source: MemberAccessSearchTests.SuggestionsFor("jane", ["Billing"], index, SuggestionLists.Empty));

        string query = $"/did-you-mean?index={MemberAccessSearchTests.Index}&q=anual+quartrly";
        Assert.Equal(["annual quartrly"], JsonSerializer.Deserialize<string[]>(await anonymous.Client.GetStringAsync(Url + query))!);
        Assert.Equal(["annual quarterly"], JsonSerializer.Deserialize<string[]>(await billing.Client.GetStringAsync(Url + query))!);
    }

    [Fact]
    public void SuggestionDefaults_MatchTheDocumentedValues()
    {
        var options = new SuiteWidgetsOptions();

        Assert.Equal((0, 300, 60), (options.SuggestionIndexes.Length, options.SuggestionsPerMinute, options.SuggestionsMaxAgeSeconds));
    }

    /// <summary>Sends a GET with Kentico's preferred language set to <paramref name="preferred"/>.</summary>
    internal static async Task<HttpResponseMessage> Get(Host host, string url, string preferred)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(SuiteLanguageScopeTests.FixedLanguages.Header, preferred);
        return await host.Client.SendAsync(request);
    }

    internal sealed class Host(WebApplication app, FakeSuggestions suggestions, NoInteractions logger) : IAsyncDisposable
    {
        public WebApplication App { get; } = app;

        public HttpClient Client { get; } = app.GetTestClient();

        public FakeSuggestions Suggestions { get; } = suggestions;

        public NoInteractions Logger { get; } = logger;

        /// <summary>
        /// Starts the endpoint over <paramref name="index"/> listing <paramref name="languages"/> (none when null), answering from
        /// <paramref name="source"/> when given, else from <see cref="Suggestions"/>; every request is signed in when <paramref name="signedIn"/>;
        /// <paramref name="access"/> is the site's registered access filter.
        /// </summary>
        public static async Task<Host> Start(Action<SuiteWidgetsOptions>? configure = null, string[]? languages = null, ISuiteSuggestions? source = null, string index = "DancingGoatSample",
            bool signedIn = false, RegisterAccessFilterAttribute? access = null)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseTestServer();
            var suggestions = new FakeSuggestions();
            var logger = new NoInteractions();
            builder.Services.AddSingleton<ISearchInteractionLogger>(logger);
            builder.Services.AddSingleton(source ?? suggestions);
            builder.Services.AddSiteAccess(access is null ? [] : [access]);
            builder.Services.AddSingleton<SuiteStoredSearches>(provider => new FixedStoredSearches(provider, () => []));
            builder.Services.AddSingleton<ILuceneIndexManager>(new SuiteLanguageScopeTests.LanguageIndexes(index, languages ?? []));
            builder.Services.AddSingleton<ISuiteContentLanguages>(new SuiteLanguageScopeTests.FixedLanguages());
            builder.Services.AddLuceneSuiteWidgets(o =>
            {
                o.SuggestionIndexes = [index];
                configure?.Invoke(o);
            });
            var app = builder.Build();
            if (signedIn)
            {
                app.Use((context, next) =>
                {
                    context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "jane")], "Identity.Application"));
                    return next(context);
                });
            }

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

    internal sealed class FakeSuggestions : ISuiteSuggestions
    {
        public List<(string IndexName, string? Input, int? MaxResults)> Calls { get; } = [];

        /// <summary>The language of every call to either method, in order.</summary>
        public List<string?> Languages { get; } = [];

        public Task<IReadOnlyList<string>> SuggestAsync(string indexName, string? input, int? maxResults = null, string? languageName = null, CancellationToken cancellationToken = default)
        {
            Calls.Add((indexName, input, maxResults));
            Languages.Add(languageName);
            return Task.FromResult<IReadOnlyList<string>>(["coffee", "coff <b>"]);
        }

        public List<(string IndexName, string? QueryText)> DidYouMeanCalls { get; } = [];

        // "cofee" has a correction; anything else has none.
        public Task<SuiteDidYouMean?> DidYouMeanAsync(string indexName, string? queryText, string? languageName = null, CancellationToken cancellationToken = default)
        {
            DidYouMeanCalls.Add((indexName, queryText));
            Languages.Add(languageName);
            return Task.FromResult(queryText == "cofee" ? new SuiteDidYouMean("coffee", SuiteDidYouMeanSource.IndexTerms) : null);
        }
    }

    internal sealed class NoInteractions : ISearchInteractionLogger
    {
        public List<string> Calls { get; } = [];

        public void LogClick(SearchClick click) => Calls.Add("click");

        public void LogConversion(Guid searchId, int sequence, Guid itemGuid, int? position = null, Guid? eventId = null) => Calls.Add("conversion");
    }
}
