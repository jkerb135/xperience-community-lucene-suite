---
title: Query suggestions
parent: Marketers
nav_order: 50
---

# Query suggestions

As-you-type suggestions built from what visitors already search successfully on an index. They steer visitors to queries that work. When a search finds nothing, [Did you mean](#did-you-mean) offers one corrected search. A per-index blocklist keeps unwanted texts out of both; reports are unaffected.

Suggestions come from the same daily search statistics as [Search reports](search-reports). Showing autocomplete suggestions records nothing in analytics; Did you mean is [measured](#how-a-click-is-measured).

Suggestions appear only on indexes that have them turned on in the site's code; there is no switch for this in the admin.

A developer lists the index among the suggestion indexes and maps the suggestions endpoint, so the search box can request suggestions for it.
[Turn on suggestions for an index](widgets#search-box-suggestions)
{: .developer }

## Which queries are suggested

A query text is suggested only when all of these hold:

1. **It is surfaced:** it was searched at least 5 times on at least 2 different days, over all kept history. This is the same rule that decides which queries the reports name (see [Queries and "(other)"](search-reports#queries-and-other)).
2. **It was searched at least 5 times in the last 90 complete days** (UTC, ending yesterday). Suggestions show query text to every visitor, while reports show it only to admins, so public exposure has its own floor.
3. **It mostly finds something:** fewer than half of its searches in those 90 days returned no results.
4. **It is not browse** (the empty query) **or "(other)"** (texts below the threshold that the rollup folded together).
5. **It contains no `{email}` or `{number}` placeholder.** Capture replaces emails and long digit runs with these, so such texts are never shown.
6. **No blocklist entry of the index matches it.**
7. **It is among the 2,000 most searched texts** of the index that pass 1–6.

So a popular query may be missing because:

- it is new and not surfaced yet, or its searches are older than 90 days;
- most of its searches returned nothing;
- it is blocked;
- it changed less than 60 minutes ago: the list of candidate queries is refreshed at most once an hour.

These numbers apply to every index and can't be changed in the admin.

A developer changes them in the site's configuration, for example to suggest only queries searched 20 times.
[Change the suggestion thresholds](configuration#suggestions)
{: .developer }

### Matching and order

Typed text and query texts are compared lower-cased, with whitespace collapsed and punctuation trimmed from the ends of each word (the same comparison synonyms use). Accents are not folded: `creme` does not match `crème`.

1. First, queries that start with the typed text (`coff` → `coffee`, `coffee grinder`).
2. Then, queries where a later word starts the match: the earlier typed words must match whole, in order, and the last typed word is a prefix (`coffee gr` → `best coffee grinder`).

Each group is ordered by searches, then text. Texts that differ only in punctuation are one suggestion, shown as their most searched form.

How many suggestions are shown (default 8) and how many characters a visitor types before they appear (default 2) can be set per index in **Site search → Indexes → (index) → Index settings**, under **Suggestion max results** and **Suggestion min input length**.

## Blocklist

Each index has its own blocklist. Reports are unaffected: a blocked query still appears in Search reports.

- **Exact query:** removes the query that equals the entry, ignoring case, extra spaces and punctuation at the ends of words (`Coffee Grinder!` blocks `coffee grinder`, not `coffee grinders`).
- **Contains words:** removes every query that contains the entry as whole words (`acme` blocks `acme grinder` and `grinder acme deal`, not `acmeco`).

### Blocking suggestions in the admin

You need Site Search → **Manage synonyms** to block or unblock a suggestion. Site Search → View can open the list read-only.

- **Site Search → index → Blocked suggestions** lists the index's entries with their text, match mode and last change (UTC). From there:
  - **Block suggestion** adds an entry. Choose **Exact query** or **Contains words**.
  - **Delete** removes an entry, which undoes the block.
  - The editor refuses:
    - empty or punctuation-only text;
    - more than 100 characters;
    - texts with `{email}`/`{number}` (never suggested anyway);
    - an entry that already exists with the same match mode.
  - Letter case and punctuation are ignored, so `PLUNGER!` and `plunger` are the same entry.
  - To change an entry, delete it and add it again.
- **Search reports → query table → Block suggestion** (the ⃠ icon) blocks that query as an exact entry in one click.
  - A toast confirms it; clicking again reports "already blocked".
  - The button is disabled for the browse row and for `{email}`/`{number}` rows.
  - In the **Did you mean** view it blocks the row's suggested text instead of the query (see [Search reports › The Did you mean view](search-reports#the-did-you-mean-view)).
- **Search reports → Fix these first → a "Results not clicked" finding → Block suggestion** blocks that query the same way. No other finding kind has the button, and neither does the **Queries without results** list the card shows when there are no findings: those queries mostly return nothing, and suggestions already skip queries that return nothing half the time or more.

Every block and unblock, from either page or from code, is written to the Kentico event log with the signed-in user who made it, or no user outside an admin request (source `LuceneSuite`, event codes `BLOCKED_SUGGESTION_CREATE`, `BLOCKED_SUGGESTION_UPDATE` and `BLOCKED_SUGGESTION_DELETE`), naming the index, the id, the text and the match mode. The trail lives only in Kentico's event log, so how long it is kept follows **Settings → System → Event log → Event log size** (a site keeping 1,000 events rotates in about two days). Raise that number there if you need a longer history.

### How fast a block applies

- **On the server: at once,** on every web-farm server.
- **In visitors' browsers and CDNs: up to 60 seconds later** with the default settings, because the answers may be cached for that long.

The 60 seconds can't be changed in the admin.

A developer lowers or turns off the browser cache time of suggestion answers when a block must apply everywhere at once.
[Shorten the suggestion cache time](configuration#suggestions)
{: .developer }

New popular queries and changed no-result rates reach the suggestions within 60 minutes.

## Privacy and residual risk

Suggestions are not personalized and identify no one. Every suggestion is a query that many searches typed, with emails and long numbers already replaced at capture.

The residual risk: personal or sensitive text that is typed repeatedly (a name, an address fragment, a short ID) can still pass the thresholds and be shown to every visitor. In the admin, block the text (**Exact query**) or a word of it (**Contains words**).

Raising the thresholds, shortening the 90-day window or turning suggestions off for an index can't be done in the admin.

A developer changes these site-wide settings when blocking single texts is not enough.
[Tighten suggestion privacy](configuration#suggestion-privacy)
{: .developer }

## Search box autocomplete

The Lucene Suite search box widget shows suggestions as the visitor types. In the Page Builder, choose the index in the widget's **Suggestions index** property. Left empty, the widget uses the only index that has suggestions turned on, if there is exactly one. Suggestions never show in preview or Page Builder edit mode.

If the box shows no suggestions on the live site, the index has suggestions turned off, or the site does not serve them; neither can be fixed in the admin. Without JavaScript the search box still works, without suggestions.

A developer checks that the index is a suggestion index and that the suggestions endpoint is mapped.
[Check the search box suggestion setup](widgets#search-box-suggestions)
{: .developer }

Visitors can use the list with the keyboard and screen readers; the keys and announcements are listed in [Widgets › Suggestions accessibility](widgets#suggestions-accessibility).

## Did you mean

When a search finds nothing, the results page offers one corrected search above the result count. It is on for every index, with no setup: unlike the search box autocomplete, it does not need the index to have suggestions turned on in the site's code.

### What visitors see

![Results page for "bleachd" showing "Did you mean bleached?" with "bleached" as a link, above the line "0 results for “bleachd”"]({{ "/assets/images/did-you-mean/widget-popular-search.png" | relative_url }})

- **One suggestion at most,** as the line "Did you mean *suggestion*?" above the result count of the Lucene Suite search results widget.
- **The suggestion is a link** that starts a new search for the suggested text on the same results page. Selected filters and the page number are not carried over.
- **The results stay as they were.** The suggestion is only offered; the search is never replaced by it.
- **No line** when there is nothing to suggest, and never for a search without text (filters only).

![Results page for "espreso" showing "Did you mean espresso?" above "0 results for “espreso”"]({{ "/assets/images/did-you-mean/widget-index-terms.png" | relative_url }})

![Results page for "coldbrew" showing "Did you mean cold brew?" above "0 results for “coldbrew”"]({{ "/assets/images/did-you-mean/widget-split.png" | relative_url }})

![Results page for "Ethi opia" showing "Did you mean ethiopia?" above "0 results for “Ethi opia”"]({{ "/assets/images/did-you-mean/widget-join.png" | relative_url }})

![Results page for "tanzanya" showing only "0 results for “tanzanya”", with no Did you mean line]({{ "/assets/images/did-you-mean/widget-no-suggestion.png" | relative_url }})

The line gets its spacing from the Suite only on pages whose search box shows autocomplete suggestions. Everywhere else it looks like any other paragraph of the site.

A developer styles the line in the site's stylesheet.
[Style the Did you mean line](widgets#styling-the-did-you-mean-line)
{: .developer }

### Where suggestions come from

A search gets a suggestion when it has text and found fewer results than the index's [**Did you mean below**](#setting-when-suggestions-appear) value (default 1, which means only searches with no results). Two sources are tried, in this order:

1. **Popular searches.** A past search from the same list the autocomplete draws on (see [Which queries are suggested](#which-queries-are-suggested)) is offered when it is a close spelling of what the visitor typed:
   - it has the same number of words, or one word more or fewer because of a missing or extra space: one typed word can match two words of the past search (`coldbrew` matches `cold brew`), or two typed words one word (`note book` matches `notebook`). Each of the two parts must be at least the index's **Minimum word length** (default 4 characters), the two typed words must be separated only by spaces, and only one such split or join is allowed;
   - each word is the same as the visitor's, or a misspelling of it within the index's typo limits: words shorter than the index's **Minimum word length** (default 4 characters) must match exactly, longer words may differ by 1 edit, and words of at least **Two-edit minimum length** characters (default 8) by 2 edits (an edit is a letter added, removed or changed, or two neighboring letters swapped);
   - at least one word is different.

   Words are compared as in autocomplete: lower-cased, with punctuation at the ends of words ignored. When several past searches qualify, the most searched one wins, then the first in alphabetical order. It is shown as visitors most often typed it.
2. **Index terms.** Otherwise, each misspelled word is replaced by the closest word the index holds in its searched fields, chosen the way [typo tolerance](rules-and-synonyms#typo-tolerance) chooses corrections. The rest of the visitor's text stays exactly as typed: the other words, their order, punctuation and spacing (`the espreso` becomes `the espresso`). The corrected word is shown as the index stores it, in lower case.
   - **A missing or extra space is fixed too.** Two typed words are joined when together they are a word of the index and at least one of them is not (`espr esso` becomes `espresso`). A word that is not in the index and has no close spelling is split in two when both parts are words of the index (`frenchpress` becomes `french press`). Each part must be at least the index's **Minimum word length** (default 4 characters), so `web site` is never joined. Words separated by punctuation or a stopword are never joined. One split or join per suggestion; the other words can still be corrected.
   - **Stopwords are never changed.** Words removed by the index's [stopword sets](rules-and-synonyms#stopwords) stay as typed.
   - **Only fields that keep words as typed are used.** A field whose analyzer changes words beyond lower-casing them (for example, a stemming analyzer that turns `running` into `run`) is skipped, so stems are never shown to visitors. An index whose searched fields all use such an analyzer gets popular-search suggestions only.

**A suggestion must find more.** A suggestion is offered only when a search for it finds more results than a search for the visitor's text. Both are counted plainly: without filters, synonyms, typo corrections or rules. When the popular search fails this check, the index-terms suggestion is tried; when both fail, there is no line. Because rules are not counted, a suggestion whose results are all hidden by a rule can still be offered.

Both sources use the index's typo limits even when typo tolerance is off for the index. Neither source ever offers a [blocked](#blocklist) text.

**Typo tolerance comes first.** On an index with typo tolerance on, results found through corrected words count. When typo tolerance already brought the results up to the **Did you mean below** value, there is no suggestion.

**Suggestions are measured.** A search records the suggestion it showed, and a click on the suggestion is linked back to that search. The reports show per query how often a suggestion was shown, followed and found results; see [How a click is measured](#how-a-click-is-measured).

**Failures don't break the search.** If the suggestion cannot be worked out (for example, after a database error), the results show without it, and a warning is logged at most once a minute.

### How a click is measured

[Search reports](search-reports#did-you-mean) count, per query, the searches that showed a suggestion (**Shown**), those whose suggestion the visitor followed (**Accepted**) and those where the followed search found results (**Helped**). This is how a click is tied to the search that showed the suggestion:

1. **The showing search records its suggestion.** Every tracked search that shows a Did you mean line stores the suggested text with the search. Searches in preview and Page Builder edit mode are not tracked.
2. **The link names the showing search.** The Lucene Suite search results widget adds the showing search's id to the suggestion link as `dym`: `?q=bleached&dym=3f2b8c1e-5d4a-4c7b-9e21-0a6f1d2c3b4e`. In preview and Page Builder edit mode the link carries only `q`.
3. **The search the link opens is linked back** to the showing search when all of these hold:
   - it is on the same index;
   - it starts after the showing search, within the attribution window (default 1 hour);
   - the visitor followed the link on the site itself: like the `sid` of paging links, `dym` is read only on same-origin navigation, so a pasted, bookmarked or cross-site link is not credited;
   - `dym` holds a valid, non-empty GUID.

Anything else counts nowhere: the opened search is an ordinary new search, recorded and reported under its own text, and the showing search stays shown but not accepted. The opened search has its own id; its paging and filter links do not carry `dym`.

The attribution window applies to the whole site and can't be changed in the admin.

A developer changes it in the site's analytics configuration.
[Change the attribution window](configuration#analytics)
{: .developer }

### Measuring Did you mean on your own search page

A search page that renders its own results (an MVC controller, tag helpers, htmx or JavaScript) instead of the Lucene Suite search results widget gets **Shown** counted without any work: every search through `ISuiteSearchService` with `TrackAnalytics` on (the default) records the suggestion of its `SuiteSearchResponse.DidYouMean`. To count **Accepted** and **Helped** as well:

1. Build the suggestion link with the `SuiteSearchUrl.DidYouMeanParameter` parameter (`"dym"`, namespace `XperienceCommunity.Lucene.Suite.Widgets.Search`) set to the showing response's `SearchId`, formatted `"D"`.
2. On the search the link opens, set `SuiteSearchRequest.DidYouMeanOf` to that id.

An MVC controller (`Controllers/SearchController.cs`) with its view (`Views/Search/Index.cshtml`):

```csharp
using Microsoft.AspNetCore.Mvc;

using XperienceCommunity.Lucene.Suite.Search;
using XperienceCommunity.Lucene.Suite.Widgets.Search;

namespace MySite.Controllers;

public sealed record SearchPage(SuiteSearchResponse? Response, string? DidYouMeanLink);

public sealed class SearchController(ISuiteSearchService search) : Controller
{
    [HttpGet("/search")]
    public IActionResult Index(string? q, int page = 1, [FromQuery(Name = SuiteSearchUrl.DidYouMeanParameter)] Guid? didYouMeanOf = null)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return View(new SearchPage(null, null));
        }

        try
        {
            var response = search.Search(new SuiteSearchRequest
            {
                IndexName = "SiteSearch",
                Query = q,
                Page = page,
                // Credit the suggestion only when the visitor followed it on this site, as the Widgets do.
                DidYouMeanOf = Request.Headers["Sec-Fetch-Site"].FirstOrDefault() is null or "same-origin" ? didYouMeanOf : null,
            });

            // The link carries the id this search was recorded under, so a click on it counts as accepted.
            string? link = response.DidYouMean is { } didYouMean
                ? $"?q={Uri.EscapeDataString(didYouMean.Text)}&{SuiteSearchUrl.DidYouMeanParameter}={response.SearchId:D}"
                : null;
            return View(new SearchPage(response, link));
        }
        catch (ArgumentException)
        {
            return BadRequest();
        }
    }
}
```

```cshtml
@model MySite.Controllers.SearchPage

@if (Model.DidYouMeanLink is { } link)
{
    <p>Did you mean <a href="@link" rel="nofollow">@Model.Response!.DidYouMean!.Text</a>?</p>
}
```

For `bleachd`, the line links to `?q=bleached&dym=…` with the search's id; following it sends that id back as `DidYouMeanOf`.

- **The opened search is a new search.** Do not pass the showing search's id as its `SearchId`; `DidYouMeanOf` is the only link between the two.
- **Only `DidYouMeanOf` matters to analytics.** The parameter name is a convention: a page without the Widgets package can use the literal `dym`, and a JSON endpoint called by htmx or JavaScript can take the id however it likes, as long as the request it builds sets `DidYouMeanOf`. With the Widgets package, `SuiteSearchUrl.Parse(Request.Query, pageSize).DidYouMeanOf` reads the parameter too, and is null unless it is a valid, non-empty GUID.
- **The same-origin check is optional.** It keeps pasted and cross-site links from being credited, as on the widget's page. An id that matches no search that showed a suggestion on the same index within the attribution window counts nowhere either way.

### Setting when suggestions appear

![The Suggestions category of the Index settings page, with the fields Suggestion max results, Suggestion min input length and Did you mean below, each with its explanation text]({{ "/assets/images/did-you-mean/index-settings-field.png" | relative_url }})

1. Open **Site search → Indexes → (index) → Index settings**.
2. In the **Suggestions** category, enter a whole number from 0 to 1000 in **Did you mean below**:
   - **1** offers a suggestion only for searches with no results;
   - a higher number also covers searches with few results: **5** offers one for searches with 0 to 4 results;
   - **0** turns Did you mean off for the index;
   - leave it empty to use the site default, which the text under the field names (1 unless a developer changed it).
3. Select **Save**. You need the **Manage index settings** permission.

The next search on the index uses the new value, on every web-farm server.

A developer can change the site default for every index.
[Change the Did you mean site default](configuration#suggestions)
{: .developer }

### Did you mean in the query tester

Open **Site search → Indexes → (index) → Query tester** and search for a misspelled query. The summary card shows the line under **Total hits**: "Did you mean *suggestion*?", followed by where it came from, **from popular searches** or **from index terms**.

![Query tester summary card for "bleachd": Total hits 0, then "Did you mean bleached? from popular searches"]({{ "/assets/images/did-you-mean/query-tester-single.png" | relative_url }})

![Query tester summary card for "frenchpress": Total hits 0, then "Did you mean french press? from index terms"]({{ "/assets/images/did-you-mean/query-tester-split.png" | relative_url }})

- **Click the suggestion** to put it in the query box and search it. Focus moves to the query box.
- **Compare** shows the line in each column, worked out with that column's settings. Clicking a column's suggestion runs it as the query of both columns.
- **"Did you mean could not be computed."** is shown as a warning when the suggestion failed; the results are still correct.

![Query tester Compare mode for "espreso": the Baseline and Tuned columns both show Total hits 0 and "Did you mean espresso? from index terms"]({{ "/assets/images/did-you-mean/query-tester-compare.png" | relative_url }})

The tester uses the index's saved **Did you mean below** value, so a search with at least that many results shows no line. The **Typo tolerance** switch changes the result count, and with it whether a suggestion appears.

### What suggestions can reveal

Index-terms suggestions can use any word in the index's searched fields, which means any word of the content indexed in those fields. A word that is in the index but that you would not want to put in front of visitors, such as an internal code name or a misspelling in the content, can be offered as a correction.

To keep a word out of every suggestion of an index:

1. Open **Site search → Indexes → (index) → Blocked suggestions** and select **Block suggestion**.
2. Enter the word and choose **Contains words**.
3. Select **Save**. No suggestion that contains the word is offered any more, neither as Did you mean nor in the autocomplete.

The permission needed and the editor's rules are in [Blocking suggestions in the admin](#blocking-suggestions-in-the-admin).

### Configuration scenarios

The examples use **Did you mean below** = 1 (the default) unless the row says otherwise.

| Scenario | What the visitor sees | Query tester |
|---|---|---|
| A close popular search exists: `bleachd` finds nothing, and `bleached` is searched often | "Did you mean bleached?" above "0 results for “bleachd”" | "Did you mean bleached? from popular searches" |
| No close popular search, but the index holds the word: `espreso` | "Did you mean espresso?" | "Did you mean espresso? from index terms" |
| A missing space: `coldbrew` | "Did you mean cold brew?" | "Did you mean cold brew? from index terms" |
| An extra space: `Ethi opia` | "Did you mean ethiopia?" | "Did you mean ethiopia? from index terms" |
| An extra space in a short word: `web site` | No join, because `web` is shorter than **Minimum word length** | No join |
| The suggestion finds no more results than the visitor's text | No line (or the index-terms suggestion, if it finds more) | Same as the visitor |
| Nothing close in either source: `tanzanya` | Only "0 results for “tanzanya”" | No line |
| The suggestion is blocked | The blocked text is never offered. Another qualifying text may be offered instead, or nothing. | Same as the visitor |
| **Did you mean below** = 0 | No line, for any search | No line |
| **Did you mean below** raised to 5 | Searches with 0 to 4 results get a suggestion; searches with 5 or more results get none | Same as the visitor |
| Typo tolerance is on and already found results for the misspelling | No line, because the results reached the threshold | No line while the **Typo tolerance** switch is on |
| The index's searched fields use a stemming analyzer | Only suggestions from popular searches | Never "from index terms" |

### Related pages

- [Search reports](search-reports)
- [Rules and synonyms](rules-and-synonyms)
- [Widgets › Search box suggestions](widgets#search-box-suggestions)
- [Configuration › Suggestions](configuration#suggestions)
- [Widgets › Did you mean](widgets#did-you-mean)
