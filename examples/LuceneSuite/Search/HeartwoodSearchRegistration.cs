using Kentico.Xperience.Lucene.Core;

using Lucene.Net.Util;

using Microsoft.Extensions.DependencyInjection.Extensions;

using XperienceCommunity.Lucene.Suite;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;

namespace LuceneSuiteExample.Search;

/// <summary>Registers Kentico Lucene, the Lucene Suite, the Suite widgets and the sample's index.</summary>
public static class HeartwoodSearchRegistration
{
    /// <summary>Adds search services, the prefix-matching query factory and the startup index seeder.</summary>
    /// <param name="services">The application's services.</param>
    /// <param name="configuration">Configuration holding the <c>CMSLuceneSearch</c> and <c>LuceneSuite</c> sections.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddHeartwoodSearch(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddKenticoLucene(builder => builder
                .RegisterStrategy<HeartwoodIndexingStrategy>(HeartwoodIndexingStrategy.StrategyName)
                .SetAnalyzerLuceneVersion(LuceneVersion.LUCENE_48),
            configuration);

        services.AddLuceneSuite(options => options.SearchFields[HeartwoodIndexingStrategy.IndexName] = new()
        {
            [HeartwoodIndexingStrategy.TitleField] = 3f,
            [HeartwoodIndexingStrategy.BodyField] = 1f
        });

        // Decorates the Suite's factory, so it must come after AddLuceneSuite registered it.
        var suiteFactory = services.Last(descriptor => descriptor.ServiceType == typeof(ISearchQueryFactory));
        services.Replace(ServiceDescriptor.Singleton<ISearchQueryFactory>(provider =>
            new PrefixSearchQueryFactory((ISearchQueryFactory)suiteFactory.ImplementationFactory!(provider))));

        // AddLuceneSuiteWidgets requires AddLuceneSuite first.
        services.AddLuceneSuiteWidgets(options => options.SuggestionIndexes = [HeartwoodIndexingStrategy.IndexName]);

        services.AddHostedService<HeartwoodIndexSeeder>();

        return services;
    }
}
