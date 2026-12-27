using CMS.Websites.Routing;

using Heartwood.Indexing;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Suggestions;

namespace Heartwood.Features.Search;

/// <summary>
/// "Popular searches" for an empty search page: the most searched queries of the last 30 complete UTC days from the Suite's
/// search reports, counting only the searches suggestions are made from (not those of <c>LuceneSuite:Suggestions:ExcludedSources</c>), kept only when the Suite would also suggest them, so blocked suggestions and the suggestion floor apply.
/// Suggestions show only searches that find something the visitor may see, so the anonymous list is cached for an hour and shared (the store's
/// access filter, <c>PublishedArticles</c>, gives every anonymous visitor the same answer; one that does not would rule this out), while a
/// signed-in visitor or a preview gets a list read for them each time. When it cannot be read the component renders nothing.
/// </summary>
/// <param name="metrics">Reads the daily search report rows.</param>
/// <param name="suggestions">Confirms each query is one the Suite would suggest.</param>
/// <param name="cache">Holds the anonymous list for an hour.</param>
/// <param name="channel">Tells whether the page is shown in Kentico's preview, where secured pages are visible.</param>
/// <param name="clock">Gives today's UTC date.</param>
/// <param name="logger">Logs a failed read, without query text.</param>
public sealed class PopularSearchesViewComponent(ISuiteSearchMetrics metrics, ISuiteSuggestions suggestions, IMemoryCache cache, TimeProvider clock,
    IWebsiteChannelContext channel, ILogger<PopularSearchesViewComponent> logger) : ViewComponent
{
    /// <summary>Most queries shown.</summary>
    private const int MaxShown = 6;

    /// <summary>Report rows read, enough to fill the list after blocked and unsuggested queries are dropped.</summary>
    private const int MaxRead = 12;

    /// <summary>Complete UTC days counted.</summary>
    private const int Days = 30;

    /// <summary>Renders the list of links, or nothing when there are no popular searches or they cannot be read.</summary>
    public async Task<IViewComponentResult> InvokeAsync()
    {
        string key = $"heartwood:popular:{HeartwoodIndexingStrategy.IndexName}";
        // Only the anonymous list is the same for everyone who gets it.
        bool shared = User.Identity?.IsAuthenticated != true && !channel.IsPreview;
        if (!shared || !cache.TryGetValue(key, out IReadOnlyList<string>? queries))
        {
            try
            {
                queries = await Load(HttpContext.RequestAborted);
                if (shared)
                {
                    cache.Set(key, queries, TimeSpan.FromHours(1));
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Popular searches could not be read; the search page shows none.");
                queries = [];
            }
        }

        return View(queries);
    }

    /// <summary>Reads the top report rows and keeps the named text queries the Suite suggests as they are.</summary>
    private async Task<IReadOnlyList<string>> Load(CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var page = metrics.Queries(HeartwoodIndexingStrategy.IndexName, today.AddDays(-Days), today.AddDays(-1), SuiteMetricsQuerySort.Searches, 0, MaxRead, SuiteSearchSource.Suggestible);
        var shown = new List<string>();
        foreach (var row in page.Rows)
        {
            if (row.QueryText is not { Length: > 0 } text || row.IsBrowse || row.HasPlaceholder)
            {
                continue;
            }

            // Suggestions apply the block list and their own minimum; a query they would not offer is not shown either.
            var suggested = await suggestions.SuggestAsync(HeartwoodIndexingStrategy.IndexName, text, 1, cancellationToken: cancellationToken);
            if (suggested is [var first] && first == text && shown.Count < MaxShown)
            {
                shown.Add(text);
            }
        }

        return shown;
    }
}
