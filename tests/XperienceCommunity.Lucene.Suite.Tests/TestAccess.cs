using CMS.Websites.Routing;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Search;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.Access;
using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Semantic;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Registered access filters for tests, without scanning assemblies.</summary>
internal static class TestAccess
{
    /// <summary>A visitor who may see only the documents <paramref name="filter"/> matches, for tests that call the executor directly.</summary>
    public static SuiteVisitorAccess Only(Query filter) => new(new Lazy<IReadOnlyList<string>>([]), false, _ => new SiteAccessDecision(filter, []));

    /// <summary>What a site's document writers get from dependency injection, with <paramref name="filters"/> registered and those services.</summary>
    public static SuiteDocumentEmbeddings Embeddings(
        IEmbeddingGenerator<string, Embedding<float>>? generator, SuiteSemanticOptions? semantic = null, IServiceCollection? services = null, params RegisterAccessFilterAttribute[] filters) =>
        new(generator, semantic ?? new SuiteSemanticOptions(), (services ?? new ServiceCollection()).AddSiteAccess(filters).BuildServiceProvider().GetRequiredService<SiteAccessFilters>);

    /// <summary>
    /// Kentico's own website channel service, which keeps the channel in the accessor's request, so a Kentico version that keeps it elsewhere fails
    /// the tests that use it.
    /// </summary>
    public static IWebsiteChannelContext KenticoChannel(IHttpContextAccessor accessor) => (IWebsiteChannelContext)Activator.CreateInstance(
        typeof(Kentico.Content.Web.Mvc.IWebPageDataContextInitializer).Assembly.GetType("Kentico.Content.Web.Mvc.WebsiteChannelContext", throwOnError: true)!, accessor)!;

    /// <summary>Makes a channel the current one of the accessor's request, as Kentico's routing does.</summary>
    public static void SetChannel(IWebsiteChannelContext channel, int id, string name, bool preview = false)
    {
        channel.GetType().GetProperty(nameof(channel.WebsiteChannelID))!.SetValue(channel, id);
        channel.GetType().GetProperty(nameof(channel.WebsiteChannelName))!.SetValue(channel, name);
        channel.GetType().GetProperty(nameof(channel.IsPreview))!.SetValue(channel, preview);
    }

    /// <summary>A site with Kentico's channel service and those website channels, numbered from 1 in that order.</summary>
    public static IServiceCollection AddChannels(this IServiceCollection services, IHttpContextAccessor accessor, params string[] names) =>
        services.AddSingleton(accessor).AddSingleton(KenticoChannel(accessor)).AddSingleton<WebsiteChannels>(new Channels(names));

    /// <summary>The index a document is written for, as Kentico passes it.</summary>
    public static LuceneDocumentMappingContext For(string indexName) => new() { IndexName = indexName };

    /// <summary>Registers <paramref name="filters"/> as a site's assemblies would; none leaves every index unrestricted.</summary>
    public static IServiceCollection AddSiteAccess(this IServiceCollection services, params RegisterAccessFilterAttribute[] filters) =>
        services.AddSiteAccess(null, NullLogger<SiteAccessFilters>.Instance, filters);

    /// <summary>Registers <paramref name="filters"/> with the indexes that exist and a logger to read.</summary>
    public static IServiceCollection AddSiteAccess(this IServiceCollection services, ILuceneIndexManager? indexes, ILogger<SiteAccessFilters> logger, params RegisterAccessFilterAttribute[] filters) =>
        services.AddSingleton(provider => new SiteAccessFilters(filters, provider.GetRequiredService<IServiceScopeFactory>(), indexes ?? new EveryIndex(), TimeProvider.System, logger));

    /// <summary>Website channels without a database, which would ignore the letter case too.</summary>
    private sealed class Channels(string[] names) : WebsiteChannels(null!, null!)
    {
        /// <inheritdoc/>
        public override WebsiteChannel? Find(string channelName) =>
            Array.FindIndex(names, name => name.Equals(channelName, StringComparison.OrdinalIgnoreCase)) is >= 0 and int index ? new WebsiteChannel(index + 1, names[index]) : null;
    }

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
