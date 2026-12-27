---
title: Query suggestions
parent: Marketers
nav_order: 50
---

# Query suggestions

As-you-type suggestions built from what visitors already search successfully on an index, after the [suggestions added for the index](#suggestions-you-add). They steer visitors to queries that work. When a search finds nothing, [Did you mean](#did-you-mean) offers one corrected search. A per-index blocklist keeps unwanted texts out of both; reports are unaffected.

Suggestions come from the same daily search statistics as [Search reports](search-reports). Showing autocomplete suggestions records nothing in analytics; Did you mean is [measured](#how-a-click-is-measured).

Suggestions in the search box appear only on indexes that have them turned on in the site's code; there is no switch for this in the admin.

A developer lists the index among the suggestion indexes and maps the suggestions endpoint, so the search box can request suggestions for it.
[Turn on suggestions for an index](suggestions-ui#search-box-suggestions)
{: .developer }

## Which queries are suggested

A query text is suggested only when all of these hold:

1. **It is surfaced:** it was searched at least 5 times on at least 2 different days, over all kept history. This is the same rule that decides which queries the reports name (see [Queries and "(other)"](search-reports#queries-and-other)).
2. **It was searched at least 5 times in the last 90 complete days** (UTC, ending yesterday). Suggestions show query text to every visitor, while reports show it only to admins, so public exposure has its own floor.
3. **It mostly finds something:** fewer than half of its searches in those 90 days returned no results.
4. **It is not browse** (the empty query) **or "(other)"** (the row the reports use for the texts too rare to be named).
5. **It contains no `{email}` or `{number}` placeholder.** Capture replaces emails and long digit runs with these, so such texts are never shown.
6. **No blocklist entry of the index matches it.**
7. **It is among the 2,000 most searched texts** of the index that pass 1–6.

Searches from a source the site leaves out never count toward these rules, so their text is never suggested. In the example store, the questions visitors ask the chat assistant Burl are left out: Search reports show them under the source **Burl**, but no other visitor is offered them, as a suggestion or in the "Popular searches" list on the empty search page.

Which sources are left out is set in the site's configuration.
[Ask a developer to leave a source out of suggestions](configuration#suggestions)
{: .developer }

So a popular query may be missing because:

- it is new and not surfaced yet, or its searches are older than 90 days;
- most of its searches returned nothing;
- its searches came from a source the site leaves out, such as a chat assistant;
- it is blocked;
- it has a word that only documents this visitor may not see hold ([Only what the visitor may see](#only-what-the-visitor-may-see));
- it changed less than 60 minutes ago: the list of candidate queries is refreshed at most once an hour;
- on an index with several languages, it was searched in another language ([On an index with several languages](#on-an-index-with-several-languages)).

These numbers apply to every index and can't be changed in the admin.

A developer changes them in the site's configuration, for example to suggest only queries searched 20 times.
[Change the suggestion thresholds](configuration#suggestions)
{: .developer }

### On an index with several languages

When an index holds several languages, a visitor is offered only queries that visitors searched in the language of the page. Rules 2, 3 and 7 above then count that language's searches only:

- A query searched 40 times in English and 3 times in German is suggested on English pages only.
- A query searched in both languages appears in both, ranked in each by that language's searches.
- Rule 1 still counts every language together, as the reports do.
- The blocklist applies to every language.

**After an upgrade, suggestions start empty.** Searches recorded before the Suite stored the language have none, and searches without a language are never offered in a language. Each language's suggestions appear once its own searches pass the rules above: at least 5 searches of a query in the last 90 days, on top of the reports' threshold.

On an index with one language, nothing changes. Did you mean's [popular searches](#where-suggestions-come-from) follow the same rule.

Whether searches are split by language is decided in the site's code.
[See where the language comes from](localization#where-the-language-comes-from)
{: .developer }

### Matching and order

Typed text and query texts are compared lower-cased, with whitespace collapsed and punctuation trimmed from the ends of each word (the same comparison synonyms use). Accents are not folded: `creme` does not match `crème`.

1. First, queries that start with the typed text (`coff` → `coffee`, `coffee grinder`).
2. Then, queries where a later word starts the match: the earlier typed words must match whole, in order, and the last typed word is a prefix (`coffee gr` → `best coffee grinder`).

Each group is ordered by searches, then text. Texts that differ only in punctuation are one suggestion, shown as their most searched form.

How many suggestions are shown, and how many characters a visitor types before they appear, are set per index with **Suggestions shown** and **Start suggesting after (characters)** ([Index settings › Suggestions and Did you mean](index-settings#suggestions-and-did-you-mean)).

### Only what the visitor may see

When your site hides some content from some visitors, a suggestion is offered only when every word of it is in a document this visitor may see. This holds for popular queries, for [suggestions you add](#suggestions-you-add) and for Did you mean, so a text about an article that is not out yet, or about another customer's documents, is not offered, however often it was searched.

A developer decides in code what each visitor may see.
[Decide what visitors may see](custom-search-code#decide-what-visitors-may-see)
{: .developer }

## Suggestions you add

Besides the queries visitors searched, an index can have its own list of suggestions: texts such as a campaign name or a product line that visitors should find as they type, even before anyone has searched them.

- **They come first.** Suggestions from the list that match what the visitor typed are shown before every popular query, in the list's order. Two with the same place are shown in alphabetical order.
- **They match like popular queries.** The typed text is compared as described in [Matching and order](#matching-and-order): the text starts with it, or a later word does.
- **Each text once.** A popular query that equals a suggestion from the list, ignoring case, extra spaces and punctuation at the ends of words, is not shown a second time.
- **They need no searches.** An index without any recorded searches still suggests them.
- **The blocklist wins.** A suggestion that a [blocklist](#blocklist) entry matches is never shown.
- **Only published ones are shown.** A draft, scheduled or unpublished suggestion is not ([Rules and synonyms › Publishing](rules-and-synonyms#publishing)). A popular query with the same text still is, when it passes the [rules for popular queries](#which-queries-are-suggested).
- **The index's limits cover the whole list.** **Suggestions shown** counts them together with the popular queries, so with 8 shown and 8 matching suggestions from the list, no popular query appears. **Start suggesting after (characters)** applies to them too.
- **At most 100 per index are used:** the first 100 in the list's order, whatever their status. **Add suggestion** refuses a 101st. An index can still hold more, for example after a deployment brings in suggestions from another environment; the ones past the first 100 are never shown, and the list marks them **Not offered (past 100)**.
- **Did you mean never offers them.** It picks among popular queries by how often they were searched, which suggestions you add do not have.

On an index with several languages, each suggestion is either for every language or for one language. A visitor is offered the suggestions for every language and those for the language of the page; a text added for both is shown once. Requests that name no language get every suggestion of the index.

Every change to the list is written to the Kentico event log (source `LuceneSuite`, event codes `CURATED_SUGGESTION_CREATE`, `CURATED_SUGGESTION_UPDATE` and `CURATED_SUGGESTION_DELETE`), naming the index, the id, the text, its language, its publication (`draft`, `published from 2026-01-01 00:00:00Z` or `published from … until …`) and its place, and kept as long as the [blocklist's entries](#blocking-suggestions-in-the-admin).

A change to the list applies as fast as a block: at once on the server, and in visitors' browsers up to 60 seconds later with the default settings ([How fast a block applies](#how-fast-a-block-applies)).

### Managing suggestions in the admin

Open **Site search → Indexes → (index) → Suggestions**, the tab above **Blocked suggestions**. Anyone with Site search → View sees the list and opens a suggestion read-only. Adding, editing, publishing, moving and deleting need Site search → **Manage synonyms, stopwords and suggestions**; without it the list has no **Add suggestion** button and no row actions.

The list shows the suggestions in the order visitors get them:

![The Suggestions tab of the Heartwood index: Add suggestion, a search box, and three suggestions in order, 1 steady rest for Every language, 2 maple bowl blank in English and 3 schwarznuss-rohling in Deutsch, all Published, each with Move to top, Move up, Move down and a menu of more actions; Move to top and Move up are dimmed on the first row and Move down on the last]({{ "/assets/images/admin/suggestions-list.png" | relative_url }})


| Column | Shows |
|---|---|
| Order | The suggestion's place, from 1 |
| Text | The text visitors see. Search the list by it |
| Language | **Every language** or the language's name. Only on an index with several languages |
| Status | **Draft**, **Scheduled**, **Published** or **Unpublished** ([Publishing](rules-and-synonyms#publishing)). A published suggestion shows **Blocked** instead when a [blocklist](#blocklist) entry keeps it back, and **Not offered (past 100)** past the first 100 |
| Last modified (UTC) | When it was last saved or moved |

An index without suggestions shows a tip that suggestions added here come first, and that visitors still get suggestions from popular searches without any.

**Add a suggestion:**

1. Select **Add suggestion**.
2. Type the **Text**: at most 100 characters, with at least one letter or digit, and no email address or long number (what [Search reports](search-reports) record as `{email}` or `{number}`: 7 or more digits after `+`, 10 or more digits, or 7 or more digits separated by punctuation). `Stillwater 12x18` and `4-jaw` are fine.
3. Choose the **Language**: **Every language**, the default, or one of the index's languages.
4. Select **Save**. The list opens with *Suggestion added.*, and the new suggestion is last, as a **Draft**.
5. Open it and select **Publish** beside **Save** for visitors to get it, or **Publish and schedule…** to choose when ([Rules and synonyms › Publishing](rules-and-synonyms#publishing)).

![The Add suggestion form: the status Draft with the note Save to publish, an empty Text field that holds at most 100 characters, and Language set to Every language, under the Save button]({{ "/assets/images/admin/suggestion-create.png" | relative_url }})


**Change the order:** the row actions **Move to top**, **Move up** and **Move down** move a suggestion one place, or to the top, and number the list again from 1. **Move to top** and **Move up** are disabled on the first row, **Move down** on the last. They work with the keyboard: Tab to the action and press Enter.

**Edit a suggestion:** select its row, change it and select **Save**. The page shows *Suggestion saved.* Its place stays the same, and a published suggestion changes for visitors at once. To stop offering it without deleting it, select **Unpublish**.

**Delete a suggestion:** the delete action on its row, then confirm. The other suggestions keep their order.

**Save refuses:**

- an empty text, or one without a letter or digit;
- more than 100 characters;
- a text with an email address, a long number, `{email}` or `{number}`: *The text contains an email address or a long number, or {email} or {number}. Suggestions are shown to every visitor, so remove it.*;
- a text the index already has for the same language: *This index already has this suggestion for the same language. Letter case and punctuation are ignored.* The same text for every language and for one language are two suggestions;
- a text on the index's blocklist: *This text is on the index's Blocked suggestions list, so visitors never get it. Remove it from Blocked suggestions first.*;
- a 101st suggestion: *This index already has 100 suggestions, the most it can have. Delete one before adding another.*;
- a suggestion someone else saved since you opened it: *This suggestion was changed by someone else. Reload to see the changes.* Moving it does not count as a change.

**A text that finds nothing is saved with a warning:** *"(text)" finds no results today, so visitors who pick it see none. Check the spelling, or add content or a synonym.* Visitors still get the suggestion. To give them results, correct its text (**Edit a suggestion** above) or add a [synonym](rules-and-synonyms#the-synonym-form) that links its words to words of the content. The check searches the suggestion's language and is not recorded in Search reports. When the check itself fails, the suggestion is saved without a warning.

**From Search reports:** **Search terms → Add as suggestion** (the light bulb on a query's row) opens **Add suggestion** with the query already in **Text**. Choose the language and select **Save**; nothing is saved before. The suggestion is saved as a **Draft**: publish it as above. The button is disabled, with the reason in its tooltip, for the browse row, for `{email}`/`{number}` rows and without **Manage synonyms, stopwords and suggestions**. The **Did you mean** view does not have it.

![The Search terms card of Search reports in the Top view, titled Most searched queries: each query row ends with five actions, the light bulb, Add as suggestion, fourth; on the (browse – no query text) row the light bulb is dimmed]({{ "/assets/images/admin/search-reports-add-as-suggestion.png" | relative_url }})

## Blocklist

Each index has its own blocklist. Reports are unaffected: a blocked query still appears in Search reports.

- **Exact query:** removes the query that equals the entry, ignoring case, extra spaces and punctuation at the ends of words (`Coffee Grinder!` blocks `coffee grinder`, not `coffee grinders`).
- **Contains words:** removes every query that contains the entry as whole words (`acme` blocks `acme grinder` and `grinder acme deal`, not `acmeco`).

### Blocking suggestions in the admin

You need Site search → **Manage synonyms, stopwords and suggestions** to block or unblock a suggestion. With only Site search → View, the list has no **Block suggestion** button and no delete action.

- **Site search → Indexes → (index) → Blocked suggestions** lists the index's entries with their **Text**, **Match** and **Last modified (UTC)**, newest first. From there:
  - **Block suggestion** adds an entry: type the **Blocked text**, choose the **Match** (**Exact query**, the default, or **Contains words**) and select **Save**.
  - The delete action on a row removes the entry, which undoes the block.
  - The form refuses:
    - empty or punctuation-only text;
    - more than 100 characters;
    - texts with an email address, a long number, `{email}` or `{number}` (never suggested anyway);
    - an entry that already exists: *This text is already blocked in this index with the same match.*
  - Letter case and punctuation are ignored, so `PLUNGER!` and `plunger` are the same entry.
  - To change an entry, delete it and add it again.
- **Search reports → Search terms → Block suggestion** (an icon on the query's row) blocks that query as an **Exact query** entry in one click.
  - A message at the top of the page confirms it, with an **Undo** button and a **Blocked suggestions** link to the index's list. **Undo** removes the entry you just added. It is offered until you leave the page, close the message or block another query.
  - Blocking a query that is already blocked reports *"(query)" is already blocked.*, without **Undo**.
  - The button is disabled for the browse row and for `{email}`/`{number}` rows.
  - In the **Did you mean** view it blocks the row's suggested text instead of the query (see [Search reports › The Did you mean view](search-reports#the-did-you-mean-view)).
- **Search reports → Fix these first → a "Results not clicked" finding → Block suggestion** blocks that query the same way. No other finding kind has the button, and neither does the list of top queries without results the card shows when there are no findings: those queries mostly return nothing, and suggestions already skip queries that return nothing half the time or more.

Every block and unblock, from either page or from code, is written to the Kentico event log with the signed-in user who made it, or no user outside an admin request (source `LuceneSuite`, event codes `BLOCKED_SUGGESTION_CREATE`, `BLOCKED_SUGGESTION_UPDATE` and `BLOCKED_SUGGESTION_DELETE`), naming the index, the id, the text and the match mode. The trail lives only in Kentico's event log, so how long it is kept follows **Settings → System → Event log → Event log size**: past that number of events, the oldest are deleted. Raise it there if you need a longer history.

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

The Lucene Suite search box widget shows suggestions as the visitor types, from the index of the search picked in its **Search** property. Suggestions never show in preview or Page Builder edit mode.

If the box shows no suggestions on the live site, the index has suggestions turned off, or the site does not serve them; neither can be fixed in the admin. Without JavaScript the search box still works, without suggestions.

A developer checks that the index is a suggestion index and that the suggestions endpoint is mapped.
[Check the search box suggestion setup](suggestions-ui#search-box-suggestions)
{: .developer }

Visitors can use the list with the keyboard and screen readers; the keys and announcements are listed in [Suggestions and Did you mean UI › Suggestions accessibility](suggestions-ui#suggestions-accessibility).

### Recent searches

A search box built on the Suite's autocomplete can also list the visitor's own recent searches, next to the suggestions and product or page previews. The example store's header box does this.

- **They stay on the visitor's device.** The list is kept in the visitor's browser only. It is never sent to the site, never stored with the contact and never appears in Search reports, insights or activities. Another visitor, or the same visitor in another browser, never sees it.
- **Visitors can clear them.** When the site offers it, a "Clear recent searches" line at the end of the list removes them from the device.
- **What reports still count.** A recent search the visitor picks is submitted like a typed search, so that search is counted like any other. The list it came from is not.
- **Suggestions are unchanged.** The popular searches the box suggests are the query suggestions described on this page, with the same thresholds and blocklist.

Whether the box shows recent searches, and whether it waits for the visitor's cookie consent first, is decided in the site's code; there is no switch for it in the admin.

A developer adds recent searches to the search box, and only for visitors whose consent allows them.
[Set up recent searches with consent](autocomplete#recent-searches-and-consent)
{: .developer }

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
[Style the Did you mean line](suggestions-ui#styling-the-did-you-mean-line)
{: .developer }

### Where suggestions come from

A search gets a suggestion when it has text and found fewer results than the index's [**Offer Did you mean below (results)**](#setting-when-suggestions-appear) value; unless it was changed, that means only searches with no results. Two sources are tried, in this order:

1. **Popular searches.** A past search from the same list the autocomplete draws on (see [Which queries are suggested](#which-queries-are-suggested)), on an index with several languages the list of the search's language ([On an index with several languages](#on-an-index-with-several-languages)), is offered when it is a close spelling of what the visitor typed:
   - it has the same number of words, or one word more or fewer because of a missing or extra space: one typed word can match two words of the past search (`coldbrew` matches `cold brew`), or two typed words one word (`note book` matches `notebook`). Each of the two parts must be at least as long as the index's [**Words this long get one typo**](index-settings#typo-tolerance), the two typed words must be separated only by spaces, and only one such split or join is allowed;
   - each word is the same as the visitor's, or a misspelling of it within the index's typo limits: words shorter than the **Words this long get one typo** must match exactly, longer words may differ by 1 edit, and words of at least [**Words this long get two typos**](index-settings#typo-tolerance) characters by 2 edits (an edit is a letter added, removed or changed, or two neighboring letters swapped);
   - at least one word is different.

   Words are compared as in autocomplete: lower-cased, with punctuation at the ends of words ignored. When several past searches qualify, the most searched one wins, then the first in alphabetical order. It is shown as visitors most often typed it.
2. **Index terms.** Otherwise, each misspelled word is replaced by the closest word the index holds in its searched fields, chosen the way [typo tolerance](rules-and-synonyms#typo-tolerance) chooses corrections. The rest of the visitor's text stays exactly as typed: the other words, their order, punctuation and spacing (`the espreso` becomes `the espresso`). The corrected word is shown as the index stores it, in lower case.
   - **A missing or extra space is fixed too.** Two typed words are joined when together they are a word of the index and at least one of them is not (`espr esso` becomes `espresso`). A word that is not in the index and has no close spelling is split in two when both parts are words of the index (`frenchpress` becomes `french press`). Each part must be at least as long as the **Words this long get one typo**, so `web site` is not joined while that is 4, the default. Words separated by punctuation or a stopword are never joined. One split or join per suggestion; the other words can still be corrected.
   - **Stopwords are never changed.** Words removed by the index's [stopword sets](rules-and-synonyms#stopwords) stay as typed.
   - **Only fields that keep words as typed are used.** A field that stores words in a shortened form (`run` for `running`) is skipped, so visitors never see the shortened form. An index whose searched fields all do that gets popular-search suggestions only. Which fields do is decided in the site's code.

**A suggestion must find more.** A suggestion is offered only when a search for it finds more results than a search for the visitor's text. Both are counted plainly: without filters, synonyms, typo corrections or rules. When the popular search fails this check, the index-terms suggestion is tried; when both fail, there is no line. Because rules are not counted, a suggestion whose results are all hidden by a rule can still be offered.

Both sources use the index's typo limits even when typo tolerance is off for the index. Neither source ever offers a [blocked](#blocklist) text.

**Typo tolerance comes first.** On an index with typo tolerance on, results found through corrected words count. When typo tolerance already brought the results up to the **Offer Did you mean below (results)** value, there is no suggestion.

**Suggestions are measured.** A search records the suggestion it showed, and a click on the suggestion is linked back to that search. The reports show per query how often a suggestion was shown, followed and found results; see [How a click is measured](#how-a-click-is-measured).

**Failures don't break the search.** If the suggestion cannot be worked out (for example, after a database error), the results show without it, and a warning is logged at most once a minute.

### How a click is measured

[Search reports](search-reports#did-you-mean) count, per query, the searches that showed a suggestion (**Shown**), those whose suggestion the visitor followed (**Accepted**) and those where the followed search found results (**Helped**). This is how a click is tied to the search that showed the suggestion:

1. **The search records the suggestion it showed.** Searches in preview and Page Builder edit mode are not recorded.
2. **The suggestion link remembers that search.**
3. **The search the link opens is credited to it** when all of these hold:
   - it is on the same index;
   - it starts after the search that showed the suggestion, within the attribution window (default 1 hour);
   - the visitor followed the link on the site itself: a pasted, bookmarked or external link is not credited.

Anything else counts nowhere: the opened search is an ordinary new search, reported under its own text, and the search that showed the suggestion stays shown but not accepted.

The attribution window applies to the whole site and can't be changed in the admin.

A developer changes it in the site's analytics configuration.
[Change the attribution window](configuration#analytics)
{: .developer }

### Measuring Did you mean on your own search page

The search results widget and every page built on one of the site's declared searches count **Shown**, **Accepted** and **Helped** without any work. A search page with its own search code counts **Shown** by itself; **Accepted** and **Helped** stay 0 until its suggestion links are set up to be measured.

A developer builds the suggestion link with the id of the search that showed it, and passes that id on with the search the link opens.
[Ask a developer to measure suggestion clicks on a custom search page](suggestions-ui#measure-did-you-mean-on-your-own-search-page)
{: .developer }

### Setting when suggestions appear

![The Suggestions and Did you mean category of the Index settings page, with the fields Suggestions shown, Start suggesting after (characters) and Offer Did you mean below (results), each with its explanation text]({{ "/assets/images/did-you-mean/index-settings-field.png" | relative_url }})

1. Open **Site search → Indexes → (index) → Index settings**.
2. In the **Suggestions and Did you mean** category, enter a whole number in **Offer Did you mean below (results)** ([allowed values](index-settings#suggestions-and-did-you-mean)):
   - **1** offers a suggestion only for searches with no results;
   - a higher number also covers searches with few results: **5** offers one for searches with 0 to 4 results;
   - **0** turns Did you mean off for the index;
   - leave it empty to use the site default, which the text under the field names.
3. Select **Save**. The page shows *Index settings saved.* Who can save, and what the page says when it refuses, is in [Index settings](index-settings#open-and-save-the-settings).

The next search on the index uses the new value, on every web-farm server.

A developer can change the site default for every index.
[Change the Did you mean site default](configuration#suggestions)
{: .developer }

### Did you mean in the query tester

Open **Site search → Indexes → (index) → Query tester** and search for a misspelled query. The summary card shows the line under the search steps: "Did you mean *suggestion*?", followed by where it came from, **from popular searches** or **from index terms**. When nothing matches, the line is in the **No documents match** box below the card instead, with the other next steps ([Testing in the admin](rules-and-synonyms#results)).

![Query tester for "bowll": Total hits 0, and the No documents match box with "Did you mean bowl? from popular searches", Add synonym and Turn on typo tolerance]({{ "/assets/images/did-you-mean/query-tester-single.png" | relative_url }})

![Query tester for "bowlgouge": Total hits 0, and the No documents match box with "Did you mean bowl gouge? from index terms"]({{ "/assets/images/did-you-mean/query-tester-split.png" | relative_url }})

- **Click the suggestion** to put it in the query box and search it. Focus moves to the query box.
- **Compare** shows the line in each column, worked out with that column's settings. Clicking a column's suggestion runs it as the query of both columns.
- **"Did you mean could not be computed."** is shown as a warning when the suggestion failed; the results are still correct.

![Query tester Compare for "turnning": the Baseline and Tuned columns both show Total hits 0 and "Did you mean turning? from popular searches"]({{ "/assets/images/did-you-mean/query-tester-compare.png" | relative_url }})

The tester uses the index's saved **Offer Did you mean below (results)** value, so a search with at least that many results shows no line. The **Apply typo tolerance** switch, in the tester's **Search settings**, changes the result count, and with it whether a suggestion appears.

### What suggestions can reveal

Index-terms suggestions can use any word in the index's searched fields, which means any word of the content indexed in those fields. A word that is in the index but that you would not want to put in front of visitors who may see that content, such as an internal code name or a misspelling in the content, can be offered as a correction.

To keep a word out of every suggestion of an index:

1. Open **Site search → Indexes → (index) → Blocked suggestions** and select **Block suggestion**.
2. Enter the word in **Blocked text** and, under **Match**, choose **Contains words**.
3. Select **Save**. No suggestion that contains the word is offered any more, neither as Did you mean nor in the autocomplete.

The permission needed and the editor's rules are in [Blocking suggestions in the admin](#blocking-suggestions-in-the-admin).

### Configuration scenarios

The examples use **Offer Did you mean below (results)** = 1 (the default) unless the row says otherwise.

| Scenario | What the visitor sees | Query tester |
|---|---|---|
| A close popular search exists: `bleachd` finds nothing, and `bleached` is searched often | "Did you mean bleached?" above "0 results for “bleachd”" | "Did you mean bleached? from popular searches" |
| No close popular search, but the index holds the word: `espreso` | "Did you mean espresso?" | "Did you mean espresso? from index terms" |
| A missing space: `coldbrew` | "Did you mean cold brew?" | "Did you mean cold brew? from index terms" |
| An extra space: `Ethi opia` | "Did you mean ethiopia?" | "Did you mean ethiopia? from index terms" |
| An extra space in a short word: `web site` | No join, because `web` is shorter than **Words this long get one typo** | No join |
| The suggestion finds no more results than the visitor's text | No line (or the index-terms suggestion, if it finds more) | Same as the visitor |
| Nothing close in either source: `tanzanya` | Only "0 results for “tanzanya”" | No line |
| The suggestion is blocked | The blocked text is never offered. Another qualifying text may be offered instead, or nothing. | Same as the visitor |
| **Offer Did you mean below (results)** = 0 | No line, for any search | No line |
| **Offer Did you mean below (results)** raised to 5 | Searches with 0 to 4 results get a suggestion; searches with 5 or more results get none | Same as the visitor |
| Typo tolerance is on and already found results for the misspelling | No line, because the results reached the threshold | No line while the **Apply typo tolerance** switch is on |
| The index's searched fields store words only in a shortened form | Only suggestions from popular searches | Never "from index terms" |

### Related pages

- [Search reports](search-reports)
- [Index settings](index-settings)
- [Rules and synonyms](rules-and-synonyms)
- [Suggestions and Did you mean UI › Search box suggestions](suggestions-ui#search-box-suggestions)
- [Configuration › Suggestions](configuration#suggestions)
- [Suggestions and Did you mean UI › Did you mean](suggestions-ui#did-you-mean)
