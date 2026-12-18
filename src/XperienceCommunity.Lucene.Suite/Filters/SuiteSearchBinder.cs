using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Index;
using Lucene.Net.Search;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.ContentTypes;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Filters;

/// <summary>A bound search: the request to run and the manifest of its declared filters.</summary>
/// <param name="Request">The request, ready for <see cref="ISuiteSearchService.SearchAsync"/>.</param>
/// <param name="Filters">One entry per declared filter, in declaration order.</param>
/// <param name="State">
/// The request values of each filter that took effect, by filter name in declaration order: the values to keep when building links. Filters
/// that were inactive, did not bind, or were left out by the filter limit are absent, and so are request keys that no filter declares. The
/// values are visitor input (at most 20 per filter, none over 256 characters): encode them when writing them into URLs or markup.
/// </param>
public sealed record SuiteBoundSearch(SuiteSearchRequest Request, IReadOnlyList<SuiteFilterManifestEntry> Filters, IReadOnlyDictionary<string, IReadOnlyList<string>> State)
{
    /// <summary>
    /// Names of the active filters whose request values were given but not all taken, in evaluation order: values that did not bind, a contribution
    /// left out by the filter limit, more than 20 values, or a value over 256 characters. The search still binds what it could; the Widgets
    /// package's pages and endpoints refuse a search with a name in this list. Inactive filters never appear here.
    /// </summary>
    public IReadOnlyList<string> Rejected { get; init; } = [];

    /// <summary>The definition the search was bound to, for the options <see cref="ISuiteSearchBinder.Describe"/> adds; null when built outside the binder.</summary>
    internal SuiteSearchDefinition? Definition { get; init; }

    /// <summary>
    /// The <see cref="State"/> pairs with the values of filter <paramref name="name"/> replaced, for <c>QueryString.Create</c>: one pair per
    /// value, keys as declared, filters in declaration order. The values are raw visitor input; <c>QueryString.Create</c> encodes them.
    /// </summary>
    /// <param name="name">A declared filter's name, matched ignoring case; it may be absent from <see cref="State"/>.</param>
    /// <param name="values">The filter's new values; null or empty removes the filter.</param>
    /// <returns>The pairs; <see cref="State"/> itself is not changed.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a declared filter.</exception>
    public IEnumerable<KeyValuePair<string, string?>> StateWith(string name, IEnumerable<string>? values)
    {
        string declared = Declared(name);
        string[] replacement = values?.ToArray() ?? [];
        return Filters.SelectMany(filter => (filter.Name == declared ? replacement : State.TryGetValue(filter.Name, out var current) ? current : [])
            .Select(value => new KeyValuePair<string, string?>(filter.Name, value)));
    }

    /// <summary>
    /// The <see cref="State"/> pairs with <paramref name="value"/> removed from filter <paramref name="name"/> when it is selected (compared
    /// ordinally, as the binder does), otherwise appended after the filter's values; see <see cref="StateWith"/>.
    /// </summary>
    /// <param name="name">A declared filter's name, matched ignoring case.</param>
    /// <param name="value">The value to toggle.</param>
    /// <returns>The pairs; <see cref="State"/> itself is not changed.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a declared filter.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public IEnumerable<KeyValuePair<string, string?>> StateToggled(string name, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        IReadOnlyList<string> current = State.TryGetValue(Declared(name), out var selected) ? selected : [];
        return StateWith(name, current.Contains(value, StringComparer.Ordinal) ? current.Where(v => !string.Equals(v, value, StringComparison.Ordinal)) : current.Append(value));
    }

    /// <summary>The declared name of filter <paramref name="name"/>.</summary>
    /// <param name="name">The name to look up, ignoring case.</param>
    /// <returns>The name as declared.</returns>
    /// <exception cref="ArgumentException">No filter has that name.</exception>
    private string Declared(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Filters.FirstOrDefault(filter => string.Equals(filter.Name, name, StringComparison.OrdinalIgnoreCase))?.Name
            ?? throw new ArgumentException($"\"{name}\" is not a declared filter of this search.", nameof(name));
    }
}

/// <summary>One declared filter as clients see it.</summary>
/// <param name="Name">The filter's URL key.</param>
/// <param name="Identifier">The filter type's registered identifier.</param>
/// <param name="DisplayName">The filter type's registered display name.</param>
/// <param name="Field">The document field it filters, or null.</param>
/// <param name="ContentTypes">The content types it applies to; empty for every type.</param>
/// <param name="Value">The bound value, or null when the request has none or it did not bind.</param>
/// <param name="Data">The filter type's static data (a range's bounds), or null; null while the filter is inactive.</param>
/// <param name="Active">Whether the filter's condition holds; an inactive filter ignored its values and added nothing to the search.</param>
/// <param name="Visible">
/// Whether to show the filter. From <see cref="ISuiteSearchBinder.Bind"/> it equals <paramref name="Active"/>; <see cref="ISuiteSearchBinder.Describe"/>
/// also sets it from the results for active filters scoped to content types.
/// </param>
public sealed record SuiteFilterManifestEntry(string Name, string Identifier, string DisplayName, string? Field, IReadOnlyList<string> ContentTypes, object? Value,
    object? Data, bool Active, bool Visible)
{
    /// <summary>The filter's heading for people, declared with <c>Label</c> on the definition builder; the filter name when none is declared. Plain text.</summary>
    public string Label { get; init; } = Name;

    /// <summary>
    /// The choices to offer (facet values with counts, the sorts, a Boolean filter's single option), set by <see cref="ISuiteSearchBinder.Describe"/>
    /// for active filters whose type offers options. Null from <see cref="ISuiteSearchBinder.Bind"/>, for inactive filters, and for filter types
    /// without options (Range, Term, Custom).
    /// </summary>
    public IReadOnlyList<SuiteFilterOption>? Options { get; init; }
}

/// <summary>Binds raw request values to a <see cref="SuiteSearchDefinition"/>.</summary>
public interface ISuiteSearchBinder
{
    /// <summary>
    /// Builds a search request from raw values in the query-string shape. Each declared filter reads the values under its name; other keys
    /// are ignored. A filter whose values do not bind, or whose type throws, adds nothing and is logged (name and identifier only, never the
    /// values, at most once per filter every 5 minutes); the search still runs. Such filters, and filters whose values were cut to the limits,
    /// are listed in <see cref="SuiteBoundSearch.Rejected"/>.
    /// </summary>
    /// <param name="definition">The definition.</param>
    /// <param name="values">Raw values, for example <c>HttpRequest.Query</c>; keys match filter names case-insensitively.</param>
    /// <param name="baseRequest">Query text, paging and any filters of the site's own; its index is replaced by the definition's.</param>
    /// <returns>The request and the manifest.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="definition"/> or <paramref name="values"/> is null.</exception>
    /// <exception cref="InvalidOperationException">When the definition is invalid; the same message, listing every problem, on every call.</exception>
    SuiteBoundSearch Bind(SuiteSearchDefinition definition, IEnumerable<KeyValuePair<string, StringValues>> values, SuiteSearchRequest? baseRequest = null);

    /// <summary>
    /// Returns the manifest of <paramref name="bound"/> with <see cref="SuiteFilterManifestEntry.Options"/> set for active filters from the filter
    /// types (an exception leaves the entry without options), and <see cref="SuiteFilterManifestEntry.Visible"/> set from the search's results. A filter
    /// scoped to content types is visible when it has a value (so a visitor can always clear it), or when its types are in the results: in the
    /// visitor's own content type selection when the request selects some, otherwise in the <c>ContentTypeName</c> facet counts. Without that
    /// facet (the index writer's <c>IncludeContentTypeFacet</c>), or when its list may be cut short, scoped filters are visible; the missing facet
    /// is logged once per index. Unscoped active filters are always visible; inactive filters never are.
    /// </summary>
    /// <param name="bound">The bound search.</param>
    /// <param name="response">The response to <paramref name="bound"/>'s request.</param>
    /// <returns>The manifest, in declaration order.</returns>
    /// <exception cref="ArgumentNullException">When an argument is null.</exception>
    IReadOnlyList<SuiteFilterManifestEntry> Describe(SuiteBoundSearch bound, SuiteSearchResponse response);
}

/// <summary>Registered filter types, read once from the discoverable assemblies' <see cref="RegisterSearchFilterAttribute"/>s.</summary>
internal sealed class SearchFilterRegistry
{
    private readonly Dictionary<Type, RegisterSearchFilterAttribute> byType = [];

    /// <summary>Reads the registrations of <paramref name="assemblies"/>.</summary>
    /// <param name="assemblies">The assemblies to scan.</param>
    /// <exception cref="InvalidOperationException">When identifiers repeat or a registered type is not a filter type; lists every problem.</exception>
    public SearchFilterRegistry(IEnumerable<Assembly> assemblies)
    {
        var errors = new List<string>();
        var identifiers = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        foreach (var attribute in assemblies.Distinct().SelectMany(assembly => assembly.GetCustomAttributes<RegisterSearchFilterAttribute>()))
        {
            if (!typeof(SearchFilterType).IsAssignableFrom(attribute.Type) || attribute.Type.IsAbstract)
            {
                errors.Add($"{attribute.Identifier}: {attribute.Type.FullName} is not a concrete SearchFilterType<TValue, TProperties>.");
            }
            else if (string.IsNullOrWhiteSpace(attribute.Identifier))
            {
                errors.Add($"{attribute.Type.FullName}: the identifier is empty.");
            }
            else if (identifiers.TryGetValue(attribute.Identifier, out var other))
            {
                errors.Add($"{attribute.Identifier}: registered for both {other.FullName} and {attribute.Type.FullName}.");
            }
            else if (!byType.TryAdd(attribute.Type, attribute))
            {
                errors.Add($"{attribute.Type.FullName}: registered twice.");
            }
            else
            {
                identifiers[attribute.Identifier] = attribute.Type;
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Search filter registrations are not valid:{Environment.NewLine}- {string.Join($"{Environment.NewLine}- ", errors)}");
        }
    }

    /// <summary>The registered filter types.</summary>
    public IReadOnlyCollection<RegisterSearchFilterAttribute> Registrations => byType.Values;

    /// <summary>Finds the registration of <paramref name="type"/>.</summary>
    /// <param name="type">The filter type.</param>
    /// <returns>The registration, or null when the type is not registered.</returns>
    public RegisterSearchFilterAttribute? Find(Type type) => byType.GetValueOrDefault(type);
}

/// <summary>The default <see cref="ISuiteSearchBinder"/>.</summary>
/// <param name="registry">The registered filter types.</param>
/// <param name="services">Creates filter types with their dependencies.</param>
/// <param name="indexSettings">Supplies each index's facet value limit, to tell a cut-short content type facet from a complete one.</param>
/// <param name="schemas">Resolves the reusable field schemas of ForSchema groups to their content types.</param>
/// <param name="timeProvider">Times the throttle of the fail-open warnings.</param>
/// <param name="logger">Receives fail-open warnings.</param>
internal sealed class SuiteSearchBinder(SearchFilterRegistry registry, IServiceProvider services, IndexSettingsProvider indexSettings, ReusableSchemaMap schemas,
    TimeProvider timeProvider, ILogger<SuiteSearchBinder> logger)
    : ISuiteSearchBinder
{
    /// <summary>Most raw values one filter reads; the page search's facet-value limit.</summary>
    internal const int MaxValues = 20;

    /// <summary>Longest raw value passed to a filter type; longer ones are dropped.</summary>
    internal const int MaxValueLength = 256;

    private readonly ConcurrentDictionary<Type, SearchFilterType> instances = new();
    private readonly ConditionalWeakTable<SuiteSearchDefinition, DefinitionCheck> validated = [];
    private readonly ConcurrentDictionary<string, bool> warnedNoContentTypeFacet = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How often each filter's fail-open warning is written at most.</summary>
    private static readonly TimeSpan WarningInterval = TimeSpan.FromMinutes(5);

    // One throttle per filter name and warning: request values are visitor input, so a public endpoint must not write a log entry per request.
    // The keys come from declared filter names, never from the request, so the dictionary stays small.
    private readonly ConcurrentDictionary<(string Filter, bool OverLimit), LogThrottle> warnings = new();

    /// <inheritdoc />
    public SuiteBoundSearch Bind(SuiteSearchDefinition definition, IEnumerable<KeyValuePair<string, StringValues>> values, SuiteSearchRequest? baseRequest = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(values);
        var check = validated.GetValue(definition, Validate);
        if (check.Error is { } error)
        {
            throw new InvalidOperationException(error);
        }

        var raw = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in values)
        {
            if (!raw.TryGetValue(key, out var list))
            {
                raw[key] = list = [];
            }

            list.AddRange(value.OfType<string>());
        }

        var request = (baseRequest ?? new SuiteSearchRequest { IndexName = definition.IndexName }) with { IndexName = definition.IndexName };
        var filters = new List<SuiteFilter>(request.Filters);
        var facets = request.Facets.ToDictionary(pair => pair.Key, pair => pair.Value.ToList());
        var sort = request.Sort;
        var queries = request.FilterQuery is { } baseQuery ? new List<Query> { baseQuery } : [];
        var entries = new Dictionary<SearchFilterDeclaration, SuiteFilterManifestEntry>();

        // The request values of each filter that took effect; conditions read them, and State reports them.
        var applied = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var rejected = new List<string>();

        // Dependency order: a filter named by a condition is applied before the filters that depend on it.
        foreach (var declaration in check.Order)
        {
            var registration = registry.Find(declaration.FilterType)!;
            var type = Instance(declaration.FilterType);
            if (declaration.Condition is { } condition && !condition.Evaluate(name => applied.GetValueOrDefault(name)))
            {
                // Inactive is expected, not a failure: nothing is bound or logged.
                entries[declaration] = new SuiteFilterManifestEntry(declaration.Name, registration.Identifier, registration.DisplayName, declaration.Field?.Name,
                    declaration.ContentTypes, Value: null, Data: null, Active: false, Visible: false)
                { Label = declaration.Label };
                continue;
            }

            object? bound = null;
            if (raw.TryGetValue(declaration.Name, out var given) && given.Count > 0)
            {
                // Raw values are untrusted: cap their number and length before any filter type sees them.
                var capped = given.Where(value => value.Length <= MaxValueLength).Take(MaxValues).ToList();
                if (capped.Count == 0 || !TryBind(type, declaration, capped, out bound, out var contribution))
                {
                    if (ShouldWarn(declaration.Name, overLimit: false))
                    {
                        logger.LogWarning("Lucene Suite filter {Filter} ({Identifier}) did not bind the request's values; it was left out of the search.",
                            declaration.Name, registration.Identifier);
                    }

                    bound = null;
                    rejected.Add(declaration.Name);
                }
                else if (declaration.ContentTypes.Count == 0 && filters.Count + contribution!.Filters.Count > SearchExecutor.MaxFilters)
                {
                    if (ShouldWarn(declaration.Name, overLimit: true))
                    {
                        logger.LogWarning("Lucene Suite filter {Filter} ({Identifier}) was left out: the request would exceed {Max} filters.",
                            declaration.Name, registration.Identifier, SearchExecutor.MaxFilters);
                    }

                    bound = null;
                    rejected.Add(declaration.Name);
                }
                else
                {
                    Merge(declaration.ContentTypes.Count == 0 ? contribution! : PassThrough(contribution!, declaration.ContentTypes), filters, facets, queries, ref sort);
                    applied[declaration.Name] = capped;

                    // The values within the caps stay bound; the name tells the caller that some were dropped. The Widgets pages and endpoints then refuse the search.
                    if (capped.Count != given.Count)
                    {
                        rejected.Add(declaration.Name);
                    }
                }
            }

            entries[declaration] = new SuiteFilterManifestEntry(declaration.Name, registration.Identifier, registration.DisplayName, declaration.Field?.Name,
                declaration.ContentTypes, bound, Data(type, declaration), Active: true, Visible: true)
            { Label = declaration.Label };
        }

        var state = new OrderedDictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var declaration in definition.Filters.Where(declaration => applied.ContainsKey(declaration.Name)))
        {
            state.Add(declaration.Name, applied[declaration.Name]);
        }

        return new SuiteBoundSearch(request with
        {
            Filters = filters,
            Facets = facets.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)pair.Value),
            Sort = sort,
            FilterQuery = Combine(queries),
        }, [.. definition.Filters.Select(declaration => entries[declaration])], state)
        {
            Rejected = rejected,
            Definition = definition,
        };
    }

    /// <inheritdoc />
    public IReadOnlyList<SuiteFilterManifestEntry> Describe(SuiteBoundSearch bound, SuiteSearchResponse response)
    {
        ArgumentNullException.ThrowIfNull(bound);
        ArgumentNullException.ThrowIfNull(response);
        var index = bound.Request.IndexName;
        var selected = bound.Request.Facets.GetValueOrDefault(BaseDocumentProperties.CONTENT_TYPE_NAME) is { Count: > 0 } selection
            ? selection.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;
        var facet = response.Facets.FirstOrDefault(candidate => candidate.Dimension == BaseDocumentProperties.CONTENT_TYPE_NAME);
        var counted = facet?.Values.Where(value => value.Count > 0).Select(value => value.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The response lists at most the index's facet value limit and no total, so a type missing from a full list may just be cut off.
        var complete = facet is not null && facet.Values.Count < indexSettings.GetOrDefaults(index).FacetValuesPerDimension;
        bool scoped = bound.Filters.Any(entry => entry.ContentTypes.Count > 0);
        if (scoped && selected is null && facet is null && response.TotalHits > 0 && warnedNoContentTypeFacet.TryAdd(index, true))
        {
            logger.LogWarning("Lucene Suite index {Index} has no ContentTypeName facet, so filters scoped to content types are always shown. "
                + "Set IncludeContentTypeFacet on the index's SuiteDocumentWriter to show them only when their types are in the results.", index);
        }

        return [.. bound.Filters.Select(entry => entry with
        {
            Visible = entry.Active && (entry.ContentTypes.Count == 0 || entry.Value is not null || (selected, counted) switch
            {
                // The visitor's own selection: drill sideways counts the unselected types too, so the counts would not reflect it.
                ({ } chosen, _) => entry.ContentTypes.Any(chosen.Contains),
                (null, { } present) => entry.ContentTypes.Any(present.Contains) || !complete,

                // No facet: a search without results has none of the scope's types; otherwise the types cannot be told apart.
                _ => response.TotalHits > 0,
            }),
            Options = entry.Active ? Options(bound.Definition, entry, response) : null,
        })];
    }

    /// <summary>
    /// Checks a definition once: its declaration problems, schemas no generated class uses, unregistered filter types, each filter type's own
    /// checks, and the conditions (names that are not declared, and dependency loops). Sets the content types of ForSchema declarations from the
    /// schema map, and orders the filters so that a filter named by a condition comes before its dependents.
    /// </summary>
    /// <param name="definition">The definition.</param>
    /// <returns>An error listing every problem (null when valid), and the evaluation order.</returns>
    private DefinitionCheck Validate(SuiteSearchDefinition definition)
    {
        var errors = new List<string>(definition.Errors);

        // A blank schema is already a declaration error. Types are resolved before the filter types' checks, which may read them.
        foreach (var group in definition.Filters.Where(declaration => !string.IsNullOrWhiteSpace(declaration.Schema))
            .GroupBy(declaration => declaration.Schema!, StringComparer.OrdinalIgnoreCase))
        {
            var types = schemas.ContentTypes(group.Key);
            if (types.Count == 0)
            {
                errors.Add($"ForSchema({group.Key}): {ReusableSchemaMap.UnknownSchema(group.Key)}");
            }

            foreach (var declaration in group)
            {
                declaration.ContentTypes = types;
            }
        }

        foreach (var declaration in definition.Filters)
        {
            if (registry.Find(declaration.FilterType) is null)
            {
                errors.Add($"{declaration.Name}: {declaration.FilterType.Name} is not registered with [assembly: RegisterSearchFilter].");
                continue;
            }

            var found = new List<string>();
            try
            {
                Instance(declaration.FilterType).ValidateDeclaration(declaration, found);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                found.Add($"its check failed: {exception.Message}");
            }

            errors.AddRange(found.Select(problem => $"{declaration.Name}: {problem}"));
        }

        var order = Order(definition, errors);
        return new DefinitionCheck(errors.Count == 0
            ? null
            : $"Search definition for index {definition.IndexName} ({definition.DocumentType.Name}) is not valid:{Environment.NewLine}- {string.Join($"{Environment.NewLine}- ", errors)}",
            order);
    }

    /// <summary>
    /// Orders the filters by their conditions with a depth-first search from each declaration in declaration order, so that the order and the
    /// messages are the same on every run. Filters without conditions keep declaration order.
    /// </summary>
    /// <param name="definition">The definition.</param>
    /// <param name="errors">Receives undeclared names and dependency loops.</param>
    /// <returns>The filters in evaluation order.</returns>
    private static List<SearchFilterDeclaration> Order(SuiteSearchDefinition definition, List<string> errors)
    {
        var byName = definition.Filters.GroupBy(declaration => declaration.Name).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var depends = new Dictionary<SearchFilterDeclaration, List<SearchFilterDeclaration>>();
        foreach (var declaration in definition.Filters)
        {
            var targets = new List<SearchFilterDeclaration>();
            foreach (var name in declaration.Condition?.Names.Distinct(StringComparer.Ordinal) ?? [])
            {
                if (byName.TryGetValue(name, out var target))
                {
                    targets.Add(target);
                }
                else
                {
                    errors.Add($"{declaration.Name}: its condition names {name}, which is not declared.");
                }
            }

            depends[declaration] = targets;
        }

        var order = new List<SearchFilterDeclaration>();
        var done = new HashSet<SearchFilterDeclaration>();
        var path = new List<SearchFilterDeclaration>();
        foreach (var declaration in definition.Filters)
        {
            Visit(declaration);
        }

        return order;

        // Post-order: a filter is added after everything it depends on; a filter met again on the current path closes a loop.
        void Visit(SearchFilterDeclaration declaration)
        {
            if (done.Contains(declaration))
            {
                return;
            }

            if (path.IndexOf(declaration) is var start and >= 0)
            {
                errors.Add($"{declaration.Name}: the conditions depend on each other in a loop: {string.Join(" -> ", path.Skip(start).Append(declaration).Select(item => item.Name))}.");
                return;
            }

            path.Add(declaration);
            foreach (var target in depends[declaration])
            {
                Visit(target);
            }

            path.RemoveAt(path.Count - 1);
            done.Add(declaration);
            order.Add(declaration);
        }
    }
    /// <summary>Binds one filter; an exception from the filter type counts as not bound.</summary>
    private static bool TryBind(SearchFilterType type, SearchFilterDeclaration declaration, IReadOnlyList<string> raw, out object? value, out SearchFilterContribution? contribution)
    {
        try
        {
            return type.BindDeclaration(declaration, raw, out value, out contribution) && contribution is not null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            value = null;
            contribution = null;
            return false;
        }
    }

    /// <summary>The filter type's manifest data; null when it throws.</summary>
    private static object? Data(SearchFilterType type, SearchFilterDeclaration declaration)
    {
        try
        {
            return type.DataFor(declaration);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>The filter type's options for an active entry; null when the definition is unknown, the type offers none, or it throws.</summary>
    /// <param name="definition">The bound definition, or null.</param>
    /// <param name="entry">The manifest entry, with its bound value.</param>
    /// <param name="response">The search's response.</param>
    /// <returns>The options, or null.</returns>
    private IReadOnlyList<SuiteFilterOption>? Options(SuiteSearchDefinition? definition, SuiteFilterManifestEntry entry, SuiteSearchResponse response)
    {
        if (definition?.Filters.FirstOrDefault(declaration => declaration.Name == entry.Name) is not { } declaration)
        {
            return null;
        }

        try
        {
            return Instance(declaration.FilterType).OptionsFor(declaration, entry.Value, response);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>Adds a contribution to the request parts: filters appended, facet values merged, the last sort wins, queries collected.</summary>
    private static void Merge(SearchFilterContribution contribution, List<SuiteFilter> filters, Dictionary<string, List<string>> facets, List<Query> queries, ref Sort? sort)
    {
        filters.AddRange(contribution.Filters);
        foreach (var (dimension, selected) in contribution.Facets)
        {
            if (!facets.TryGetValue(dimension, out var list))
            {
                facets[dimension] = list = [];
            }

            list.AddRange(selected.Where(value => !list.Contains(value)));
        }

        sort = contribution.Sort ?? sort;
        if (contribution.Query is { } query)
        {
            queries.Add(query);
        }
    }

    /// <summary>
    /// Turns a scoped contribution's typed filters and query into one query that documents of other content types pass unfiltered:
    /// (not of the types) OR (of the types AND the filters). Facet selections and the sort are kept as they are.
    /// </summary>
    /// <param name="contribution">The filter type's contribution.</param>
    /// <param name="contentTypes">The declaration's content types.</param>
    /// <returns>The contribution with no typed filters and the pass-through query.</returns>
    private static SearchFilterContribution PassThrough(SearchFilterContribution contribution, IReadOnlyList<string> contentTypes)
    {
        var parts = contribution.Filters.Select(filter => filter.ToQuery()).ToList();
        if (contribution.Query is { } own)
        {
            parts.Add(own);
        }

        if (parts.Count == 0)
        {
            return contribution;
        }

        var types = new BooleanQuery();
        foreach (var contentType in contentTypes)
        {
            types.Add(new TermQuery(new Term(BaseDocumentProperties.CONTENT_TYPE_NAME, contentType)), Occur.SHOULD);
        }

        var scoped = new BooleanQuery { { types, Occur.MUST } };
        foreach (var part in parts)
        {
            scoped.Add(part, Occur.MUST);
        }

        var others = new BooleanQuery { { new MatchAllDocsQuery(), Occur.MUST }, { types, Occur.MUST_NOT } };
        return contribution with { Filters = [], Query = new BooleanQuery { { scoped, Occur.SHOULD }, { others, Occur.SHOULD } } };
    }

    /// <summary>ANDs the collected filter queries; null when there are none.</summary>
    private static Query? Combine(List<Query> queries)
    {
        if (queries.Count <= 1)
        {
            return queries.FirstOrDefault();
        }

        var combined = new BooleanQuery();
        foreach (var query in queries)
        {
            combined.Add(query, Occur.MUST);
        }

        return combined;
    }

    /// <summary>The result of checking a definition.</summary>
    /// <param name="Error">Every problem in one message, or null when the definition is valid.</param>
    /// <param name="Order">The filters in evaluation order: a filter named by a condition before the filters that depend on it.</param>
    private sealed record DefinitionCheck(string? Error, IReadOnlyList<SearchFilterDeclaration> Order);

    /// <summary>Whether a fail-open warning for filter <paramref name="filter"/> may be written now: once per filter and warning per <see cref="WarningInterval"/>.</summary>
    /// <param name="filter">The declared filter name.</param>
    /// <param name="overLimit">True for the filter-limit warning, false for the did-not-bind warning.</param>
    /// <returns>True when the warning should be logged.</returns>
    private bool ShouldWarn(string filter, bool overLimit) =>
        warnings.GetOrAdd((filter, overLimit), _ => new LogThrottle(timeProvider, WarningInterval)).ShouldLog();

    /// <summary>The shared instance of a filter type, created once with its dependencies.</summary>
    private SearchFilterType Instance(Type type) =>
        instances.GetOrAdd(type, key => (SearchFilterType)ActivatorUtilities.CreateInstance(services, key));
}
