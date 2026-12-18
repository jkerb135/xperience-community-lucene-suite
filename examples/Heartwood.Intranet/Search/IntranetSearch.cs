using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;

namespace Heartwood.Intranet.Search;

/// <summary>Registers the intranet's declared search over its index.</summary>
public static class IntranetSearch
{
    /// <summary>Name of the declared intranet search, which is also its source in Search reports.</summary>
    public const string SearchName = "Intranet";

    /// <summary>
    /// Declares the <see cref="SearchName"/> search over the <see cref="IntranetIndexingStrategy.IndexName"/> index, with no filters and the
    /// page summary under each hit, and sets the index's searched fields: the title, weighted highest, and the body. Field weights saved in the
    /// admin's Index settings replace them. Call after <c>AddKenticoLucene</c>, <c>AddLuceneSuite</c> and <c>AddLuceneSuiteWidgets</c>.
    /// </summary>
    /// <param name="services">The application's services.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddIntranetSearch(this IServiceCollection services) =>
        services
            .Configure<SuiteSearchOptions>(options => options.SearchFields[IntranetIndexingStrategy.IndexName] = new()
            {
                [nameof(IntranetDocument.Title)] = 3f,
                [nameof(IntranetDocument.Body)] = 1f
            })
            .AddLuceneSuiteSearch(SearchName,
                SuiteSearchDefinition<IntranetDocument>.Create(IntranetIndexingStrategy.IndexName, _ => { }),
                o => o.SummaryField = nameof(IntranetDocument.Summary));
}
