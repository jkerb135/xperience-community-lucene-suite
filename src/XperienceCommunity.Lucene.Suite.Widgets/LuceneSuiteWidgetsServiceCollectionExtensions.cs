using CMS.ContentEngine;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Searches;
using XperienceCommunity.Lucene.Suite.Widgets.Events;
using XperienceCommunity.Lucene.Suite.Widgets.Localization;
using XperienceCommunity.Lucene.Suite.Widgets.PageBuilder;
using XperienceCommunity.Lucene.Suite.Widgets.Projection;
using XperienceCommunity.Lucene.Suite.Widgets.Search;
using XperienceCommunity.Lucene.Suite.Widgets.Suggestions;

namespace XperienceCommunity.Lucene.Suite.Widgets;

/// <summary>Widgets package settings.</summary>
public sealed class SuiteWidgetsOptions
{
    /// <summary>Click and conversion events accepted per client IP per minute (0–10 000); 0 turns the limit off, for sites that rate-limit upstream.</summary>
    public int EventsPerMinute { get; set; } = 60;

    /// <summary>Results per page (1–100) of every declared search and search endpoint that sets no page size of its own.</summary>
    public int PageSize { get; set; } = 10;

    /// <summary>Whether a declared search or endpoint that does not set it searches when the visitor has entered no text and chosen no filter (browse all).</summary>
    public bool SearchOnEmptyQuery { get; set; }

    /// <summary>Indexes (case-insensitive) the suggest endpoint serves; any other index gets 404. Empty (the default) turns the endpoint off.</summary>
    public string[] SuggestionIndexes { get; set; } = [];

    /// <summary>Suggest requests accepted per client IP per minute (0–10 000), separate from <see cref="EventsPerMinute"/>; 0 turns the limit off. Default 300.</summary>
    public int SuggestionsPerMinute { get; set; } = 300;

    /// <summary>How long browsers and CDNs may cache a suggest response (0–3600 s), so also how long a blocklist change can take to reach a visitor; 0 sends no-store. Default 60.</summary>
    public int SuggestionsMaxAgeSeconds { get; set; } = 60;

    /// <summary>
    /// Searches accepted per client IP per minute (0–10 000), shared by every mapped search endpoint (<c>MapLuceneSuiteSearch</c>) and every page
    /// that runs a declared search (one per request, outside Page Builder edit mode), and separate from <see cref="EventsPerMinute"/> and
    /// <see cref="SuggestionsPerMinute"/>; 0 turns the limit off. Over it, an endpoint answers 429 and a page's search is unavailable. Default 120.
    /// </summary>
    public int SearchesPerMinute { get; set; } = 120;

    /// <summary>
    /// Type-ahead requests (search endpoints mapped with <c>UseTypeAhead</c>) accepted per client IP per minute (0–10 000), shared by every type-ahead
    /// endpoint and separate from <see cref="SearchesPerMinute"/>, so typing never uses up the search page's budget; 0 turns the limit off. Default 600.
    /// </summary>
    public int TypeAheadPerMinute { get; set; } = 600;

    /// <summary>Whether a search box with suggestions references the shipped <c>lucene-suite-suggest.css</c>. Turn off to style the documented class names yourself. Default true.</summary>
    public bool SuggestionStyles { get; set; } = true;

    /// <summary>
    /// Whether the site's layout loads the widgets' scripts and stylesheet. When true, the search components and widgets (search box, hits and
    /// search root) print no <c>&lt;link&gt;</c> or <c>&lt;script&gt;</c> tags, so the layout must contain <c>&lt;lucene-suite-styles /&gt;</c>
    /// (or <c>Html.LuceneSuite().Styles()</c>) in <c>&lt;head&gt;</c> and <c>&lt;lucene-suite-scripts /&gt;</c> (or <c>Html.LuceneSuite().Scripts()</c>)
    /// before <c>&lt;/body&gt;</c>; without them, suggestions, click tracking and the search core stop working. Default false: the first component
    /// of a request that needs an asset references it, so a widget works on any page with no layout change.
    /// </summary>
    public bool AssetsInLayout { get; set; }

    /// <summary>
    /// Whether the shipped sort control submits as soon as the visitor picks an order, when the search core runs, instead of waiting for its Apply
    /// button. Default false: changing the page on a select's change fails WCAG 3.2.2 (On Input) for keyboard users moving through the options, so
    /// turn it on only when that trade-off is accepted. Without JavaScript the Apply button works either way.
    /// </summary>
    public bool SortSubmitsOnChange { get; set; }

    /// <summary>
    /// Whether searches on an index that lists more than one language show only the visitor's language: a page's search and a search endpoint
    /// without <c>lang</c> use Kentico's preferred language of the request, an endpoint request with <c>lang</c> the index language matching
    /// that tag. An index with one language is never scoped. False searches every language. Default true.
    /// </summary>
    public bool ScopeToLanguage { get; set; } = true;
}

/// <summary>Registers the Lucene Suite Widgets services.</summary>
public static class LuceneSuiteWidgetsServiceCollectionExtensions
{
    /// <summary>Adds the services behind <see cref="SuiteEventsEndpoints.MapLuceneSuiteEvents"/>, <see cref="SuiteSuggestEndpoints.MapLuceneSuiteSuggestions"/> and <see cref="SuiteSearchEndpoints.MapLuceneSuiteSearch{TDocument}"/>. Call after AddLuceneSuite. Leaves the host's own rate limiter configuration untouched.</summary>
    /// <exception cref="InvalidOperationException">When AddLuceneSuite has not been called.</exception>
    public static IServiceCollection AddLuceneSuiteWidgets(this IServiceCollection services, Action<SuiteWidgetsOptions>? configure = null)
    {
        if (!services.Any(d => d.ServiceType == typeof(ISearchInteractionLogger)))
        {
            throw new InvalidOperationException("Lucene Suite Widgets needs the Lucene Suite services: call services.AddLuceneSuite() before services.AddLuceneSuiteWidgets().");
        }

        var options = services.AddOptions<SuiteWidgetsOptions>()
            .Validate(o => o.EventsPerMinute is >= 0 and <= 10_000, "LuceneSuite Widgets EventsPerMinute must be between 0 and 10 000.")
            .Validate(o => o.PageSize is >= 1 and <= 100, "LuceneSuite Widgets PageSize must be between 1 and 100.")
            .Validate(o => o.SuggestionIndexes is not null, "LuceneSuite Widgets SuggestionIndexes must not be null.")
            .Validate(o => o.SuggestionsPerMinute is >= 0 and <= 10_000, "LuceneSuite Widgets SuggestionsPerMinute must be between 0 and 10 000.")
            .Validate(o => o.SearchesPerMinute is >= 0 and <= 10_000, "LuceneSuite Widgets SearchesPerMinute must be between 0 and 10 000.")
            .Validate(o => o.TypeAheadPerMinute is >= 0 and <= 10_000, "LuceneSuite Widgets TypeAheadPerMinute must be between 0 and 10 000.")
            .Validate(o => o.SuggestionsMaxAgeSeconds is >= 0 and <= 3600, "LuceneSuite Widgets SuggestionsMaxAgeSeconds must be between 0 and 3600.")
            .ValidateOnStart();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<SuiteEventsRateLimiter>();
        services.TryAddSingleton<SuiteSuggestRateLimiter>();
        services.TryAddSingleton<SuiteSearchRateLimiter>();
        services.TryAddSingleton<SuiteTypeAheadRateLimiter>();
        services.TryAddSingleton<SuiteEventsPath>();
        services.TryAddSingleton<SuiteSuggestPath>();
        services.TryAddSingleton<ISuitePreviewState, KenticoPreviewState>();
        services.TryAddSingleton<ISuiteEditorStrings, KenticoEditorStrings>();
        services.TryAddSingleton<SuitePreviewReader>();
        services.TryAddSingleton<ISuiteContentLanguages, KenticoContentLanguages>();
        // Built on first use by a search, which needs Kentico's index registry anyway; hosts using only the events or suggest endpoints never build it.
        services.TryAddSingleton(provider => new SuiteSearchLanguage(provider.GetRequiredService<ILuceneIndexManager>(), provider.GetRequiredService<ISuiteContentLanguages>(),
            provider.GetRequiredService<IOptions<SuiteWidgetsOptions>>(), provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILogger<SuiteSearchLanguage>>()));

        // Declared searches: built once, on first use or at startup through ValidateOnStart, whichever comes first. Stored searches are read
        // on first use and cached; the Suite core learns the declared names, which stored searches cannot take.
        services.TryAddSingleton<SuiteSearchRegistry>();
        services.TryAddSingleton<SuiteStoredSearches>();
        services.Replace(ServiceDescriptor.Singleton(provider => new SuiteCodeSearchNames(provider.GetServices<SuiteSearchDeclaration>().Select(declaration => declaration.Name))));
        services.TryAddSingleton(provider => new SuiteSearchPages(
            provider.GetRequiredService<SuiteSearchRegistry>(), provider.GetRequiredService<SuiteEventsPath>(), provider.GetRequiredService<SuiteSuggestPath>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<SuiteDeclaredSearches>, SuiteDeclaredSearchesValidation>());
        services.AddOptions<SuiteDeclaredSearches>().ValidateOnStart();
        return AddSuiteStrings(services);
    }

    /// <summary>
    /// Gives the Suite's visitor strings the site's own translations: resources of <typeparamref name="TResource"/> (a marker class of the site,
    /// with <c>.resx</c> files per culture such as <c>SiteStrings.de.resx</c>) override any subset of the keys in
    /// <see cref="LuceneSuiteStringKeys"/>, per key and per culture; keys they lack keep the shipped English. The resources are found by the
    /// host's <see cref="Microsoft.Extensions.Localization.IStringLocalizerFactory"/>, so the host's <c>ResourcesPath</c> applies to them. Call
    /// before or after AddLuceneSuiteWidgets. A site that registers its own <c>IStringLocalizer&lt;LuceneSuiteStrings&gt;</c> needs no call.
    /// </summary>
    /// <typeparam name="TResource">The site's marker class of the resources.</typeparam>
    /// <param name="services">The application's services.</param>
    /// <returns>The same service collection.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="services"/> is null.</exception>
    /// <exception cref="InvalidOperationException">When another resource type was registered already: an application has one.</exception>
    public static IServiceCollection AddLuceneSuiteStrings<TResource>(this IServiceCollection services)
        where TResource : class
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Select(descriptor => descriptor.ImplementationInstance).OfType<SuiteSiteResource>().FirstOrDefault() is { } registered)
        {
            return registered.Type == typeof(TResource)
                ? services
                : throw new InvalidOperationException($"Lucene Suite site strings are registered as {registered.Type.FullName}; AddLuceneSuiteStrings<{typeof(TResource).FullName}>() cannot add a second resource. An application has one.");
        }

        services.AddSingleton(new SuiteSiteResource(typeof(TResource)));
        services.AddLocalization();
        return AddSuiteStrings(services);
    }

    /// <summary>Registers the visitor strings' services once, whichever of AddLuceneSuiteWidgets and AddLuceneSuiteStrings runs first.</summary>
    /// <param name="services">The application's services.</param>
    /// <returns>The same service collection.</returns>
    private static IServiceCollection AddSuiteStrings(IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ISuiteLanguageCultures, KenticoLanguageCultures>();
        services.TryAddSingleton<SuiteCultureReader>();
        // A site's own localizer, registered before or after this, wins.
        services.TryAddSingleton<IStringLocalizer<LuceneSuiteStrings>, SuiteSiteStringLocalizer>();
        services.TryAddSingleton(provider => new LuceneSuiteText(provider, provider.GetRequiredService<IHttpContextAccessor>(),
            provider.GetRequiredService<SuiteCultureReader>(), provider.GetRequiredService<ILogger<LuceneSuiteText>>()));
        return services;
    }

    /// <summary>
    /// Declares a search by name: its definition and settings, shared by every page that renders it (<see cref="SuiteSearchPages"/>) and every
    /// endpoint that maps it (<see cref="SuiteSearchEndpoints.MapLuceneSuiteSearch(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder, string, string)"/>).
    /// Analytics record its searches under <paramref name="name"/> as their source, and projectors receive it as
    /// <see cref="Projection.SuiteProjectionContext.EndpointName"/>. The declaration is checked when the application starts, with the checks
    /// <see cref="SuiteSearchEndpoints.MapLuceneSuiteSearch{TDocument}"/> runs (including that its index has searched fields), whether or not an
    /// endpoint maps it; an invalid one stops startup
    /// with an <see cref="OptionsValidationException"/> naming it. Call after AddLuceneSuiteWidgets.
    /// </summary>
    /// <typeparam name="TDocument">The index's document type.</typeparam>
    /// <param name="services">The application's services.</param>
    /// <param name="name">The search's name: unique ignoring case, at most 100 characters.</param>
    /// <param name="definition">The search: its index and declared filters.</param>
    /// <param name="configure">Sets the search's <see cref="SuiteSearchEndpointOptions"/>; null keeps the defaults. Type-ahead applies to endpoints only.</param>
    /// <returns>The same service collection.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="services"/> or <paramref name="definition"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// When <paramref name="name"/> is blank, longer than 100 characters, or already declared (ignoring case); the message names it.
    /// </exception>
    /// <exception cref="InvalidOperationException">When AddLuceneSuiteWidgets has not been called.</exception>
    public static IServiceCollection AddLuceneSuiteSearch<TDocument>(this IServiceCollection services, string name, SuiteSearchDefinition<TDocument> definition,
        Action<SuiteSearchEndpointOptions>? configure = null)
        where TDocument : SuiteDocument, new()
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(definition);
        CheckNewName(services, name);
        services.AddSingleton(new SuiteSearchDeclaration(name, provider =>
        {
            var search = SuiteSearchEndpoints.Create(provider, name, name, definition, configure);
            return SuiteSearchEndpoints.MissingSearchFields(provider, definition.IndexName) is { } problem ? throw new InvalidOperationException(problem) : search;
        }));
        return services;
    }

    /// <summary>
    /// Declares a federated search: one request that runs the declared searches <paramref name="searchNames"/> with the same query text and
    /// visitor and answers one group per search, in this order. Map it with
    /// <see cref="SuiteSearchEndpoints.MapLuceneSuiteSearch(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder, string, string)"/>, which
    /// describes the response. Each search keeps its own index, rules, filters, access and settings; pages and widgets do not serve a federated
    /// search. When the application starts, a named search that is not declared in code with <see cref="AddLuceneSuiteSearch{TDocument}"/>, or
    /// is invalid, stops startup with an <see cref="OptionsValidationException"/> naming both. Call after AddLuceneSuiteWidgets.
    /// </summary>
    /// <param name="services">The application's services.</param>
    /// <param name="name">The federated search's name: unique among all searches ignoring case, at most 100 characters; recorded as the source of its searches.</param>
    /// <param name="searchNames">At least two declared searches' names, each once (ignoring case).</param>
    /// <returns>The same service collection.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="services"/> or <paramref name="searchNames"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// When <paramref name="name"/> is blank, longer than 100 characters or already declared, or <paramref name="searchNames"/> has fewer than two
    /// names, a blank one or a repeated one; the message names it.
    /// </exception>
    /// <exception cref="InvalidOperationException">When AddLuceneSuiteWidgets has not been called.</exception>
    public static IServiceCollection AddLuceneSuiteFederatedSearch(this IServiceCollection services, string name, params string[] searchNames)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(searchNames);
        if (searchNames.Length < 2 || searchNames.Any(string.IsNullOrWhiteSpace) || searchNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() != searchNames.Length)
        {
            throw new ArgumentException($"Lucene Suite federated search '{name}' needs at least two searches, each named once.", nameof(searchNames));
        }

        CheckNewName(services, name);
        services.AddSingleton(new SuiteFederatedDeclaration(name, [.. searchNames]));
        return services;
    }

    /// <summary>Checks the name of a new search or federated search: its length, the widgets services, and that no other declaration has it.</summary>
    /// <param name="services">The application's services.</param>
    /// <param name="name">The new name, not blank.</param>
    /// <exception cref="ArgumentException">When the name is longer than 100 characters or already declared, ignoring case.</exception>
    /// <exception cref="InvalidOperationException">When AddLuceneSuiteWidgets has not been called.</exception>
    private static void CheckNewName(IServiceCollection services, string name)
    {
        if (name.Length > SearchEventInfo.EndpointMaxLength)
        {
            throw new ArgumentException($"Lucene Suite search name '{name}' is longer than {SearchEventInfo.EndpointMaxLength} characters.", nameof(name));
        }

        if (!services.Any(descriptor => descriptor.ServiceType == typeof(SuiteSearchRegistry)))
        {
            throw new InvalidOperationException("Lucene Suite searches need the widgets services: call services.AddLuceneSuiteWidgets() before services.AddLuceneSuiteSearch().");
        }

        // The name is the analytics source and what MapLuceneSuiteSearch resolves, so two searches must never share it.
        if (services.Any(descriptor => (descriptor.ImplementationInstance as SuiteSearchDeclaration)?.Name is { } other && string.Equals(other, name, StringComparison.OrdinalIgnoreCase)
            || (descriptor.ImplementationInstance as SuiteFederatedDeclaration)?.Name is { } federated && string.Equals(federated, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException($"A Lucene Suite search named '{name}' is already declared; names must be unique, ignoring case.", nameof(name));
        }
    }

    /// <summary>
    /// Registers <typeparamref name="TProjector"/> as the projector of <typeparamref name="TModel"/>'s content type on index
    /// <paramref name="indexName"/>: search endpoints over that index send its data for hits of that type, unless the endpoint has its own
    /// projector (<see cref="SuiteSearchEndpointOptions.UseProjector{TProjector}"/>). The projector is registered as scoped. Mapping an endpoint
    /// over the index fails when the projector's document type is not the endpoint's, or when another projector has the same content type.
    /// </summary>
    /// <typeparam name="TProjector">A <see cref="SuiteHitProjector{TDocument, THit}"/>.</typeparam>
    /// <typeparam name="TModel">The content type's generated model class, for example <c>ProductPage</c>.</typeparam>
    /// <param name="services">The application's services.</param>
    /// <param name="indexName">The index, matched ignoring case.</param>
    /// <returns>The same service collection.</returns>
    /// <exception cref="ArgumentException">
    /// When <paramref name="indexName"/> is blank, <typeparamref name="TProjector"/> is not a concrete projector, or <typeparamref name="TModel"/> has
    /// no content type mapping.
    /// </exception>
    public static IServiceCollection AddLuceneSuiteProjector<TProjector, TModel>(this IServiceCollection services, string indexName)
        where TProjector : class
        where TModel : IContentItemFieldsSource
    {
        string contentType = ModelUtils.GetContentTypeNameFromModel<TModel>();
        if (string.IsNullOrWhiteSpace(contentType))
        {
            throw new ArgumentException($"{typeof(TModel).FullName} has no content type: use a generated model class with [RegisterContentTypeMapping].", nameof(TModel));
        }

        return AddProjector(services, indexName, contentType, typeof(TProjector));
    }

    /// <summary>
    /// Registers <typeparamref name="TProjector"/> as the projector of index <paramref name="indexName"/>: search endpoints over that index send its
    /// data for hits whose content type has no projector of its own and uses no schema with one. The projector is registered as scoped. Mapping an endpoint over the index
    /// fails when the projector's document type is not the endpoint's, or when the index has another index projector.
    /// </summary>
    /// <typeparam name="TProjector">A <see cref="SuiteHitProjector{TDocument, THit}"/>.</typeparam>
    /// <param name="services">The application's services.</param>
    /// <param name="indexName">The index, matched ignoring case.</param>
    /// <returns>The same service collection.</returns>
    /// <exception cref="ArgumentException">When <paramref name="indexName"/> is blank or <typeparamref name="TProjector"/> is not a concrete projector.</exception>
    public static IServiceCollection AddLuceneSuiteIndexProjector<TProjector>(this IServiceCollection services, string indexName)
        where TProjector : class => AddProjector(services, indexName, null, typeof(TProjector));

    /// <summary>
    /// Registers <typeparamref name="TProjector"/> as the projector of reusable field schema <paramref name="schemaName"/> on index
    /// <paramref name="indexName"/>: search endpoints over that index send its data for hits of every content type that uses the schema, unless the
    /// type has its own projector (<see cref="AddLuceneSuiteProjector{TProjector, TModel}"/>) or the endpoint has one. The types come from the
    /// site's generated content type classes and schema interfaces (Kentico's code generator). The projector is registered as scoped. Mapping an
    /// endpoint over the index fails when no generated class uses the schema, another projector has the same schema, a type uses two schemas
    /// with projectors and has no projector of its own, or the projector's document type is not the endpoint's.
    /// </summary>
    /// <typeparam name="TProjector">A <see cref="SuiteHitProjector{TDocument, THit}"/>.</typeparam>
    /// <param name="services">The application's services.</param>
    /// <param name="indexName">The index, matched ignoring case.</param>
    /// <param name="schemaName">The schema's code name, for example <c>IListingCard.REUSABLE_FIELD_SCHEMA_NAME</c>; matched ignoring case.</param>
    /// <returns>The same service collection.</returns>
    /// <exception cref="ArgumentException">
    /// When <paramref name="indexName"/> or <paramref name="schemaName"/> is blank, or <typeparamref name="TProjector"/> is not a concrete projector.
    /// </exception>
    public static IServiceCollection AddLuceneSuiteSchemaProjector<TProjector>(this IServiceCollection services, string indexName, string schemaName)
        where TProjector : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaName);
        return AddProjector(services, indexName, null, typeof(TProjector), schemaName);
    }

    /// <summary>Registers a projector as scoped and records it for the endpoints over its index.</summary>
    /// <param name="services">The application's services.</param>
    /// <param name="indexName">The index.</param>
    /// <param name="contentType">The content type, or null for a schema or the whole index.</param>
    /// <param name="projectorType">The projector type.</param>
    /// <param name="schemaName">The reusable field schema, or null for a content type or the whole index.</param>
    /// <returns>The same service collection.</returns>
    /// <exception cref="ArgumentException">When the index is blank or the type is not a concrete projector.</exception>
    private static IServiceCollection AddProjector(IServiceCollection services, string indexName, string? contentType, Type projectorType, string? schemaName = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(indexName);
        _ = SuiteProjectorRegistration.DocumentType(projectorType);
        services.TryAddScoped(projectorType);
        services.AddSingleton(new SuiteProjectorRegistration(indexName, contentType, projectorType) { SchemaName = schemaName });
        return services;
    }
}
