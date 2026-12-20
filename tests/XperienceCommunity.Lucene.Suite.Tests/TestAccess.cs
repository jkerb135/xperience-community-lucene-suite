using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Search;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Registered access filters for tests, without scanning assemblies.</summary>
internal static class TestAccess
{
    /// <summary>A visitor who may see only the documents <paramref name="filter"/> matches, for tests that call the executor directly.</summary>
    public static SuiteVisitorAccess Only(Query filter) => new(new Lazy<IReadOnlyList<string>>([]), false, _ => new SiteAccessDecision(filter, []));

    /// <summary>Registers <paramref name="filters"/> as a site's assemblies would; none leaves every index unrestricted.</summary>
    public static IServiceCollection AddSiteAccess(this IServiceCollection services, params RegisterAccessFilterAttribute[] filters) =>
        services.AddSiteAccess(null, NullLogger<SiteAccessFilters>.Instance, filters);

    /// <summary>Registers <paramref name="filters"/> with the indexes that exist and a logger to read.</summary>
    public static IServiceCollection AddSiteAccess(this IServiceCollection services, ILuceneIndexManager? indexes, ILogger<SiteAccessFilters> logger, params RegisterAccessFilterAttribute[] filters) =>
        services.AddSingleton(provider => new SiteAccessFilters(filters, provider.GetRequiredService<IServiceScopeFactory>(), indexes ?? new EveryIndex(), TimeProvider.System, logger));

    /// <summary>An index manager whose site has every index asked for.</summary>
    private sealed class EveryIndex : ILuceneIndexManager
    {
        /// <inheritdoc/>
        public LuceneIndex? GetIndex(string indexName) => TestIndexes.Named(indexName, typeof(DefaultLuceneIndexingStrategy), MemberAccessSearchTests.Analyzer);

        /// <inheritdoc/>
        public LuceneIndex? GetIndex(int identifier) => throw new NotSupportedException();

        /// <inheritdoc/>
        public IEnumerable<LuceneIndex> GetAllIndices() => throw new NotSupportedException();

        /// <inheritdoc/>
        public LuceneIndex GetRequiredIndex(string indexName) => throw new NotSupportedException();

        /// <inheritdoc/>
        public void AddIndex(LuceneIndexModel indexConfiguration) => throw new NotSupportedException();
    }
}
