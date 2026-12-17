---
title: Rules and synonyms
parent: Marketers
nav_order: 30
---

# Rules and synonyms

Tune what an index returns without reindexing or deploying:

- **Rules** pin items to fixed positions, hide items, boost or bury items by field value, and return custom data to the site. Each rule fires for the searches its conditions describe.
- **Synonyms** make a query also find other words: `laptop` finds `notebook`.
- **Stopwords** remove filler words from the query, and **typo tolerance** also searches misspelled words as the closest term the index holds.

All of them are stored per index in the database, edited in the **Site search** admin application, and applied on every search the site runs through the Suite (the Suite's search widgets, or the site's own search code). They take effect on the next search, with no restart.

## Authoring in the admin

Open **Site search → Indexes → (index) → Rules**, **→ Synonyms** or **→ Stopwords**. Kentico's own Lucene index listing also has a **Search tuning** row action that opens the same section.

| Action | Permission |
|---|---|
| See the lists and open a rule or synonym read-only | Site search → View |
| Create, edit and delete rules | Site search → **Manage rules** |
| Create, edit and delete synonyms | Site search → **Manage synonyms, stopwords and suggestions** |
| Create, edit and delete stopword sets | Site search → **Manage synonyms, stopwords and suggestions** |

Shortcuts from **Search reports**:

- In the **Search terms** table, **Create rule** on a query's row opens a new rule whose first condition is *Is* that query, and **Add synonym** opens a new synonym with that query as its first term. In the **Did you mean** view, the suggested text is filled in as the second term.
- In the **Top clicked items** card, **Pin in a new rule** opens a new rule with that item in **Pinned items** at position 1, and **Hide in a new rule** opens one with the item in **Hidden items**. The rule has no conditions yet, so choose them before you save (see [Conditions](#conditions)).

The query tester has the same shortcuts for the query you searched, and **Pin for this query** and **Hide for this query** on each result, which also add the query as the rule's condition ([Act on the results](#act-on-the-results)).

A shortcut only fills the new form; nothing is saved until you save it.

If someone else saved the same rule or synonym after you opened it, your save is refused, so their change is not lost silently. On a rule, the status line at the top of the form then shows **This rule was changed by someone else.** with a **Reload** button. Reload asks first, because your unsaved changes are lost, and then loads their version.

After a successful save the rule form reloads with the saved rule, so you can keep editing and save again.

Every create, edit and delete of a rule or synonym, from the admin or from code, is written to the Kentico event log with the signed-in user who made it, or no user outside an admin request (source `LuceneSuite`, event codes `RULE_CREATE`, `RULE_UPDATE`, `RULE_DELETE`, `SYNONYM_CREATE`, `SYNONYM_UPDATE` and `SYNONYM_DELETE`); the entry names the index, the id and the rule name or the synonym's terms. A bulk action on the rules list is one summary entry instead (see below). The trail lives only in Kentico's event log, so how long it is kept follows **Settings → System → Event log → Event log size**: past that number of events, the oldest are deleted. Raise it there if you need a longer history.

### Term and word lists

The **Terms** field of a synonym and the **Words** field of a stopword set work the same way. From the top:

- **Add:** type in **Add a term** (or **Add a word**) and press Enter, select **Add** beside it, or move to another field. A term that breaks the rules stays in the field with the reason under it.
- **Paste a list:** paste entries separated by commas or new lines (for words, also spaces) into the Add field and each becomes an entry, in order. Entries already in the list are skipped, with one message saying how many; adding stops at the list's limit. Synonym terms may be phrases, so a paste never splits them on spaces: `new york, nyc` adds two terms.
- **Count:** the line under the Add field says how many entries the list holds, such as *175 words*, or *12 of 175 words* while the filter hides some. A screen reader reads the new count once after each change.
- **Filter:** a list of more than 30 entries has a **Filter words** (or **Filter terms**) field. It shows only the entries that contain the typed text, ignoring case, and never changes the list: removing an entry while filtering removes that entry only. When you add an entry the filter would hide, the filter is cleared and the count line says so.
- **Keyboard:** the list is a single Tab stop. Left and Right arrow move between entries, Home and End go to the first and the last. Delete or Backspace removes the focused entry and moves to the next one, or the previous one, or the Add field when none is left. Backspace in an empty Add field moves to the last entry.
- **Remove with the mouse:** select the × on an entry.
- **Edit as text:** shows the list as text, one entry per line; a line of a stopword set may also hold several words separated by spaces or commas. **Back to the list**, or moving to another field, applies the text: blank lines and duplicates are removed, and the count line says how many. A line that is not a valid entry, or that goes past the limit, keeps the text open with the line named, for example *Line 3: A word needs a letter or digit.*, and a save is refused until you fix it. A save while the text is open saves what the text holds.
- **Errors:** an entry the search would refuse is highlighted, and the message under the field names it once you leave the field or after a failed save.

Without **Manage synonyms, stopwords and suggestions** you see the entries, the count and, for a synonym, what a search does with it, and you can still filter the list; there is no Add field, no removing and no **Edit as text**.

### The rules list

**Rules** lists the index's rules with their Name, Priority, Status, Valid from (UTC), Valid until (UTC), Conditions and Actions. On a narrow screen the two date columns are hidden. The status is worked out when the list loads, checked in this order:

| Status | When |
|---|---|
| Disabled | **Enabled** is off |
| Scheduled | Enabled, and **Valid from** is in the future |
| Expired | Enabled, and **Valid until** has passed |
| Active | Enabled and inside its validity window: the rule fires on matching searches |

Each status shows as its name with its own icon, here and on the rule form.

- **Search by name** keeps the rules whose name contains the text, not case-sensitive.
- The status buttons (**All**, **Active**, **Scheduled**, **Expired**, **Disabled**) filter by status. Each shows how many of the searched rules have that status.
- Click the **Name** or **Priority** header to sort. The default is priority, lowest first; ties are broken by rule id.
- Show 25, 50 or 100 rules per page.
- The search, status, sort, page and page size are kept per index for the browser tab's session, so returning from a rule shows the list as you left it. The selection is not kept.

With **Manage rules**, select rules with the row checkboxes to act on them together. When every rule on the page is selected and more rules match, **Select all {n} matching** selects every rule that matches the search and status, across all pages.

| Bulk action | What it does |
|---|---|
| **Enable** | Enables the rules at once |
| **Disable** | Asks first, then disables the rules. Disabled rules stay in the list. |
| **Change priority** | **Shift by** adds a whole number to each rule's priority (negative moves rules earlier). **Set to** gives every rule the same priority, 1 or more. Select **Apply** to change them. |
| **Delete** | Asks first, naming up to three of the rules, then deletes them permanently |

Each rule is changed on its own. A rule that someone else changed since the list loaded, that is no longer in the index, or whose shifted priority would drop below 1, is left unchanged; the page then reports how many rules could not be changed, with the first reason, for example *1 rule could not be disabled: it was changed by someone else. Reload and try again.* The other rules are changed. With **Select all … matching**, nothing is changed when the number of matching rules differs from the one you saw (*The matching rules changed. Reload and try again.*). A selection without it can hold at most 1,000 rules.

Every bulk action is written to the event log (source `LuceneSuite`, event codes `RULES_BULK_ENABLE`, `RULES_BULK_DISABLE`, `RULES_BULK_PRIORITY` and `RULES_BULK_DELETE`) with each rule's values before and after.

Without **Manage rules**, the list has no checkboxes, no **Create rule** button and no delete action; **Edit** opens the rule read-only.

An index without rules shows **No rules yet** with a link to **Search reports**, where most rules start from a query (see the [shortcuts from Search reports](#authoring-in-the-admin)). With **Manage rules** it also has a **Create rule** button.

## Rules

### The rule form

Select **Create rule** on the [rules list](#the-rules-list), or **Edit** on a rule's row, fill in the form and select **Save**.

The form has four sections: **General** (Name to Valid until), **Conditions**, **Actions** (boosts, pins and hides) and **Custom data**. Above them, **Status** shows what the rule would do now with the values in the form, before you save: **Active** · fires on matching searches, **Scheduled** · starts *date* UTC, **Expired** · ended *date* UTC, or **Disabled**. It is worked out the same way as in the [rules list](#the-rules-list).

| Field | Default | Meaning |
|---|---|---|
| Name | | Shown in lists, the query tester and nowhere on the site |
| Description | | Notes |
| Enabled | on | A disabled rule never fires |
| Priority | 10 | ≥ 1. 1 runs first. When two rules pin to the same position, the earlier rule wins. Ties are broken by rule id. |
| Valid from | empty | The rule fires from this time on (inclusive), entered in your local time; the status line shows it in UTC. Empty: no start. |
| Valid until | empty | The rule stops firing at this time (exclusive), entered in your local time; the status line shows it in UTC. Must be later than Valid from. Empty: no end. |
| Conditions | none | When the rule fires; see below |
| Boosts and buries | none | Field, Value, Strength |
| Pinned items | none | Item and Position |
| Pinned items must match the applied filters | on | See [Pins](#pins) |
| Hidden items | none | Items removed from results |
| Custom data | empty | A JSON object of at most 1 KB, returned to the site's search code when the rule fires |

A rule needs at least one action: a pin, a hide, a boost or custom data. Enabled and validity are checked on every search, so a scheduled rule starts and stops on time without a cache clear.

#### Dates and time zones

- **In the form:** you enter and see both dates in your own time zone. The rule starts and ends at exactly that moment, wherever the server is.
- **In the status line, the rules list and the event log:** the same moment in UTC.
- **In the database:** the server's local time, like every date Kentico stores. All servers of a web farm must therefore run in the same time zone. If you move the site to a server in another time zone with a copy of its database, or change the server's time zone, the stored dates mean other moments: check the scheduled rules and save them again with the right dates.
- **In CI/CD files:** UTC. Kentico converts the dates when it stores and restores the files, so a rule keeps its moment on a server in another time zone.
- **When the server's clocks change:** in the hour that repeats in autumn, the stored date can't say which of the two passes you meant, and it counts as the second one, in standard time. A rule that should start in the first pass starts an hour later. Avoid that hour, or check the date after saving. Servers that run in UTC have no such hour.

### Conditions

A rule fires when **any** of its conditions matches. A rule with **no** conditions fires on every search of the index. While the list is empty, the form shows the warning **No conditions: this rule applies to every search.** on create and edit. It is only a warning: the rule can still be saved without conditions, for example to pin an item on every search.

Within one condition, **every** part that is set must match:

| Part | Matches when |
|---|---|
| **Query**: *Any query* | Always (no text part) |
| **Query**: *Is* + Text | The query is exactly these words. *Is* with empty Text matches the empty (browse) query. |
| **Query**: *Starts with* + Text | The query starts with these words |
| **Query**: *Ends with* + Text | The query ends with these words |
| **Query**: *Contains* + Text | These words appear in the query, together and in order |
| **Facet** + Value (repeatable) | Every listed facet value is among the filters the visitor applied |
| **Visitor context** (repeatable) | At least one listed context is among the contexts the site sent with the search |

How text is compared:

- Both sides are lower-cased, trimmed and have their whitespace collapsed. `Black  Friday deals` contains `black friday`.
- Matching is on **whole words**: *Starts with* `coffee` does not match `coffeemaker`.
- **Punctuation is kept**: *Contains* `black friday` does not match `black friday!`. Synonyms trim punctuation; rules do not.
- Rules see the query **as typed**, never its synonym variants.

Facet dimensions, facet values and contexts are compared exactly (case-sensitive).

In the editor, each condition is a box, with an **Or** line between the boxes. Inside a box, an **And** line stands before each facet and before the visitor contexts, and an **Or** line between the contexts, so the condition reads the way it matches. With *Any query* there is no text part, so nothing stands before the first facet, or before the first context when there is no facet.

**Add facet** adds a Facet and Value pair. **Facet** lists the index's facet dimensions; **Value** lists the dimension's values with their document counts, as an empty search with rules and synonyms off reports them (the top values, as many as the index's [**Values per filter**](index-settings#filters) setting allows). Choose **Other value…** to type a value that is not listed. A stored dimension or value the index no longer reports is kept and marked *not in the index*. For an index without facets, or when the values cannot be loaded, you type the dimension and value.

#### Visitor contexts

A context is a text the site sends with each search. In a rule it may hold 1–100 letters, digits, `_`, `.` or `-`. The Suite's search widgets send the current contact's **contact group code names** by default, so *Visitor context* `VipCustomers` targets the contact group with that code name.

See it in the example store: [Returning searchers](example-store-scenarios#returning-searchers).

You can type any other context in a rule, such as a region (`region.emea`), but the admin can't make the site send it: a rule with that context fires only once the site's search code sends it with each search.

A developer adds the context to every search request the site makes, for example from the visitor's region, so rules can target it.
[Send custom visitor contexts with each search](custom-search-code#reading-rule-output)
{: .developer }

In the editor, **Add context** adds a **Visitor context**:

- With Contact groups → View (administrators always have it), you pick a contact group by its display name, and the rule stores its code name. Recipient lists are not offered, and at most 500 groups are listed. Choose **Custom context…** to type any other context.
- Without that permission, or when the contact groups cannot be loaded, you type the context.

### Actions

#### Pins

- A pinned item is placed at its 1-based position (1–300) in the full result list, wherever it would otherwise rank. It **does not need to match the query**.
- Pinned items count in the total number of results and in facet counts.
- An item already ranked elsewhere moves to its pinned position; it is never listed twice. For multilingual indexes, every language document of the item is one pin.
- A pin past the end of the results is appended.
- A pin is skipped when the item is not in the index, when any fired rule hides it, or, with **Pinned items must match the applied filters** on, when it does not match the request's filters: its facet filters and any filters the site's code adds to the search.
- A pin is always skipped when the site's access filter excludes the item, for example content only members may see, whatever **Pinned items must match the applied filters** says. Developers set this filter; see [Custom search code › Filters, access filter and sort](custom-search-code#filters-access-filter-and-sort).
- In the query tester, a pinned result has a **Pinned #n** tag whose tooltip names the rule.

In the editor, **Pin items** searches the index (rules off, no analytics; the first 20 results) to pick items. Each pinned item shows its title and a **Position** field; new pins take the lowest free positions. An item that has left the index has a **Not in this index** tag. **Pin in a new rule** on the Search reports **Top clicked items** card opens a new rule with that item already pinned at position 1; **Pin for this query** in the query tester does the same and adds the query as the condition.

#### Hides

Hidden items are removed from results, totals and facet counts. A hide beats any pin, from any rule. In the editor, **Hide items** picks items the same way as **Pin items**. **Hide in a new rule** on the Search reports **Top clicked items** card opens a new rule with that item already in **Hidden items**; **Hide for this query** in the query tester does the same and adds the query as the condition.

#### Boosts and buries

Each boost is a **Field**, a **Value** and a **Strength** from −100 to 100, not 0. A document matches when that index field holds the exact value, or the value's words as a phrase. Its score is multiplied by the index's [**Strongest rule boost**](index-settings#ranking) raised to Strength/100:

| Strength | Factor with the default **Strongest rule boost** of 10 |
|---|---|
| 100 | × 10 |
| 50 | × 3.16 |
| −50 | ÷ 3.16 |
| −100 | ÷ 10 (bury) |

Boost **index fields**, not facets: a facet dimension matches only if the indexing strategy also writes it as a field.

#### Custom data

The JSON object is returned to the site unchanged, so the site can show a banner, a redirect hint or anything else when a rule fires, for example the text of a banner about free shipping. Custom data has a fixed format that the site's code reads, so get the exact text to paste from your developers. The query tester shows it in its **Rules** step, under the fired rules.

Saving custom data in the admin does not change the page by itself: the results page shows it only when the site's code reads it and renders it.

A developer reads the custom data of the fired rules from each search response and renders it, for example as a banner above the results.
[Show rule custom data on the results page](custom-search-code#reading-rule-output)
{: .developer }

On most pages custom data stays on the server, and only what the page shows from it reaches visitors. A site can also let visitors' browsers fetch search results directly from a search endpoint. If its developers turned on rule data for that endpoint, the full custom data of every rule that fires is sent to the visitor's browser, where anyone can read it, including the parts the page does not show. On such a site, write custom data only for visitors to read: no internal notes, names or plans.

Whether an endpoint sends rule data is set in the site's code.
[Ask a developer which search endpoints send rule data](search-endpoint#rule-output)
{: .developer }

### When several rules fire

All fired rules apply together, in priority order:

- **Pins:** rules place their pins in priority order. If the position is already taken by an earlier rule, the pin moves to the next free position (up to 300). An item pinned by an earlier rule keeps that rule's position.
- **Hides:** the union of all hides.
- **Boosts:** strengths for the same field and value are added, then clamped to ±100. +50 and +80 give +100. Opposite strengths that cancel out to 0 are dropped. At most the 200 strongest boosts apply to one search; the rest are left out and a warning is logged.
- **Custom data:** one entry per fired rule that has it, in run order.

### Limits

| Item | Limit |
|---|---|
| Conditions per rule | 25 |
| Text per condition | 200 characters |
| Facet pairs per condition | 10 |
| Visitor contexts per condition | 20 |
| Pins per rule / highest position | 300 / 300 |
| Hides per rule | 50 |
| Boosts per rule | 50 |
| Boost field name | 100 characters |
| Boost value, facet dimension, facet value | 200 characters |
| Custom data | 1 024 bytes (UTF-8, compact JSON) |

The editor checks these with the same rules the search uses, while you type: a message appears under a control once you leave it, or after a failed save. For example, a pin position outside the range shows *Must be 1–300.* and a strength of 0 shows *Must be −100..100 and not 0.* A problem with a pinned or hidden item, or with a whole list, shows under the field and names the item or the condition. At a limit, the list's **Add** button is disabled and the text beside it says why, for example *A rule can have up to 25 conditions.* A stored rule that is no longer valid is skipped at search time, and a warning naming it is logged at most once a minute per index.

## Synonyms

### The synonyms list

**Site search → Indexes → (index) → Synonyms** lists the index's synonyms, the last changed first:

| Column | Shows |
|---|---|
| Terms | Two-way: `laptop ⇔ notebook`. One-way: `tv → television`, with the input term before the arrow. |
| Kind | *Two-way* or *One-way* |
| Enabled | *Yes* or *No* |
| Last modified (UTC) | When the synonym was last saved |

- **Find a synonym:** type part of a term or of an input term in the list's search box.
- **Sort:** select the **Kind**, **Enabled** or **Last modified (UTC)** header.
- **Open a synonym:** select its row. Without **Manage synonyms, stopwords and suggestions** it opens read-only.
- **Delete a synonym:** select the delete action (the bin) on its row and confirm. The synonym is removed permanently and its row leaves the list; the next search no longer uses it. To stop using a synonym without losing it, open it, clear **Enabled** and save.

*Invalid — open to fix* in place of the terms marks a synonym whose stored terms break the rules below; searches skip it until you open it, correct it and save.

Without **Manage synonyms, stopwords and suggestions**, the list has no **Create synonym** button and no delete action.

### The synonym form

On the [synonyms list](#the-synonyms-list), select **Create synonym**, or open a synonym. Fill in the form and select **Save**.

| Field | Meaning |
|---|---|
| Kind | **Two-way: every term finds the others** or **One-way: the input term finds the terms**, side by side |
| Input term | One-way only: the term that expands. Searches for the terms below do not find it. |
| Terms | Two-way: 2–20 terms. One-way: 1–20 terms. Added and removed as described in [Term and word lists](#term-and-word-lists). |
| Enabled | Disabled synonyms are not loaded |

Each term or input term: at most 100 characters and 5 words, with at least one letter or digit. Terms must be distinct from each other and from the input term, ignoring case and edge punctuation.

The count line of **Terms** also says what a search does with the synonym as it stands:

| The synonym | The line says |
|---|---|
| Two-way: sofa, couch, settee | *3 terms. Searching any of sofa, couch, settee finds all three.* |
| One-way: tv → television, flat screen | *2 terms. Searching tv also finds television, flat screen.* |
| More than five terms | The first five and how many more: *… a, b, c, d, e and 3 more finds all eight.* |
| Too few terms, or no input term | What is missing: *Add one more term.*, *Enter the input term.* |

### How a query is expanded

The Suite looks for runs of 1–5 consecutive query words that equal a synonym term, and builds a **variant** of the query with that run replaced. With the synonyms `laptop ⇔ notebook`, `bag ⇔ case` and `tv → television`:

| Query | Variants searched besides the query itself |
|---|---|
| `Laptop bag` | `notebook bag`, `Laptop case` |
| `tv stand` | `television stand` |
| `television stand` | none (one-way) |
| `laptop!` | `notebook` |

- **Comparison:** words are compared lower-cased, with punctuation trimmed from the start and end of each word. Accents are not folded.
- **One substitution per variant, no chaining:** `Laptop bag` does not also search `notebook case`.
- **Variant count:** variants that equal the query or an earlier variant are dropped. At most as many are built as the index's [**Most synonym variants per search**](index-settings#synonyms) setting allows, in query word order.
- **Building variants:** each variant is searched the same way as the query, with its score weighted by the index's [**Synonym match strength**](index-settings#synonyms).
- **Scoring:** a document scores by its best-matching variant, so a document that matches both the query and a synonym is not counted twice. Exact matches of what the visitor typed rank higher by default.
- **Browse:** synonyms never apply to the empty (browse) query.

The query tester lists each variant in its **Synonyms** step, as `term → replacement`.

## Stopwords

A stopword set is a named list of words that are removed from the query text of one index before it is searched: filler such as `buy`, `cheap` or `online`, or a brand name every product carries. Each set holds up to 1 000 single words of at most 50 characters. Disabled sets and sets that fail validation are not loaded; an invalid set is logged at most once a minute per index.

Unless the site's developers set the index up differently, common English words such as `the` and `a` are already ignored. Stopword sets matter for words of your own field, such as product or brand words, and for other languages.

Whether the index already ignores common words depends on how it was set up.
[Ask a developer which words the index ignores](configuration#stopwords)
{: .developer }

### Rewrite order

1. **Synonyms** expand the text as the visitor typed it, so a synonym containing a stopword (`the matrix`) still matches.
2. **Stopwords** are removed from that text and from every synonym variant.
3. **Typo tolerance** (when the index has it on) builds one corrected variant from the stopword-free text; synonym variants get no corrected variant. See [Typo tolerance](#typo-tolerance).
4. **The query** is built from the stopword-free texts, then field weights and rules apply.

With the stopwords `buy` and `the` and the synonym `the matrix → matrix film`, the search `buy the matrix` searches `matrix` and the variant `matrix film`.

- **Comparison:** words are compared lower-cased, with punctuation trimmed from the start and end of each word, like synonyms. `Buy,` is the stopword `buy`; `buying` is not.
- **Nothing left:** when a text holds only stopwords, punctuation or symbols (`the buy`, `the - buy`), it is searched unchanged. Searching nothing would find nothing.
- **Variants:** a variant that becomes equal to the searched text or to an earlier variant is dropped, and is not listed under **Synonyms applied**.
- **What is not changed:** rule conditions, analytics, activities and suggestions all see the text as typed.
- **Browse:** stopwords never apply to the empty (browse) query.

### Managing stopword sets

Open **Site search → Indexes → (index) → Stopwords**. The list shows each set's **Name**, its **Words** (the count and the first three words, for example `3 words: buy, cheap, shoes`), **Enabled** and **Last modified (UTC)**, newest first. Search the list by a name or by a word. Anyone with Site search → View can open a set read-only; creating, editing and deleting sets needs **Manage synonyms, stopwords and suggestions**, the same permission as synonyms.

To add a set, select **Create stopword set**, fill in the form and select **Save**. The set's edit page opens.

| Field | Meaning |
|---|---|
| Start from | **Empty set** or **Language preset**. Only a new set has this choice. |
| Language | Language preset only: the language whose list the set starts with |
| Name | Up to 200 characters, shown in the list and in the query tester. Required for an empty set. With a language preset, leave it empty to name the set after the language, such as *German stopwords*. |
| Words | Empty set only, and on the edit page. Each word: one word only, at most 50 characters, with a letter or digit, no duplicates (ignoring case and edge punctuation). Up to 1 000 words, added and removed as described in [Term and word lists](#term-and-word-lists). |
| Enabled | Disabled sets are not loaded |

**Language preset** fills the new set with a ready-made list of one language: Arabic, Armenian, Basque, Brazilian Portuguese, Bulgarian, Catalan, Czech, Danish, Dutch, English, Finnish, French, Galician, German, Greek, Hungarian, Indonesian, Irish, Italian, Latvian, Norwegian, Persian, Portuguese, Romanian, Russian, Sorani, Spanish, Swedish and Turkish. Choose a language and save; the set opens with the language's words, which you can edit.

- The words are **copied**, not linked: the set never changes when the Suite is upgraded, and editing it changes nothing else.
- Words that differ only in punctuation at their ends are kept once.
- Hindi is not offered, because its list would also remove unrelated words.
- The English list mostly repeats the words that are ignored anyway. A preset helps most in another language, or as a starting point you trim.

A set whose stored words are damaged shows **Invalid words: fix or delete this set** in the list. Its form opens with no words and an error under **Words** that quotes the stored text; the text is kept until you save at least one valid word, which replaces it.

If someone else saved the set after you opened it, your save is refused with **This stopword set was changed by someone else. Reload to see the changes.** Every create, edit and delete is written to the event log (event codes `STOPWORD_SET_CREATE`, `STOPWORD_SET_UPDATE` and `STOPWORD_SET_DELETE`).

### Removed words

The query tester lists the words removed from the visitor's text in its **Stopwords** step, as typed. Words removed only from synonym variants are not listed. To see the full text searched, turn **Apply stopwords** off in the query tester.

## Typo tolerance

Typo tolerance makes a misspelled word find what the visitor meant: `runnig shoees` also searches `running shoes`. It is **off until an index turns it on**: in **Site search → Indexes → (index) → Index settings**, set **Typo tolerance** to *On* and save. A developer can also turn it on for every index ([Configuration › Typo tolerance](configuration#typo-tolerance)). The settings named below, with their defaults and limits, are described in [Index settings › Typo tolerance](index-settings#typo-tolerance).

When it is on, every search with text also searches **one corrected variant**: each misspelled word is replaced by the closest term the index holds in its searched fields (the field weights of the index), and the other words stay as typed. Corrections come from the index's own terms, so they follow the content without any list to maintain.

- **Exact first:** the corrected variant is searched the same way as the query, with its score weighted by the index's **Typo match strength**. A document scores by its best-matching variant (the text, a synonym variant or the corrected variant), never the sum, so a document matching what the visitor typed ranks above one found only through a correction.
- **Which words are corrected:** a word that is found as typed in any searched field is never changed. A word is also left alone when it is shorter than the index's **Words this long get one typo**, longer than 40 characters, contains a digit (`x200`), or is one the index splits into several words (`e-mail`) or ignores.
- **How far:** a word is corrected within 1 edit (a letter added, removed, changed, or two neighboring letters swapped). A word of at least **Words this long get two typos** characters is corrected within 2 edits, but only when it has no 1-edit candidate.
- **Which term:** among the terms within reach, the one in the most documents wins, then the one with fewer edits, then the first in alphabetical order. Terms that contain a digit (SKUs, codes, ID fragments) are never chosen. Unless a developer set the index up differently, capital letters make no difference: `SHOEES` is corrected like `shoees`.
- **Shortened words:** the correction is the term as stored in the index. Some indexes store words in a shortened form, so it may be `shoe` for `shoes`; the search still matches.
- **Long searches and large indexes:** at most 10 misspelled words are looked up per search, and only a limited number of similar terms is compared for each, so on a very large index a better correction can be missed.
- **What is not changed:** rule conditions, analytics, activities and suggestions all see the text as typed. The browse (empty) query is never corrected.
- **Effect on analytics:** typo matches count in the hit total and in facet counts. With typo tolerance on, fewer searches find nothing, so fewer are recorded as "no results" in the search reports and insights; keep this in mind when comparing periods before and after turning it on.

The query tester's **Corrections** step lists each correction as "typed → corrected", and its **Apply typo tolerance** switch previews the search with typo tolerance on or off without saving anything. While the index has it off, turning the switch on shows *Previewing typo tolerance. It is off for this index; turn it on in Index settings.*, and the preview uses the index's saved lengths and weight.

## Caching and failures

- Any create, edit or delete of a rule, synonym or stopword set applies on the next search, on every web-farm server.
- If rules, synonyms, stopwords or typo corrections cannot be loaded or applied, the search still runs without them, and a warning is logged at most once a minute. The site's search code can tell which of them failed ([Custom search code › Response fields](custom-search-code#response-fields)).
- Every create, edit and delete of a stopword set writes an event-log entry (source `LuceneSuite`) with the set's name, index and words.

## Testing in the admin

**Site search → Indexes → (index) → Query tester** runs searches the way the site does, without recording analytics. Type a query and press Enter; an empty query lists all documents. On a faceted index, **Filter** applies facet values.

**Visitor** shows who the search runs as: *Anonymous*, or the contexts you chose. To search as someone else, select **Change**, then:

- type a context in **Add a context** and press Enter; or
- for users who can view Kentico's Contact groups application, tick groups under **Contact groups**. **Filter contact groups** narrows the list by name.

Select **Apply**, and the search runs again as that visitor, in both the **Results** and the **Compare** view. Contexts are sent as the site would send them; contact-group membership is not checked. Remove one with its ×.

**Results** and **Compare** switch between the two views. Switching keeps the query, the filters, the visitor, the language and every setting.

### Test in one language

On an index with several languages, **Language**, next to **Visitor**, chooses the language the search runs in. It starts at **All languages**, which searches every language at once; a visitor never does that, because a page searches in its own language only ([Localization › Indexes with several languages](localization#indexes-with-several-languages)). Choose a language, by its name in **Languages**, to see the results a visitor of a page in that language gets:

- **What it limits:** the results and their total, the facet counts under **Filter**, and pinned items: a pin in another language is not shown, as on the site. Rules, synonyms and stopwords still apply as they do for every language, because they belong to the index.
- **Both views:** the search runs again in the chosen language in **Results** and in both **Compare** columns.
- **From Search reports:** **Open "…" in the query tester** on a report filtered to a language opens the tester in that language ([Search reports › Language](search-reports#language)).

An index with one language shows no **Language** choice: its searches are the visitor's already.

### Results

A summary card above the results shows **Total hits** and **Elapsed** (milliseconds), and then what each step of the search did, in the order the steps ran. Select a step to open its details; selecting another one closes it.

| Step | The number counts | Details |
|---|---|---|
| **Synonyms** | Variants added to the search | **Synonyms applied**: one tag per variant, `term → replacement`, that opens the synonym |
| **Stopwords** | Words removed from the query | **Stopwords removed**: one tag per word, as typed. The tag opens the enabled set that removed the word (the first by name when several contain it); a word whose set was deleted or disabled since is shown without a link |
| **Rules** | Rules that fired | **Fired rules**: one chip per rule with an icon for what it mainly does (pin, boost, hide or custom data, the first that applies), its name and a summary of its actions such as `2 pins, 1 boost`. The chip opens the rule. Custom data is shown below the chips as JSON. A rule deleted since is shown as *(deleted)*, without a link |
| **Corrections** | Words corrected by typo tolerance | **Corrections**: one tag per corrected word, `typed → corrected` |

Each step shows one of three things:

- **a number**: the step ran. **0** means it changed nothing in this search;
- **off**: its switch under **Search steps** is off, so the search ran without it;
- **failed**: the step could not be applied, so the search ran without it. A warning below the steps says what was searched instead.

When the search has a correction, the **Did you mean** line follows the steps ([Did you mean in the query tester](suggestions#did-you-mean-in-the-query-tester)).

The results table has the columns **#** (position), **Title**, the index's other searched fields that have a value on the page, **Score** and **Actions**. A pinned hit has a **Pinned #n** tag before its title; its tooltip names the rule. The bar next to each score is relative to the top score on the page. Select a title, or anywhere in its row, to see the item's GUID and every stored field. Show 10, 25 or 50 rows per page.

When nothing matches, the **No documents match** box offers the next steps: the **Did you mean** suggestion when there is one, **Add synonym** for the query, **Turn on typo tolerance** while its switch is off (in the tester only; nothing is saved), and **Clear filters** while filters are applied.

If a search fails, **Search failed** offers **Try again**, which repeats the same search; the previous results stay on screen.

Use the **Search steps** switches, **Apply rules**, **Apply synonyms**, **Apply stopwords** and **Apply typo tolerance**, to see the results without each of them. **Apply typo tolerance** starts as the index has it set; the other three start on.

If your site's code narrows or orders its searches, for example to show only in-stock products or only what members may see, results here can differ from the site's. **Developer filters** adds those filters and that order to the tester's searches, in both Results and Compare.

With **Language** at **All languages**, the tester searches every language of the index, so its total can be higher than a page's; choose the page's language to match it ([Test in one language](#test-in-one-language)).

Filling in **Developer filters** needs the index's field names and types.
[Ask a developer to reproduce the site's filters](custom-search-code#reproduce-in-the-query-tester).
{: .developer }

#### Act on the results

Each shortcut opens a create page in the same tab with the values filled in. Nothing is saved until you save the rule or synonym there.

- **Create rule** and **Add synonym**, below the steps in the summary card, act on the query you searched: a new rule whose first condition is *Is* that query, or a new synonym with the query as its first term.
- **Pin for this query** and **Hide for this query**, the pin and eye icons in each result's **Actions** column and the buttons at the bottom of a result's details, open a new rule with the item under **Pinned items**, at position 1, or under **Hidden items**, and the query as its *Is* condition. Choose the pin's position in the rule.

A shortcut you cannot use is disabled, and the reason is in its tooltip and read out by screen readers:

| Reason | When |
|---|---|
| *Requires Site search → Manage rules* | Create rule, Pin and Hide, without **Manage rules** |
| *Requires Site search → Manage synonyms, stopwords and suggestions* | Add synonym, without **Manage synonyms, stopwords and suggestions** |
| *Search with a query first* | The search had an empty query |
| *The query is longer than 200 characters, the most a rule condition holds* | Pin and Hide, for a longer query |
| *The item has no ItemGuid* | Pin and Hide, for a document the index stores without one |

### Compare

The **Compare** view shows a **Baseline** and a **Tuned** column side by side. It is also where **Try in query tester** of the Index settings page compares unsaved field weights with the saved ones ([Change the field weights](index-settings#change-the-field-weights)). Both run the same query and filters and show the same number of results: 20, or 10 or 50 with **Rows per column**. Each column keeps its own settings:

- **Draft field weights** (Tuned, only after **Try in query tester**): searches with the unsaved field weights. All other settings then start the same in both columns, as a visitor's search uses them, so the weights are the only difference.
- **Apply rules**, **Apply synonyms** and **Apply stopwords**: off in Baseline and on in Tuned when you open Compare without unsaved field weights. A column that removed stopwords lists them under **Stopwords removed (n)**, linked to their sets.
- **Apply typo tolerance**: off in Baseline when you open Compare without unsaved field weights; in Tuned it starts as the index has it set. A column that corrected words lists them under **Corrections (n)**.
- **The visitor**: both columns search as the **Visitor** chosen at the top, shown as **Shared visitor**. To give one column its own, select **Change** in that column; its row then reads *Baseline's own visitor* or *Tuned's own visitor*, and later changes at the top no longer affect it. **Use the shared visitor** goes back.

Each column shows its **Total hits** and **Elapsed** time. When both columns have their results, a line above them sums up the difference per item, for example *Tuned changed 7 of the top 20 · 2 new · 1 dropped · top 3 unchanged*: the items that moved or are new, the items Baseline did not return, the Baseline items Tuned did not return, and whether the first three are in the same order. An item with several language documents counts once. When the lists match, the line reads *No changes in the top 20*.

Tuned has a **Moved** column: an arrow and the number of places a document moved up or down compared with Baseline, **—** when unchanged, or **New** when Baseline did not return it. **Not in this column (n)** lists the Baseline documents Tuned did not return. If a column's search fails, change one of its settings to try again.

### Related pages

- [Index settings](index-settings)
- [Configuration](configuration)
- [Query suggestions](suggestions)
- [Example store scenarios › Try it in the admin](example-store-scenarios#try-it-in-the-admin)
- [Search reports](search-reports)
- [Custom search code](custom-search-code)
