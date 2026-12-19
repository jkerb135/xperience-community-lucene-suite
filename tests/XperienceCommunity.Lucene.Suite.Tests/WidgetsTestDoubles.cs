using System.Globalization;
using System.Resources;

using CMS.Helpers;
using CMS.Websites;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Facet;
using Lucene.Net.Search;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Searches;
using XperienceCommunity.Lucene.Suite.Segments;
using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;
using XperienceCommunity.Lucene.Suite.Widgets.Resources;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>
/// The contact group reader over its real preview, filtering, caching and failure path; the contact and the Kentico query are stubbed (null groups =
/// lookup failure).
/// </summary>
/// <param name="contactId">The current contact's id, or null for no contact.</param>
/// <param name="groups">The contact's group names, or null to fail the lookup.</param>
/// <param name="http">The current request, for the preview state; null is outside a request.</param>
/// <param name="logger">Receives lookup failures; null discards them.</param>
internal sealed class StubGroups(int? contactId, IEnumerable<string>? groups, IHttpContextAccessor? http = null, ILogger<ContactGroupReader>? logger = null)
    : ContactGroupReader(null!, http ?? new HttpContextAccessor(), null!, null!, new PassThroughCache(), new CustomerDataPlatformGuard(false), TimeProvider.System,
        logger ?? NullLogger<ContactGroupReader>.Instance)
{
    /// <inheritdoc/>
    protected override int? CurrentContactId() => contactId;

    /// <inheritdoc/>
    protected override IEnumerable<string> LoadGroups(int contactId) => groups ?? throw new InvalidOperationException("db down");
}

/// <summary>The member role reader over its real signed-in, preview, caching and failure path; the Kentico query is stubbed (null roles = lookup failure).</summary>
/// <param name="roles">The member's role names, or null to fail the lookup.</param>
/// <param name="context">The current request, with its signed-in user and preview state; null is outside a request.</param>
/// <param name="logger">Receives lookup failures; null discards them.</param>
/// <param name="isMember">Whether a Kentico member has the signed-in user's name.</param>
internal sealed class StubMember(IEnumerable<string>? roles, HttpContext? context, ILogger<MemberRoleReader>? logger = null, bool isMember = true)
    : MemberRoleReader(new FixedHttpContext(context), null!, null!, null!, new PassThroughCache(), TimeProvider.System,
        logger ?? NullLogger<MemberRoleReader>.Instance)
{
    /// <inheritdoc/>
    protected override IEnumerable<string> LoadRoles(string memberName) => roles ?? throw new InvalidOperationException("db down");

    /// <inheritdoc/>
    protected override bool IsMember(string memberName) => roles is null ? throw new InvalidOperationException("db down") : isMember;
}

/// <summary>Report segments over fixed conditions, matched like the real ones; no database.</summary>
/// <param name="segments">Each segment's ID and conditions JSON; none by default.</param>
/// <param name="services">Resolves the rule types, the custom conditions' scope and the visitor readers; null is an empty container.</param>
/// <param name="budget">The custom conditions' budget; null is the default.</param>
/// <param name="logger">Receives the warnings.</param>
internal sealed class StubSegments(
    (int Id, string Conditions)[]? segments = null,
    IServiceProvider? services = null,
    TimeSpan? budget = null,
    ILogger<SegmentEvaluator>? logger = null)
    : SegmentEvaluator(
        null!,
        new PassThroughCache(),
        services ?? new ServiceCollection().BuildServiceProvider(),
        Microsoft.Extensions.Options.Options.Create(new SuiteAnalyticsOptions { SegmentBudget = budget ?? new SuiteAnalyticsOptions().SegmentBudget }),
        TimeProvider.System,
        logger ?? NullLogger<SegmentEvaluator>.Instance)
{
    /// <summary>No segments.</summary>
    public static StubSegments None { get; } = new();

    /// <summary>How many times the segments were read.</summary>
    public int Reads { get; private set; }

    /// <inheritdoc/>
    protected override IReadOnlyList<RuleDefinition> Enabled()
    {
        Reads++;
        return [.. (segments ?? []).Select(segment => Parse(segment.Id, segment.Conditions)).OfType<RuleDefinition>()];
    }
}

/// <summary>An accessor of one fixed request, which unlike <see cref="HttpContextAccessor"/> does not share its request with other accessors.</summary>
/// <param name="context">The request; null is outside a request.</param>
internal sealed class FixedHttpContext(HttpContext? context) : IHttpContextAccessor
{
    /// <inheritdoc/>
    public HttpContext? HttpContext { get => context; set => throw new NotSupportedException(); }
}

/// <summary>The contact group and member role check of a save over fixed sets of names.</summary>
/// <param name="contactGroups">The existing contact groups' code names, or null when every name exists.</param>
/// <param name="memberRoles">The existing member roles' code names, or null when every name exists.</param>
internal sealed class KnownNames(string[]? contactGroups = null, string[]? memberRoles = null) : RuleNames(null!, null!, new CustomerDataPlatformGuard(false))
{
    /// <summary>A check under which every contact group and member role exists.</summary>
    public static KnownNames Every { get; } = new();

    /// <inheritdoc/>
    public override IReadOnlySet<string> MissingContactGroups(IReadOnlyCollection<string> names) => Except(names, contactGroups);

    /// <inheritdoc/>
    public override IReadOnlySet<string> MissingMemberRoles(IReadOnlyCollection<string> names) => Except(names, memberRoles);

    /// <summary>The names not among <paramref name="existing"/>; none when it is null.</summary>
    private static HashSet<string> Except(IReadOnlyCollection<string> names, string[]? existing) =>
        existing is null ? [] : names.Except(existing, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
}

/// <summary>A Kentico cache that caches nothing: every load runs its loader.</summary>
internal sealed class PassThroughCache : IProgressiveCache
{
    public TData Load<TData>(Func<CacheSettings, TData> loadDataFunc, CacheSettings settings)
    {
        settings.Cached = false;
        return loadDataFunc(settings);
    }

    public Task<TData> LoadAsync<TData>(Func<CacheSettings, Task<TData>> loadDataFuncAsync, CacheSettings settings) => loadDataFuncAsync(settings);

    public Task<TData> LoadAsync<TData>(Func<CacheSettings, CancellationToken, Task<TData>> loadDataFuncAsync, CacheSettings settings, CancellationToken cancellationToken) =>
        loadDataFuncAsync(settings, cancellationToken);
}

/// <summary>A Kentico cache that keeps each first load until <see cref="Touch"/>, as a cache dependency would.</summary>
internal sealed class KeepingCache : IProgressiveCache
{
    private readonly Dictionary<string, object?> loaded = [];

    /// <summary>Drops every kept load, as a touched dependency does.</summary>
    public void Touch() => loaded.Clear();

    public TData Load<TData>(Func<CacheSettings, TData> loadDataFunc, CacheSettings settings)
    {
        settings.Cached = false;
        string key = string.Join('|', settings.CacheItemNameParts.Cast<object>());
        if (!loaded.TryGetValue(key, out var data))
        {
            loaded[key] = data = loadDataFunc(settings);
        }

        return (TData)data!;
    }

    public Task<TData> LoadAsync<TData>(Func<CacheSettings, Task<TData>> loadDataFuncAsync, CacheSettings settings) => throw new NotSupportedException();

    public Task<TData> LoadAsync<TData>(Func<CacheSettings, CancellationToken, Task<TData>> loadDataFuncAsync, CacheSettings settings, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

/// <summary>Stored searches over the real snapshot, building and logging path; only the database read is replaced by <paramref name="rows"/>.</summary>
/// <param name="services">The host's root services.</param>
/// <param name="rows">Returns the stored rows on each read; may throw to fail the read.</param>
/// <param name="cache">The cache; null caches nothing.</param>
/// <param name="logger">Receives the snapshot's log entries; null discards them.</param>
internal sealed class FixedStoredSearches(IServiceProvider services, Func<IEnumerable<SuiteStoredSearchRow>> rows, IProgressiveCache? cache = null, ILogger<SuiteStoredSearches>? logger = null)
    : SuiteStoredSearches(services, null!, cache ?? new PassThroughCache(), services.GetRequiredService<SuiteDocumentCatalogs>(), services.GetRequiredService<SuiteCodeSearchNames>(),
        TimeProvider.System, logger ?? NullLogger<SuiteStoredSearches>.Instance)
{
    /// <summary>How many times the rows were read.</summary>
    public int Reads { get; private set; }

    /// <inheritdoc/>
    protected override IEnumerable<SuiteStoredSearchRow> ReadRows()
    {
        Reads++;
        return rows();
    }
}

/// <summary>Resolves the one known results page; any other page throws like a deleted page.</summary>
internal sealed class OnePageUrl : IWebPageUrlRetriever
{
    /// <summary>The page that resolves, to <c>/search-results</c>.</summary>
    public static readonly Guid Page = Guid.Parse("5a5a5a5a-1111-4222-8333-944444444444");

    public Task<WebPageUrl> Retrieve(Guid webPageItemGuid, string languageName, bool forPreview = false, CancellationToken cancellationToken = default) =>
        webPageItemGuid == Page ? Task.FromResult(new WebPageUrl("~/search-results", "http://localhost/search-results")) : throw new InvalidOperationException("page not found");

    public Task<WebPageUrl> Retrieve(IWebPageFieldsSource webPageFieldsSource, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<WebPageUrl> Retrieve(IWebPageFieldsSource webPageFieldsSource, string languageName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<WebPageUrl> Retrieve(string webPageUrlPath, string webPageTreePath, int websiteChannelId, string languageName, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<WebPageUrl> Retrieve(int webPageItemId, string languageName, bool forPreview = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<IDictionary<Guid, WebPageUrl>> Retrieve(IReadOnlyCollection<Guid> webPageItemGuids, string websiteChannelName, string languageName, bool forPreview = false, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<WebPageUrl> Retrieve(string webPageTreePath, string websiteChannelName, string languageName, bool forPreview = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

/// <summary>The widgets' editor strings in English, read from their registered resource file as Kentico's fallback would.</summary>
internal sealed class EnglishEditorStrings : ISuiteEditorStrings
{
    private static readonly ResourceManager Strings = new(typeof(LuceneSuiteWidgetResources));

    public string Get(Microsoft.AspNetCore.Http.HttpContext context, string key) => Strings.GetString(key, CultureInfo.InvariantCulture) ?? key;
}

/// <summary>A preview state that cannot be read, as outside a Kentico request.</summary>
internal sealed class UnreadablePreview : ISuitePreviewState
{
    public SuitePreview Get(Microsoft.AspNetCore.Http.HttpContext context) => throw new InvalidOperationException("no Kentico context");
}

/// <summary>Resolves the named indexes only, each built with its indexing strategy type and the tests' analyzer, as Kentico Lucene does.</summary>
/// <param name="languages">The languages every index lists; null for none.</param>
/// <param name="indexes">Each index's name and strategy type.</param>
internal sealed class NamedIndexes(IEnumerable<string>? languages, params (string Name, Type Strategy)[] indexes) : ILuceneIndexManager
{
    private readonly Dictionary<string, LuceneIndex> byName = indexes.ToDictionary(
        index => index.Name, index => TestIndexes.Named(index.Name, index.Strategy, SuiteDocumentWriterTests.Analyzer, languages), StringComparer.OrdinalIgnoreCase);

    /// <summary>Resolves the named indexes, which list no languages.</summary>
    /// <param name="indexes">Each index's name and strategy type.</param>
    public NamedIndexes(params (string Name, Type Strategy)[] indexes)
        : this(null, indexes)
    {
    }

    public LuceneIndex? GetIndex(string indexName) => byName.GetValueOrDefault(indexName);

    public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

    public IEnumerable<LuceneIndex> GetAllIndices() => byName.Values;

    public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

    public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
}

/// <summary>Lends each index its own in-memory searcher.</summary>
/// <param name="searchers">The searcher of each index, by index name.</param>
internal sealed class PerIndexSearch(IReadOnlyDictionary<string, IndexSearcher> searchers) : ILuceneSearchService
{
    public TResult UseSearcher<TResult>(LuceneIndex index, Func<IndexSearcher, TResult> useIndexSearcher) => useIndexSearcher(searchers[index.IndexName]);

    public TResult UseSearcherWithFacets<TResult>(LuceneIndex index, Query query, int n, Func<IndexSearcher, MultiFacets, TResult> useIndexSearcher) =>
        throw new NotSupportedException();

    public TResult UseSearcherWithDrillSideways<TResult>(LuceneIndex index, Func<IndexSearcher, DrillSideways, TResult> useIndexSearcher) =>
        throw new NotSupportedException();
}
