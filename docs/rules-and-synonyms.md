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

Open **Site search → Indexes → (index) → Rules**, **→ Synonyms** or **→ Stopwords**. Kentico's own Lucene index listing also has a **Search tuning** row action that opens the same section, and a **Search reports** one that opens the index's [Search reports](search-reports).

| Action | Permission |
|---|---|
| See the lists and open a rule or synonym read-only | Site search → View |
| Create, edit, publish and delete rules | Site search → **Manage rules** |
| Create, edit, publish and delete synonyms | Site search → **Manage synonyms, stopwords and suggestions** |
| Create, edit, publish and delete stopword sets | Site search → **Manage synonyms, stopwords and suggestions** |

Shortcuts from **Search reports**:

- In the **Search terms** table, **Create rule** on a query's row opens a new rule with one group holding a *Query text* condition *Is* that query, and **Add synonym** opens a new synonym with that query as its first term. In the **Did you mean** view, the suggested text is filled in as the second term.
- In the **Top clicked items** card, **Pin in a new rule** opens a new rule with that item on the **Pin** card at position 1, and **Hide in a new rule** opens one with the item on the **Hide** card. The rule has no conditions yet, so choose them before you save (see [Conditions](#conditions)).

The query tester has the same shortcuts for the query you searched, and **Pin for this query** and **Hide for this query** on each result, which also add the query as the rule's condition ([Act on the results](#act-on-the-results)).

A shortcut only fills the new form; nothing is saved until you save it.

If someone else saved the same rule or synonym after you opened it, your save is refused, so their change is not lost silently. On a rule, **Status** at the top of the form then shows *This item was changed by someone else.* with a **Reload** button. Reload asks first, because your unsaved changes are lost, and then loads their version.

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

**Rules** lists the index's rules with their Name, Priority, Status, **Published from (UTC)**, **Unpublish on (UTC)**, Conditions and Actions. On a narrow screen the two date columns are hidden. The status is worked out when the list loads:

| Status | When |
|---|---|
| Draft | Never published: the rule has no publish date and never fires |
| Scheduled | Its publish date is in the future |
| Published | Live: its publish date has passed and its unpublish date, if any, has not. The rule fires on matching searches |
| Unpublished | Its unpublish date has passed, or it was unpublished |

Each status shows as its name with its own icon, here and on the rule form: **Published** with a green check circle, **Draft** with a pencil, **Scheduled** with a clock and **Unpublished** with a minus circle. How a rule moves between them is described in [Publishing](#publishing).

A rule that the index's running [A/B test](ab-tests) turns off or on for a variant has an *In test: (test)* tag after its name. Select the tag to open the test's results. The rule's own status doesn't change: the test turns it off or on only for that variant's visitors.

- **Search by name** keeps the rules whose name contains the text, not case-sensitive.
- The status buttons (**All**, **Draft**, **Scheduled**, **Published**, **Unpublished**) filter by status. Each shows how many of the searched rules have that status.
- Click the **Name** or **Priority** header to sort. The default is priority, lowest first; ties are broken by rule id.
- Show 25, 50 or 100 rules per page.
- The search, status, sort, page and page size are kept per index for the browser tab's session, so returning from a rule shows the list as you left it. The selection is not kept.

With **Manage rules**, select rules with the row checkboxes to act on them together. When every rule on the page is selected and more rules match, **Select all {n} matching** selects every rule that matches the search and status, across all pages.

| Bulk action | What it does |
|---|---|
| **Publish** | Drafts and unpublished rules go live now. Scheduled rules go live now and keep their unpublish date. Published rules are unchanged. Reports, for example, *3 rules published.* |
| **Unpublish** | Asks first: *Published rules stop affecting searches now, and scheduled rules go back to drafts. Rules stay in the list, and you can publish them again at any time.* Then unpublishes them, for example *1 rule unpublished.* Drafts and unpublished rules are unchanged. |
| **Change priority** | **Shift by** adds a whole number to each rule's priority (negative moves rules earlier). **Set to** gives every rule the same priority, 1 or more. Select **Apply** to change them. |
| **Delete** | Asks first, naming up to three of the rules, then deletes them permanently |

Each rule is changed on its own. A rule that someone else changed since the list loaded, that is no longer in the index, or whose shifted priority would drop below 1, is left unchanged; the page then reports how many rules could not be changed, with the first reason, for example *1 rule could not be unpublished: it was changed by someone else. Reload and try again.* The other rules are changed. With **Select all … matching**, nothing is changed when the number of matching rules differs from the one you saw (*The matching rules changed. Reload and try again.*). A selection without it can hold at most 1,000 rules.

Every bulk action is written to the event log (source `LuceneSuite`, event codes `RULES_BULK_PUBLISH`, `RULES_BULK_UNPUBLISH`, `RULES_BULK_PRIORITY` and `RULES_BULK_DELETE`) with each rule's values before and after. A rule's publication is written as `draft`, `published from 2026-01-01 00:00:00Z` or `published from … until …`.

Without **Manage rules**, the list has no checkboxes, no **Create rule** button and no delete action; **Edit** opens the rule read-only.

An index without rules shows **No rules yet** with a link to **Search reports**, where most rules start from a query (see the [shortcuts from Search reports](#authoring-in-the-admin)). With **Manage rules** it also has a **Create rule** button.

### Publishing

Rules, synonyms, stopword sets and [curated suggestions](suggestions#suggestions-you-add) are published the way Kentico publishes content items. Searches use only the published ones, so you can prepare a change as a draft, publish it when it is ready, or schedule it to go live and to stop on given dates.

| Status | Badge | Searches use it |
|---|---|---|
| **Draft** | Pencil | No. It was never published and has no publish date. |
| **Scheduled** | Clock | Not yet. Its publish date is in the future. |
| **Published** | Green check circle | Yes. Its publish date has passed and its unpublish date, if any, has not. |
| **Unpublished** | Minus circle | No longer. Its unpublish date has passed, or it was unpublished. |

The publish date is inclusive and the unpublish date exclusive. Statuses are checked on every search, so a scheduled item goes live, and stops, at its date without a save or a cache clear.

Each item has one version. A new item is saved as a **Draft** and doesn't affect searches until you publish it. Selecting **Save** on a published item puts your changes live at once; there is no separate draft of a published item.

**The status.** At the top of the edit form of all four types, **Status** shows the badge and, next to it, the dates in your local time:

| Status | Detail |
|---|---|
| Scheduled | *Goes live (date) · until (date)* |
| Published | *Since (date) · until (date)* |
| Unpublished | *Since (date)*, the date it stopped |

The *until* part is shown only when an unpublish date is set. On the create form it says *Save to publish.*: an item can be published once it is saved.

**The actions** are a split button in the page's toolbar, beside **Save**, as in the content hub: a main action and a menu of more. The button is disabled, with the tooltip *Save to publish.*, while the form has unsaved changes, so what goes live is what you saved. Without the permission to edit the item, there is no button.

| Status | Main action | Menu |
|---|---|---|
| Draft | **Publish** (primary) | **Publish and schedule…** |
| Unpublished | **Publish** (primary) | **Publish and schedule…** |
| Scheduled | **Publish now** | **Change schedule…**, **Cancel schedule** (back to Draft) |
| Published | **Unpublish** | **Schedule unpublish…** |

- **Publish** and **Publish now** put the item live at once. A scheduled item keeps its unpublish date.
- **Unpublish** asks first: *Unpublish now?* — *Searches stop using it right away. You can publish it again at any time.*
- **Publish and schedule…** and **Change schedule…** open a dialog with **Publish on** (required: *Choose when it goes live.*) and **Unpublish on** (optional: *Leave empty to keep it published.*). A **Publish on** date that has already passed publishes now. **Schedule unpublish…** has only **Unpublish on**; leaving it empty keeps the item published. You enter the dates in your local time, as the dialog says (*In your local time.*), and select **Schedule** to apply them. **Unpublish on** must be later than **Publish on** (*Unpublish on must be later than Publish on.*) and in the future (*Unpublish on must be in the future.*).

After an action the page reloads with the new status and a message:

| Action | Message |
|---|---|
| Publish, Publish now | *Published.* |
| Publish and schedule, Change schedule | *Publishing scheduled.* |
| Cancel schedule | *Schedule canceled. It is a draft again.* |
| Unpublish | *Unpublished.* |
| Schedule unpublish | *Unpublish date saved.* |

An action is refused, and nothing changes, when a dialog shows one of these messages:

| Message | Why |
|---|---|
| *Someone else changed this item. Reload to see the latest version, then try again.* (with **Reload**) | The item was saved by someone else since the page loaded. |
| *The status changed since this page loaded. Reload to see it.* (with **Reload**) | The action no longer fits the status, for example the schedule has gone live meanwhile. |
| *This item no longer exists. It may have been deleted.* | The item was deleted. |

Publishing needs the same permission as saving: **Manage rules** for rules, **Manage synonyms, stopwords and suggestions** for synonyms, stopword sets and curated suggestions. Without it the form shows the status and dates but the toolbar has no publish button.

A publish action is a change like any other: it is written to the event log with the item's `RULE_UPDATE`, `SYNONYM_UPDATE`, `STOPWORD_SET_UPDATE` or `CURATED_SUGGESTION_UPDATE` code.

#### Dates and time zones

- **In the schedule dialog and the status:** you enter and see the dates in your own time zone. The item goes live and stops at exactly that moment, wherever the server is.
- **In the rules list and the event log:** the same moment in UTC.
- **In the database:** the server's local time, like every date Kentico stores. All servers of a web farm must therefore run in the same time zone. If you move the site to a server in another time zone with a copy of its database, or change the server's time zone, the stored dates mean other moments: check the scheduled items and change their schedule to the right dates.
- **In CI/CD files:** UTC. Kentico converts the dates when it stores and restores the files, so an item keeps its moment on a server in another time zone.
- **When the server's clocks change:** in the hour that repeats in autumn, the stored date can't say which of the two passes you meant, and it counts as the second one, in standard time. An item that should go live in the first pass goes live an hour later. Avoid that hour, or check the date after scheduling. Servers that run in UTC have no such hour.

## Rules

### The rule form

Select **Create rule** on the [rules list](#the-rules-list), or **Edit** on a rule's row, fill in the form and select **Save**.

The form has three sections: **General** (Name to Priority), **Conditions** and **Actions**. Above them, **Status** shows the rule's publish status; the publish button is in the toolbar beside **Save** ([Publishing](#publishing)).

| Field | Default | Meaning |
|---|---|---|
| Name | | Shown in lists, the query tester and nowhere on the site |
| Description | | Notes |
| Priority | 10 | ≥ 1. 1 runs first. When two rules pin to the same position, the earlier rule wins. Ties are broken by rule id. |
| Conditions | none | When the rule fires; see [Conditions](#conditions) |
| Actions | none | What the rule does to the results; see [Actions](#actions) |

A rule needs at least one action. A new rule is saved as a **Draft** and fires only once you publish it. Saving a published rule changes what searches do at once.

Without **Manage rules**, the rule opens read-only: every condition and action shows its values, and there are no **Add** or remove buttons.

When the index's running [A/B test](ab-tests) changes the rule, a note above **Status** says what it does, one line per variant, for example *Variant B of "Gouge banner off" turns this rule off for its visitors while the test runs.* or *… turns this rule on for its visitors while the test runs.* You can still edit, save, publish and unpublish the rule. Unpublishing a rule the test turns off, or publishing one it turns on, removes that difference between the variant and the control, and the test's results then warn about it ([A/B tests › Read the results](ab-tests#read-the-results)).

### Conditions

![The Conditions section of a rule: "The rule fires when any of these groups match", then Group 1, which matches when all of its conditions are true, holding one Query text card with Query "Contains" and Words "gouge", an Add condition button inside the group and Add condition group below it](assets/images/admin/rule-editor-conditions.png)

Conditions sit in **groups**, and each condition is a card in its group:

- **The rule:** *The rule fires when* **any** *of these groups match* (the default), or **all** of them.
- **A group:** *Matches when* **all** *of these conditions are true* (the default for a new group), or **any** of them.
- **Between cards:** an **And** line in a group that needs all of its conditions, an **Or** line in one that needs any.

For example, *Query text contains `chisel`* and *Facet value Category is Chisels* in one group that needs all of them fire only when both are true. Put them in two groups of a rule that needs any group, and either one fires the rule.

To build the conditions:

1. Select **Add condition group** and pick a condition type. The new group holds that condition.
2. To add a condition to a group, select **Add condition** in that group and pick a type.
3. Choose **any** or **all** in the sentences at the top of the section and of each group.
4. To remove a condition, select the bin on its card. Removing the last condition of a group removes the group; the bin beside a group's sentence removes the whole group.

![The Add condition menu open under a group: Query text, Facet value, Contact group and Query matches a field value, each with its icon and a line that explains it, then below a divider the developers' Seasonal sale condition, "Matches searches made during a sale's months, in UTC."](assets/images/admin/rule-editor-condition-menu.png)

The type menu lists the built-in conditions first, then the ones your developers added, each with its icon, name and a line that explains it. With more than 12 condition types, **Find a type** above the list keeps the types whose name contains the text.

A rule with **no** conditions fires on every search of the index. While there are none, the form shows the warning **No conditions: this rule applies to every search.** It is only a warning: the rule can still be saved without conditions, for example to pin an item on every search.

| Condition | Settings | Matches when |
|---|---|---|
| **Query text** | **Query** (*Is*, *Starts with*, *Ends with* or *Contains*) and **Words** | The query is these words, starts with them, ends with them, or holds them together and in order. *Is* with empty **Words** matches the empty (browse) query. |
| **Facet value** | **Facet** and **Value** | The visitor applied this facet value |
| **Contact group** | One or more contact groups | The visitor's contact is in at least one of them |
| **Signed-in member** | None | The visitor is signed in as a member |
| **Member is in role** | One or more member roles | The visitor is a signed-in member with at least one of them |
| **Query matches a field value** | **Field** | The whole query equals a value of that index field, such as a brand name |
| Your developers' types | Their own fields | What your developers made them check |

How *Query text* compares the words:

- Both sides are lower-cased, trimmed and have their whitespace collapsed. `Black  Friday deals` contains `black friday`.
- Matching is on **whole words**: *Starts with* `coffee` does not match `coffeemaker`.
- **Punctuation is kept**: *Contains* `black friday` does not match `black friday!`. Synonyms trim punctuation; rules do not.
- Rules see the query **as typed**, never its synonym variants.

Facet dimensions, facet values, contact group and member role code names are compared exactly (case-sensitive).

In a *Facet value* card, **Facet** lists the index's facet dimensions; **Value** lists the dimension's values with their document counts, as an empty search with rules and synonyms off reports them (the top values, as many as the index's [**Values per filter**](index-settings#filters) setting allows). Choose **Other value…** to type a value that is not listed. A stored dimension or value the index no longer reports is kept and marked *not in the index*. For an index without facets, or when the values cannot be loaded, you type the dimension and value. To require two facet values, add two *Facet value* conditions to a group that needs all of its conditions.

#### Contact groups

A *Contact group* condition targets visitors by Kentico's [contact groups](https://docs.kentico.com/documentation/business-users/digital-marketing/contact-groups). It matches when the current visitor's contact is in at least one of the condition's groups. Every search reads it the same way, whatever runs it: the search widgets and endpoints, a page's own search code, or the search service called from code. No setting turns it on, and the site's code sends nothing for it.

See it in the example store: [Returning searchers](example-store-scenarios#returning-searchers).

A *Contact group* card holds 1–20 contact groups; **Add contact group** adds one more. You pick each group by its display name, and the rule stores its code name. Recipient lists are not offered, and at most 500 groups are listed. Saving checks that every chosen group exists; a group deleted later stays in the rule and simply never matches.

- Picking needs Contact groups → View (administrators always have it). Without it, the card says so, and the rule's groups show by code name.
- Under Kentico's customer data platform, which replaces contact groups with segments, no contact groups are offered and no *Contact group* condition matches.

What the visitor's contact groups are:

- Only contacts that already exist count. The Suite never creates a contact to read its groups, so a visitor without a contact (for example before consenting to tracking) is in no group.
- Membership is read when a rule with a *Contact group* condition is checked, and cached per contact for 5 minutes or until a contact group or its members change. A search whose published rules have no such condition reads no groups.
- Page preview, Page Builder and the admin's own searches (rule and search previews, the query tester) never use the editor's contact: there the visitor is in no group, except for the groups you choose in the [query tester](#search-as-a-visitor).
- When the groups can't be read, the search still runs: *Contact group* conditions don't match, and a warning is logged at most once a minute, without the visitor's data.

#### Members

*Signed-in member* and *Member is in role* target visitors signed in to the site as [members](https://docs.kentico.com/documentation/business-users/members). *Signed-in member* matches a signed-in visitor whose user name is a member's; a visitor signed in some other way, such as an employee login whose name no member has, does not match. *Member is in role* matches a signed-in member with at least one of the condition's member roles. Like contact groups, they work the same in every search, and the site's code sends nothing for them.

A *Member is in role* card holds 1–20 member roles; **Add member role** adds one more. You pick each role by its display name, and the rule stores its code name. At most 500 roles are listed. Saving checks that every chosen role exists; a role deleted later stays in the rule and simply never matches. Picking needs Members → View (administrators always have it); without it, the card says so, and the rule's roles show by code name.

What the visitor's membership is:

- A visitor is a member while signed in to the site. Anonymous visitors match neither condition.
- A member's roles are read only when a rule with a *Member is in role* condition is checked for a signed-in visitor, and cached for 5 minutes or until a member, role or role assignment changes. A search whose published rules have no member condition reads nothing.
- Page preview, Page Builder and the admin's own searches (rule and search previews, the query tester) never treat the editor as a member: neither condition matches there, unless the query tester [assumes](#assume-visitor) it.
- When the roles can't be read, the search still runs: *Member is in role* conditions don't match, and a warning is logged at most once a minute, without the member's data. Nothing about the member is stored.

#### Query matches a field value

![A Query matches a field value card with its Field list open, showing the index's fields AddedOn, Body, Brand, Category, ContentTypeName, InStock, ItemGuid, LanguageName, Price and Price range](assets/images/admin/rule-editor-field-list.png)

This condition fires a rule for every value of a field without a rule per value, for example to promote a brand whenever a visitor searches for exactly that brand's name:

- **Field** lists the index's fields. A stored field the index no longer has is kept and marked *not in the index*. When the fields cannot be listed, you type the field name.
- The whole query must equal one value of the field, ignoring capitals and extra spaces. With the field `Brand`, the queries `Ironbark Tool Co.` and `  ironbark  tool co. ` match the brand *Ironbark Tool Co.*; `ironbark` does not. The empty (browse) query never matches.
- Only content the search could return counts. A value held only by content the visitor may not see, by content in a language other than the one searched, or by deleted content does not match.
- On a field with more than 10,000 different values, or whose values have more than 1,000,000 characters together, capitals count: the query must match the value as the index stores it.
- A rule whose field the index does not have is skipped at search time; the query tester lists it under **Skipped rules** ([Results](#results)).

#### Conditions your developers add

Your developers can add condition types of their own, for example *Seasonal sale*, which matches during chosen months. They appear in the type menu after the built-in ones, and each card shows the fields the developers gave it. A field that breaks its rules, such as a month of 13, shows the reason under it when you leave the field, and the rule is not saved until you fix it. Some fields may show *This field cannot be edited here. Its saved value is kept.*: their value stays as it was.

A developer writes and registers a condition type in the site's code.
[Ask a developer to add a condition type](rules-in-code#write-a-condition)
{: .developer }

#### Unknown condition and action types

![A rule's group holding a Query text card and, after an And line, an Unknown condition type card whose only control is its bin, with the warning "Unknown condition type 'Acme.Missing'. Searches skip this rule until a developer registers it."](assets/images/admin/rule-editor-unknown-condition.png)

When a condition or action type your developers added is removed from the site, the rules that use it keep it as an **Unknown condition type** or **Unknown action type** card with the warning *Searches skip this rule until a developer registers it.* You can only remove the card. Saving the rule keeps it unchanged, so the rule works again as soon as the type is back. In the rules list, the **Conditions** column shows *Unknown type '…'* for it, and the **Actions** column *1 unknown action*.

The type comes back when a developer registers it again under the same identifier.
[Ask a developer about types that are no longer registered](rules-in-code#types-that-are-no-longer-registered)
{: .developer }

### Actions

![The Add action menu open above its button: Pin, Hide, Boost and Custom data, each with its icon and a line that explains it, then below a divider the developers' Feature a brand action, "Raises one of the store's brands in the results."](assets/images/admin/rule-editor-action-menu.png)

Select **Add action** and pick an action type. The menu lists the built-in actions first, then the ones your developers added:

| Action | What picking it does |
|---|---|
| **Pin** | Opens the item picker; the chosen items go on the **Pin** card ([Pins](#pins)) |
| **Hide** | Opens the item picker; the chosen items go on the **Hide** card ([Hides](#hides)) |
| **Boost** | Adds a Field, Value and Strength row to the **Boost** card ([Boosts and buries](#boosts-and-buries)) |
| **Custom data** | Adds the **Custom data** card ([Custom data](#custom-data)). A rule has one; while it has it, the menu shows *Already added*. |
| Your developers' types | Adds a card with the fields the developers gave the type ([Actions your developers add](#actions-your-developers-add)) |

![The Actions section of a rule with two cards: a Pin card holding the article "Sharpening a bowl gouge on a jig" at position 1 with "Pinned items must match the applied filters" checked, and a Custom data card with a banner text in its JSON, then Add action below them](assets/images/admin/rule-editor-action-cards.png)

All pins of a rule share one **Pin** card, all hides one **Hide** card and all boosts one **Boost** card. The bin at the top of a card removes everything on it. While a rule has no actions, the section says *No actions: the rule changes nothing when it fires.*, and **Save** is refused with *Add at least one action.*

#### Pins

- A pinned item is placed at its 1-based position (1–300) in the full result list, wherever it would otherwise rank. It **does not need to match the query**.
- Pinned items count in the total number of results and in facet counts.
- An item already ranked elsewhere moves to its pinned position; it is never listed twice. For multilingual indexes, every language document of the item is one pin.
- A pin past the end of the results is appended.
- A pin is skipped when the item is not in the index, when any fired rule hides it, or, with **Pinned items must match the applied filters** on, when it does not match the request's filters: its facet filters and any filters the site's code adds to the search.
- A pin is always skipped when the site's access filter excludes the item, for example content only members may see, whatever **Pinned items must match the applied filters** says. Developers set this filter; see [Custom search code › Decide what visitors may see](custom-search-code#decide-what-visitors-may-see).
- In the query tester, a pinned result has a **Pinned #n** tag whose tooltip names the rule.

On the **Pin** card, **Pin items** searches the index (rules off, no analytics; the first 20 results) to pick items. Each pinned item shows its title and a **Position** field; new pins take the lowest free positions. An item that has left the index has a **Not in this index** tag. **Pin in a new rule** on the Search reports **Top clicked items** card opens a new rule with that item already pinned at position 1; **Pin for this query** in the query tester does the same and adds the query as the condition.

![The Pin card with two pinned items and the checkbox "Pinned items must match the applied filters" showing a dash, because one pin has the setting on and the other off](assets/images/admin/rule-editor-pins-mixed.png)

**Pinned items must match the applied filters** is stored for each pin; the checkbox under the pins sets it for all of them:

- **Checked** (the default): every pin has it on. **Cleared**: every pin has it off.
- **A dash:** the pins differ, for example in a rule your developers created in code. Each pin keeps its own setting until you select the checkbox, which then sets all of them.
- **New pins** take the setting the pins share, or on while they differ.

#### Hides

Hidden items are removed from results, totals and facet counts. A hide beats any pin, from any rule. On the **Hide** card, **Hide items** picks items the same way as **Pin items**. An item can't be both pinned and hidden by the same rule: **Save** then shows *Item is also pinned by this rule.* **Hide in a new rule** on the Search reports **Top clicked items** card opens a new rule with that item already on the **Hide** card; **Hide for this query** in the query tester does the same and adds the query as the condition.

#### Boosts and buries

Each row of the **Boost** card is a **Field**, a **Value** and a **Strength** from −100 to 100, not 0; **Add boost** adds a row. A document matches when that index field holds the exact value, or the value's words as a phrase. Its score is multiplied by the index's [**Strongest rule boost**](index-settings#ranking) raised to Strength/100:

| Strength | Factor with the default **Strongest rule boost** of 10 |
|---|---|
| 100 | × 10 |
| 50 | × 3.16 |
| −50 | ÷ 3.16 |
| −100 | ÷ 10 (bury) |

Boost **index fields**, not facets: a facet dimension matches only if the indexing strategy also writes it as a field.

#### Custom data

The **Data (JSON)** field of the **Custom data** card holds a JSON object of at most 1 KB. It is returned to the site unchanged, so the site can show a banner, a redirect hint or anything else when a rule fires, for example the text of a banner about free shipping. Custom data has a fixed format that the site's code reads, so get the exact text to paste from your developers. The query tester shows it in its **Rules** step, under the fired rules.

Saving custom data in the admin does not change the page by itself: the results page shows it only when the site's code reads it and renders it.

A developer reads the custom data of the fired rules from each search response and renders it, for example as a banner above the results.
[Show rule custom data on the results page](custom-search-code#reading-rule-output)
{: .developer }

On most pages custom data stays on the server, and only what the page shows from it reaches visitors. A site can also let visitors' browsers fetch search results directly from a search endpoint. If its developers turned on rule data for that endpoint, the full custom data of every rule that fires is sent to the visitor's browser, where anyone can read it, including the parts the page does not show. On such a site, write custom data only for visitors to read: no internal notes, names or plans.

Whether an endpoint sends rule data is set in the site's code.
[Ask a developer which search endpoints send rule data](search-endpoint#rule-output)
{: .developer }

#### Actions your developers add

Action types your developers add, such as *Feature a brand* with a **Brand** and a **Strength**, each get their own card, with their fields checked the same way as [conditions your developers add](#conditions-your-developers-add). Such an action can pin, hide, boost or return custom data like the built-in ones, and it can also keep only the results whose field has a chosen value. A rule holds at most 25 of them.

A developer writes and registers an action type in the site's code.
[Ask a developer to add an action type](rules-in-code#write-an-action)
{: .developer }

### When several rules fire

All fired rules apply together, in priority order:

- **Pins:** rules place their pins in priority order. If the position is already taken by an earlier rule, the pin moves to the next free position (up to 300). An item pinned by an earlier rule keeps that rule's position.
- **Hides:** the union of all hides.
- **Boosts:** strengths for the same field and value are added, then clamped to ±100. +50 and +80 give +100. Opposite strengths that cancel out to 0 are dropped. At most the 200 strongest boosts apply to one search; the rest are left out and a warning is logged.
- **Custom data:** one entry per fired rule that has it, in run order.
- **Filters** of actions your developers add: a result must pass all of them.

### Limits

| Item | Limit |
|---|---|
| Conditions per rule, in all groups together | 25 |
| Words of a *Query text* condition | 200 characters |
| Contact groups per *Contact group* condition | 20 |
| Member roles per *Member is in role* condition | 20 |
| Pins per rule / highest position | 300 / 300 |
| Hides per rule | 50 |
| Boosts per rule | 50 |
| Boost field name | 100 characters |
| Boost value, facet dimension, facet value | 200 characters |
| Custom data | 1 per rule; 1 024 bytes (UTF-8, compact JSON) |
| Settings of one condition or action, of any type | 4 096 bytes (UTF-8, compact JSON) |
| Actions of your developers' types per rule | 25 |

The editor checks these with the same rules the search uses, while you type: a message appears under a control once you leave it, or after a failed save. For example, a pin position outside the range shows *Must be 1–300.* and a strength of 0 shows *Must be −100..100 and not 0.* A problem with a pinned or hidden item, or with a whole list, shows under the field and names the item or the condition. At a limit, the **Add** button is disabled and the text beside it says why, for example *A rule can have up to 25 conditions.* A stored rule that is no longer valid is skipped at search time, and a warning naming it is logged at most once a minute per index.

## Synonyms

### The synonyms list

**Site search → Indexes → (index) → Synonyms** lists the index's synonyms, the last changed first:

| Column | Shows |
|---|---|
| Terms | Two-way: `laptop ⇔ notebook`. One-way: `tv → television`, with the input term before the arrow. |
| Kind | *Two-way* or *One-way* |
| Status | **Draft**, **Scheduled**, **Published** or **Unpublished**, with their badges ([Publishing](#publishing)). Searches use only published synonyms. |
| Last modified (UTC) | When the synonym was last saved |

- **Find a synonym:** type part of a term or of an input term in the list's search box.
- **Sort:** select the **Kind** or **Last modified (UTC)** header.
- **Open a synonym:** select its row. Without **Manage synonyms, stopwords and suggestions** it opens read-only.
- **Delete a synonym:** select the delete action (the bin) on its row and confirm. The synonym is removed permanently and its row leaves the list; the next search no longer uses it. To stop using a synonym without losing it, open it and select **Unpublish** ([Publishing](#publishing)).

*Invalid — open to fix* in place of the terms marks a synonym whose stored terms break the rules below; searches skip it until you open it, correct it and save.

Without **Manage synonyms, stopwords and suggestions**, the list has no **Create synonym** button and no delete action.

### The synonym form

On the [synonyms list](#the-synonyms-list), select **Create synonym**, or open a synonym. Fill in the form and select **Save**. A new synonym is saved as a **Draft**: select **Publish** beside **Save** for searches to use it ([Publishing](#publishing)).

| Field | Meaning |
|---|---|
| Kind | **Two-way: every term finds the others** or **One-way: the input term finds the terms**, side by side |
| Input term | One-way only: the term that expands. Searches for the terms below do not find it. |
| Terms | Two-way: 2–20 terms. One-way: 1–20 terms. Added and removed as described in [Term and word lists](#term-and-word-lists). |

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

A stopword set is a named list of words that are removed from the query text of one index before it is searched: filler such as `buy`, `cheap` or `online`, or a brand name every product carries. Each set holds up to 1 000 single words of at most 50 characters. Only published sets are loaded, and a set that fails validation is skipped; an invalid set is logged at most once a minute per index.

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

Open **Site search → Indexes → (index) → Stopwords**. The list shows each set's **Name**, its **Words** (the count and the first three words, for example `3 words: buy, cheap, shoes`), **Status** (**Draft**, **Scheduled**, **Published** or **Unpublished**) and **Last modified (UTC)**, newest first. Search the list by a name or by a word. Anyone with Site search → View can open a set read-only; creating, editing, publishing and deleting sets needs **Manage synonyms, stopwords and suggestions**, the same permission as synonyms.

To add a set, select **Create stopword set**, fill in the form and select **Save**. The set's edit page opens with the set as a **Draft**; select **Publish** beside **Save** for searches to use it ([Publishing](#publishing)).

| Field | Meaning |
|---|---|
| Start from | **Empty set** or **Language preset**. Only a new set has this choice. |
| Language | Language preset only: the language whose list the set starts with |
| Name | Up to 200 characters, shown in the list and in the query tester. Required for an empty set. With a language preset, leave it empty to name the set after the language, such as *German stopwords*. |
| Words | Empty set only, and on the edit page. Each word: one word only, at most 50 characters, with a letter or digit, no duplicates (ignoring case and edge punctuation). Up to 1 000 words, added and removed as described in [Term and word lists](#term-and-word-lists). |

**Language preset** fills the new set with a ready-made list of one language: Arabic, Armenian, Basque, Brazilian Portuguese, Bulgarian, Catalan, Czech, Danish, Dutch, English, Finnish, French, Galician, German, Greek, Hungarian, Indonesian, Irish, Italian, Latvian, Norwegian, Persian, Portuguese, Romanian, Russian, Sorani, Spanish, Swedish and Turkish. Choose a language and save; the set opens with the language's words, which you can edit.

- The words are **copied**, not linked: the set never changes when the Suite is upgraded, and editing it changes nothing else.
- Words that differ only in punctuation at their ends are kept once.
- Hindi is not offered, because its list would also remove unrelated words.
- The English list mostly repeats the words that are ignored anyway. A preset helps most in another language, or as a starting point you trim.

A set whose stored words are damaged shows **Invalid words: fix or delete this set** in the list. Its form opens with no words and an error under **Words** that quotes the stored text; the text is kept until you save at least one valid word, which replaces it.

If someone else saved the set after you opened it, your save is refused with **This stopword set was changed by someone else. Reload to see the changes.** Every create, edit and delete is written to the event log (event codes `STOPWORD_SET_CREATE`, `STOPWORD_SET_UPDATE` and `STOPWORD_SET_DELETE`).

### Removed words

The query tester lists the words removed from the visitor's text in its **Stopwords** step, as typed. Words removed only from synonym variants are not listed. To see the full text searched, turn **Apply stopwords** off in the query tester's **Search settings** ([Results](#results)).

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

The query tester's **Corrections** step lists each correction as "typed → corrected", and its **Apply typo tolerance** switch, under **Search steps** in **Search settings** ([Results](#results)), previews the search with typo tolerance on or off without saving anything. While the index has it off, turning the switch on shows *Previewing typo tolerance. It is off for this index; turn it on in Index settings.*, and the preview uses the index's saved lengths and weight.

## Caching and failures

- Any create, edit or delete of a rule, synonym or stopword set applies on the next search, on every web-farm server.
- If rules, synonyms, stopwords or typo corrections cannot be loaded or applied, the search still runs without them, and a warning is logged at most once a minute. The site's search code can tell which of them failed ([Custom search code › Response fields](custom-search-code#response-fields)).
- Every create, edit and delete of a stopword set writes an event-log entry (source `LuceneSuite`) with the set's name, index and words.

## Testing in the admin

**Site search → Indexes → (index) → Query tester** runs searches the way the site does, without recording analytics. Type a query and press Enter; an empty query lists all documents. On a faceted index, **Filter** applies facet values.

**Results** and **Compare** switch between the two views. Switching keeps the query, the filters and the search settings.

### Search settings

Who the search runs as and which steps it runs are set in the **Search settings** panel. To open it, select the gear button at the right end of the row with **Results** and **Compare** (screen readers announce it as *Search settings*). The panel holds, from top to bottom:

- **Visitor**: who the search runs as ([Search as a visitor](#search-as-a-visitor)).
- **Assumed conditions**: conditions the search treats as met ([Assume visitor](#assume-visitor)).
- **Access filters**, when your developers limit what visitors may see in this index: each filter's rule, and other values to try for its fields ([Test an access filter](#test-an-access-filter)).
- **Language**, on an index with several languages ([Test in one language](#test-in-one-language)).
- **Test variant**, while an A/B test of the index runs ([A/B tests › Check a variant in the query tester](ab-tests#check-a-variant-in-the-query-tester)).
- In the **Results** view, **Search steps**: the switches **Apply rules**, **Apply synonyms**, **Apply stopwords** and **Apply typo tolerance** ([Results](#results)).
- In the **Compare** view, **Left column** and **Right column**: each column's own switches, visitor and assumed conditions ([Compare](#compare)).

Nothing changes until you select **Apply** at the bottom of the panel; the search then runs again from page 1. **Cancel** or the × closes the panel and discards the changes.

The query tester starts with the settings of a visitor's search: an *Anonymous* visitor in no contact group, no assumed conditions, **All languages**, no test variant, **Apply rules**, **Apply synonyms** and **Apply stopwords** on, and **Apply typo tolerance** as the index has it set. Each setting that differs shows as a chip in the **Applied filters:** row, next to the facet and developer filter chips:

| Setting | Chip |
|---|---|
| Language | *Language:* and the language's name, such as *Language: Deutsch* |
| Test variant | *Variant:* and the variant, such as *Variant: B (Titles first)* or *Variant: Control* |
| Contact group | One chip per group, such as *Contact group: Heartwood searchers* |
| Assumed condition | One chip per condition: its type, with the roles of a *Member is in role* condition, such as *Member is in role: Woodturners* |
| Search step (**Results** view only) | *Rules off*, *Synonyms off*, *Stopwords off*, and *Typo tolerance on* or *Typo tolerance off* when it differs from the index's setting |

Select a chip to open **Search settings**. Its × puts that one setting back and searches again from page 1. **Clear all** removes every facet value, developer filter and sort, and puts every search setting back. While any of these chips shows, the gear button carries a dot.

#### Search as a visitor

**Visitor** shows, in a dashed box, who the search runs as: *Anonymous*, *Signed-in member* or *Member in roles:* with the roles ([Assume visitor](#assume-visitor)), then the chosen contact groups as tags, or *In no contact group*. To search as a visitor in contact groups:

1. Open **Search settings** and, under **Visitor**, select **Select contact groups**. The **Change the visitor** panel opens.
2. Tick groups under **Contact groups**; **Filter contact groups** narrows the list by name.
3. Select **Apply** in **Change the visitor**, then **Apply** in **Search settings**.

The search runs again as a visitor in those groups, in both the **Results** and the **Compare** view, and each group shows as a chip. *Contact group* conditions see the chosen groups, never your own contact. Remove a group with the × on its tag in **Search settings**, or on its chip. Picking needs Contact groups → View; under the customer data platform no groups are offered.

### Assume visitor

**Assumed conditions**, under **Visitor** in **Search settings**, lists conditions the search treats as met, so you can see what a member, a member with a role, or a visitor your developers' conditions describe gets, without signing in as one. It shows the conditions as tags, or *None*. To assume a condition:

1. Open **Search settings** and, under **Assumed conditions**, select **Select conditions**. The **Change the assumed conditions** panel opens.
2. **Assume a condition** opens the same list of condition types as a rule's conditions, without *Query text*, *Facet value*, *Query matches a field value* and *Contact group* (contact groups have **Visitor**; the query and facets are the search's own).
3. Fill in the card as in a rule: member roles for *Member is in role*, the settings form for a developer's condition. *Signed-in member* has no settings.
4. Select **Apply** in **Change the assumed conditions**, then **Apply** in **Search settings**. The search runs again in both views, and each condition shows as a chip. **Cancel** or closing a panel changes nothing. Remove a condition with the × on its tag or chip, or the card's remove button.

How a rule's condition counts as met:

- **Member conditions simulate a member:** assuming *Signed-in member* or *Member is in role* makes the visitor a signed-in member in every role the assumed conditions name, and the rules' member conditions are checked against that member. The search also shows the secured documents that member may see ([Secured content › Who sees what](secured-content#who-sees-what)); without a member condition it shows public documents only. **Visitor** names who the search runs as: *Anonymous*, *Signed-in member*, or *Member in roles:* with the roles. Assuming *Member is in role: Editors* meets *Member is in role: Editors, Authors* in any order, and *Signed-in member*, but not *Member is in role: Authors*. Assuming *Signed-in member* alone meets no role condition.
- **Developers' conditions: same type, same settings:** a developer's condition is met when an assumed condition has its type and the same field values. Settings that differ only in the order of their fields or in spacing count as the same. An assumed developer's condition is not run, so its time budget and failures don't apply to it.
- **Everything else as usual:** conditions that aren't assumed are checked as for any admin search, where no one is a member ([Members](#members)).
- **Limits:** up to 10 conditions; a *Member is in role* card holds up to 20 roles, and blank role rows are dropped on **Apply**. The search refuses more roles, or a condition whose settings are over 4 KB, with a message.
- **Only here:** assumed conditions apply to the query tester's searches only. A visitor's search, a widget or a search address can't set them.

In **Compare**, each column can assume its own conditions ([Compare](#compare)).

### Test an access filter

Your site's code can limit what each visitor may see, for example to the articles already published or to their own company's products. The query tester then shows an **Access** step after each search. Select it to read each filter's rule, such as *Shows Type = Product or Published up to 2026-12-19 23:59 UTC.*

The tester searches without a signed-in visitor. To see what another visitor, or the same visitor on another day, gets:

1. Open **Search settings** and go to **Access filters**.
2. Enter the values to try, one per line, or a first and last day for a date. Empty boxes keep the filter's own values.
3. Select **Apply**. The results change, the **Access** step shows the rule with your values, and a chip such as *Assumed access: Published up to 2027-01-31* stays above the results. Its × goes back to the filter's own values.

Nothing is saved, and visitors are not affected.

When the step reads **Access: failed**, a filter could not be applied and the search shows nothing, here and on the site. Select the step to see which filter it is and why.
[Ask a developer to check the access filter](custom-search-code#when-a-filter-cant-be-applied)
{: .developer }

### Test in one language

On an index with several languages, **Language** in **Search settings** chooses the language the search runs in. It starts at **All languages**, which searches every language at once; a visitor never does that, because a page searches in its own language only ([Localization › Indexes with several languages](localization#indexes-with-several-languages)). To see the results a visitor of a page in one language gets, open **Search settings**, choose the language under **Language** by its name in **Languages**, and select **Apply**. The chip *Language:* with its name shows in **Applied filters:**; its × goes back to **All languages**.

- **What it limits:** the results and their total, the facet counts under **Filter**, and pinned items: a pin in another language is not shown, as on the site. Rules, synonyms and stopwords still apply as they do for every language, because they belong to the index.
- **Both views:** the search runs again in the chosen language in **Results** and in both **Compare** columns.
- **From Search reports:** **Open "…" in the query tester** on a report filtered to a language opens the tester in that language ([Search reports › Language](search-reports#language)).

An index with one language shows no **Language** choice: its searches are the visitor's already.

### Results

A summary card above the results shows **Total hits** and **Elapsed** (milliseconds), and then what each step of the search did, in the order the steps ran. Select a step to open its details; selecting another one closes it.

| Step | The number counts | Details |
|---|---|---|
| **Synonyms** | Variants added to the search | **Synonyms applied**: one tag per variant, `term → replacement`, that opens the synonym |
| **Stopwords** | Words removed from the query | **Stopwords removed**: one tag per word, as typed. The tag opens the published set that removed the word (the first by name when several contain it); a word whose set was deleted or unpublished since is shown without a link |
| **Rules** | Rules that fired | **Fired rules**: one chip per rule with an icon for what it mainly does (pin, boost, hide or custom data, the first that applies), its name and a summary of its actions such as `2 pins, 1 boost`. The chip opens the rule. Custom data is shown below the chips as JSON. A rule deleted since is shown as *(deleted)*, without a link. **Skipped rules**: see below |
| **Corrections** | Words corrected by typo tolerance | **Corrections**: one tag per corrected word, `typed → corrected` |
| **Access** | Access filters of your site's code; the step is there only when the index has some | **Access filters**: each filter's rule in words ([Test an access filter](#test-an-access-filter)) |

![The query tester after a search for "chisel": the Rules step is open and lists two fired rules, "Retired: hide the Hook-and-Loop Sanding Kit · 1 hide" and "Winter workshop sale: feature Ironbark · Feature a brand", above the results Taming the skew chisel and Ironbark 1" Oval Skew](assets/images/admin/query-tester-developer-rule.png)

A rule whose condition or action from your developers could not run is skipped: it does not fire, and the search goes on without it. The **Rules** step then lists it under **Skipped rules (n)**, even when no rule fired: a chip with a warning icon that opens the rule, followed by *skipped:* the reason and the type, for example *skipped: its condition or action failed (Heartwood.SeasonalSale)*. The reasons:

![The query tester's Rules step after a search for "Ironbark Tool Co.": one fired rule, and under Skipped rules (1) the rule "TEMP skipped rule check" with a warning icon and the line skipped: its settings cannot be read, or name a field the index does not have (LuceneSuite.QueryMatchesField)](assets/images/admin/query-tester-skipped-rule.png)

| Reason | What to do |
|---|---|
| *its condition or action type is not registered* | The type was removed from the site ([Unknown condition and action types](#unknown-condition-and-action-types)) |
| *its settings cannot be read, or name a field the index does not have* | Open the rule and check the card's fields, for example the **Field** of a *Query matches a field value* condition |
| *its condition or action failed* | The developers' code failed; tell them the rule and the type |
| *the search's time for custom conditions ran out* | The developers' code took too long; tell them the rule and the type |

Why a developer's condition or action failed is in the site's log.
[Ask a developer to check skipped rules](rules-in-code#failures-skip-the-rule)
{: .developer }

Each step shows one of three things:

- **a number**: the step ran. **0** means it changed nothing in this search;
- **off**: its switch under **Search steps** in **Search settings** is off, so the search ran without it;
- **failed**: the step could not be applied, so the search ran without it; when it is the **Access** step, the search shows nothing. A warning below the steps says what was searched instead.

When the search has a correction, the **Did you mean** line follows the steps ([Did you mean in the query tester](suggestions#did-you-mean-in-the-query-tester)).

The results table has the columns **#** (position), **Title**, the index's other searched fields that have a value on the page, **Score** and **Actions**. A pinned hit has a **Pinned #n** tag before its title; its tooltip names the rule. The bar next to each score is relative to the top score on the page. Select a title, or anywhere in its row, to see the item's GUID and every stored field. Show 10, 25 or 50 rows per page.

When nothing matches, the **No documents match** box offers the next steps: the **Did you mean** suggestion when there is one, **Add synonym** for the query, **Turn on typo tolerance** while its switch is off (in the tester only; nothing is saved), and **Clear filters** while filters are applied.

If a search fails, **Search failed** offers **Try again**, which repeats the same search; the previous results stay on screen.

To see the results without a step, open **Search settings**, turn off its switch under **Search steps** (**Apply rules**, **Apply synonyms**, **Apply stopwords** or **Apply typo tolerance**) and select **Apply**. **Apply typo tolerance** starts as the index has it set; the other three start on. Each changed step shows as a chip, such as *Rules off*; its × turns the step back.

If your site's code narrows or orders its searches, for example to show only in-stock products, results here can differ from the site's. **Developer filters** adds those filters and that order to the tester's searches, in both Results and Compare.

With **Language** at **All languages**, the tester searches every language of the index, so its total can be higher than a page's; choose the page's language in **Search settings** to match it ([Test in one language](#test-in-one-language)).

Filling in **Developer filters** needs the index's field names and types.
[Ask a developer to reproduce the site's filters](custom-search-code#reproduce-in-the-query-tester).
{: .developer }

#### Act on the results

Each shortcut opens a create page in the same tab with the values filled in. Nothing is saved until you save the rule or synonym there.

- **Create rule** and **Add synonym**, below the steps in the summary card, act on the query you searched: a new rule with a *Query text* condition *Is* that query, or a new synonym with the query as its first term.
- **Pin for this query** and **Hide for this query**, the pin and eye icons in each result's **Actions** column and the buttons at the bottom of a result's details, open a new rule with the item on the **Pin** card, at position 1, or on the **Hide** card, and a *Query text* condition *Is* that query. Choose the pin's position in the rule.

A shortcut you cannot use is disabled, and the reason is in its tooltip and read out by screen readers:

| Reason | When |
|---|---|
| *Requires Site search → Manage rules* | Create rule, Pin and Hide, without **Manage rules** |
| *Requires Site search → Manage synonyms, stopwords and suggestions* | Add synonym, without **Manage synonyms, stopwords and suggestions** |
| *Search with a query first* | The search had an empty query |
| *The query is longer than 200 characters, the most a rule condition holds* | Pin and Hide, for a longer query |
| *The item has no ItemGuid* | Pin and Hide, for a document the index stores without one |

### Compare

The **Compare** view shows a **Baseline** and a **Tuned** column side by side. It is also where **Try in query tester** of the Index settings page compares unsaved field weights with the saved ones ([Change the field weights](index-settings#change-the-field-weights)). Both run the same query and filters and show the same number of results: 20, or 10 or 50 with **Rows per column**.

Each column keeps its own settings, set in **Search settings** under **Left column** (Baseline) and **Right column** (Tuned). The **Visitor**, **Assumed conditions**, **Language** and **Test variant** at the top of the panel apply to both columns. A line under each column's heading sums up how it differs from a visitor's search, such as *Rules off · Synonyms off · Stopwords off* or *Draft field weights · Own visitor*, or reads *As a visitor searches* when nothing differs. Each column section holds:

- **Apply rules**, **Apply synonyms** and **Apply stopwords**. When you open the query tester directly, they start off in Baseline and on in Tuned. A column that removed stopwords lists them under **Stopwords removed (n)**, linked to their sets.
- **Apply typo tolerance**. When you open the query tester directly, it starts off in Baseline and, in Tuned, as the index has it set. A column that corrected words lists them under **Corrections (n)**.
- **Draft field weights** (**Right column** only, and only after **Try in query tester**): Tuned searches with the unsaved field weights. All other settings then start the same in both columns, as a visitor's search uses them, so the weights are the only difference.
- The column's visitor, in a box captioned **Shared visitor**: the column searches as the **Visitor** at the top of the panel. To give the column its own, select **Select contact groups** in the column's section, tick the groups in **Change the visitor for Baseline** (or Tuned) and select **Apply**. The box is then captioned *Baseline's own visitor* or *Tuned's own visitor*, and later changes to the shared **Visitor** no longer affect the column. **Use the shared visitor** goes back.
- The column's assumed conditions, in a box captioned **Shared assumed conditions**, set the same way: **Select conditions** opens **Change the assumed conditions for Baseline** (or Tuned), the box is then captioned *Baseline's own assumed conditions* or *Tuned's own assumed conditions*, and **Use the shared conditions** goes back.

Changes take effect when you select **Apply** in **Search settings**. Switching from **Results** to **Compare** gives Tuned the four switches of the **Results** view, so Tuned searches as you set up the Results view; Baseline keeps its own. In **Compare**, the **Applied filters:** row shows chips for the shared settings only, not for the columns' switches; read those in the line under each column's heading.

Each column shows its **Total hits** and **Elapsed** time. When both columns have their results, a line above them sums up the difference per item, for example *Tuned changed 7 of the top 20 · 2 new · 1 dropped · top 3 unchanged*: the items that moved or are new, the items Baseline did not return, the Baseline items Tuned did not return, and whether the first three are in the same order. An item with several language documents counts once. When the lists match, the line reads *No changes in the top 20*.

Tuned has a **Moved** column: an arrow and the number of places a document moved up or down compared with Baseline, **—** when unchanged, or **New** when Baseline did not return it. **Not in this column (n)** lists the Baseline documents Tuned did not return. If a column's search fails, change one of its settings in **Search settings** and select **Apply** to try again.

With an A/B test variant chosen in **Test variant**, the columns are named **Control** and after the variant, such as *Variant B: Titles first*, and the summary line names the variant instead of Tuned ([A/B tests › Check a variant in the query tester](ab-tests#check-a-variant-in-the-query-tester)).

### Related pages

- [Index settings](index-settings)
- [Configuration](configuration)
- [Query suggestions](suggestions)
- [Example store scenarios › Try it in the admin](example-store-scenarios#try-it-in-the-admin)
- [Search reports](search-reports)
- [Custom search code](custom-search-code)
