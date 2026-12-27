---
title: Search reports
parent: Marketers
nav_order: 70
---

# Search reports

What the numbers on the **Search reports** tab of the **Site search** application mean. Open it from **Site search → Indexes → (index)**, or with the **Search reports** row action on Kentico's own Lucene index listing. Once a day is over, the site adds up its searches, clicks and conversions into daily totals per query and, for the [top clicked items](#top-clicked-items), per item. The reports read only those totals.

A developer can look up how the totals are made and compared.
[How the numbers are computed](analytics-from-code#how-the-numbers-are-computed)
{: .developer }

A developer can also put these numbers on a dashboard beside the site's other reports.
[Set up the search dashboard](search-dashboard#install)
{: .developer }

## Days and ranges

- A report covers one index and an inclusive range of **UTC days**. The UTC day is the one on which a logical search started.
- The last day of the range may not be after today (UTC).
- **Presets** (7 days, 30 days, 90 days, 12 months) end yesterday (UTC). To include today, choose **Custom** and end the range today. A custom range loads shortly after you stop typing; one the reports can't show stays in the field with the reason under it.
- **When a day appears:** a day's searches reach the reports once the day is complete: with the default settings, between 02:05 and 02:20 UTC the next day. Until then the day shows no searches, so today's searches never appear today, whatever range you choose.
- The range may not be longer than the daily history the site keeps (default 25 months).
- **Previous period:** the range of equal length that ends the day before the range's first day. For example, 1–31 March compares with 29 January – 28 February.
- **Completeness:**
  - A day is final once its totals are in the reports.
  - Days that are not final yet, including today, are dashed in the trend chart (*Not final yet*), and a note above the numbers says *Recent days are not final*.
- **Partial previous period:**
  - The first data day is the earliest day with any data for the index.
  - When the previous period starts before that day, the previous period is partial: a note says *No comparison*, and so does every tile instead of its change. A half-covered period would otherwise show growth that isn't real.

## Counts

Each count is a number of **logical searches**: everything a visitor types, pages through and filters while looking for one thing counts as one search, not one per keystroke.

| Metric | Meaning |
|---|---|
| Searches | Logical searches |
| No-result searches | Searches whose results were empty |
| Clicked searches | Searches with at least one attributed click |
| Clicks | Attributed result clicks |
| Converted searches / Conversions | Searches with at least one attributed conversion / attributed conversions |
| Session-days | The sum of each day's distinct sessions. A session active on two days counts twice, so this is not a count of unique sessions. |

## Rates and deltas

The name in brackets is the one in the **Search terms** table, where it differs from the tile's.

| Rate | Formula |
|---|---|
| No-result rate (*No results*) | No-result searches ÷ Searches |
| Click-through rate (*CTR*) | Clicked searches ÷ Searches |
| Conversion rate | Converted searches ÷ Searches |
| Avg. click position | Sum of click positions (1-based) ÷ Clicks |
| Did you mean helped | Helped searches ÷ Shown searches (see [Did you mean](#did-you-mean)) |

- A rate that has nothing to divide by, for example the click-through rate of a period without searches, is shown as **—**, never as 0.
- **Change from the previous period**, on each tile:
  - **Counts** show the change in percent: 120 searches after 100 is *+20.0 % vs previous period*.
  - **Rates** show the change in percentage points: a click-through rate of 15 % after 12 % is *+3.0 pp vs previous period*.
  - **Avg. click position** shows the change in positions: 2.5 after 3.0 is *−0.5 vs previous period*.
  - *No previous data* means the previous period has no value to compare with (for a count, also when it was 0).

## Queries and "(other)"

- **Surfacing rule:** a query is named only when, over **all retained history** of the index, it has at least 5 searches on at least 2 distinct days.
  - The browse query (empty text, flagged as browse) is treated like any other text.
  - Because the rule looks at all history, a query can appear by name in a range where it had fewer searches than the threshold.
- Everything else in the range is summed into one **(other)** row. That includes queries below the threshold and old, rare queries whose texts the site no longer keeps. The (other) row is never sorted or paged together with the named rows.
- **Same text:** capital letters make no difference, so "Coffee" and "coffee" are one query.

The surfacing threshold and the 25 months of kept history apply to the whole site and can't be changed in the admin.

A developer changes them in the site's analytics configuration, for example to name queries sooner on a small site.
[Change the surfacing threshold and history length](configuration#analytics)
{: .developer }

**Sort orders** (queries with the same number are listed in alphabetical order):

- **Top:** most searches first.
- **No results:** most first; only queries with at least one no-result search.
- **Lowest CTR:** lowest first.
- **Slowest:** highest [p95](#response-times) first.
- **Did you mean:** most shown searches first; only queries with at least one search that showed a [Did you mean](#did-you-mean) suggestion.

## Did you mean

When a search finds too few results, the results page can offer one corrected search, "Did you mean *suggestion*?" (see [Query suggestions › Did you mean](suggestions#did-you-mean)). The reports count, per query, how often that happened and whether it helped:

| Count | Meaning |
|---|---|
| Shown | Searches that showed a Did you mean suggestion |
| Accepted | Shown searches whose suggestion the visitor followed |
| Helped | Accepted searches where the search the suggestion opened found at least one result |

- **Where it is counted:** on the row of the query the visitor typed, on the day the showing search started. A click on "Did you mean *bleached*?" after a search for `bleachd` counts on the `bleachd` row.
- **Once per search:** each count is at most 1 per logical search, however many pages showed the suggestion or however often the visitor followed it.
- **What counts as following it:** a search opened from the suggestion link of the Lucene Suite search results widget, on the same index, after the search that showed it and within the attribution window (default 1 hour). A search that cannot be linked back this way counts nowhere; it is still an ordinary search. How the link is recognized is described in [Query suggestions › How a click is measured](suggestions#how-a-click-is-measured).
- **The followed search is a search too:** the search the suggestion opened is counted under its own text (`bleached`) in Searches and every other count, like any other search.
- **Suggestion text:** stored like query text, with emails and long digit runs replaced by `{email}` and `{number}`. For each query and day only the suggestion shown in the most searches is kept.
- **When the data starts:** on the day the Suite was installed, or upgraded to a version that records Did you mean. Earlier days count 0. When an old, rare query moves into "(other)", its counts move with it, without the suggestion text.

## Response times

The **Response time** tile shows how long searches took, as three figures and a chart of the searches in each step:

| Number | Meaning |
|---|---|
| **Median** | Half of the searches took at most this long |
| **p95** | 95 of 100 searches took at most this long |
| **p99** | 99 of 100 searches took at most this long |

- **Steps:** times are counted in steps, so a number is one of *≤ 10 ms*, *≤ 25 ms*, *≤ 50 ms*, *≤ 100 ms*, *≤ 250 ms*, *≤ 500 ms*, *≤ 1 s*, *≤ 2.5 s*, *≤ 5 s* or *over 5 s*. A p95 of *≤ 250 ms* means that 95 of 100 searches took 250 ms or less.
- **Chart:** the bars under the figures count the searches in each step.
- **Per query:** the **p95** column of **Search terms** shows it for each query.
- **No times:** the tile shows **—** when the period has no searches with a known response time.

## On the report page

**Site search → Indexes → (index) → Search reports** shows these numbers for the chosen period.

![The Search reports tab for the last 30 days: the date range with its comparison period, the Key metrics tiles with No-result rate selected, the line chart of the rate per day beside the Search funnel from 2,247 searches to 38 converted, and the round filter button at the bottom left]({{ "/assets/images/admin/search-reports-overview.png" | relative_url }})

- **Filter:** the round button with a funnel at the bottom left opens the **Filters** panel with [Source](#source), [Segment](#segment) and [Language](#language). Nothing changes until you select **Apply**. The filters in use are listed under the date range; select the cross on one to take it out, or **Clear all**. The button shows only when the index has something to choose between.
- **Table and CSV:** the chart tiles have two small buttons. **Show as table** lists the chart's numbers, and **Export as CSV** downloads them for the chosen period and filters. In the file a rate is a fraction, so 12.9 % is `0.129`.
- **Key metrics:** each tile shows a metric, what it measures, its change from the previous period and a sparkline of its daily values in the period. Hover a day in the chart below the tiles for its value and the 7-day rolling average. The **Volume** tiles are **Searches** and **Session-days**; the **Quality** tiles are the [rates](#rates-and-deltas). Select a tile to chart that metric per day, where **Show breakdown** compares the days of the period. Some tiles also [list the queries behind the number](#from-a-tile-to-its-queries). The **Did you mean helped** tile is described [below](#did-you-mean-helped-tile).
- **Search terms:** the query table. **Top**, **No results**, **Lowest CTR**, **Slowest** and **Did you mean** choose the [sort order](#queries-and-other). **Did you mean** also changes the columns; see [The Did you mean view](#the-did-you-mean-view). The Searches, No results and CTR columns show a data bar next to the number: Searches is relative to the largest count on the page; No results and CTR are rates from 0 to 100 %.
- **Search funnel:** how many searches reach each step; see [Search funnel](#search-funnel).
- **Source:** counts only the searches of one search or search box; see [Source](#source).
- **Segment:** counts only the searches of one [report segment](segments); see [Segment](#segment).
- **Language:** counts only the searches made in one content language; see [Language](#language).
- **Table size:** 10, 25 (the default) or 50 queries per page. The choice is kept per index, with the period, source, segment, language, sort and page, for the browser tab's session.
- **Add as suggestion:** the light bulb on a query's row opens the index's **Add suggestion** page with the query filled in; see [Query suggestions › Managing suggestions in the admin](suggestions#managing-suggestions-in-the-admin).
- **No searches:** when the period has no searches, the page shows **No searches in this period** with an **Open query tester** button. Searches made in the query tester are not tracked, so they never fill a report.
- **Load failures:** when the report cannot be loaded, the last loaded report stays on screen, with its charts and bars faded and a **Retry** button. When only the search terms fail, the last loaded table stays, with its own **Retry** button.

### From a tile to its queries

Selecting one of these tiles also switches **Search terms** to the view that lists the queries behind it:

| Tile | View |
|---|---|
| Searches, Session-days | **Top** |
| No-result rate | **No results** |
| Click-through rate | **Lowest CTR** |
| Did you mean helped | **Did you mean** |

A line above the table then names the tile, for example **Showing queries for: No-result rate**, with a **Show all queries** button that goes back to **Top**. The **Conversion rate** and **Avg. click position** tiles only change the chart.

### Search funnel

The **Search funnel** tile shows where searches stop, step by step:

| Step | Searches counted |
|---|---|
| **Searches** | All searches in the period |
| **With results** | Searches that found at least one result |
| **Clicked** | Searches with at least one result click |
| **Converted** | Searches followed by a conversion; shown only when the period has one |

- **Share that went on:** the list beside the funnel gives each step's count and the share that reached it from the step before, such as **With results 1,945**, *86.6% found results*. Hover a step of the funnel for the number that did not.
- **Converted is a share of all searches**, not of the clicked ones: a conversion counts for its search with or without a click.
- **Period, source and language:** the funnel follows all three, like the tiles.

### Source

![The Filters panel, with Clear all, Cancel and Apply at the bottom, and the Source menu open: All searches is selected, then Page searches, Burl, Header search, JavaScript search, Journal finder, Journal sections, Shop sections and Store]({{ "/assets/images/admin/search-reports-source.png" | relative_url }})

Every recorded search keeps the name of the search that answered it, and **Source** lists those names in alphabetical order:

- A search created under [Searches](searches) or declared in the site's code has its own name, on every page and search address that uses it.
- Any other search address in the site's code, used for example by a search box or an app, has the name its developer gave it, or its path (such as `/api/store`) when it has none.
- A search a chat assistant runs has the name its developer gave the assistant, such as **Burl** in the example store. Its search term is the visitor's question, with emails and long numbers replaced, as for the search box.

| Choice | Searches counted |
|---|---|
| **All searches** (the default) | Every search |
| **Page searches** | Only searches recorded without a name: those the site's own search code records without giving one, and those recorded before names were kept. Searches in the Suite's search widgets are not here but under their search's name. |
| A name | Only that search's searches |

- **When it shows:** only when the index has searches with a name within the days the reports keep (25 months by default; a developer sets this as the [daily retention](configuration#analytics)). A search that was renamed, deleted or used only for a test stays in the list until its last day is that old. When a chosen name has no searches left in those days, the page goes back to **All searches**.
- **Counted once:** a search the visitor starts in one place and finishes in another, such as typing in a search box and then pressing Enter, counts under the place where it started.
- **What follows the choice:** the tiles, chart, funnel, response times, search terms, top clicked items and **Fix these first**. Which queries are named in the search terms does not change: a query is named when it meets the threshold over all sources ([Queries and "(other)"](#queries-and-other)), and the source's other searches are its **(other)** row.

### Segment

**Segment**, after **Source**, reads the searches of one [report segment](segments) at a time:

| Choice | Searches counted |
|---|---|
| **All searches** (the default) | Every search |
| A segment, by its name | Only the searches the segment matched. A disabled segment is listed as *Name (off)* and still shows the searches from while it was enabled. |

A segment's search terms, findings and top items list only rows with at least 5 of its searches (`MinSegmentRowSearches`); smaller search terms count in *(other)*. See [Segments › Read a segment's numbers](segments#read-a-segments-numbers).

- **When it shows:** only when the site has at least one segment. Segments are listed by name, after **All searches**.
- **Recorded since:** under the choice, *Recorded since {date} (UTC)* says when the segment started counting; a segment that was never enabled says *Not recorded yet: this segment has never been enabled.*
- **Before that date:** when the period starts before **Recorded since**, a note says *Days before {date} have no data for this segment: it started counting searches that day.* The days before are zero for the segment, not missing searches.
- **What follows the choice:** everything **Source** changes, as listed under [Source](#source), and **Fix these first** ([Search insights](insights)). Which queries are named in the search terms does not change: a query is named when it meets the threshold over all searches, and the segment's other searches are its **(other)** row.
- **Combined with the others:** **Source** and **Language** narrow the segment's searches further.
- **Deleted segments:** a segment deleted while chosen is gone from the list on the next load, and the page goes back to **All searches**.
- **What it shows:** only the segment's name and counts, never the visitors it matched. Viewing needs Site search → **View**, like the rest of the page.

### Language

On an index with pages in several languages, every search is recorded in the language of the page it was made on, and **Language** reads one language at a time:

| Choice | Searches counted |
|---|---|
| **All languages** (the default) | Every search |
| A language, by its name in **Languages** | Only the searches made in that language |
| **No language recorded** | Only searches recorded without a language: those made before languages were kept, and those the site's code runs over every language. Listed only when there are any. |

- **When it shows:** only when the searches of the index split into more than one of these choices within the days the reports keep (25 months by default, the [daily retention](configuration#analytics)): two languages, or one language and searches without one. An index with one language records no language, so it never shows the choice.
- **Deleted or renamed languages:** a language that was deleted, or whose code name changed, in **Languages** stays in the list under its old code name until its last day is that old, so its searches can still be read.
- **What follows the choice:** everything **Source** changes, as listed under [Source](#source). Which queries are named in the search terms does not change: a query is named when it meets the threshold over all languages, and the language's other searches are its **(other)** row.
- **Open in the query tester:** a query row's or finding's **Open "…" in the query tester** searches the query in the chosen language, as a visitor of a page in that language searches it ([Test in one language](rules-and-synonyms#test-in-one-language)). With **All languages** or **No language recorded**, it searches every language.
- **Kept like the source:** when the chosen language has no searches left in the days the reports keep, the page goes back to **All languages**.

### Did you mean helped tile

The **Did you mean helped** tile, in the **Quality** group, shows the share of searches with a Did you mean suggestion where the visitor took the suggestion and found results: Helped ÷ Shown over the period (see [Did you mean](#did-you-mean)).

- **Fewer than 30 shown searches:** the tile shows the counts, for example **4 of 12 searches**, instead of the change from the previous period. So few searches make a rate and its change unreliable.
- **No shown searches:** the tile shows **—** and **No suggestions shown**.
- **Measured since:** when the period starts before the first day the index recorded a shown suggestion, the tile shows **Measured since** and that day. Earlier days count 0, so the tile covers only part of the period.

### The Did you mean view

Select **Did you mean** in **Search terms** to list the queries that showed a suggestion in the period (card title *Queries that got a Did you mean*), most shown first.

![The Search terms card in the Did you mean view, titled Queries that got a Did you mean: the columns Query, Suggested, Shown, Accepted, Helped and Actions, gogue suggested as gouge in 20 shown searches at the top, rows under 10 shown searches with counts such as 1 of 8 instead of bars, four actions on each row, and the (other) line under the table]({{ "/assets/images/admin/search-reports-did-you-mean.png" | relative_url }})

| Column | Meaning |
|---|---|
| Query | The query the visitor typed |
| Suggested | The suggestion shown in the most searches of the period. When other suggestions were shown on some days, **+n more** follows it, and its tooltip lists them (*Also suggested: …*), most shown first. |
| Shown | Shown searches, with a data bar relative to the largest value on the page |
| Accepted | Accepted ÷ Shown, with a data bar |
| Helped | Helped ÷ Shown, with a data bar |
| Actions | **Open in query tester** and **Create rule** for the query, **Add synonym** for the query and the suggested text together, and **Block suggestion** for the suggested text |

- **Fewer than 10 shown searches:** Accepted and Helped show the counts, for example **1 of 4**, without a bar.
- **Same threshold as the other views:** only [named queries](#queries-and-other) are listed. When queries below the threshold showed suggestions too, a line under the table gives their number: **(other): *n* more searches with a suggestion from queries below the reporting threshold**.
- **Block suggestion** keeps the suggested text out of the index's suggestions, both Did you mean and autocomplete: it adds the text as an **Exact query** entry of the index's [blocklist](suggestions#blocklist), not the query. It needs Site search → **Manage synonyms, stopwords and suggestions**; without it the button is disabled with the tooltip *Requires Site search → Manage synonyms, stopwords and suggestions*. A row without a suggested text has no **Block suggestion** button.
- **No rows:** when Did you mean is off for the index (its effective **Offer Did you mean below (results)** is 0), the view says **Did you mean is off for this index. Turn it on in Index settings → Offer Did you mean below (results).**, where **Index settings** opens the index's settings page. Otherwise it says **No search got a Did you mean suggestion in this period.**

### Top clicked items

The **Top clicked items** card shows what visitors open from the results: the 10 items with the most clicked searches in the period. Above the table, a summary line gives the number of items and their clicked searches and conversions in the period.

| Column | Meaning |
|---|---|
| Item | The item's title. An item that is no longer in the index shows its item GUID and a **Not in this index** tag; it stays in the list, so the totals still add up. |
| Content type | The item's content type, or **—** when it is no longer in the index |
| Clicked searches | Logical searches with a counted click on the item, with a data bar relative to the largest value in the table |
| Avg. position | Sum of the item's click positions (1-based) ÷ its clicked searches, to one decimal; **—** when it has no clicked searches |
| Conversions | Counted conversions on the item, whether or not it was clicked |
| Actions | **Pin in a new rule** and **Hide in a new rule** (see below) |

- **What counts:** clicks and conversions are attributed exactly as for the query table, so a search counts once per item however many times that item was clicked. Summed over all items, clicked searches equal the period's Clicks and conversions equal its Conversions (see [Counts](#counts)). Items with neither a click nor a conversion in the period are left out.
- **When the data starts:** on the day the Suite was installed, or upgraded to a version that records clicked items. A period that reaches back further shows only the items clicked since. The numbers per item are kept as long as the other daily history.
- **Sorting:** select the **Clicked searches**, **Conversions** or **Avg. position** header to sort by it. Clicked searches and conversions sort most first, average position lowest first with empty positions last. Clicked searches is the default.
- **Show all** opens the **All clicked items** side panel with the same columns for every item in the period, starting from the card's sort. Show 10, 25 (the default) or 50 items per page. Closing the panel returns focus to **Show all**.
- **No data:** when no item was clicked or converted on in the period, the card shows **No clicked items in this period.** and no **Show all** button.
- **Load failures:** when the items cannot be loaded, the card says **The clicked items could not be loaded. The last loaded items are shown.**, keeps the last loaded rows faded, and offers **Retry**.

**Pin in a new rule** and **Hide in a new rule** open **Create rule** for the same index with the item already on the **Pin** card, at position 1, or on the **Hide** card. Nothing is saved: choose the rule's conditions and save it yourself (see [Rules and synonyms](rules-and-synonyms#the-rule-form)). The actions are disabled, with the reason in their tooltip, without Site search → **Manage rules** (*Requires Site search → Manage rules*) or for an item no longer in the index (*The item is no longer in this index*).

The **Fix these first** card on the same page is described in [Search insights](insights).

### AI review

**Review with AI** asks the site's AI chat service for a second opinion on the report. The button shows only to users with the Site search **Manage relevance grades** permission, when the index has **Allow AI review in Search reports** on ([Index settings › AI review](index-settings#ai-review)) and the site has an AI chat service. It opens the **AI review** side panel:

1. Under **Review**, choose what to look at:
   - **No-result searches**: the searches of the period that found nothing, each sorted into **Typo**, **Missing synonym**, **Missing content** or **Out of scope**.
   - **Synonym ideas**: synonyms that would help the period's searches without results or clicks.
   - **Suggestions to block**: suggestions visitors may see as they type that are offensive, show personal data or touch a sensitive topic.
2. Check the **Date range** and **Segment** shown in the panel. They are the report's; change them on the report page. **Suggestions to block** uses the language chosen on the report, not the range or segment.
3. Select **Run**. A review can take a few seconds; **Cancel** stops it.

![The AI review side panel after a No-result searches run for the last 30 days and all searches: rows such as gogue (22 searches, Typo, suggestion gouge), job openings (Missing synonym), wifi password, pizza delivery and returns policy (Missing content), and parking and shipping costs (Out of scope), each with its row actions]({{ "/assets/images/admin/search-reports-ai-review.png" | relative_url }})

The results are suggestions only. Nothing changes until you act on a row, and a review is not stored: close the panel or choose another review and it is gone. Check each row before you act on it: in the example above, the AI service also proposed *sedeary* for *seady*, where *steady* was meant.

| Review | Columns | Row actions |
|---|---|---|
| No-result searches | Search, Searches (without results), Kind, Suggestion (the corrected spelling, the other word, or the topic) | **Open in query tester**; **Add synonym** for typos and missing synonyms, with the suggestion as a second term; **Create rule** for the others |
| Synonym ideas | Terms, Kind (**Two-way** or **One-way**), Searches it would fix | **Add synonym** opens **Create synonym** with the terms filled in. For a one-way idea, set **Kind** and the input words yourself. |
| Suggestions to block | Suggestion, Reason | **Block suggestion**, after you confirm, adds it to the index's [blocklist](suggestions#blocklist) |

- Below the no-result searches, **Content gaps** lists the searches the site has no content for. **Copy as text** copies the list, one search per line, for a content brief.
- Synonym ideas are checked like a synonym you type: an idea with too many or too long terms, or one the index already has, is not shown.
- When the AI service fails or takes too long, the panel says **The AI service did not answer. Try again.**
- The actions need the same permissions as in the query table: **Add synonym** and **Block suggestion** need Site search → **Manage synonyms, stopwords and suggestions**, **Create rule** needs **Manage rules**.

The panel says what leaves the site: the search texts, with email addresses and long numbers removed, and their counts. Names a visitor typed are sent as typed.

AI review needs an AI chat service set up in the site's code.
[Ask a developer to set up AI review](chat-features#ai-review)
{: .developer }

## The same numbers in the site's code

The site can show these numbers outside the admin, for example on an internal dashboard. This needs code.
[Ask a developer to read search metrics in code](analytics-from-code#read-search-metrics)
{: .developer }

## Demo history

A new site has no searches to report. For a development or demo database, the reports, insights and suggestions can be filled with plausible generated history; this can't be done in the admin, and it must never be done on a production database.

A developer runs the seeder from the repository against the demo database.
[Seed demo search history](demo-data#run-the-seeder)
{: .developer }

### Related pages

- [Search insights](insights)
- [Rules and synonyms](rules-and-synonyms)
- [Query suggestions](suggestions)
