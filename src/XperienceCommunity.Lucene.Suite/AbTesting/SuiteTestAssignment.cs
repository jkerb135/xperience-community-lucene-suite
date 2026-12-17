using System.Security.Cryptography;

using CMS.Helpers;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>
/// Resolves the visitor's variant of an index's running A/B test from the variant cookie, assigning a new visitor by the variants' traffic
/// percents. The cookie holds only tests and variants, one entry per running test, and is written only when the visitor's Kentico cookie
/// level reaches <see cref="SuiteTestsOptions.CookieLevel"/>.
/// </summary>
internal sealed class SuiteTestAssignment(
    TestProvider tests,
    IHttpContextAccessor httpContextAccessor,
    IOptions<SuiteSearchOptions> options,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Cookie name; one cookie per site, holding entries <c>&lt;test GUID, 32 hex digits&gt;.&lt;variant key&gt;</c> joined by <c>~</c>,
    /// one per running test.
    /// </summary>
    internal const string CookieName = "lucenesuite.test";

    /// <summary>Most entries the cookie holds; a visitor already in this many running tests is not assigned to another.</summary>
    internal const int MaxEntries = 8;

    /// <summary>Separates the cookie's entries; a cookie-safe character that neither a GUID nor a variant key contains.</summary>
    private const char Separator = '~';

    /// <summary>How long the cookie lasts from its last write, unless its tests stop first.</summary>
    internal static readonly TimeSpan Lifetime = TimeSpan.FromDays(90);

    /// <summary>Key of the request's resolved variants (test GUID to variant) in <see cref="HttpContext.Items"/>.</summary>
    private static readonly object ResolvedKey = new();

    /// <summary>Key of the cookie entries this request wrote in <see cref="HttpContext.Items"/>, which later writes in the request build on.</summary>
    private static readonly object WrittenKey = new();

    /// <summary>Returns a uniform number from 0 up to, not including, the argument; cryptographic randomness unless a test replaces it.</summary>
    internal Func<int, int> NextInt { get; init; } = RandomNumberGenerator.GetInt32;

    /// <summary>
    /// A variant of a test of <paramref name="indexName"/> viewed without an assignment, in any status, so a Draft can be checked before it
    /// starts: the cookie is neither read nor written.
    /// </summary>
    /// <param name="indexName">The searched index.</param>
    /// <param name="testGuid">The viewed test.</param>
    /// <param name="variantKey">The viewed variant.</param>
    /// <returns>The variant with its saved changes, always excluded from metrics; null when the index has no such valid test or variant.</returns>
    public SuiteTestVariant? View(string indexName, Guid testGuid, string variantKey) =>
        tests.Get(indexName, testGuid) is { } test && test.Variants.Any(variant => variant.Key == variantKey)
            ? new(testGuid, variantKey, Included: false) { Changes = test.ChangesOf(variantKey) }
            : null;

    /// <summary>
    /// Resolves the visitor's variant of the running test of <paramref name="indexName"/>, once per request and test. When
    /// <paramref name="assign"/> is true it may write the variant cookie (a new assignment, dropping entries of tests no longer running), or
    /// delete it when it holds no running test.
    /// </summary>
    /// <param name="indexName">The searched index.</param>
    /// <param name="assign">
    /// False for untracked searches (admin tools, previews, cross-site requests): they only read the cookie, never assign, write, renew or delete it.
    /// </param>
    /// <param name="readCookie">False for admin searches: they never read the cookie and always get the excluded control.</param>
    /// <returns>
    /// Null when the index has no running test. Otherwise the visitor's variant, included in metrics unless <paramref name="assign"/> is false;
    /// or the control, excluded, when <paramref name="readCookie"/> is false, there is no HTTP request, the cookie level is too low, <paramref name="assign"/> is false and the cookie
    /// holds no valid entry for the test, the response has started before an assignment could be written, or the cookie already holds
    /// <see cref="MaxEntries"/> other running tests.
    /// </returns>
    public SuiteTestVariant? Resolve(string indexName, bool assign = true, bool readCookie = true)
    {
        var test = tests.GetRunning(indexName);
        var context = httpContextAccessor.HttpContext;
        if (test is null)
        {
            if (assign && readCookie && context is not null)
            {
                DeleteStaleCookie(context);
            }

            return null;
        }

        if (context is null || !readCookie)
        {
            return Excluded(test);
        }

        // An untracked search shows the visitor the variant their tracked searches get, but is never counted and never assigns.
        if (!assign)
        {
            return CookieAllowed(context) && Held(Entries(context), test) is { } held ? held with { Included = false } : Excluded(test);
        }

        // Several searches in one request (widgets, a search and its suggestions) share one resolution, so the cookie is written once per test.
        if (context.Items[ResolvedKey] is not Dictionary<Guid, SuiteTestVariant> resolved)
        {
            context.Items[ResolvedKey] = resolved = [];
        }

        if (!resolved.TryGetValue(test.TestGuid, out var variant))
        {
            resolved[test.TestGuid] = variant = Assign(context, test);
        }

        return variant;
    }

    /// <summary>Reads the visitor's variant from the cookie, or assigns one and rewrites the cookie when the cookie level allows it.</summary>
    /// <param name="context">The current request.</param>
    /// <param name="test">The index's running test.</param>
    /// <returns>The variant; the excluded control when the visitor cannot hold an assignment for this test.</returns>
    private SuiteTestVariant Assign(HttpContext context, TestDefinition test)
    {
        if (!CookieAllowed(context))
        {
            return Excluded(test);
        }

        var entries = Entries(context);
        if (Held(entries, test) is { } held)
        {
            return held;
        }

        // Each test owns only its own entry; entries of tests that stopped, or of variants they no longer have, are dropped on the rewrite.
        var running = tests.GetRunning();
        var kept = entries.Where(entry => entry.TestGuid != test.TestGuid && IsRunning(running, entry)).ToList();

        // An assignment that cannot be stored would change on the next request, so it is not made.
        if (kept.Count >= MaxEntries || context.Response.HasStarted)
        {
            return Excluded(test);
        }

        string key = Pick(test.Variants);
        kept.Add((test.TestGuid, key));
        context.Items[WrittenKey] = kept;

        // A second test assigned in the same request appends a later Set-Cookie holding both entries; the browser keeps the last one.
        context.Response.Cookies.Append(CookieName, string.Join(Separator, kept.Select(entry => $"{entry.TestGuid:N}.{entry.Key}")), new CookieOptions
        {
            Expires = timeProvider.GetUtcNow() + Lifetime,
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/",
        });
        return new(test.TestGuid, key, Included: true) { Changes = test.ChangesOf(key) };
    }

    /// <summary>Picks a variant key at random, each variant as likely as its traffic percent (they add up to 100).</summary>
    /// <param name="variants">The test's variants.</param>
    /// <returns>The picked key.</returns>
    private string Pick(IReadOnlyList<TestVariantDefinition> variants)
    {
        int roll = NextInt(100);
        foreach (var variant in variants)
        {
            roll -= variant.TrafficPercent;
            if (roll < 0)
            {
                return variant.Key;
            }
        }

        return variants[^1].Key;
    }

    /// <summary>Deletes the variant cookie when none of its entries holds a running test's variant, so assignments end with their tests.</summary>
    /// <param name="context">The current request; nothing is deleted once its response has started.</param>
    private void DeleteStaleCookie(HttpContext context)
    {
        if (context.Request.Cookies.ContainsKey(CookieName) && !context.Response.HasStarted)
        {
            var running = tests.GetRunning();
            if (!Entries(context).Any(entry => IsRunning(running, entry)))
            {
                context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });
            }
        }
    }

    /// <summary>Whether an entry's test runs and still has the entry's variant.</summary>
    /// <param name="running">The running tests.</param>
    /// <param name="entry">The cookie entry.</param>
    /// <returns>True when the assignment is current.</returns>
    private static bool IsRunning(IReadOnlyList<TestDefinition> running, (Guid TestGuid, string Key) entry) =>
        running.Any(test => test.TestGuid == entry.TestGuid && test.Variants.Any(variant => variant.Key == entry.Key));

    /// <summary>Whether the visitor's cookie level allows the variant cookie at the configured level.</summary>
    /// <param name="context">The current request.</param>
    /// <returns>False when the level is lower or Kentico's cookie level provider is not registered.</returns>
    private bool CookieAllowed(HttpContext context) =>
        // Below the configured level the cookie is ignored and never written or renewed, so a visitor who withdrew consent is not tracked by an old one.
        context.RequestServices?.GetService<ICurrentCookieLevelProvider>() is { } cookieLevel
        && cookieLevel.GetCurrentCookieLevel() >= options.Value.Tests.CookieLevel;

    /// <summary>The variant of <paramref name="test"/> the visitor's cookie entries hold, included in metrics.</summary>
    /// <param name="entries">The visitor's cookie entries.</param>
    /// <param name="test">The running test.</param>
    /// <returns>Null when there is no entry for the test or its variant key is not one of the test's variants.</returns>
    private static SuiteTestVariant? Held(List<(Guid TestGuid, string Key)> entries, TestDefinition test) =>
        entries.FirstOrDefault(entry => entry.TestGuid == test.TestGuid) is { Key: { } heldKey } && test.Variants.Any(variant => variant.Key == heldKey)
            ? new(test.TestGuid, heldKey, Included: true) { Changes = test.ChangesOf(heldKey) }
            : null;

    /// <summary>The control of a test, excluded from its metrics.</summary>
    /// <param name="test">The running test.</param>
    /// <returns>The excluded control variant.</returns>
    private static SuiteTestVariant Excluded(TestDefinition test) => new(test.TestGuid, TestValidator.Control, Included: false);

    /// <summary>The visitor's cookie entries: those this request already wrote, else the request cookie's.</summary>
    /// <param name="context">The current request.</param>
    /// <returns>The well-formed entries, first entry per test.</returns>
    private static List<(Guid TestGuid, string Key)> Entries(HttpContext context) =>
        context.Items[WrittenKey] as List<(Guid TestGuid, string Key)> ?? Parse(context.Request.Cookies[CookieName]);

    /// <summary>Reads a cookie value of entries <c>&lt;32 hex digits&gt;.&lt;variant key&gt;</c> joined by <c>~</c>.</summary>
    /// <param name="value">The cookie value, or null.</param>
    /// <returns>The well-formed entries, first entry per test; malformed entries are skipped.</returns>
    private static List<(Guid TestGuid, string Key)> Parse(string? value)
    {
        var entries = new List<(Guid TestGuid, string Key)>();
        foreach (string entry in value?.Split(Separator) ?? [])
        {
            int dot = entry.IndexOf('.', StringComparison.Ordinal);
            if (dot > 0
                && Guid.TryParseExact(entry.AsSpan(0, dot), "N", out var guid)
                && TestValidator.VariantKeys.FirstOrDefault(key => entry.AsSpan(dot + 1).SequenceEqual(key)) is { } variantKey
                && !entries.Any(existing => existing.TestGuid == guid))
            {
                entries.Add((guid, variantKey));
            }
        }

        return entries;
    }
}
