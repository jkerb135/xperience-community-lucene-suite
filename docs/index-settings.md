---
title: Index settings
parent: Marketers
nav_order: 35
---

# Index settings

Decide which fields of an index are searched and how much each one counts, how strongly synonyms, rules and typo corrections affect the order of the results, and how many filter values and suggestions visitors see. Each index has its own settings.

For example, when pages that only mention a word rank above the page about it, give the title field a higher weight, compare the results in the query tester, and save.

## Open and save the settings

Open **Site search → Indexes → (index) → Index settings**.

| Action | Permission |
|---|---|
| See the settings, read-only, and use **Try in query tester** | Site search → View |
| Change and save the settings | Site search → **Manage index settings** |

Without **Manage index settings**, the page has no **Save** button, and weights you tried in the query tester are not brought back to it.

Every setting may stay empty. An empty setting uses the **site default**. The text under the field names it, for example *Leave empty to use the site default (20).*, and an empty whole-number field also shows it as its placeholder. The defaults on this page are the ones the Suite comes with; a site can have others.

Select **Save** to store all settings of the page at once. The page reloads and shows *Index settings saved.* The next search uses the new values, without rebuilding the index or restarting the site.

To go back to a site default, clear the field and save; for **Typo tolerance**, choose **Site default**.

### Reset every setting

1. Select **Reset to site defaults** next to **Save**.
2. Confirm with **Reset to site defaults**. This clears every setting of this index, the field weights included, and any change you have not saved. It cannot be undone.

The page reloads and shows *Index settings reset to the site defaults.* Other indexes keep their settings. Without **Manage index settings**, the page has no **Reset to site defaults** button.

A developer sets the site defaults, which apply to every index that has no value of its own.
[Change the site defaults](configuration#per-index-settings)
{: .developer }

## Searched fields

![The Searched fields category: Field weights with Title at weight 3 and Body at weight 1, each with move and delete buttons, then Add field, Try in query tester and the help text that starts with “Searches look in these fields.”]({{ "/assets/images/admin/index-settings-ranking.png" | relative_url }})

| Setting | Default | Allowed values |
|---|---|---|
| **Field weights** | The site's fields, named in the text under the list | 1 to 50 fields, each once. Each weight is greater than 0 and at most 100; fractions are allowed. |

**Field weights** is the list of fields a search looks in. A field that is not in the list is not searched.

- **Raise a weight** and documents with the searched words in that field move up. With *Title* at 3 and *Body* at 1, matches in the title get three times the weight of matches in the body. What counts is the ratio between the weights: 6 and 2 rank like 3 and 1.
- **Lower a weight** and matches in that field count for less. They are still found.
- **Remove a field** and documents that hold the words only in that field are no longer found.
- **Your list replaces the site's fields; it does not add to them.** A field of the site default that is not in your list is not searched. With an empty list, the page says *No field weights saved. Search uses the site defaults.* When the text under the list names the site defaults as *none configured*, add at least one field: without one, searches with text fail.
- **The order of the list does not change the ranking**; only the weights do. The first field is the one the admin uses as a document's title: in the query tester's **Title** column, in the pinned and hidden items of a [rule](rules-and-synonyms#pins), and in the [top clicked items](search-reports#top-clicked-items) of Search reports. Keep the field that holds the title first. The title visitors see in the results is not set here: for a search created in the admin, it is the search's [**Title field**](searches#results).

### Change the field weights

1. Open **Index settings**. If you changed other settings on the page, save them first: only the field weights come back from the query tester.
2. Select **Add field**, choose the field in the new row's **Field** list, and type its **Weight**. A new row starts at 1. To start from the site's fields, add each field the text under the list names.
3. Use **Move up** and **Move down** to put the title field first, and **Remove** (the red bin) to take a field out of the list.
4. Select **Try in query tester**. When the browser asks whether to leave the page with unsaved changes, confirm: your new weights are passed on. The [query tester](rules-and-synonyms#testing-in-the-admin) opens in the **Compare** view with the message *Comparing unsaved field weights*.
5. Type a search visitors really use and press Enter. Both columns show their first 20 results (**Rows per column** changes it):
   - **Baseline** uses the saved field weights.
   - **Tuned** uses your new ones, while the **Draft field weights** switch under **Search settings** → **Right column** is on.
6. Leave the other settings as they are. Both columns start with the same settings, those of a visitor's search, so only the weights differ; the line under each column's heading reads *As a visitor searches* for Baseline and *Draft field weights* for Tuned.
7. Read the line above the columns, such as *Tuned changed 7 of the top 20 · 2 new · 1 dropped · top 3 unchanged*, and the **Moved** column of Tuned: how many places each document went up or down compared with Baseline, or **New** when Baseline does not show it. Repeat with a few more searches.
8. Select **Back to Index settings** in the message. The page shows the weights you tried as unsaved changes. Use this button, not the browser's Back button, which drops them.
9. Change the weights further and try them again, or select **Save**. The page shows *Index settings saved.*, and the next search on the site uses the new weights.

**Try in query tester** is unavailable while the list is empty (*Add a field to try these weights.*) or a row has a problem (*Fix the rows above to try these weights.*). It takes only the field weights with it: the other unsaved settings are not tried, and they are lost when you leave the page.

The **Draft field weights** switch is disabled, with *Draft field weights need the built-in query factory* next to it, when the site's own code chooses the searched fields. The field weights on this page then have no effect; the other settings still apply.
[Ask a developer how the site chooses the searched fields](configuration#per-index-settings)
{: .developer }

## Matching

| Setting | Default | Allowed values |
|---|---|---|
| **Typo tolerance** | **Site default (Off)** | **Site default**, **On** or **Off**. The site default names its value in brackets. |
| **Words this long get one typo** | 4 | A whole number from 3 to 20, both included |
| **Words this long get two typos** | 8 | A whole number from **Words this long get one typo** up to 30, both included |
| **Typo match strength** | 0.5 | Greater than 0 and at most 1 |
| **Synonym match strength** | 0.8 | Greater than 0 and at most 1 |
| **Most synonym variants per search** | 20 | A whole number from 1 to 50, both included |

### Typo tolerance

**Typo tolerance** set to **On** also searches a corrected version of misspelled words. Visitors find more despite typos, and some searches return results for a word they did not mean. How words are corrected is described in [Rules and synonyms › Typo tolerance](rules-and-synonyms#typo-tolerance).

**Words this long get one typo** is the length, in characters, of the shortest word that is corrected. Raise it to leave short words alone, which gives fewer wrong corrections; lower it to correct shorter words.

**Words this long get two typos** is the length of the shortest word that may have two wrong letters instead of one. Lower it to catch worse misspellings, with more wrong guesses; raise it to allow only one wrong letter in more words.

**Typo match strength** decides how much a match through a corrected word counts, compared with a match of the visitor's own words. Lower it to push such matches down; raise it to bring them closer to exact matches. At 1 they count the same.

The two lengths also limit the spellings [Did you mean](suggestions#where-suggestions-come-from) offers, even while typo tolerance is off.

### Synonyms

**Synonym match strength** decides how much a match through a [synonym](rules-and-synonyms#synonyms) counts, compared with a match of the visitor's own words. Lower it to push synonym matches down; raise it to bring them closer to exact matches. At 1 they count the same.

**Most synonym variants per search** limits how many rewordings of one search are tried. Raise it when long searches with many synonyms miss some of them; every extra rewording adds work to the search. Lower it to keep such searches fast.

## Ranking

| Setting | Default | Allowed values |
|---|---|---|
| **Strongest rule boost** | 10 | Greater than 1 and at most 1000 |
| **Ranking method** | **Standard ranking** | **Standard ranking**, or a ranking method your developers registered |

**Strongest rule boost** is how much a [rule's boost](rules-and-synonyms#boosts-and-buries) of 100 multiplies a document's score; a boost of −100 divides by it. Raise it to make every boost and bury of the index stronger, lower it to make them gentler.

**Ranking method** is how the index orders its results. **Standard ranking** scores them with the field weights, synonyms, typo tolerance and rule boosts on this page. The other choices are the ranking methods your developers registered, each with its description in the list. Compare a method with the standard ranking on real visitors in an [A/B test](ab-tests) before you choose it here; applying a test's variant that uses a ranking method sets this field for you ([A/B tests › Apply a variant](ab-tests#apply-a-variant)). **Reset to site defaults** sets it back to **Standard ranking**.

When the chosen method is no longer registered on the site, the list shows it as *(identifier) (not registered)* with *(identifier) is not registered with RegisterRankingMethod.* under it, searches use the standard ranking meanwhile, and the page can't be saved until you choose another method.

**Hybrid (keywords and meaning)** also finds results by what they mean, not only by their words, so a search can find a page that shares no word with it. Until the site is set up for it, it ranks exactly like **Standard ranking**.

Adding a ranking method to the list needs code.
[Ask a developer to register a ranking method](ranking-methods#register-the-method)
{: .developer }

Searching by meaning needs an embedding model set up in the site's code and a rebuilt index.
[Ask a developer to set up semantic search](semantic-search#register-an-embedding-generator)
{: .developer }

## Suggestions and Did you mean

| Setting | Default | Allowed values |
|---|---|---|
| **Suggestions shown** | 8 | A whole number from 1 to 20, both included |
| **Start suggesting after (characters)** | 2 | A whole number from 1 to 20, both included |
| **Offer Did you mean below (results)** | 1 | A whole number from 0 to 1000, both included |

**Suggestions shown** is the most [suggestions](suggestions#matching-and-order) listed under the search box as a visitor types. Raise it for a longer list, lower it for a shorter one.

**Start suggesting after (characters)** is how many characters a visitor types before suggestions appear. Raise it and suggestions come later but fit better; lower it and they appear sooner.

**Offer Did you mean below (results)** decides which searches get a [Did you mean](suggestions#did-you-mean) line: those with fewer results than this number. At 1, only searches without results get one. Raise it to cover searches with few results too; 0 turns Did you mean off for the index. The steps are in [Query suggestions › Setting when suggestions appear](suggestions#setting-when-suggestions-appear).

## Filters

| Setting | Default | Allowed values |
|---|---|---|
| **Values per filter** | 10 | A whole number from 1 to 100, both included |
| **Turn sentence-like searches into filters** | Off | On or off |

**Values per filter** is the most values a filter lists, such as the projects in a *Project* filter. The values with the most results are kept, and a value the visitor has chosen always stays listed. Raise it when visitors miss values in a filter; lower it to keep the filters short. It also limits the values listed in the query tester's **Filter** panel and in a rule's [**Value** list](rules-and-synonyms#conditions).

**Turn sentence-like searches into filters** sends a submitted search of several words to the site's AI chat service, which picks filter values from it. A search for *a hart mallet under 50 dollars* then shows Hart products under 50 that match *mallet*, with a notice and a *Search the words instead* link. Searches with a filter the visitor chose, and short searches, are searched as typed. The search text goes to the AI chat service with email addresses and long numbers masked; names a visitor types are sent as typed. **Reset to site defaults** turns it off.

Natural-language filters need an AI chat service set up in the site's code.
[Ask a developer to set up natural-language filters](chat-features#register-a-chat-client)
{: .developer }

## AI review

| Setting | Default | Allowed values |
|---|---|---|
| **Allow AI review in Search reports** | Off | On or off |

**Allow AI review in Search reports** adds **Review with AI** to the index's [Search reports](search-reports#ai-review). It sends the reported search texts, with email addresses and long numbers masked, and the index's synonyms and frequent words of its public pages to the site's AI chat service, which sorts searches without results, proposes synonyms and flags suggestions to block. It also adds **Draft with AI** to the [Relevance page](relevance-grades#draft-grades-with-ai). Nothing is saved until an editor acts on a row or saves the drafts. **Reset to site defaults** turns it off.

AI review needs an AI chat service set up in the site's code.
[Ask a developer to set up AI review](chat-features#ai-review)
{: .developer }

## When a save is refused

Nothing is saved when one setting has a problem. The page shows *The settings were not saved. Fix the fields marked below.*, and the reason is under each field:

| Message | What to do |
|---|---|
| *Must be between 1 and 50.* (with the limits of the setting), *Must be greater than 0 and at most 1.* or *Must be greater than 1 and at most 1000.* | Enter a value in the allowed range, or clear the field. |
| *Must be at most "Words this long get two typos" (site default 8). Set that field too.* | **Words this long get one typo** is above the site default of **Words this long get two typos**. Enter a number that is at least as high in the second field. |
| *Choose Site default, On or Off.* | No **Typo tolerance** option is selected. Choose one. |

Problems in the field weights show under their row as soon as you leave it. A refused save repeats them under the list with the row's number, for example *Row 2 (Body): …*

| Message | What to do |
|---|---|
| *Choose a field.* | Choose a field, or remove the row. |
| *(field) is already in the list.* | Remove one of the two rows. |
| *(field) is not a field of this index.* | The index no longer holds the field; the list shows it as *(not in index)*. Choose another field, or remove the row. |
| *Enter a number greater than 0 and at most 100.* | Enter a weight in that range. |

**Someone else saved first.** When the settings were saved after you opened the page, your save is refused with *These settings were changed by someone else. Reload to see the changes.* Reload the page in the browser, which drops your unsaved changes, then make them again. **Reset to site defaults** is refused with the same message, and changes nothing.

**The saved field weights can't be read.** This happens when the stored list was changed outside the admin. The page says *The saved field weights can't be read, so search uses the site defaults. Saving is refused until you add a field or clear the list.* Select **Clear the list** to use the site defaults, or add the fields you want, then select **Save**.

**The index is empty or rebuilding.** The field list then has nothing to offer, and the page says *The index has no searchable fields yet (empty or rebuilding). Rebuild it before choosing fields.* A changed field list is refused with the same message. The other settings can still be saved, as long as you leave the field weights as they are or clear them. To fill an empty index, open Kentico's **Lucene Search** application and select **Rebuild** on the index's row. Reload the Index settings page once the index is built; the field list then offers its fields.

### Related pages

- [Rules and synonyms](rules-and-synonyms)
- [Query suggestions](suggestions)
- [Searches](searches)
- [A/B tests](ab-tests)
- [Configuration › Per-index settings](configuration#per-index-settings)
