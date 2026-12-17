using System.Net;
using System.Text.RegularExpressions;

using CMS.Helpers;
using CMS.Websites;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

public sealed partial class SuiteTestAssignmentTests
{
    private const string Index = "assign-test";
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
    private static readonly TestDefinition Running = Test(Index, ("control", 50), ("b", 50));

    // Bug: an index without a running test still gets a variant, or a cookie.
    [Fact]
    public void IndexWithoutARunningTest_HasNoVariant_AndWritesNoCookie()
    {
        var context = Context(CookieLevelConstants.ALL);

        Assert.Null(Assignment(context, Running).Resolve("other-index"));
        Assert.False(context.Response.Headers.ContainsKey(HeaderNames.SetCookie));
    }

    // Bug: a visitor without consent for the configured level is assigned and tracked by the cookie, or counted in the test's metrics.
    [Theory]
    [InlineData(CookieLevelConstants.ESSENTIAL, CookieLevelConstants.VISITOR)]
    [InlineData(CookieLevelConstants.VISITOR, CookieLevelConstants.ALL)]
    public void CookieLevelBelowTheConfiguredLevel_GetsTheControl_Excluded_WithoutACookie(int current, int configured)
    {
        var context = Context(current);

        var variant = Assignment(context, Running, configured).Resolve(Index);

        Assert.Equal(new SuiteTestVariant(Running.TestGuid, "control", Included: false), variant);
        Assert.False(context.Response.Headers.ContainsKey(HeaderNames.SetCookie));
    }

    // Bug: the cookie carries an identifier (contact, session, IP-derived) or misses an attribute that keeps it private and site-only.
    [Theory]
    [InlineData(CookieLevelConstants.VISITOR, false)]
    [InlineData(CookieLevelConstants.ALL, true)]
    public void AllowedLevel_AssignsAVariant_InACookieHoldingOnlyTheTestAndVariant(int level, bool https)
    {
        var context = Context(level);
        context.Request.IsHttps = https;
        context.Request.Headers.Cookie = $"{SearchSessionCookie.Name}={Guid.NewGuid():N}";
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.7");

        var variant = Assignment(context, Running).Resolve(Index);

        Assert.NotNull(variant);
        Assert.True(variant.Included);
        var cookie = Assert.Single(SetCookies(context));
        Assert.Equal(SuiteTestAssignment.CookieName, cookie.Name.Value);
        Assert.Matches(CookieValue(), cookie.Value.Value);
        Assert.Equal($"{Running.TestGuid:N}.{variant.VariantKey}", cookie.Value.Value);
        Assert.Equal(Now + TimeSpan.FromDays(90), cookie.Expires);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(https, cookie.Secure);
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, cookie.SameSite);
        Assert.Equal("/", cookie.Path.Value);
    }

    // Bug: a returning visitor is reassigned (switching variants mid-test) or the cookie is rewritten, extending it on every search.
    [Theory]
    [InlineData("control")]
    [InlineData("b")]
    public void ValidCookie_KeepsItsVariant_WithoutRewritingTheCookie(string key)
    {
        var context = Context(CookieLevelConstants.VISITOR, $"{Running.TestGuid:N}.{key}");

        Assert.Equal(new SuiteTestVariant(Running.TestGuid, key, Included: true), Assignment(context, Running).Resolve(Index));
        Assert.False(context.Response.Headers.ContainsKey(HeaderNames.SetCookie));
    }

    // Bug: a cookie of a stopped test, a variant the test no longer has or a tampered value keeps the visitor out of the running test.
    [Theory]
    [InlineData("stopped")]
    [InlineData("removed-variant")]
    [InlineData("garbage")]
    [InlineData("unknown-key")]
    [InlineData("braced-guid")]
    public void StaleOrBadCookie_IsReplacedByANewAssignment(string kind)
    {
        string value = kind switch
        {
            "stopped" => $"{Guid.NewGuid():N}.b",
            "removed-variant" => $"{Running.TestGuid:N}.c",
            "unknown-key" => $"{Running.TestGuid:N}.x",
            "braced-guid" => $"{Running.TestGuid:B}.b",
            _ => "not a cookie",
        };
        var context = Context(CookieLevelConstants.VISITOR, value);

        var variant = Assignment(context, Running).Resolve(Index);

        Assert.True(variant!.Included);
        Assert.Equal($"{Running.TestGuid:N}.{variant.VariantKey}", Assert.Single(SetCookies(context)).Value.Value);
    }

    // Bug: a visitor in a test on one index is reassigned or excluded by a search on another tested index, so one test's sample depends on
    // how visitors browse, or variants flip between requests.
    [Fact]
    public void TwoRunningTestsOnTwoIndexes_EachAddsAndKeepsItsOwnEntry()
    {
        var other = Test("other-index", ("control", 50), ("b", 50));
        TestDefinition[] running = [Running, other];

        var first = Context(CookieLevelConstants.VISITOR);
        var a = Assignment(first, Running, tests: running).Resolve(Index)!;
        string afterFirst = Assert.Single(SetCookies(first)).Value.Value!;

        var second = Context(CookieLevelConstants.VISITOR, afterFirst);
        var b = Assignment(second, Running, tests: running).Resolve("other-index")!;
        string afterSecond = Assert.Single(SetCookies(second)).Value.Value!;
        Assert.Matches(CookieValue(), afterSecond);
        Assert.Equal($"{Running.TestGuid:N}.{a.VariantKey}~{other.TestGuid:N}.{b.VariantKey}", afterSecond);

        var third = Context(CookieLevelConstants.VISITOR, afterSecond);
        var assignment = Assignment(third, Running, tests: running);
        Assert.Equal(a, assignment.Resolve(Index));
        Assert.Equal(b, assignment.Resolve("other-index"));
        Assert.True(a.Included && b.Included);
        Assert.False(third.Response.Headers.ContainsKey(HeaderNames.SetCookie));

        // Both assigned in one request: the last cookie written holds both entries.
        var both = Context(CookieLevelConstants.VISITOR);
        var together = Assignment(both, Running, tests: running);
        var x = together.Resolve(Index)!;
        var y = together.Resolve("other-index")!;
        Assert.Equal($"{Running.TestGuid:N}.{x.VariantKey}~{other.TestGuid:N}.{y.VariantKey}", SetCookies(both)[^1].Value.Value);
    }

    // Bug: entries of stopped tests pile up in the cookie, or a garbage entry costs the visitor a valid entry of another running test.
    [Fact]
    public void Rewrite_DropsStoppedAndBadEntries_AndKeepsTheOtherRunningTestsEntry()
    {
        var other = Test("other-index", ("control", 50), ("b", 50));
        var context = Context(CookieLevelConstants.VISITOR, $"{Guid.NewGuid():N}.c~not-an-entry~{other.TestGuid:N}.b~{Guid.NewGuid():N}.x");

        var variant = Assignment(context, Running, tests: [Running, other]).Resolve(Index)!;

        Assert.Equal($"{other.TestGuid:N}.b~{Running.TestGuid:N}.{variant.VariantKey}", Assert.Single(SetCookies(context)).Value.Value);
    }

    // Bug: a garbage entry beside a valid one makes the visitor lose the valid assignment.
    [Fact]
    public void GarbageEntryBesideAValidOne_KeepsTheValidVariant_WithoutARewrite()
    {
        var context = Context(CookieLevelConstants.VISITOR, $"garbage~{Running.TestGuid:N}.b");

        Assert.Equal(new SuiteTestVariant(Running.TestGuid, "b", Included: true), Assignment(context, Running).Resolve(Index));
        Assert.False(context.Response.Headers.ContainsKey(HeaderNames.SetCookie));
    }

    // Bug: the cookie grows without bound, or a visitor at the cap loses an older test's entry to a new one.
    [Fact]
    public void CookieAtTheCap_GetsTheExcludedControl_WithoutARewrite()
    {
        var others = Enumerable.Range(0, SuiteTestAssignment.MaxEntries).Select(i => Test($"index-{i}", ("control", 50), ("b", 50))).ToArray();
        var context = Context(CookieLevelConstants.VISITOR, string.Join('~', others.Select(test => $"{test.TestGuid:N}.b")));

        var variant = Assignment(context, Running, tests: [Running, .. others]).Resolve(Index);

        Assert.Equal(new SuiteTestVariant(Running.TestGuid, "control", Included: false), variant);
        Assert.False(context.Response.Headers.ContainsKey(HeaderNames.SetCookie));
    }

    // Bug: the split ignores the traffic percents (or always picks the first variant).
    [Fact]
    public void NewVisitors_AreSplitByTrafficPercent()
    {
        var test = Test(Index, ("control", 90), ("b", 10));
        var random = new Random(20261217);
        int control = 0;
        const int draws = 2_000;
        for (int i = 0; i < draws; i++)
        {
            var assignment = new SuiteTestAssignment(new FixedTests(test), new HttpContextAccessor { HttpContext = Context(CookieLevelConstants.VISITOR) }, Options(CookieLevelConstants.VISITOR), new FixedTime(Now))
            {
                NextInt = random.Next,
            };
            control += assignment.Resolve(Index)!.VariantKey == "control" ? 1 : 0;
        }

        Assert.InRange(control / (double)draws, 0.87, 0.93);
    }

    // Bug: a search outside a request (a background job) is assigned at random and counted in the test.
    [Fact]
    public void WithoutAnHttpContext_TheControlIsUsed_Excluded() =>
        Assert.Equal(
            new SuiteTestVariant(Running.TestGuid, "control", Included: false),
            new SuiteTestAssignment(new FixedTests(Running), new HttpContextAccessor(), Options(CookieLevelConstants.VISITOR), new FixedTime(Now)).Resolve(Index));

    // Bug: several searches in one request (widgets on one page) each draw a variant, so one page mixes variants and the cookie is written twice.
    [Fact]
    public void SearchesInOneRequest_ShareOneAssignment()
    {
        var context = Context(CookieLevelConstants.VISITOR);
        int draws = 0;
        var counting = new SuiteTestAssignment(new FixedTests(Running), new HttpContextAccessor { HttpContext = context }, Options(CookieLevelConstants.VISITOR), new FixedTime(Now))
        {
            NextInt = max => draws++ % 2 == 0 ? 0 : max - 1,
        };

        var first = counting.Resolve(Index);
        var second = counting.Resolve(Index.ToUpperInvariant());

        Assert.Equal(first, second);
        Assert.Equal(1, draws);
        Assert.Single(SetCookies(context));
    }

    // Bug: an assignment is made after the response started, so it is never stored and the visitor switches variants on the next request.
    [Fact]
    public void ResponseAlreadyStarted_WithoutAValidCookie_GetsTheControl_Excluded()
    {
        var context = Context(CookieLevelConstants.VISITOR);
        context.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());

        Assert.Equal(new SuiteTestVariant(Running.TestGuid, "control", Included: false), Assignment(context, Running).Resolve(Index));
    }

    // Bug: a stopped test's cookie lingers for 90 days on visitors who search an index without a test, or a running test's cookie is deleted there.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SearchOnAnIndexWithoutATest_DeletesOnlyACookieOfNoRunningTest(bool stale)
    {
        var context = Context(CookieLevelConstants.VISITOR, stale ? $"{Guid.NewGuid():N}.b" : $"{Running.TestGuid:N}.b");

        Assert.Null(Assignment(context, Running).Resolve("other-index"));

        var deleted = SetCookies(context).SingleOrDefault();
        Assert.Equal(stale, deleted is not null && deleted.Expires < Now);
    }

    // Bug: the variant cookie is registered with Kentico at a level other than the configured one, so Kentico keeps it after consent is
    // withdrawn, or removes it from visitors who consented.
    [Fact]
    public void VariantCookie_IsRegisteredWithKentico_AtTheConfiguredLevel()
    {
        using var provider = new ServiceCollection().AddLuceneSuite(options => options.Tests.CookieLevel = CookieLevelConstants.ALL).BuildServiceProvider();

        var registered = provider.GetRequiredService<IOptions<Kentico.Web.Mvc.CookieLevelOptions>>().Value.CookieConfigurations[SuiteTestAssignment.CookieName];

        Assert.Equal(CookieLevelConstants.ALL, registered.Level);
    }

    private static TestDefinition Test(string indexName, params (string Key, int Percent)[] variants) =>
        new(Guid.NewGuid(), indexName, [.. variants.Select(variant => new TestVariantDefinition(variant.Key, variant.Key, variant.Percent))]);

    private static SuiteTestAssignment Assignment(HttpContext context, TestDefinition test, int configuredLevel = CookieLevelConstants.VISITOR, TestDefinition[]? tests = null) =>
        new(new FixedTests(tests ?? [test]), new HttpContextAccessor { HttpContext = context }, Options(configuredLevel), new FixedTime(Now));

    private static IOptions<SuiteSearchOptions> Options(int cookieLevel)
    {
        var options = new SuiteSearchOptions();
        options.Tests.CookieLevel = cookieLevel;
        return Microsoft.Extensions.Options.Options.Create(options);
    }

    private static DefaultHttpContext Context(int cookieLevel, string? variantCookie = null)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton<ICurrentCookieLevelProvider>(new FixedCookieLevel(cookieLevel)).BuildServiceProvider(),
        };
        if (variantCookie is not null)
        {
            context.Request.Headers.Cookie = $"{SuiteTestAssignment.CookieName}={variantCookie}";
        }

        return context;
    }

    private static IList<SetCookieHeaderValue> SetCookies(HttpContext context) => SetCookieHeaderValue.ParseList([.. context.Response.Headers.SetCookie.OfType<string>()]);

    /// <summary>Only entries of a 32-digit lowercase GUID, a dot and a fixed variant key, joined by '~'.</summary>
    [GeneratedRegex(@"\A[0-9a-f]{32}\.(control|b|c|d)(~[0-9a-f]{32}\.(control|b|c|d))*\z")]
    private static partial Regex CookieValue();

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StartedResponseFeature : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }
}

/// <summary>Running tests fixed by a test, instead of read from the database.</summary>
internal sealed class FixedTests(params TestDefinition[] tests)
    : TestProvider(null!, null!, null!, TimeProvider.System, NullLogger<TestProvider>.Instance)
{
    /// <summary>Stored tests that are not running, such as Drafts, which only <see cref="Get"/> returns.</summary>
    public IReadOnlyList<TestDefinition> NotRunning { get; init; } = [];

    public override IReadOnlyList<TestDefinition> GetRunning() => tests;

    public override TestDefinition? Get(string indexName, Guid testGuid) =>
        tests.Concat(NotRunning).FirstOrDefault(test => test.TestGuid == testGuid && string.Equals(test.IndexName, indexName, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A visitor's Kentico cookie level fixed by a test.</summary>
internal sealed class FixedCookieLevel(int level) : ICurrentCookieLevelProvider
{
    public int GetCurrentCookieLevel() => level;

    public int GetDefaultCookieLevel() => level;

    public void SetCurrentCookieLevel(int cookieLevel) => throw new NotSupportedException();
}
