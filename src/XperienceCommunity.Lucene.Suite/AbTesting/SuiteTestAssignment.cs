using System.Security.Cryptography;

using CMS.Helpers;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.AbTesting;

/// <summary>
/// Resolves the visitor's variant of an index's running A/B test from the variant cookie, assigning a new visitor by the variants' traffic
/// percents. The cookie holds only the test and the variant, and is written only when the visitor's Kentico cookie level reaches
/// <see cref="SuiteTestsOptions.CookieLevel"/>.
/// </summary>
internal sealed class SuiteTestAssignment(
    TestProvider tests,
    IHttpContextAccessor httpContextAccessor,
    IOptions<SuiteSearchOptions> options,
    TimeProvider timeProvider)
{
    /// <summary>Cookie name; one cookie per site, holding <c>&lt;test GUID, 32 hex digits&gt;.&lt;variant key&gt;</c> of one test.</summary>
    internal const string CookieName = "lucenesuite.test";

    /// <summary>How long an assignment lasts unless its test stops first.</summary>
    internal static readonly TimeSpan Lifetime = TimeSpan.FromDays(90);

    /// <summary>Key of the request's resolved variants (test GUID to variant) in <see cref="HttpContext.Items"/>.</summary>
    private static readonly object ResolvedKey = new();

    /// <summary>Returns a uniform number from 0 up to, not including, the argument; cryptographic randomness unless a test replaces it.</summary>
    internal Func<int, int> NextInt { get; init; } = RandomNumberGenerator.GetInt32;

    /// <summary>
    /// Resolves the visitor's variant of the running test of <paramref name="indexName"/>, once per request and test. May append the variant
    /// cookie to the response (a new or replaced assignment), or delete it when it names no running test.
    /// </summary>
    /// <param name="indexName">The searched index.</param>
    /// <returns>
    /// Null when the index has no running test. Otherwise the visitor's variant, included in metrics; or the control, excluded, when there is no
    /// HTTP request, the cookie level is too low, the response has started before an assignment could be written, or the cookie holds
    /// another running test.
    /// </returns>
    public SuiteTestVariant? Resolve(string indexName)
    {
        var test = tests.GetRunning(indexName);
        var context = httpContextAccessor.HttpContext;
        if (test is null)
        {
            if (context is not null)
            {
                DeleteStaleCookie(context);
            }

            return null;
        }

        if (context is null)
        {
            return Excluded(test);
        }

        // Several searches in one request (widgets, a search and its suggestions) share one resolution, so the cookie is written once.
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

    /// <summary>Reads the visitor's variant from the cookie, or assigns and writes one when the cookie level allows it.</summary>
    /// <param name="context">The current request.</param>
    /// <param name="test">The index's running test.</param>
    /// <returns>The variant; the excluded control when the visitor cannot hold an assignment for this test.</returns>
    private SuiteTestVariant Assign(HttpContext context, TestDefinition test)
    {
        // Below the configured level Kentico removes the cookie itself, so a visitor who withdrew consent is not tracked by an old one.
        if (context.RequestServices?.GetService<ICurrentCookieLevelProvider>() is not { } cookieLevel
            || cookieLevel.GetCurrentCookieLevel() < options.Value.Tests.CookieLevel)
        {
            return Excluded(test);
        }

        if (Parse(context.Request.Cookies[CookieName]) is { } held)
        {
            if (held.TestGuid == test.TestGuid && test.Variants.Any(variant => variant.Key == held.Key))
            {
                return new(test.TestGuid, held.Key, Included: true);
            }

            // One cookie holds one test: a visitor already in another index's running test stays there and is left out of this one.
            if (held.TestGuid != test.TestGuid && IsRunningAssignment(held))
            {
                return Excluded(test);
            }
        }

        // An assignment that cannot be stored would change on the next request, so it is not made.
        if (context.Response.HasStarted)
        {
            return Excluded(test);
        }

        string key = Pick(test.Variants);
        context.Response.Cookies.Append(CookieName, $"{test.TestGuid:N}.{key}", new CookieOptions
        {
            Expires = timeProvider.GetUtcNow() + Lifetime,
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/",
        });
        return new(test.TestGuid, key, Included: true);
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

    /// <summary>Deletes the variant cookie when it holds no running test's variant, so a stopped test's assignment ends with the test.</summary>
    /// <param name="context">The current request; nothing is deleted once its response has started.</param>
    private void DeleteStaleCookie(HttpContext context)
    {
        if (context.Request.Cookies.ContainsKey(CookieName) && !context.Response.HasStarted
            && (Parse(context.Request.Cookies[CookieName]) is not { } held || !IsRunningAssignment(held)))
        {
            context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });
        }
    }

    /// <summary>Whether a cookie's test runs and still has the cookie's variant.</summary>
    /// <param name="held">The parsed cookie.</param>
    /// <returns>True when the assignment is current.</returns>
    private bool IsRunningAssignment((Guid TestGuid, string Key) held) =>
        tests.GetRunning().Any(test => test.TestGuid == held.TestGuid && test.Variants.Any(variant => variant.Key == held.Key));

    /// <summary>The control of a test, excluded from its metrics.</summary>
    /// <param name="test">The running test.</param>
    /// <returns>The excluded control variant.</returns>
    private static SuiteTestVariant Excluded(TestDefinition test) => new(test.TestGuid, TestValidator.Control, Included: false);

    /// <summary>Reads a cookie value of the form <c>&lt;32 hex digits&gt;.&lt;variant key&gt;</c>.</summary>
    /// <param name="value">The cookie value, or null.</param>
    /// <returns>The test GUID and a known variant key; null for a missing or malformed value.</returns>
    private static (Guid TestGuid, string Key)? Parse(string? value)
    {
        int dot = value?.IndexOf('.', StringComparison.Ordinal) ?? -1;
        return dot > 0
            && Guid.TryParseExact(value!.AsSpan(0, dot), "N", out var guid)
            && TestValidator.VariantKeys.FirstOrDefault(key => value.AsSpan(dot + 1).SequenceEqual(key)) is { } variantKey
                ? (guid, variantKey)
                : null;
    }
}
