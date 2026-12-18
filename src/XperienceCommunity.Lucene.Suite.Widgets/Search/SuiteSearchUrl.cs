using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;

using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Widgets.Search;

/// <summary>
/// The parameters a search carries in the URL besides its filters: <c>q</c>, <c>page</c>, <c>sid</c>, <c>seq</c>, <c>submit</c> and <c>dym</c>, and
/// <c>lang</c> on endpoint requests. The search endpoint, the page model and the browser script share these names. Also the rule that turns a stored URL into a link a browser may follow.
/// </summary>
public static class SuiteSearchUrl
{
    /// <summary>Query text parameter.</summary>
    public const string QueryParameter = "q";

    /// <summary>1-based page parameter.</summary>
    public const string PageParameter = "page";

    /// <summary>Search id parameter of continuation links.</summary>
    public const string SearchIdParameter = "sid";

    /// <summary>Sequence parameter of continuation links.</summary>
    public const string SequenceParameter = "seq";

    /// <summary>Parameter of a "Did you mean" link: the search id of the search that showed the suggestion.</summary>
    public const string DidYouMeanParameter = "dym";

    /// <summary>Parameter that marks a continuation link as the visitor's submit ("1"), for a search a client-side search box started; links the page builds never carry it.</summary>
    public const string SubmitParameter = "submit";

    /// <summary>
    /// Parameter of a search endpoint request naming the page's language as a BCP 47 tag (for example <c>de-DE</c>); on an index with several
    /// languages the search shows only the matching language. Pages ignore it, and no link the Suite builds carries it.
    /// </summary>
    public const string LanguageParameter = "lang";

    /// <summary>
    /// Parameter that turns natural-language filters off for one search (<c>nl=off</c>), so a sentence is searched as typed; the only value is
    /// <c>off</c>. The interpretation notice's "Search the words instead" link sets it.
    /// </summary>
    public const string NaturalLanguageParameter = "nl";

    /// <summary>The value of <see cref="NaturalLanguageParameter"/> that searches the text as typed.</summary>
    public const string NaturalLanguageOff = "off";

    /// <summary>Highest sequence a continuation link may carry.</summary>
    public const int MaxSequence = SearchStepLedger.MaxSequence;

    /// <summary>Query string ("?…") of a new search for <paramref name="query"/>: no page, filters or continuation, so it stays on the same results page.</summary>
    /// <param name="query">The query text to search.</param>
    /// <param name="didYouMeanOf">Id of the tracked search that offered <paramref name="query"/> as its "Did you mean"; null leaves the link unmarked.</param>
    /// <returns>For example <c>?q=coffee%20mug</c>, or <c>?q=coffee%20mug&amp;dym=…</c> with the id in the hyphenated "D" format.</returns>
    public static string NewSearchLink(string query, Guid? didYouMeanOf = null)
    {
        var builder = new QueryBuilder();
        if (query.Length > 0)
        {
            builder.Add(QueryParameter, query);
        }

        if (didYouMeanOf is { } shownBy)
        {
            builder.Add(DidYouMeanParameter, shownBy.ToString("D"));
        }

        return builder.ToString();
    }

    /// <summary>
    /// A link a browser may follow, by the rule the shipped components, the endpoint and <see cref="Projection.SuiteProjectionContext.Link"/> use:
    /// Kentico's <c>~/path</c> becomes a site path under the path base; a site path or an http(s) URL is kept; anything else (<c>javascript:</c>,
    /// <c>//host</c>, <c>/\host</c>, a value with a space or control character, blank) gives null.
    /// </summary>
    /// <param name="url">A stored URL, for example a document's <c>Url</c> or an image path.</param>
    /// <param name="request">The request, for the path base.</param>
    /// <returns>The safe link, or null.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="request"/> is null.</exception>
    public static string? SafeLink(string? url, HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Projection.SuiteProjectionContext.SafeLink(url, request).Href;
    }

    /// <summary>The query text the visitor typed, as a search box or status line shows it.</summary>
    /// <param name="query">The request's query string.</param>
    /// <returns>The first <c>q</c> value, trimmed; empty when missing or longer than the search accepts.</returns>
    internal static string TypedQuery(IQueryCollection query)
    {
        string raw = query[QueryParameter].FirstOrDefault()?.Trim() ?? string.Empty;
        return raw.Length > SearchExecutor.MaxTextLength ? string.Empty : raw;
    }
}
