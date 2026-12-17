using CMS.DataEngine;
using CMS.Helpers;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Searches;

namespace XperienceCommunity.Lucene.Suite.Widgets.Search;

/// <summary>One stored search row as the registry reads it.</summary>
/// <param name="Id">The row's ID; the lowest wins among names that differ only in case.</param>
/// <param name="Name">The search name.</param>
/// <param name="IndexName">The searched index.</param>
/// <param name="Definition">The stored JSON.</param>
internal sealed record SuiteStoredSearchRow(int Id, string Name, string IndexName, string Definition);

/// <summary>
/// The searches stored in the admin that can be served, built into endpoints. One site-wide snapshot is cached and dropped whenever a stored
/// search changes on any web-farm node; each load replaces the whole snapshot, so a request never sees half of one. The strategy search services a
/// snapshot creates are disposed once it is replaced (or the application stops) and no request still uses it.
/// </summary>
/// <param name="services">The application's root services, which build the endpoints.</param>
/// <param name="rows">The stored searches.</param>
/// <param name="cache">Kentico's cache.</param>
/// <param name="catalogs">The document catalog of each index.</param>
/// <param name="code">The names declared in code, which win over stored searches of the same name.</param>
/// <param name="timeProvider">The clock, for throttling read failures.</param>
/// <param name="logger">Receives one entry per problem per load: the search name, the index, the JSON paths or the search service type, never values or JSON.</param>
internal class SuiteStoredSearches(
    IServiceProvider services,
    IInfoProvider<SearchDefinitionInfo> rows,
    IProgressiveCache cache,
    SuiteDocumentCatalogs catalogs,
    SuiteCodeSearchNames code,
    TimeProvider timeProvider,
    ILogger<SuiteStoredSearches> logger) : IDisposable
{
    /// <summary>How long a snapshot is kept when nothing changes.</summary>
    private const int CacheMinutes = 60;

    private readonly LogThrottle failures = new(timeProvider, TimeSpan.FromMinutes(1));

    /// <summary>The last snapshot loaded, which the cache serves until a load replaces it.</summary>
    private Snapshot? latest;

    /// <summary>
    /// The servable stored searches by name, ignoring case: none shadowed by a code search, duplicated by a lower ID or skipped for a problem.
    /// Empty, with a throttled warning, when the stored searches cannot be read (for example before the table is installed). For names only:
    /// a search that runs is taken with <see cref="Rent"/>.
    /// </summary>
    public IReadOnlyDictionary<string, SuiteSearchEndpoint> Current => Load().Endpoints;

    /// <summary>
    /// The servable stored search <paramref name="name"/> for the rest of a request: the snapshot it comes from keeps its search services
    /// undisposed until the response completes, even when a newer snapshot replaces it meanwhile.
    /// </summary>
    /// <param name="context">The request, whose completion releases the snapshot.</param>
    /// <param name="name">The name, matched ignoring case.</param>
    /// <returns>The search; null when no servable stored search has that name.</returns>
    /// <exception cref="InvalidOperationException">When the snapshot keeps being replaced while it is taken.</exception>
    public SuiteSearchEndpoint? Rent(HttpContext context, string name)
    {
        // A snapshot replaced and released between the load and the entry cannot be used; the next load returns its successor.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var snapshot = Load();
            if (!snapshot.TryEnter())
            {
                continue;
            }

            if (snapshot.Endpoints.TryGetValue(name, out var endpoint))
            {
                context.Response.RegisterForDispose(snapshot);
                return endpoint;
            }

            snapshot.Dispose();
            return null;
        }

        throw new InvalidOperationException("Lucene Suite stored searches were replaced while being read; try again.");
    }

    /// <summary>Releases the current snapshot, so its search services are disposed once no request uses them; for the container at shutdown.</summary>
    public void Dispose()
    {
        Interlocked.Exchange(ref latest, null)?.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The cached snapshot, loading it when the cache has none.</summary>
    /// <returns>The snapshot; an empty one, with a throttled warning, when the stored searches cannot be read.</returns>
    private Snapshot Load()
    {
        try
        {
            return cache.Load(
                settings =>
                {
                    if (settings.Cached)
                    {
                        settings.CacheDependency = CacheHelper.GetCacheDependency($"{SearchDefinitionInfo.OBJECT_TYPE}|all");
                    }

                    return Build();
                },
                new CacheSettings(CacheMinutes, "lucenesuite", "storedsearches"));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (failures.ShouldLog())
            {
                logger.LogWarning(exception, "Lucene Suite could not read the searches stored in the admin; only searches declared in code are served.");
            }

            return new Snapshot([], [], logger);
        }
    }

    /// <summary>Reads every stored search, lowest ID first.</summary>
    /// <returns>The rows.</returns>
    /// <remarks>Queries the database.</remarks>
    protected virtual IEnumerable<SuiteStoredSearchRow> ReadRows() =>
        rows.Get()
            .Columns(nameof(SearchDefinitionInfo.SearchDefinitionID), nameof(SearchDefinitionInfo.SearchName), nameof(SearchDefinitionInfo.IndexName), nameof(SearchDefinitionInfo.Definition))
            .OrderBy(nameof(SearchDefinitionInfo.SearchDefinitionID))
            .GetEnumerableTypedResult()
            .Select(row => new SuiteStoredSearchRow(row.SearchDefinitionID, row.SearchName, row.IndexName, row.Definition))
            .ToList();

    /// <summary>
    /// Builds the snapshot, logging each search left out or served without some of its rows, and releases the one it replaces. A failed build
    /// disposes the search services it already created.
    /// </summary>
    /// <returns>The servable searches by name, ignoring case, with the search services they own.</returns>
    private Snapshot Build()
    {
        var servable = new Dictionary<string, SuiteSearchEndpoint>(StringComparer.OrdinalIgnoreCase);
        var created = new List<SearchCaptureService>();
        try
        {
            BuildRows(servable, created);
        }
        catch
        {
            DisposeAll(created, logger);
            throw;
        }

        var snapshot = new Snapshot(servable, created, logger);
        Interlocked.Exchange(ref latest, snapshot)?.Dispose();
        return snapshot;
    }

    /// <summary>Builds every stored search that can be served into <paramref name="servable"/>.</summary>
    /// <param name="servable">Receives the searches by name.</param>
    /// <param name="created">Receives each strategy search service created, so it can be disposed with the snapshot.</param>
    private void BuildRows(Dictionary<string, SuiteSearchEndpoint> servable, List<SearchCaptureService> created)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in ReadRows().OrderBy(row => row.Id))
        {
            // A name outside the rule (possible through CI/CD) is never logged as is; the ID stands in for it.
            if (!SuiteSearchNameCheck.IsValid(row.Name))
            {
                logger.LogWarning("Lucene Suite stored search {SearchId} is not served: its name breaks the naming rule (path name).", row.Id);
                continue;
            }

            if (code.Names.Contains(row.Name))
            {
                logger.LogWarning("Lucene Suite stored search {SearchName} on index {IndexName} is shadowed by a search declared in code with the same name; the code search is served.", row.Name, row.IndexName);
                continue;
            }

            if (!seen.Add(row.Name))
            {
                logger.LogWarning("Lucene Suite stored search {SearchName} on index {IndexName} has the name of a stored search with a lower ID, which is the one served.", row.Name, row.IndexName);
                continue;
            }

            if (Build(row, created) is { } endpoint)
            {
                servable[row.Name] = endpoint;
            }
        }
    }

    /// <summary>Builds one stored search, or logs why it is not served.</summary>
    /// <param name="row">The row.</param>
    /// <param name="created">Receives the strategy search service it creates; a skipped search disposes its own.</param>
    /// <returns>The endpoint; null when the search is skipped.</returns>
    private SuiteSearchEndpoint? Build(SuiteStoredSearchRow row, List<SearchCaptureService> created)
    {
        if (catalogs.ForIndex(row.IndexName) is not { } catalog)
        {
            Skip(row, "indexName");
            return null;
        }

        var read = StoredSearch.Read(row.Definition);
        if (read.Model is not { } model)
        {
            Skip(row, Paths(read.Errors));
            return null;
        }

        var check = StoredSearch.Check(model, catalog);
        if (!check.Servable)
        {
            Skip(row, Paths(check.Errors));
            return null;
        }

        if (check.Errors.Count > 0)
        {
            logger.LogWarning(
                "Lucene Suite stored search {SearchName} on index {IndexName} is served without the filters or sort options with problems at: {Paths}.",
                row.Name,
                row.IndexName,
                Paths(check.Errors));
        }

        // The strategy's own search service (an access filter, say) applies to its stored searches; one that cannot be created stops only this search.
        SearchCaptureService? search = null;
        if (catalogs.SearchServiceType(row.IndexName) is { } serviceType)
        {
            try
            {
                search = SearchCaptureService.Create(services, serviceType);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Lucene Suite stored search {SearchName} on index {IndexName} is not served: its search service {ServiceType} could not be created.",
                    row.Name, row.IndexName, serviceType.FullName);
                return null;
            }

            created.Add(search);
        }

        try
        {
            var definition = StoredSearch.Definition(row.IndexName, catalog, check);
            return catalog.Invoke(new EndpointFactory(services, row.Name, definition, model, search));
        }
        catch (InvalidOperationException)
        {
            // The filter types' own checks, which the stored check mirrors; the message may quote stored text, so only the path is logged.
            Skip(row, "definition");
            if (search is not null)
            {
                created.Remove(search);
                DisposeAll([search], logger);
            }

            return null;
        }
    }

    /// <summary>Disposes strategy search services, logging each one whose disposal throws and carrying on with the rest.</summary>
    /// <param name="services">The services.</param>
    /// <param name="logger">Receives the failures.</param>
    private static void DisposeAll(IEnumerable<SearchCaptureService> services, ILogger logger)
    {
        foreach (var service in services)
        {
            try
            {
                service.DisposeInner();
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Lucene Suite could not dispose the search service of a stored search.");
            }
        }
    }

    /// <summary>Logs a skipped search.</summary>
    /// <param name="row">The row.</param>
    /// <param name="paths">Where its problems are.</param>
    private void Skip(SuiteStoredSearchRow row, string paths) =>
        logger.LogWarning("Lucene Suite stored search {SearchName} on index {IndexName} is not served: problems at {Paths}.", row.Name, row.IndexName, paths);

    /// <summary>The distinct paths of some problems, for a log entry.</summary>
    /// <param name="errors">The problems.</param>
    /// <returns>The paths, comma-separated.</returns>
    private static string Paths(IEnumerable<RuleError> errors) => string.Join(", ", errors.Select(error => error.Path).Distinct());

    /// <summary>
    /// One load's searches and the search services it created. It is in use once for being the latest load and once per request that rented a
    /// search from it; the services are disposed when the last use ends.
    /// </summary>
    /// <param name="endpoints">The servable searches by name.</param>
    /// <param name="services">The strategy search services the searches own.</param>
    /// <param name="logger">Receives disposal failures.</param>
    private sealed class Snapshot(Dictionary<string, SuiteSearchEndpoint> endpoints, List<SearchCaptureService> services, ILogger logger) : IDisposable
    {
        private int uses = 1;

        /// <summary>The servable searches by name, ignoring case.</summary>
        public IReadOnlyDictionary<string, SuiteSearchEndpoint> Endpoints => endpoints;

        /// <summary>Starts one more use, unless every use has ended and the services are already disposed.</summary>
        /// <returns>Whether the use started.</returns>
        public bool TryEnter()
        {
            int current = Volatile.Read(ref uses);
            while (current > 0)
            {
                int seen = Interlocked.CompareExchange(ref uses, current + 1, current);
                if (seen == current)
                {
                    return true;
                }

                current = seen;
            }

            return false;
        }

        /// <summary>Ends one use; the last disposes the search services.</summary>
        public void Dispose()
        {
            if (Interlocked.Decrement(ref uses) == 0)
            {
                DisposeAll(services, logger);
            }
        }
    }

    /// <summary>Wraps a stored search's definition in an endpoint, with its stored settings, analytics recording it under its name.</summary>
    /// <param name="services">The application's root services.</param>
    /// <param name="name">The search name.</param>
    /// <param name="definition">The definition, over the catalog's document type.</param>
    /// <param name="model">The stored settings.</param>
    /// <param name="search">The index strategy's search service, already created; null for the site-wide service.</param>
    private sealed class EndpointFactory(IServiceProvider services, string name, SuiteSearchDefinition definition, StoredSearchModel model, ISuiteSearchService? search)
        : ISuiteDocumentFunc<SuiteSearchEndpoint>
    {
        /// <inheritdoc />
        public SuiteSearchEndpoint Invoke<TDocument>()
            where TDocument : SuiteDocument, new() =>
            SuiteSearchEndpoints.Create(services, name, name, (SuiteSearchDefinition<TDocument>)definition, search: search, configure: options =>
            {
                options.PageSize = model.PageSize;
                options.Track = model.Track;
                var hits = model.Hits ?? new();
                options.TitleField = hits.Title!;
                options.UrlField = hits.Url!;
                options.SummaryField = string.IsNullOrEmpty(hits.Summary) ? null : hits.Summary;
                foreach (var row in model.ShowOnly ?? [])
                {
                    options.ShowOnly(row!.Field, [.. row.Values]);
                }
            });
    }
}
