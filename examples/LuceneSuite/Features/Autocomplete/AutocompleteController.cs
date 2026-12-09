using LuceneSuiteExample.Features.Search;
using LuceneSuiteExample.Search;

using Microsoft.AspNetCore.Mvc;

using XperienceCommunity.Lucene.Suite.Search;

namespace LuceneSuiteExample.Features.Autocomplete;

/// <summary>
/// Item autocomplete built on the Suite's public search API: the top product and journal hits for what the
/// visitor has typed, rendered as HTML by one partial view per hit type.
/// </summary>
/// <param name="search">The Suite's search service (rules, synonyms and typo tolerance apply).</param>
[Route("autocomplete")]
public sealed class AutocompleteController(ISuiteSearchService search) : Controller
{
    /// <summary>Shortest input that is searched.</summary>
    private const int MinLength = 2;

    /// <summary>Longest input accepted; longer input is answered with 400.</summary>
    private const int MaxLength = 100;

    /// <summary>Returns the autocomplete list partial for <paramref name="q"/>; empty content below 2 characters.</summary>
    [HttpGet("")]
    public IActionResult Index([FromQuery] string? q)
    {
        q = q?.Trim() ?? string.Empty;
        if (q.Length > MaxLength)
        {
            return BadRequest();
        }

        if (q.Length < MinLength)
        {
            return Content(string.Empty, "text/html");
        }

        // Not recorded as a search: every keystroke would otherwise count as a submitted search in the reports.
        var response = search.Search(new SuiteSearchRequest
        {
            IndexName = HeartwoodIndexingStrategy.IndexName,
            Query = q,
            PageSize = 6,
            TrackAnalytics = false
        });

        // Browsers may reuse an answer briefly while the visitor edits the same text.
        Response.Headers.CacheControl = "private, max-age=30";

        return PartialView("_Autocomplete", response.Hits.Select(hit => HitView.From(hit, Url)).OfType<HitView>().ToList());
    }
}
