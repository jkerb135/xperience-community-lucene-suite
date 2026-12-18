using Kentico.Xperience.Lucene.Core;

using Heartwood.Features.Search.AbTesting;
using Heartwood.Features.Search.Rules;
using Heartwood.Features.Search.Segments;
using Heartwood.Indexing;
using Heartwood.Intranet.Search;

using Lucene.Net.Util;

using XperienceCommunity.Lucene.Suite;
using XperienceCommunity.Lucene.Suite.Widgets;

namespace Heartwood.Features.Search.Setup;

/// <summary>Registers Kentico Lucene, the Lucene Suite, the Suite widgets and the sample's index.</summary>
public static class HeartwoodSearchRegistration
{
    /// <summary>Name of the declared store search, which is also its source in Search reports.</summary>
    public const string StoreSearchName = "Store";

    /// <summary>Name of the declared store search over the UK market's index, with prices in pounds.</summary>
    public const string StoreUkSearchName = "Store UK";

    /// <summary>Adds search services, <see cref="HeartwoodSearchService"/>, the declared store search, the startup index seeder, the winter sale rule created in code and the demo A/B test.</summary>
    /// <param name="services">The application's services.</param>
    /// <param name="configuration">Configuration holding the <c>CMSLuceneSearch</c> and <c>LuceneSuite</c> sections.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddHeartwoodSearch(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddKenticoLucene(builder => builder
                .RegisterStrategy<HeartwoodIndexingStrategy>(HeartwoodIndexingStrategy.StrategyName)
                // The UK market's index: the same pages, priced in pounds.
                .RegisterStrategy<HeartwoodUkIndexingStrategy>(HeartwoodUkIndexingStrategy.StrategyName)
                // The intranet example's indexes: pages and documents published in this admin are indexed here as well as in the intranet's own copies.
                .RegisterStrategy<IntranetIndexingStrategy>(IntranetIndexingStrategy.StrategyName)
                .RegisterStrategy<DocumentsIndexingStrategy>(DocumentsIndexingStrategy.StrategyName)
                .SetAnalyzerLuceneVersion(LuceneVersion.LUCENE_48),
            configuration);

        // Both markets' indexes hold the same text, so they search the same fields.
        services.AddLuceneSuite(options =>
        {
            foreach (string index in new[] { HeartwoodIndexingStrategy.IndexName, HeartwoodUkIndexingStrategy.IndexName })
            {
                options.SearchFields[index] = new()
                {
                    [HeartwoodIndexingStrategy.TitleField] = 3f,
                    [HeartwoodIndexingStrategy.BodyField] = 1f
                };
            }
        });

        services.AddLuceneSuiteSearchService<HeartwoodSearchService>();

        // AddLuceneSuiteWidgets requires AddLuceneSuite first.
        services.AddLuceneSuiteWidgets(options =>
        {
            options.SuggestionIndexes = [HeartwoodIndexingStrategy.IndexName];
            // Twelve fills whole rows of the three- and four-column result grids.
            options.PageSize = 12;
            // The layout loads the widgets' scripts and styles once (lucene-suite-styles and lucene-suite-scripts), so the widgets print none.
            options.AssetsInLayout = true;
            // The sort control submits on change (the tag-helpers page shows it); this fails WCAG 3.2.2 for keyboard users, which the
            // example accepts to show the option.
            options.SortSubmitsOnChange = true;
        });

        // The store search, declared once by name: /api/search maps it for the JavaScript page, the other interfaces render it on the
        // server, and Search reports record all of them under "Store". Rule custom data (the banner) is sent to browsers because Heartwood's rules
        // hold only visitor-facing text. Product and journal hits render with Heartwood's hit templates; the summary field is what a hit of any
        // other type, without a projector, shows in the shipped template.
        services.AddLuceneSuiteSearch(StoreSearchName, HeartwoodSearches.Store, StoreOptions);

        // The UK market's store search (/search/uk), recorded under "Store UK" in the HeartwoodUK index's reports.
        services.AddLuceneSuiteSearch(StoreUkSearchName, HeartwoodSearches.StoreUk, StoreOptions);

        services.AddHostedService<HeartwoodIndexSeeder>();

        // Hosted services start in order, so the index the rule needs exists by the time the rule is created.
        services.AddHostedService<WinterSaleRuleSeeder>();

        // Development only: a stopped A/B test with sample results, so its Results page has data to show.
        services.AddHostedService<DemoTestSeeder>();

        // Development only: report segments with sample history, and a member role with a rule for the query tester's Assume visitor.
        services.AddHostedService<DemoSegmentSeeder>();
        services.AddHostedService<WoodturnersRuleSeeder>();

        return services;
    }

    /// <summary>The settings both markets' store searches share.</summary>
    /// <param name="o">The search's settings.</param>
    private static void StoreOptions(SuiteSearchEndpointOptions o)
    {
        o.PageSize = 12;
        o.IncludeRuleData = true;
        o.SummaryField = nameof(HeartwoodDocument.Summary);
    }
}
