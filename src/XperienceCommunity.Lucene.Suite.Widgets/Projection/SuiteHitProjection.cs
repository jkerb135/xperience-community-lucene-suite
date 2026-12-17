using System.Text.Json;

using Kentico.Content.Web.Mvc.Routing;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.ContentTypes;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.Projection;

/// <summary>
/// A projector registered for an index: for one content type, for the types that use a reusable field schema (<see cref="SchemaName"/>), or for
/// the whole index when both are null.
/// </summary>
/// <param name="IndexName">The index.</param>
/// <param name="ContentTypeName">The content type code name, or null for a schema or for every type without a projector of its own.</param>
/// <param name="ProjectorType">The projector, a <see cref="SuiteHitProjector{TDocument, THit}"/>.</param>
internal sealed record SuiteProjectorRegistration(string IndexName, string? ContentTypeName, Type ProjectorType)
{
    /// <summary>The reusable field schema code name, or null for a content type or the whole index.</summary>
    public string? SchemaName { get; init; }

    /// <summary>What the projector is registered for, in words, for messages; also the key that two projectors must not share.</summary>
    public string Scope => ContentTypeName is { } type ? $"content type {type}" : SchemaName is { } schema ? $"reusable field schema {schema}" : "the whole index";

    /// <summary>The document type a projector type projects.</summary>
    /// <param name="projectorType">The projector type.</param>
    /// <returns>Its <c>TDocument</c>.</returns>
    /// <exception cref="ArgumentException">When the type is abstract or does not derive from <see cref="SuiteHitProjector{TDocument, THit}"/>.</exception>
    public static Type DocumentType(Type projectorType)
    {
        for (var type = projectorType; type is not null && !projectorType.IsAbstract; type = type.BaseType)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(SuiteHitProjector<,>))
            {
                return type.GetGenericArguments()[0];
            }
        }

        throw new ArgumentException($"{projectorType.FullName} is not a concrete SuiteHitProjector<TDocument, THit>.", nameof(projectorType));
    }
}

/// <summary>Projects one page of hits for a search endpoint or page; returns null when projection failed.</summary>
internal interface ISuiteHitProjection
{
    /// <summary>
    /// Projects every hit of <paramref name="response"/> with the projector that applies to it, each projector called once with its hits in rank
    /// order, and with <paramref name="serialize"/> serializes the results. A failure is logged (at most once a minute, never with hit data) and gives null.
    /// </summary>
    /// <param name="context">The request; projectors are created from its services.</param>
    /// <param name="response">The search response.</param>
    /// <param name="bound">The bound search, for the filter values.</param>
    /// <param name="isPreview">Whether the request is a Kentico preview; false when the state cannot be read.</param>
    /// <param name="endpointName">The declared search's name, else the endpoint's name, else its route pattern.</param>
    /// <param name="serialize">
    /// Whether each projected object is serialized to a <see cref="JsonElement"/> with the host's JSON settings, inside the failure guard, so data
    /// that cannot be written fails as projection; false keeps the objects.
    /// </param>
    /// <param name="cancellationToken">Canceled when the client aborts.</param>
    /// <returns>One value per hit (a boxed <see cref="JsonElement"/> with <paramref name="serialize"/>; null to leave the hit out), or null when a projector failed.</returns>
    /// <exception cref="OperationCanceledException">When the client aborted the request.</exception>
    Task<IReadOnlyList<object?>?> ProjectAsync(HttpContext context, SuiteSearchResponse response, SuiteBoundSearch bound, bool isPreview, string endpointName,
        bool serialize, CancellationToken cancellationToken);
}

/// <summary>The projection of one endpoint over <typeparamref name="TDocument"/> documents.</summary>
/// <typeparam name="TDocument">The endpoint's document type.</typeparam>
internal sealed class SuiteHitProjection<TDocument> : ISuiteHitProjection
    where TDocument : SuiteDocument, new()
{
    private readonly string indexName;
    private readonly SuiteSearchEndpointOptions options;
    private readonly Type? endpointProjector;
    private readonly Type? indexProjector;
    private readonly Dictionary<string, Type> contentTypeProjectors;
    private readonly Dictionary<string, Type> schemaProjectors;
    private readonly JsonSerializerOptions json;
    private readonly TimeProvider timeProvider;
    private readonly ILogger logger;
    private readonly LogThrottle failures;

    /// <summary>Resolves and checks the projectors of an endpoint when it is mapped.</summary>
    /// <param name="indexName">The endpoint's index.</param>
    /// <param name="pattern">The route pattern or the declared search's name, for messages.</param>
    /// <param name="options">The endpoint's settings: its own projector and the default projection's fields.</param>
    /// <param name="registrations">Every registered projector; those of other indexes are ignored.</param>
    /// <param name="schemas">Resolves the schemas of schema projectors to their content types.</param>
    /// <param name="json">The host's JSON settings, the same the response is written with.</param>
    /// <param name="timeProvider">Times projection and the failure log throttle.</param>
    /// <param name="logger">Receives projector failures and timings.</param>
    /// <exception cref="InvalidOperationException">
    /// When a projector for the index projects another document type; two projectors are registered for the same content type, the same schema or
    /// both for the whole index; no generated class uses a projector's schema; or a content type without a projector of its own uses two schemas
    /// that both have projectors. The message names the projector types, content types and schemas.
    /// </exception>
    public SuiteHitProjection(string indexName, string pattern, SuiteSearchEndpointOptions options, IEnumerable<SuiteProjectorRegistration> registrations,
        ReusableSchemaMap schemas, JsonSerializerOptions json, TimeProvider timeProvider, ILogger logger)
    {
        (this.indexName, this.options, this.json, this.timeProvider, this.logger) = (indexName, options, json, timeProvider, logger);
        failures = new LogThrottle(timeProvider, TimeSpan.FromMinutes(1));
        endpointProjector = options.ProjectorType;

        var errors = new List<string>();
        var mine = registrations.Where(registration => string.Equals(registration.IndexName, indexName, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var type in mine.Select(registration => registration.ProjectorType).Append(endpointProjector).OfType<Type>().Distinct())
        {
            var document = SuiteProjectorRegistration.DocumentType(type);
            if (document != typeof(TDocument))
            {
                errors.Add($"{type.FullName} projects {document.Name} documents, but the endpoint searches {typeof(TDocument).Name} documents.");
            }
        }

        foreach (var group in mine.GroupBy(registration => registration.Scope, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
        {
            errors.Add($"{string.Join(" and ", group.Select(registration => registration.ProjectorType.FullName))} are all registered for {group.Key}; register one.");
        }

        // Each content type that uses a schema with a projector, with those projectors; a duplicate schema is reported above, so it is counted once.
        var ownProjectors = mine.Where(registration => registration.ContentTypeName is not null).Select(registration => registration.ContentTypeName!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bySchema = new Dictionary<string, List<SuiteProjectorRegistration>>(StringComparer.OrdinalIgnoreCase);
        foreach (var registration in mine.Where(registration => registration.SchemaName is not null).DistinctBy(registration => registration.SchemaName, StringComparer.OrdinalIgnoreCase))
        {
            var types = schemas.ContentTypes(registration.SchemaName!);
            if (types.Count == 0)
            {
                errors.Add($"{registration.ProjectorType.FullName}: {ReusableSchemaMap.UnknownSchema(registration.SchemaName!)}");
            }

            foreach (var type in types)
            {
                (bySchema.TryGetValue(type, out var list) ? list : bySchema[type] = []).Add(registration);
            }
        }

        // Registration order must not pick between two schemas: the type needs its own projector.
        foreach (var (type, candidates) in bySchema.Where(pair => pair.Value.Count > 1 && !ownProjectors.Contains(pair.Key)))
        {
            errors.Add($"content type {type} uses the reusable field schemas {string.Join(" and ", candidates.Select(candidate => candidate.SchemaName))}, which have the projectors "
                + $"{string.Join(" and ", candidates.Select(candidate => candidate.ProjectorType.FullName))}; register a projector for {type} itself.");
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Lucene Suite search endpoint {pattern} on index {indexName} has invalid projectors:{Environment.NewLine}- {string.Join($"{Environment.NewLine}- ", errors)}");
        }

        indexProjector = mine.FirstOrDefault(registration => registration.ContentTypeName is null && registration.SchemaName is null)?.ProjectorType;
        contentTypeProjectors = mine.Where(registration => registration.ContentTypeName is not null)
            .ToDictionary(registration => registration.ContentTypeName!, registration => registration.ProjectorType, StringComparer.OrdinalIgnoreCase);

        // A type in two projected schemas has its own projector (checked above), so it is left out here.
        schemaProjectors = bySchema.Where(pair => pair.Value.Count == 1)
            .ToDictionary(pair => pair.Key, pair => pair.Value[0].ProjectorType, StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<object?>?> ProjectAsync(HttpContext context, SuiteSearchResponse response, SuiteBoundSearch bound, bool isPreview, string endpointName,
        bool serialize, CancellationToken cancellationToken)
    {
        long started = timeProvider.GetTimestamp();
        var hits = response.Hits.Bind<TDocument>(logger);
        var results = new object?[hits.Count];
        SuiteProjectionContext? projectionContext = null;

        // GroupBy keeps the groups in order of first appearance and each group's hits in rank order; null is the default projection.
        var groups = Enumerable.Range(0, hits.Count).GroupBy(index => Projector(hits[index].Document.ContentTypeName)).ToList();
        foreach (var group in groups)
        {
            var positions = group.ToList();
            try
            {
                IReadOnlyList<object?> projected;
                if (group.Key is not { } type)
                {
                    projected = [.. positions.Select(index => options.DefaultData(hits[index].Hit, context.Request))];
                }
                else
                {
                    projectionContext ??= new SuiteProjectionContext(indexName, endpointName, Language(context), isPreview, bound.State, context);
                    var projector = (ISuiteHitProjector<TDocument>)ActivatorUtilities.GetServiceOrCreateInstance(context.RequestServices, type);
                    projected = await projector.ProjectAsync([.. positions.Select(index => hits[index])], projectionContext, cancellationToken);
                    if (projected.Count != positions.Count)
                    {
                        throw new InvalidOperationException($"{type.FullName} returned {projected.Count} results for {positions.Count} hits; return one per hit, null to leave a hit out.");
                    }
                }

                // Serialized here, inside the guard, so data that cannot be written fails as projection rather than after the response has started.
                for (int i = 0; i < positions.Count; i++)
                {
                    results[positions[i]] = projected[i] is not { } value ? null : serialize ? JsonSerializer.SerializeToElement(value, value.GetType(), json) : value;
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                if (failures.ShouldLog())
                {
                    // The exception comes from the projector or the serializer, whose message may quote hit data or the search text, so only its
                    // type is logged.
                    logger.LogWithoutText(LogLevel.Error, exception, "Lucene Suite search endpoint {Endpoint} on index {Index}: projector {Projector} failed; it answered with the status unavailable.",
                        endpointName, indexName, group.Key?.FullName ?? "default");
                }

                return null;
            }
        }

        logger.LogDebug("Lucene Suite search endpoint {Endpoint} projected {Hits} hits with {Projectors} projector(s) in {Elapsed} ms; the search took {SearchElapsed} ms.",
            endpointName, hits.Count, groups.Count, timeProvider.GetElapsedTime(started).TotalMilliseconds, response.Elapsed.TotalMilliseconds);
        return results;
    }

    /// <summary>
    /// The projector for a hit: the endpoint's own, else its content type's, else that of a schema its content type uses, else the index's; null
    /// for the default projection.
    /// </summary>
    /// <param name="contentTypeName">The hit's content type, or null.</param>
    /// <returns>The projector type, or null.</returns>
    private Type? Projector(string? contentTypeName) =>
        endpointProjector
        ?? (contentTypeName is null ? null : contentTypeProjectors.GetValueOrDefault(contentTypeName) ?? schemaProjectors.GetValueOrDefault(contentTypeName))
        ?? indexProjector;

    /// <summary>The request's language from Kentico's preferred language; null when it is unavailable, blank or the lookup throws.</summary>
    /// <param name="context">The request.</param>
    /// <returns>The language code name, or null.</returns>
    private static string? Language(HttpContext context)
    {
        try
        {
            return context.RequestServices.GetService<IPreferredLanguageRetriever>()?.Get() is { } name && !string.IsNullOrWhiteSpace(name) ? name : null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }
}
