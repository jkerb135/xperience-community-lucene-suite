using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Synonyms;

namespace XperienceCommunity.Lucene.Suite.Search;

/// <summary>
/// The services <see cref="SuiteSearchService"/> needs, registered by AddLuceneSuite. A subclass takes it in its constructor and passes it to
/// the base constructor, so new Suite dependencies never change the subclass.
/// </summary>
public sealed class SuiteSearchServiceDependencies
{
    /// <summary>Collects the Suite's search dependencies.</summary>
    internal SuiteSearchServiceDependencies(
        ILuceneIndexManager indexManager,
        ILuceneSearchService searchService,
        IServiceProvider serviceProvider,
        ISearchQueryFactory queryFactory,
        IndexSettingsProvider indexSettings,
        RuleProvider ruleProvider,
        SynonymProvider synonymProvider,
        StopwordProvider stopwordProvider,
        SuggestionSource suggestions,
        IHttpContextAccessor httpContextAccessor,
        TimeProvider timeProvider,
        ILogger<SuiteSearchService> logger)
    {
        (IndexManager, SearchService, ServiceProvider, QueryFactory) = (indexManager, searchService, serviceProvider, queryFactory);
        (IndexSettings, RuleProvider, SynonymProvider, StopwordProvider) = (indexSettings, ruleProvider, synonymProvider, stopwordProvider);
        (Suggestions, HttpContextAccessor, TimeProvider, Logger) = (suggestions, httpContextAccessor, timeProvider, logger);
    }

    internal ILuceneIndexManager IndexManager { get; }
    internal ILuceneSearchService SearchService { get; }
    internal IServiceProvider ServiceProvider { get; }
    internal ISearchQueryFactory QueryFactory { get; }
    internal IndexSettingsProvider IndexSettings { get; }
    internal RuleProvider RuleProvider { get; }
    internal SynonymProvider SynonymProvider { get; }
    internal StopwordProvider StopwordProvider { get; }
    internal SuggestionSource Suggestions { get; }
    internal IHttpContextAccessor HttpContextAccessor { get; }
    internal TimeProvider TimeProvider { get; }
    internal ILogger<SuiteSearchService> Logger { get; }
}
