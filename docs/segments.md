---
title: Report segments
parent: Marketers
nav_order: 72
---

# Report segments

A segment names a group of visitors, such as *Signed-in members* or *Wholesale buyers*, so search reports can show how that group searches. A segment is a set of conditions, written with the same editor as a [rule's conditions](rules-and-synonyms#conditions), without actions.

Segments are global: one list for the whole site, not one per index.

## Open the segments

In the admin, open **Site search → Segments**, next to **Indexes**. The listing shows each segment's name, whether it is enabled, its conditions in words, and **Recorded since (UTC)**: the date the segment was first enabled, or *Not yet*.

| Task | Permission |
|---|---|
| See the list and open a segment read-only | Site search → **View** |
| Create, edit, enable, disable and delete segments | Site search → **Manage report segments** |

Without **Manage report segments**, the listing has no **New segment** button and no delete action, and a segment opens read-only. The server checks the permission on every save, check and delete, so hidden buttons are not the only guard.

## Create a segment

Select **New segment**, then fill in:

- **Name**: what reports call the segment, up to 200 characters.
- **Enabled**: whether searches are counted for the segment.
- **Conditions**: the visitors the segment describes, in Any/All groups like a rule's. A search belongs to the segment when the conditions match, as they would for a rule on the same search.

Every condition a rule can use works in a segment, the built-in ones and those your developers registered, except *Query matches a field value*: it reads the searched index's fields, and a segment belongs to no index. Saving a segment that has one is refused at that condition with *Segments can't use this condition.* Saving checks the conditions as a rule's save does, so a contact group or member role that doesn't exist is refused at its field.

Useful conditions for segments:

- *Contact group*: visitors in a contact group, for example `HeartwoodSearchers`.
- *Signed-in member* and *Member is in role*: visitors signed in as members, or members with a role. See [Rules and synonyms › Members](rules-and-synonyms#members).
- *Query text* and *Facet value*: searches for a topic, or within a category.

## Enable, disable and delete

At most **20** segments can be enabled at a time. Enabling a 21st is refused with *At most 20 segments can be enabled. Disable another segment first.*; it can still be saved disabled. If more are enabled anyway, for example by a CI/CD restore, searches are matched against the 20 with the lowest IDs and a warning names the IDs of the others.

**Recorded since** is set the first time a segment is saved enabled and never moves afterward: disabling a segment and enabling it again keeps its start date, so reports can tell when counting began.

Delete a segment with the delete action on its row. The confirmation names the segment; its report data is deleted with it. Rules and searches are not affected.

## Which searches a segment counts

Every recorded search is matched against the enabled segments once it is answered, and the search's row keeps the IDs of the segments it matched. A search the suite does not record (an untracked search, a bot, a prefetch, the admin's own searches and previews) is matched against nothing.

- A segment counts a search when its conditions match it, as a rule's would. *Signed-in member*, *Member is in role* and *Contact group* conditions read the visitor only when an enabled segment has one.
- A search recorded from the site's own code with `ISearchEventRecorder.Record` is matched with its index, text and language, without facets.
- Developers' conditions share one time budget per search, `LuceneSuite:Analytics:SegmentBudget` (30 ms by default; see [Configuration](configuration)). A condition that throws, isn't registered, or is still running when the budget ends leaves its segment unmatched for that search, and a warning is logged at most once a minute, naming only the segment ID and the condition type. The search is recorded either way.
- Matching starts when a segment is enabled; searches before **Recorded since** are not matched again.
- A logical search (the requests merged while a visitor types and pages) counts toward the segments its first request matched, and its clicks and conversions count with it.
- The daily rollup keeps each segment's counts beside the counts of all searches, so a segment's numbers outlive the raw searches, which are deleted after 48 hours. Suggestions and A/B test results count all searches.

## Read a segment's numbers

1. Open **Site search → Indexes → (index) → Search reports**.
2. Select the round filter button at the bottom left, choose the segment in **Segment**, and select **Apply**. A disabled segment is listed as *Name (off)*.
3. The tiles, chart, funnel, response times, search terms, top clicked items and **Fix these first** now count only the segment's searches.

A narrow segment can be a handful of visitors, so its lists name only rows enough of its searches share: a search term (with its *Did you mean* text) or a **Fix these first** finding needs at least 5 of the segment's searches in the period, and a top clicked item at least 5 of its clicked searches. Smaller search terms count in *(other)*, smaller items are left out of the list, and the tiles and totals still count everything. Set the minimum with `LuceneSuite:Analytics:MinSegmentRowSearches` (see [Configuration](configuration)). The view of all searches is not affected.

Under **Segment**, *Recorded since {date} (UTC)* says when the segment started counting. When the period starts before that day, a note says the days before have no data for the segment: choose a later start to compare like with like. See [Search reports › Segment](search-reports#segment).

To see which rules fire for one segment's visitors, assume its conditions in the [query tester](rules-and-synonyms#assume-visitor).

## What is logged and stored

Each save and delete writes one line to the event log (source `LuceneSuite`, codes `SEGMENT_SAVE` and `SEGMENT_DELETE`) with the segment's name, clipped to 100 characters, and its ID. Conditions are not logged.

A segment stores only its name, its conditions and its dates, and a recorded search stores only the IDs of the segments it matched. A segment's daily rows, under its ID, hold the same columns as the rows of all searches: counts per search term, with the search term and the *Did you mean* text shown for it, and counts per clicked item. The reports show those texts and items only past the minimum above. Deleting a segment deletes its daily rows; a deleted segment's ID on searches not yet rolled up is ignored. Nothing about the visitors it matches, such as a member's name, email, roles or contact groups, is stored.

Segments are part of the CI/CD repository, like rules, so they deploy with the site's other admin objects.
