---
title: Search reports
parent: Marketers
nav_order: 70
---

# Search reports

How the Site Search report numbers are defined. All of them are computed from the daily rollup, never from raw events, so a report shows only what the rollup kept: daily search and query rows, and daily item rows for the [top clicked items](#top-clicked-items).

## Days and ranges

- A report covers one index and an inclusive range of **UTC days**. The UTC day is the one on which a logical search started.
- The last day of the range may not be after today (UTC).
- The range may not be longer than the daily history the site keeps (default 25 months).
- **Previous period:** the range of equal length that ends the day before the range's first day. For example, 1–31 March compares with 29 January – 28 February.
- **Completeness:**
  - The last day the rollup job has finished is called the watermark. There is none before the first rollup.
  - Days after it, including today, are not final yet: the trend marks them as incomplete.
- **Partial previous period:**
  - The first data day is the earliest day with any data for the index.
  - When the previous period starts before that day, the previous period is partial and every delta is empty. A half-covered period would otherwise show growth that isn't real.

## Counts

Each count is a number of **logical searches**: the as-you-type requests that the rollup merged into one search (see [analytics-client-contract.md](analytics-client-contract)).

| Metric | Meaning |
|---|---|
| Searches | Logical searches |
| No-result searches | Searches whose results were empty |
| Submitted searches | Searches the visitor explicitly submitted |
| Clicked searches | Searches with at least one attributed click |
| Clicks | Attributed result clicks |
| Converted searches / Conversions | Searches with at least one attributed conversion / attributed conversions |
| Session-days | The sum of each day's distinct sessions. A session active on two days counts twice, so this is not a count of unique sessions. |

## Rates and deltas

| Rate | Formula |
|---|---|
| No-result rate | No-result searches ÷ Searches |
| CTR | Clicked searches ÷ Searches |
| Conversion rate | Converted searches ÷ Searches |
| Average click position | Sum of click positions (1-based) ÷ Clicks |
| Did you mean helped | Helped searches ÷ Shown searches (see [Did you mean](#did-you-mean)) |

- A rate with a zero denominator is shown as empty, never as 0.
- **Delta:** (current − previous) ÷ previous, for counts and rates alike. It is empty when the previous value is empty or 0, or when the previous period is partial.

## Queries and "(other)"

- **Surfacing rule:** a query is named only when, over **all retained history** of the index, it has at least 5 searches on at least 2 distinct days.
  - The browse query (empty text, flagged as browse) is treated like any other text.
  - Because the rule looks at all history, a query can appear by name in a range where it had fewer searches than the threshold.
- Everything else in the range is summed into one **(other)** row. That includes queries below the threshold and rows the retention job has already folded into "(other)". The (other) row is never sorted or paged together with the named rows.
- **Text equality:** whether two texts are the same query is decided by the database collation. On the default case-insensitive collation, "Coffee" and "coffee" are one query.

The surfacing threshold and the 25 months of kept history apply to the whole site and can't be changed in the admin.

A developer changes them in the site's analytics configuration, for example to name queries sooner on a small site.
[Change the surfacing threshold and history length](configuration#analytics)
{: .developer }

**Sort orders** (ties are broken by query text, ordinal ascending):

- **Searches:** most first.
- **No results:** most first; only queries with at least one no-result search.
- **Lowest CTR:** lowest first.
- **Slowest:** highest p95 latency first.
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
- **Source:** the daily rollup also stores how many of the shown, accepted and helped searches had a suggestion from popular searches rather than from index terms. The report page does not show that split.
- **When the data starts:** Did you mean is measured from analytics schema version 13 on. Days rolled up before the upgrade count 0 and are not backfilled. Retention folds the counts into "(other)" with the other counts of a folded query, without its suggestion text.

## Latency percentiles

Each search's latency is stored in a fixed histogram:

| Bucket | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 |
|---|---|---|---|---|---|---|---|---|---|---|
| Upper bound | 10 ms | 25 ms | 50 ms | 100 ms | 250 ms | 500 ms | 1 s | 2.5 s | 5 s | overflow |

- **Percentile p:** take the histogram summed over the range, then report the upper bound of the first bucket whose cumulative count reaches ⌈p × total⌉. A p95 of "250 ms" therefore means "95 % of searches took 250 ms or less".
- **Overflow:** a percentile that lands in bucket 9 is shown as "over 5 s".
- **Empty histogram:** no percentile is reported.
- **Resolution:** results are limited to the bucket edges.

## On the report page

**Site search → an index → Search reports** shows these numbers for the chosen period.

- **Metric tiles:** each tile shows a metric, its change from the previous period and a sparkline of its daily values in the period. Select a tile to chart that metric. The **Did you mean helped** tile is described [below](#did-you-mean-helped-tile).
- **Search terms:** the query table. **Top**, **No results**, **Lowest CTR**, **Slowest** and **Did you mean** choose the sort order (Top is the *Searches* order above). **Did you mean** also changes the columns; see [The Did you mean view](#the-did-you-mean-view). The Searches, No results and CTR columns show a data bar next to the number: Searches is relative to the largest count on the page; No results and CTR are rates from 0 to 100 %.
- **Rows per page:** 10, 25 (the default) or 50. The choice is kept per index, with the period, sort and page, for the browser tab's session.
- **No searches:** when the period has no searches, the page shows **No searches in this period** with an **Open query tester** button. Searches made in the query tester are not tracked, so they never fill a report.
- **Load failures:** when the report cannot be loaded, the last loaded report stays on screen, with its charts and bars faded and a **Retry** button. When only the query table fails, the last loaded table stays; change the sort or period to retry.

### Did you mean helped tile

The **Did you mean helped** tile, in the **Quality** group, shows the share of searches with a Did you mean suggestion where the visitor took the suggestion and found results: Helped ÷ Shown over the period (see [Did you mean](#did-you-mean)).

- **Fewer than 30 shown searches:** the tile shows the counts, for example **4 of 12 searches**, instead of the change from the previous period. So few searches make a rate and its change unreliable.
- **No shown searches:** the tile shows **—** and **No suggestions shown**.
- **Measured since:** when the period starts before the first day the index recorded a shown suggestion, the tile's tooltip ends with **Measured since** and that day. Earlier days count 0, so the tile covers only part of the period.

### The Did you mean view

Select **Did you mean** in **Search terms** to list the queries that showed a suggestion in the period (card title *Queries that got a Did you mean*), most shown first.

| Column | Meaning |
|---|---|
| Query | The query the visitor typed |
| Suggested | The suggestion shown in the most searches of the period. When other suggestions were shown on some days, **+n more** follows it, and its tooltip lists them (*Also suggested: …*), most shown first. |
| Shown | Shown searches, with a data bar relative to the largest value on the page |
| Accepted | Accepted ÷ Shown, with a data bar |
| Helped | Helped ÷ Shown, with a data bar |
| Actions | **Open in query tester**, **Create rule** and **Add synonym** for the query, and **Block suggestion** for the suggested text |

- **Fewer than 10 shown searches:** Accepted and Helped show the counts, for example **1 of 4**, without a bar.
- **Same threshold as the other views:** only [named queries](#queries-and-other) are listed. When queries below the threshold showed suggestions too, a line under the table gives their number: **(other): *n* more searches with a suggestion from queries below the reporting threshold**.
- **Block suggestion** keeps the suggested text out of the index's suggestions, both Did you mean and autocomplete: it adds the text as an **Exact query** entry of the index's [blocklist](suggestions#blocklist), not the query. It needs Site Search → **Manage synonyms**; without it the button is disabled with the tooltip *Requires Site Search → Manage synonyms*. A row without a suggested text has no **Block suggestion** button.
- **No rows:** when Did you mean is off for the index (its effective **Did you mean below** is 0), the view says **Did you mean is off for this index. Turn it on in Index settings → Did you mean below.**, where **Index settings** opens the index's settings page. Otherwise it says **No search got a Did you mean suggestion in this period.**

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
- **When the data starts:** per-item rows are recorded from analytics schema version 8 on. Days rolled up before the upgrade have no item rows and are not backfilled, so a period reaching back before the upgrade shows only the items clicked since. Retention removes item rows on the same schedule as the search rows.
- **Sorting:** select the **Clicked searches**, **Conversions** or **Avg. position** header to sort by it. Clicked searches and conversions sort most first, average position lowest first with empty positions last; ties are broken by item GUID. Clicked searches is the default.
- **Show all** opens the **All clicked items** side panel with the same columns for every item in the period, starting from the card's sort. Show 10, 25 (the default) or 50 items per page. Closing the panel returns focus to **Show all**.
- **No data:** when no item was clicked or converted on in the period, the card shows **No clicked items in this period.** and no **Show all** button.
- **Load failures:** when the items cannot be loaded, the card says **The clicked items could not be loaded. The last loaded items are shown.**, keeps the last loaded rows faded, and offers **Retry**.

**Pin in a new rule** and **Hide in a new rule** open **Create rule** for the same index with the item already added under **Pinned items**, at position 1, or under **Hidden items**. Nothing is saved: choose the rule's conditions and save it yourself (see [Rules and synonyms](rules-and-synonyms#the-rule-form)). The actions are disabled, with the reason in their tooltip, without Site search → **Manage rules** (*Requires Site Search → Manage rules*) or for an item no longer in the index (*The item is no longer in this index*).

The **Fix these first** card on the same page is described in [Search insights](insights).

## Demo history

A new site has no searches to report. For a development or demo database, the reports, insights and suggestions can be filled with plausible generated history; this can't be done in the admin, and it must never be done on a production database.

A developer runs the seed runner from the repository's test project against the demo database.
[Seed demo search history](demo-data#run-the-seed-runner)
{: .developer }

### Related pages

- [Search insights](insights)
- [Rules and synonyms](rules-and-synonyms)
- [Query suggestions](suggestions)
