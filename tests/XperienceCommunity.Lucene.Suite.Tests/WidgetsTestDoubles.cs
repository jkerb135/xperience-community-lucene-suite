using System.Globalization;
using System.Resources;

using CMS.Helpers;
using CMS.Websites;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Searches;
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

/// <summary>The contact group check of a save over a fixed set of contact groups.</summary>
/// <param name="existing">The existing contact groups' code names, or null when every name exists.</param>
internal sealed class KnownContactGroups(params string[]? existing) : ContactGroupNames(null!, new CustomerDataPlatformGuard(false))
{
    /// <summary>A check under which every contact group exists.</summary>
    public static KnownContactGroups Every { get; } = new(null);

    /// <inheritdoc/>
    public override IReadOnlySet<string> Missing(IReadOnlyCollection<string> names) =>
        existing is null ? new HashSet<string>() : names.Except(existing, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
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
