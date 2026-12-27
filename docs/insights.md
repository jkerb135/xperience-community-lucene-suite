---
title: Search insights
parent: Marketers
nav_order: 75
---

# Search insights

Reports show what visitors searched for. Insights tell you **what to fix first**. Each insight (a *finding*) names one search query, the problem with it, the numbers behind it and how many searches it affected. Findings are ranked by searches affected, so the top of the list is where a fix helps the most visitors.

Insights use the same data and the same date range as the [search reports](search-reports), so their numbers always match the query table.

## Where you see them

Open **Site search → Indexes → (index) → Search reports**. The **Fix these first** card lists the findings in a table, those that affect the most searches first, 10 to a page. Each row shows:

- **Query:** the query the finding is about;
- **Issue:** the kind of finding as a colored tag; hover it for what the kind means;
- **Affected:** a bar with the share of the query's searches the finding is about: without results (**No results**), with results but no click (**Results not clicked**), clicked far down the list (**Answer buried**), slow (**Slow**), or with the rate that got worse (**Got worse**). A longer bar is always a bigger problem;
- **Details:** one line with the numbers behind it; hover a cut-off line for all of it;
- **Already applies:** the synonyms and rules already in place for the query, each linked to its editor. Not listed: rules that apply to every search, and rules that need a filter or a contact group. The [Query tester](rules-and-synonyms#testing-in-the-admin) shows every rule that fires for a search;
- **Actions:** buttons for the fixes that suit it.

![The Fix these first card: 19 findings from 56 queries checked, in a table with the columns Query, Issue, Affected, Details, Already applies and Actions. bowl is first with Results not clicked at 97.5% and a link to the rule that already applies, lathe got worse at 28.2%, and pages 1 and 2 are under the table]({{ "/assets/images/admin/search-insights.png" | relative_url }})

| Finding | Buttons |
|---|---|
| **No results** | Open in query tester · Create rule · Add synonym |
| **Results not clicked** | Open in query tester · Create rule · Block suggestion |
| **Answer buried** | Open in query tester · Create rule |
| **Slow** | Open in query tester |
| **Got worse** | Open in query tester · Create rule · Add synonym |

The buttons work like the ones in the query table. *Add synonym* and *Create rule* open the editor with the query already filled in; nothing is saved until you save it there. A button you lack the permission for is shown disabled, with the reason.

Findings follow the page's **Source**, **Segment** and **Language** choices: with a [segment](search-reports#segment) chosen, they look only at that segment's searches.

When there are more than 10 findings, the pages under the table show the rest.

When there is no finding, for example on a small site or a short date range, the card says *No findings at your thresholds. Top queries without results:* and lists up to 10 queries. When no query went without results either, it says *Nothing needs attention in this period.*

## What insights look for

A query is checked only when it is shown by name in the reports, and only when it had at least 20 searches in the selected range. Browsing without a search term and the "(other)" row are never checked.

| Finding | What it means | Default threshold | Searches affected | Usual fix |
|---|---|---|---|---|
| **No results** | Visitors search for something the site doesn't seem to have. | At least 30 % of the searches found nothing. | The searches that found nothing. | Add a synonym that maps the visitors' words to yours, or create the missing content. |
| **Results not clicked** | Searches find results, but visitors don't click any of them. | Not a **No results** finding, and 10 % or fewer of the searches got a click. | The searches with results but no click. | Pin the page visitors are looking for to the top, or boost the right content with a rule. |
| **Answer buried** | Visitors find what they want, but only far down the list. | At least 5 searches with a click, and the average clicked position is 5 or lower down. | The searches with a click. | Pin the most-clicked result, or boost it with a rule. |
| **Slow** | Too many of these searches take too long. | More than 5 % of the searches took longer than 1 second. | The searches that took longer than 1 second. | Open it in the query tester: **Elapsed** shows how long it takes now, and turning off **Apply rules**, **Apply synonyms** and **Apply stopwords** in **Search settings** shows whether tuning adds to it ([Rules and synonyms › Results](rules-and-synonyms#results)). Very broad queries that match most of the index are often the cause. |
| **Got worse** | The query got worse than in the period before. | Compared with the previous period of the same length: the share of searches that found nothing rose by 10 points or more, or the share that got a click fell by 10 points or more. | The searches lost to the change: searches in the range × the change (120 searches and a 15-point drop in clicks = 18). | Check what changed: content that was removed or renamed, or a rule or synonym that was edited (the **Event log** application lists rule and synonym changes under source `LuceneSuite`). |

A query can have several findings at once, for example **No results** and **Slow**. It is never both **No results** and **Results not clicked**: when many searches find nothing, that is the problem to fix first.

### Small numbers are ignored

A finding needs at least 5 affected searches. This keeps chance results off the list: going from 0 to 2 no-result searches out of 20 is a 10-point rise, but it is 2 searches, so it is not reported.

For **Got worse**, the previous period must also have at least 20 searches of the query. The searches behind the change must add up to at least 5 over both periods. **Got worse** is not reported when the previous period starts before the first day with data (the reports call this a *partial* previous period).

## Fixes already in place

Each finding lists the synonyms that already change the query and the rules that already fire for it, so you can see whether something has been tried.

- Rules are checked against the query text alone, at the current time. A rule whose conditions also need a facet or a contact group is not shown, even if it fires for some visitors.
- If the rules or synonyms cannot be loaded, the findings are still shown, without this list, and the card says *Existing fixes could not be checked.*

## Insights come from history

Insights are calculated from past searches each time you open them; nothing is stored. A query you have just fixed stays on the list until the date range moves past the searches from before the fix. The fixes already in place are shown next to it, so you can tell it has been handled.

## Thresholds

The thresholds above (20 searches, 30 %, 10 %, 5 clicked searches, position 5, 1 second, 10 points, 5 affected searches) are the defaults. They apply to every index of the site, and at most 1,000 queries per range are checked and 200 findings listed. None of them can be changed in the admin.

A developer changes them in the site's configuration, for example lowering the bar on a small site or raising it on a large one.
[Change the insight thresholds](configuration#insights)
{: .developer }

### Related pages

- [Search reports](search-reports)
- [Rules and synonyms](rules-and-synonyms)
- [Configuration › Insights](configuration#insights)
- [Example store scenarios › Try it in the admin](example-store-scenarios#try-it-in-the-admin)
