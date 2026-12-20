---
title: Searches
parent: Marketers
nav_order: 40
---

# Searches

Set up a search page's search yourself, without a deployment: which documents it covers, what each result shows, which filters and sort options visitors get, and how many results fit on a page. You build the search in the **Site search** admin application, then pick it by name in the Page Builder search widgets (search box, filters, results and related items), next to the searches the site's code declares.

For example, the example store's *Journal finder* search covers only journal articles, offers a Project filter, a Published date range and two sort options, and shows 6 articles per page on its own page ([Example store scenarios › Admin-defined search](example-store-scenarios#admin-defined-search)).

## Who can see and edit searches

Open **Site search → Indexes → (index) → Searches**. Each index has its own searches.

| Action | Permission |
|---|---|
| See the list, open a search read-only, see its sample and run Preview | Site search → View |
| Create, edit and delete searches | Site search → **Manage searches** |

Without **Manage searches**, the list has no **New search** button and no delete action, and a search opens read-only, without **Save**.

Every create, edit and delete is written to the Kentico event log (source `LuceneSuite`, event codes `SEARCH_DEFINITION_CREATE`, `SEARCH_DEFINITION_UPDATE` and `SEARCH_DEFINITION_DELETE`), naming the search, its index and what it shows only.

## The searches list

![The Searches tab of the Heartwood index: the tip that Related tools, Related tools en-GB, Store and Store en-GB are defined in code, a New search button, a search box, and one search, Journal finder, that shows Journal and is Active]({{ "/assets/images/admin/searches-list.png" | relative_url }})

The list shows each search of the index with these columns:

| Column | Shows |
|---|---|
| Name | The name the widgets pick the search by. The list's search box finds searches by name. |
| Shows | The values of the search's **Show only** conditions, or *All documents* |
| Status | *Active*, *Needs attention*, *Not served* or *Shadowed by code*; see [Statuses](#statuses) |
| Modified | When the search was last saved. The list is sorted by it, newest first. |

The list shows 25 searches per page. While the index has no searches, a tip above the list reads *Create a search, then pick it in the search widgets' Search property.* When the site's code declares searches, a tip lists their names: *Defined in code: (names). These names are taken; developers change them in the site's code.*

## Create a search

1. Open **Site search → Indexes → (index) → Searches** and select **New search**.
2. Fill in the sections described below. Only **Name** has no default.
3. Select **Save**. The page shows *Search created.* and opens the saved search.
4. [Place the search in the widgets](#place-the-search-in-the-widgets).

If any field has a problem, nothing is saved: the page shows *The search was not saved. Fix the fields marked below.* and each problem appears under its field or row. If someone else saved the same search after you opened it, your save is refused with *This search was changed by someone else. Reload to see the changes.*; **Reload** asks first, because your unsaved changes are lost, then loads their version.

On an index that has no document definition, **Show only**, **Filters for visitors** and **Sort** offer no rows. Each shows *Filters need this index's document definition. Ask a developer to register it for the (name) indexing strategy; text search and the result fields above work without it.* You can still save a search that covers the whole index and shows `Title` and `Url`.

A developer registers the index's document definition, which makes its fields available to the search editor.
[Ask a developer to register the document definition](typed-documents#indexes-without-a-registered-document)
{: .developer }

### Search

![The Search section of Journal finder: Name, with the note about renaming under it, Results per page set to 6, and Record searches in Search reports checked]({{ "/assets/images/admin/search-editor-search.png" | relative_url }})

| Field | Default | What visitors get |
|---|---|---|
| **Name** | (none) | Nothing directly: the widgets find the search by this name, and Search reports list its searches under it. See [Names](#names). |
| **Results per page** | 10 | 1 to 100 results on each page of results |
| **Record searches in Search reports** | On | When off, searches on pages that use this search are not recorded in [Search reports](search-reports) |

### Results

![The Results section of Journal finder: Title field, Link field and Summary field, the Preview button, and Sample results with three journal articles]({{ "/assets/images/admin/search-editor-results.png" | relative_url }})

**Title field**, **Link field** and **Summary field** choose which of the index's text fields each result shows as its title, its link and the line of text under it. The defaults are `Title`, `Url` and **No summary**. A link that is not a site path or an `http` or `https` address is not shown as a link.

The lists hold only the fields a developer has made visible to visitors in the index's document definition, plus `Url`. Other stored fields, such as internal notes, are never offered, because every visitor sees what a result shows.

A field you need is missing from the list, or the list holds only `Title` and `Url`.
[Ask a developer to make the field visible to visitors in the search editor](typed-documents#fields-in-the-search-editor)
{: .developer }

When a developer stops showing a field to visitors, a search that uses it becomes *Not served*, and its form shows the problem under **Title field**, **Link field** or **Summary field**; pick another field and save.

Some documents in this index are only for some visitors, such as signed-in members.
[Ask a developer to apply the site's access rules to searches created here](typed-documents#access-filtering-for-searches-created-in-the-admin)
{: .developer }

### Sample and Preview

The two answer different questions: the sample shows how a result looks, and Preview shows what visitors will find.

**Sample results** shows the first 3 documents that match **Show only**, with the title, link and summary fields you chose. It updates when you change the fields or the conditions. The filters and sort options do not change it. Instead of documents it can show:

- *Complete the Show only conditions to see a sample.*: a condition has no field or no values yet, or another problem.
- *No documents match Show only.*: the conditions are complete, but no document has those values.
- *This index has no documents yet.*: the search has no conditions and the index is empty.

**Preview** (*Try the unsaved settings with a search text and filters.*) opens a panel that runs your unsaved settings against the index, the way visitors get them: show only, filters, sort options and results per page. Use it to check which documents the search covers.

On an index with several languages, **Language**, under **Search text**, chooses the language Preview searches in. It starts at **All languages**, which finds the documents of every language; a page shows only its own language's ([Localization › Indexes with several languages](localization#indexes-with-several-languages)). Choose a language, by its name in **Languages**, to see what a page in that language shows: its results, total and filter counts. Each opening of Preview starts at **All languages** again. An index with one language shows no **Language** choice.

![The Preview panel of Journal finder: an empty Search text, Language at All languages, the Project values with their counts, Published From and To, Sort by Relevance, and “14 results; the first 6 are shown.” above six articles in English and German]({{ "/assets/images/admin/search-preview.png" | relative_url }})

1. The panel opens with every document the search covers. To search them, type a **Search text** and select **Search**.
2. Use **Filters and sort** to try the filters and sort options with the values the results hold.
3. Read the result count (for example *14 results; the first 6 are shown.*) and the results of the first page.

Preview saves nothing and records nothing: no search in Search reports and no contact activity. The search's rules and synonyms apply as for visitors; rules with a [*Contact group* condition](rules-and-synonyms#contact-groups) do not. When the settings have a problem that would stop the search being served, Preview shows *This search can't be served:* with the problems instead of results. Each problem starts with the name of its field, or of its section and row, such as *Show only, condition 1*.

### Show only

![The Show only section of Journal finder: Condition 1 with the field Type, “is any of” and the value Journal, then Choose values and Add condition]({{ "/assets/images/admin/search-editor-show-only.png" | relative_url }})

**Show only** keeps the search to the documents you choose, for example only journal articles in an index that also holds products. Visitors never see these conditions and cannot change them: they are not filters, so they are not in the filter panel or the page address.

1. Select **Add condition** and choose a **Field**.
2. Select **Choose values**. The *Values of (field)* panel lists the field's 12 most frequent values with the number of documents that have each; type in **Search values** to search all of them (up to 50 matches).
3. Check the values and select **Apply (n)**.

To use a value no document has yet, for example for a content type you are about to publish:

1. Type the value in **Search values**, exactly as the documents will hold it. The panel shows *No document has the value “Workshop” yet. You can use it, but the search shows nothing for it until a document with exactly this value is indexed.*
2. Select **Use “Workshop”**. The value is added to the chosen ones, marked *Workshop (no documents yet)*. The mark is also there when you open the panel again, until a document has the value.
3. Select **Apply (n)**.

**Use** also appears, without the message, for a typed value that documents have but the list doesn't show. It is unavailable while the condition has 20 values. When no document has a value in the field at all, the panel shows *No documents have this field yet; type a value to use it.*

A document must hold one of the chosen values (*is any of*). With more than one condition, a document must match every condition.

Values match exactly and are case-sensitive: `Journal` and `journal` are different values. Limits: 5 conditions, 20 values per condition, 256 characters per value. Without conditions, the search covers *All documents in this index.*

### Filters for visitors

![The Filters for visitors section of Journal finder: Filter 1, the field Projects as a List of values labeled Project, and Filter 2, the field Published as a Range with empty Label, Lowest and Highest]({{ "/assets/images/admin/search-editor-filters.png" | relative_url }})

Each filter you add appears in the search filters widget, in the order of the list. Without filters, visitors get no filter panel (*Visitors get no filters.*).

1. Select **Add filter** and choose a **Field**.
2. Choose its **Kind**. A field offers only the kinds it supports, and a field with one kind gets it preselected.
3. Optionally type a **Label**, the heading visitors see. Leave it empty to use the field's name.
4. Select **Move up** or **Move down** on a filter to change the order.

On a site in several languages, a label shows as you type it in every language until it is translated.
[Ask a developer to translate the labels](localization#translate-your-labels).
{: .developer }

| Kind | What visitors see |
|---|---|
| **List of values** | The field's values in the results, each with its number of results, as links that choose or clear the value |
| **Range** | **From** and **To** boxes (date pickers for a date field) and **Apply**. **Lowest** and **Highest** are optional: a lower value a visitor asks for is raised to **Lowest**, and a higher one lowered to **Highest**. A box the visitor leaves empty uses the limit too: with only **From** filled in, results above **Highest** are not listed. The limits apply only while the filter has a value: without one, all results are listed. To keep documents out of the search, use [Show only](#show-only). On a date field, pick dates; **Highest** includes that whole day. |
| **Yes/no** | One option, labeled with the filter's heading, that keeps only the results where the field is yes |

Each filter gets a short name in the page address, made from its field (for example `project=Bowls`). It stays the same while the filter keeps its field, so bookmarked and shared links keep working after you edit the search.

A search can have up to 8 filters. Labels are at most 100 characters.

### Sort

![The Sort section of Journal finder: the fixed Relevance (default) option, then Newest first (Published, Descending) and Oldest first (Published, Ascending)]({{ "/assets/images/admin/search-editor-sort.png" | relative_url }})

**Relevance (default)** is always the first option. Select **Add sort option** to offer more: choose a **Field**, a **Direction** (**Ascending**, lowest or earliest first, or **Descending**, highest or latest first) and optionally a **Label**, the option text visitors see. Leave the label empty to use the field's name.

Visitors get a **Sort by** list with **Relevance** first, then your options in the order of the list; **Move up** and **Move down** change it. With no option besides relevance, visitors get no sort control. A search can have up to 6 sort options besides relevance.

The filters and sort options also show which fields and kinds the index offers. A filter kind or sortable field you need is missing.
[Ask a developer to make the field available in the search editor](typed-documents#fields-in-the-search-editor)
{: .developer }

## Statuses

The **Status** column tells you whether pages can use the search. It is worked out each time the list loads, in this order:

| Status | When | What visitors get | What to do |
|---|---|---|---|
| **Shadowed by code** | The site's code now declares a search with the same name, ignoring case | Pages that pick this name get the code's search, never this one | Open the search, give it another name and save, then [pick the new name in the widgets](#place-the-search-in-the-widgets). The search shows *A search with this name is now defined in the site's code, so pages use that one. Rename this search to use it again.* |
| **Not served** | The search can't be read, or its results per page, result fields or show only conditions have a problem | Widgets that use it show visitors nothing; editors see the widget's [missing-search notice](#renaming-and-deleting) | Open the search. The message above the form starts with *Pages that use this search show visitors nothing until it is fixed.* and names each problem; fix the marked fields and save |
| **Needs attention** | A filter or sort option has a problem, for example its field is no longer in the index | Pages use the search without the filters and sort options that have problems | Open the search, then fix or remove the highlighted rows and save |
| **Active** | No problems | The search as you set it up | Nothing |

Problems usually appear when a developer changes the index's fields, for example *Brand is no longer in this index's document definition. Choose another field or remove this row.*

A search that can't be read opens read-only: *This search can't be read, so it opens read-only:* followed by the problem. When the problem says the version is newer than the site reads, the search was saved by a newer version of the Lucene Suite.
[Ask a developer to update the Lucene Suite packages](getting-started#packages)
{: .developer }

## Place the search in the widgets

1. In the Page Builder, add the **Lucene Suite search results** and **Lucene Suite search filters** widgets to the results page and pick your search in each widget's **Search** drop-down.
2. Add a **Lucene Suite search box** to that page, or to any other page with **Results page** pointing at the results page, and pick the same search.
3. Publish the page, open it as a visitor and search.

The box, filters and results show your search, and Search reports record each visitor search once, with the search's name as its **Source** ([Search reports › On the report page](search-reports#on-the-report-page)).

The **Search** drop-down lists your search as soon as it is saved, without restarting the site. It lists only searches pages can use: a search that is *Not served* or *Shadowed by code* is not offered under its own entry. What the widgets render and their other properties are described in [Widgets › Page Builder widgets](widgets#page-builder-widgets).

A saved change to a search, such as a new filter or another results per page, applies from the next visitor request on every page that uses it.

## Names

Widgets pick a search by its name, so names follow these rules:

- 1 to 100 characters: letters, digits, spaces, `-` and `_`, starting with a letter, with no double or trailing spaces (*Journal finder*, *shop-deals_2026*).
- Unique across the site, ignoring case. A name another search has is refused with *Another search is already named "(name)".*, even when that search belongs to another index.
- Not a name the site's code declares, ignoring case: *The site's code already defines a search named "(name)". Choose another name.*

## Renaming and deleting

**Renaming.** On a saved search, the note under **Name** reads *Search widgets find this search by its name. Renaming it disconnects them until an editor picks it again.* After you rename a search:

- every widget whose **Search** still names the old name shows visitors nothing. In the Page Builder, the page shows *The page contains (number) component(s) with invalid configuration.* with a warning icon on each of those widgets, and in edit mode each widget shows editors *Lucene Suite: choose a search in this widget's properties.*;
- select **Go to invalid properties** (or open each of those widgets' properties), pick the new name in **Search** and publish the page;
- renaming the search back to its old name reconnects the widgets without a re-pick;
- Search reports record new searches under the new name. The old name stays as its own **Source** for the days already recorded.

**Deleting.** Select the delete action on the search's row. The confirmation, *Delete search "(name)"?*, warns: *Search widgets that use it show editors a notice and show visitors nothing until someone picks another search. Its past searches stay in Search reports.* Select **Delete** to delete it permanently. Widgets that used it behave as after a rename, until an editor picks another search in each of them.

## Limits

| Limit | Value |
|---|---|
| Name | 1 to 100 characters ([Names](#names)) |
| Results per page | 1 to 100 |
| Show only | 5 conditions, 20 values per condition, 256 characters per value |
| Filters | 8 per search |
| Sort options | 6 per search, besides relevance |
| Filter and sort labels | 100 characters |
| Range **Lowest** and **Highest** | On a whole-number field, a whole number between -2147483648 and 2147483647; on a large whole-number field, a whole number between -9223372036854775808 and 9223372036854775807. A bound outside these is refused under it with *Must be a whole number between …* Other number fields take any number, including fractions. On a date field, a date with its month, day and year; days are in UTC. A year before 1000 is refused with *Enter the year with four digits.* A date with its month, day or year missing sets no limit: when you leave the box, the date is removed and *The date was incomplete, so it was removed.* shows under it. |
| Preview search text | 256 characters |
| One search's saved settings | 64 KB; a larger search is refused with *Is larger than 64 KB.* |

## Searches between environments

Searches are site objects like rules and synonyms: Kentico's Continuous Integration and Continuous Deployment carry them between environments, so a deployment can bring searches made in development and overwrite the ones edited in production.
[Ask a developer to keep production searches out of deployments](configuration#keep-production-tuning-out-of-deployments)
{: .developer }

### Related pages

- [Widgets › Page Builder widgets](widgets#page-builder-widgets)
- [Typed documents › Fields in the search editor](typed-documents#fields-in-the-search-editor)
- [Search reports](search-reports)
- [Rules and synonyms](rules-and-synonyms)
- [Example store scenarios › Admin-defined search](example-store-scenarios#admin-defined-search)
