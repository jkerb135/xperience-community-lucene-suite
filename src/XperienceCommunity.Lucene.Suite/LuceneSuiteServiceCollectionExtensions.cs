using CMS.ContentEngine.Internal;
using CMS.DataEngine;
using CMS.Websites;

using Kentico.Web.Mvc;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Ai;
using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Analytics.Reports;
using XperienceCommunity.Lucene.Suite.Analytics.Reports.Insights;
using XperienceCommunity.Lucene.Suite.Analytics.Rollup;
using XperienceCommunity.Lucene.Suite.Chat;
using XperienceCommunity.Lucene.Suite.ContentTypes;
using XperienceCommunity.Lucene.Suite.Documents;
using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Ranking;
using XperienceCommunity.Lucene.Suite.Relevance;
using XperienceCommunity.Lucene.Suite.Semantic;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Searches;
using XperienceCommunity.Lucene.Suite.Segments;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite;

/// <summary>Registers the Lucene Suite services.</summary>
public static class LuceneSuiteServiceCollectionExtensions
{
    /// <summary>
    /// Makes <typeparamref name="TService"/> the Suite's search: every <see cref="ISuiteSearchService"/> search, analytics capture, the query
    /// tester and rule previews run through it. Call before or after AddLuceneSuite.
    /// </summary>
    /// <typeparam name="TService">A subclass of <see cref="SuiteSearchService"/>, registered as a singleton.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns><paramref name="services"/>.</returns>
    public static IServiceCollection AddLuceneSuiteSearchService<TService>(this IServiceCollection services)
        where TService : SuiteSearchService
    {
        services.RemoveAll<SuiteSearchService>();
        services.AddSingleton<SuiteSearchService, TService>();
        return services;
    }

    /// <summary>
    /// Declares that every index built with <typeparamref name="TStrategy"/> holds <typeparamref name="TDocument"/> documents, including indexes
    /// created later in Kentico's Lucene app, so searches set up in the admin know each field's kind and the filters it allows. Call before or
    /// after AddLuceneSuite.
    /// </summary>
    /// <typeparam name="TStrategy">The Kentico indexing strategy.</typeparam>
    /// <typeparam name="TDocument">The document type the strategy writes.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Sets the registration's <see cref="SuiteStrategyDocumentOptions"/>, such as the search service of searches created in the admin; null keeps the defaults.</param>
    /// <returns><paramref name="services"/>.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="services"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// When a document is already registered for <typeparamref name="TStrategy"/> (the message names the strategy), or <paramref name="configure"/>
    /// gives an abstract search service (the message names it).
    /// </exception>
    /// <exception cref="InvalidOperationException">When <typeparamref name="TDocument"/> is not a valid Suite document; the message lists every problem.</exception>
    public static IServiceCollection AddLuceneSuiteStrategyDocument<TStrategy, TDocument>(this IServiceCollection services, Action<SuiteStrategyDocumentOptions>? configure = null)
        where TStrategy : ILuceneIndexingStrategy
        where TDocument : SuiteDocument, new()
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(descriptor => descriptor.ImplementationInstance is SuiteStrategyDocument other && other.Strategy == typeof(TStrategy)))
        {
            throw new ArgumentException($"A Lucene Suite document is already registered for indexing strategy {typeof(TStrategy).FullName}; register one document type per strategy.");
        }

        var options = new SuiteStrategyDocumentOptions();
        configure?.Invoke(options);

        // Building the catalog runs the document type's own checks, so an invalid type fails here rather than in the admin.
        services.AddSingleton(new SuiteStrategyDocument(typeof(TStrategy), SuiteDocumentCatalog<TDocument>.Instance, options.SearchServiceType));
        return services;
    }

    /// <summary>Adds suite search, search event capture, <see cref="ISearchInteractionLogger"/>, <see cref="ISearchEventRecorder"/>, <see cref="ISuiteSuggestions"/>, <see cref="ISuiteRuleService"/>, <see cref="SuiteAssetText"/>, <see cref="SuiteAiFunctions"/> and the daily rollup and retention job; options bind from configuration section "LuceneSuite", then <paramref name="configure"/>, and are validated on start. Call after AddKenticoLucene.</summary>
    public static IServiceCollection AddLuceneSuite(this IServiceCollection services, Action<SuiteSearchOptions>? configure = null)
    {
        // A host's own ISearchQueryFactory registered before this call wins; it then controls the searched fields itself.
        services.TryAddSingleton<ISearchQueryFactory>(provider => new DefaultSearchQueryFactory(
            provider.GetRequiredService<IOptions<SuiteSearchOptions>>(), provider.GetRequiredService<IndexSettingsProvider>()));
        // A subclass registered by AddLuceneSuiteSearchService, before or after this call, replaces the default service.
        services.TryAddSingleton<SuiteSearchService>();
        services.TryAddSingleton(provider => new SuiteSearchServiceDependencies(
            provider.GetRequiredService<ILuceneIndexManager>(),
            provider.GetRequiredService<ILuceneSearchService>(),
            provider,
            provider.GetRequiredService<ISearchQueryFactory>(),
            provider.GetRequiredService<IndexSettingsProvider>(),
            provider.GetRequiredService<RuleProvider>(),
            provider.GetRequiredService<SynonymProvider>(),
            provider.GetRequiredService<StopwordProvider>(),
            provider.GetRequiredService<SuggestionSource>(),
            provider.GetRequiredService<IHttpContextAccessor>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<SuiteSearchService>>()));
        services.TryAddSingleton<RuleProvider>();
        services.TryAddSingleton<SynonymProvider>();
        services.TryAddSingleton<StopwordProvider>();
        services.TryAddSingleton<IndexSettingsProvider>();
        services.TryAddSingleton<TestProvider>();
        services.TryAddSingleton<IndexFieldCatalog>();
        services.TryAddSingleton<SuiteDocumentCatalogs>();
        // Searches stored in the admin: the names code declares (filled by the widgets package) and the editor's name check.
        services.TryAddSingleton(SuiteCodeSearchNames.None);
        services.TryAddSingleton<SuiteSearchNameCheck>();
        // Search reads the candidates through the concrete source, so a host's own ISuiteSuggestions does not change Did you mean on search responses.
        services.TryAddSingleton<SuggestionSource>();
        services.TryAddSingleton<ISuiteSuggestions>(provider => provider.GetRequiredService<SuggestionSource>());
        services.TryAddSingleton<SuiteItemLookup>();
        services.TryAddSingleton<StaleRoleTokenGuard>();
        services.TryAddSingleton<SuiteFieldValues>();
        // Kentico's asset field and path services locate a file the way its own asset handler does; extractors (such as AddLuceneSuitePdf's) read it.
        services.TryAddSingleton(provider => new SuiteAssetText(
            provider.GetRequiredService<IContentItemAssetFieldsProvider>(),
            provider.GetRequiredService<IContentItemAssetPathProvider>(),
            provider.GetServices<ISuiteAssetTextExtractor>(),
            provider.GetRequiredService<IOptions<SuiteSearchOptions>>(),
            provider.GetRequiredService<ILogger<SuiteAssetText>>()));
        // Filter types registered with [assembly: RegisterSearchFilter] in Kentico's discoverable assemblies, plus the Suite's own.
        services.TryAddSingleton(_ => new SearchFilterRegistry(
            CMS.Core.AssemblyDiscoveryHelper.GetAssemblies(discoverableOnly: true).Append(typeof(SearchFilterRegistry).Assembly)));
        // Access filters registered with [assembly: RegisterAccessFilter]; searches, suggestions and everything that leaves the site ask them.
        services.TryAddSingleton(provider => new SiteAccessFilters(
            SiteAccessFilters.ReferencingAssemblies(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<ILuceneIndexManager>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<SiteAccessFilters>>()));
        services.TryAddSingleton<WebsiteChannelIds>();
        // What indexing strategies give their document writers; the generator is optional and keeps the lifetime the site registered it with.
        services.TryAddTransient(provider => new SuiteDocumentEmbeddings(
            provider.GetService<IEmbeddingGenerator<string, Embedding<float>>>(),
            provider.GetRequiredService<IOptions<SuiteSearchOptions>>().Value.Semantic,
            provider.GetRequiredService<SiteAccessFilters>));
        // Rule conditions and actions registered with [assembly: RegisterRuleCondition<T>] or RegisterRuleAction<T>, plus the Suite's own.
        services.TryAddSingleton(_ => new RuleTypeRegistry(
            CMS.Core.AssemblyDiscoveryHelper.GetAssemblies(discoverableOnly: true).Append(typeof(RuleTypeRegistry).Assembly)));
        // Ranking methods registered with [assembly: RegisterRankingMethod<T>], plus the Suite's standard ranking.
        services.TryAddSingleton(_ => new RankingMethodRegistry(
            CMS.Core.AssemblyDiscoveryHelper.GetAssemblies(discoverableOnly: true).Append(typeof(RankingMethodRegistry).Assembly)));
        services.TryAddSingleton<ISuiteRuleService, SuiteRuleService>();
        services.TryAddSingleton<ContactGroupReader>();
        services.TryAddSingleton<RuleNames>();
        services.TryAddSingleton<MemberRoleReader>();
        services.TryAddSingleton<SegmentEvaluator>();
        // Content type to reusable field schema, from the generated classes; scanned on the first ForSchema bind or schema projector.
        services.TryAddSingleton<ReusableSchemaMap>();
        services.TryAddSingleton<ISuiteSearchBinder, SuiteSearchBinder>();
        services.TryAddSingleton<SuiteFilterVocabularyBuilder>();
        services.TryAddSingleton<NaturalLanguageFilters>();
        services.TryAddSingleton<AiReviewService>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpContextAccessor();
        services.TryAddSingleton<SearchSessionCookie>();
        services.TryAddSingleton<SuiteTestAssignment>();
        services.TryAddSingleton<IndexRebuildSignal>();
        services.TryAddSingleton<TestResultsReader>();
        services.TryAddSingleton<ISuiteTestAdmin, SuiteTestAdmin>();
        services.TryAddSingleton<SearchEventQueue>();
        services.TryAddSingleton<SearchStepLedger>();
        services.TryAddSingleton<AnalyticsRequestFilter>();
        services.TryAddSingleton(CustomerDataPlatformGuard.Create);
        services.TryAddSingleton(ReadOnlyModeGuard.Create);
        services.TryAddSingleton(SearchActivityLogger.Create);
        services.TryAddSingleton<ISearchInteractionLogger, SearchInteractionLogger>();
        // Built-in capture uses the concrete recorder, so a replaced ISearchEventRecorder never changes it.
        services.TryAddSingleton<SearchEventRecorder>();
        services.TryAddSingleton<ISearchEventRecorder>(provider => provider.GetRequiredService<SearchEventRecorder>());
        services.TryAddSingleton<AnalyticsModuleInstaller>();
        services.TryAddSingleton<ISuiteSearchService>(provider => ActivatorUtilities.CreateInstance<SearchCaptureService>(
            provider, provider.GetRequiredService<SuiteSearchService>()));
        services.AddHostedService<SearchEventWriter>();
        services.TryAddSingleton<DailyRollupStore>();
        services.TryAddSingleton<AnalyticsRetention>();
        services.TryAddSingleton<SearchReportService>();
        services.TryAddSingleton<ISuiteSearchMetrics, SuiteSearchMetrics>();
        services.TryAddSingleton<SearchInsightService>();
        services.TryAddSingleton(provider => new SuiteRelevance(
            provider.GetRequiredService<SuiteSearchService>(),
            provider.GetRequiredService<IInfoProvider<RelevanceGradeInfo>>(),
            provider.GetRequiredService<ILuceneIndexManager>(),
            provider.GetRequiredService<IndexSettingsProvider>(),
            provider.GetRequiredService<RankingMethodRegistry>()));
        services.TryAddSingleton(provider => new SuiteAiFunctions(
            provider.GetRequiredService<ILuceneIndexManager>(),
            provider.GetRequiredService<SearchReportService>(),
            provider.GetRequiredService<SearchInsightService>(),
            provider.GetRequiredService<SuiteItemLookup>(),
            provider.GetRequiredService<IndexSettingsProvider>(),
            provider.GetRequiredService<ISuiteRuleService>(),
            provider.GetRequiredService<IInfoProvider<SynonymInfo>>(),
            provider.GetRequiredService<IInfoProvider<StopwordSetInfo>>(),
            provider.GetRequiredService<IInfoProvider<SegmentInfo>>(),
            provider.GetRequiredService<SynonymProvider>(),
            provider.GetRequiredService<StopwordProvider>(),
            provider.GetRequiredService<RuleProvider>(),
            provider.GetRequiredService<RuleTypeRegistry>(),
            provider.GetRequiredService<SuiteRelevance>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddHostedService<AnalyticsRollupJob>();
        services.Configure<CookieLevelOptions>(cookies =>
            cookies.CookieConfigurations[SearchSessionCookie.Name] = new CookieLevel(CookieLevelConstants.VISITOR));
        // The variant cookie is registered at its configurable level (LuceneSuite:Tests:CookieLevel); below it the Suite ignores the cookie and never writes or renews it.
        services.AddOptions<CookieLevelOptions>().Configure<IOptions<SuiteSearchOptions>>((cookies, suite) =>
            cookies.CookieConfigurations[SuiteTestAssignment.CookieName] = new CookieLevel(suite.Value.Tests.CookieLevel));
        // Bound by hand rather than BindConfiguration so a container without IConfiguration still works.
        var options = services.AddOptions<SuiteSearchOptions>()
            .Configure<IServiceProvider>((o, provider) => provider.GetService<IConfiguration>()?.GetSection(SuiteSearchOptions.SectionName).Bind(o))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<SuiteSearchOptions>, SuiteSearchOptionsValidator>());
        if (configure is not null)
        {
            options.Configure(configure);
        }

        return services;
    }
}
