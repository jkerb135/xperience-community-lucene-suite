using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.Components;

/// <summary>
/// Model of the pagination view (<c>~/Views/Shared/LuceneSuite/Pagination.cshtml</c>), which a site overrides by placing a view at the same path.
/// Every link is <see cref="SuiteSearchPage.LinkToPage"/>, so paging keeps the query and filters and continues a tracked search.
/// </summary>
public sealed class LuceneSuitePaginationModel
{
    /// <summary>Pages linked on each side of the current one.</summary>
    private const int Window = 2;

    /// <summary>Internal: built by the pagination component.</summary>
    internal LuceneSuitePaginationModel()
    {
    }

    /// <summary>The declared search as it ran for this request.</summary>
    public SuiteSearchPage Search { get; internal init; } = null!;

    /// <summary>The link to the previous page; null on page 1.</summary>
    public string? Previous { get; internal init; }

    /// <summary>The link to the next page; null on the last page.</summary>
    public string? Next { get; internal init; }

    /// <summary>Links to the pages from two before to two after the current one, within the search's pages; the current one is marked.</summary>
    public IReadOnlyList<LuceneSuitePageLink> Pages { get; internal init; } = [];

    /// <summary>The pagination of <paramref name="page"/>.</summary>
    /// <param name="page">The declared search as it ran.</param>
    /// <returns>
    /// The model; null when there is nothing to page: the search did not run, it has one page, or the requested page is past the last one (the hits
    /// link back to page 1 instead).
    /// </returns>
    internal static LuceneSuitePaginationModel? For(SuiteSearchPage page)
    {
        if (page.Status != SuiteSearchPageStatus.Ok || page.TotalPages < 2 || page.Page > page.TotalPages)
        {
            return null;
        }

        int first = Math.Max(1, page.Page - Window);
        int last = Math.Min(page.TotalPages, page.Page + Window);
        return new LuceneSuitePaginationModel
        {
            Search = page,
            Previous = page.Page > 1 ? page.LinkToPage(page.Page - 1) : null,
            Next = page.Page < page.TotalPages ? page.LinkToPage(page.Page + 1) : null,
            Pages = [.. Enumerable.Range(first, last - first + 1).Select(number => new LuceneSuitePageLink(number, page.LinkToPage(number), number == page.Page))],
        };
    }
}

/// <summary>A pagination link.</summary>
/// <param name="Page">1-based page.</param>
/// <param name="Href">Query string link.</param>
/// <param name="Current">Whether this is the page shown.</param>
public sealed record LuceneSuitePageLink(int Page, string Href, bool Current);
