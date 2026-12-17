using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Documents;

/// <summary>Settings of an indexing strategy's document registration, set in <c>AddLuceneSuiteStrategyDocument</c>.</summary>
public sealed class SuiteStrategyDocumentOptions
{
    /// <summary>The search service type set by <see cref="UseSearch{TService}"/>; null for the site-wide service.</summary>
    internal Type? SearchServiceType { get; private set; }

    /// <summary>
    /// Runs the searches created in the admin on this strategy's indexes, including their editor's Preview and sample, through
    /// <typeparamref name="TService"/> instead of the site-wide search service, so its hooks (for example an access filter in
    /// <c>OnSearching</c>) apply to them. One instance is created per search from the application's services; it does not need to be
    /// registered. Searches are still recorded. Searches declared in code keep their own service.
    /// </summary>
    /// <typeparam name="TService">A subclass of <see cref="SuiteSearchService"/>.</typeparam>
    /// <returns>These options.</returns>
    /// <exception cref="ArgumentException">When <typeparamref name="TService"/> is abstract; the message names it.</exception>
    public SuiteStrategyDocumentOptions UseSearch<TService>()
        where TService : SuiteSearchService
    {
        if (typeof(TService).IsAbstract)
        {
            throw new ArgumentException($"The search service {typeof(TService).FullName} is abstract; give a class that can be created.");
        }

        SearchServiceType = typeof(TService);
        return this;
    }
}
