using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.Lucene.Suite.Filters;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets;

namespace Heartwood.Intranet.Search;

/// <summary>Registers the intranet's declared searches: one over its pages, one over its documents, and one request that runs both.</summary>
public static class IntranetSearch
{
    /// <summary>Name of the declared search over the intranet's pages, which is also its source in Search reports.</summary>
    public const string SearchName = "Intranet";

    /// <summary>Name of the declared search over the intranet's documents.</summary>
    public const string DocumentsSearchName = "Documents";

    /// <summary>Name of the federated search that runs <see cref="SearchName"/> and <see cref="DocumentsSearchName"/> with one request.</summary>
    public const string EverythingSearchName = "Everything";

    /// <summary>Path the federated search answers on; the search page calls it.</summary>
    public const string EverythingApiPath = "/api/search";

    /// <summary>Path of the page that pages through every <see cref="SearchName"/> result.</summary>
    public const string PagesPath = "/search/pages";

    /// <summary>Path of the page that pages through every <see cref="DocumentsSearchName"/> result.</summary>
    public const string DocumentsPath = "/search/documents";

    /// <summary>
    /// Declares the <see cref="SearchName"/> search over the <see cref="IntranetIndexingStrategy.IndexName"/> index and the
    /// <see cref="DocumentsSearchName"/> search over the <see cref="DocumentsIndexingStrategy.IndexName"/> index, both with no filters and the
    /// summary under each hit, then the <see cref="EverythingSearchName"/> federated search over the two, pages first. Sets each index's
    /// searched fields: the title, weighted highest, and the body (for documents also the summary). Field weights saved in the admin's Index
    /// settings replace them. Call after <c>AddKenticoLucene</c>, <c>AddLuceneSuite</c> and <c>AddLuceneSuiteWidgets</c>.
    /// </summary>
    /// <param name="services">The application's services.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddIntranetSearch(this IServiceCollection services) =>
        services
            .Configure<SuiteSearchOptions>(options =>
            {
                options.SearchFields[IntranetIndexingStrategy.IndexName] = new()
                {
                    [nameof(IntranetDocument.Title)] = 3f,
                    [nameof(IntranetDocument.Body)] = 1f
                };
                options.SearchFields[DocumentsIndexingStrategy.IndexName] = new()
                {
                    [nameof(StaffFileDocument.Title)] = 3f,
                    [nameof(StaffFileDocument.Summary)] = 2f,
                    [nameof(StaffFileDocument.Body)] = 1f
                };
            })
            .AddLuceneSuiteSearch(SearchName,
                SuiteSearchDefinition<IntranetDocument>.Create(IntranetIndexingStrategy.IndexName, _ => { }),
                o => o.SummaryField = nameof(IntranetDocument.Summary))
            .AddLuceneSuiteSearch(DocumentsSearchName,
                SuiteSearchDefinition<StaffFileDocument>.Create(DocumentsIndexingStrategy.IndexName, _ => { }),
                o => o.SummaryField = nameof(StaffFileDocument.Summary))
            .AddLuceneSuiteFederatedSearch(EverythingSearchName, SearchName, DocumentsSearchName);
}
