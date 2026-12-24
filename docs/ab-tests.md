---
title: A/B tests
parent: Marketers
nav_order: 65
---

# A/B tests

Find out whether a change to search helps visitors before everyone gets it. An A/B test splits the visitors of one index between the **control**, which searches with the index as it is now, and up to three variants, each with its own changes: another ranking method, other index settings, or rules turned off or on. When the test has enough data, the results show which differences in click-through, no-result and conversion rate are significant, and **Apply** copies the changes of the variant you choose to the index.

Use a test for a change that affects many searches at once, such as new field weights, another ranking method or a broad boost, where a few searches in the [query tester](rules-and-synonyms#testing-in-the-admin) can't tell you whether visitors find what they want more often. Check the change in the query tester first ([Check a variant in the query tester](#check-a-variant-in-the-query-tester)), then test it on real visitors.

## Open the tests

Open **Site search → Indexes → (index) → A/B tests**.

![The A/B tests listing with a New test button, a search box and two tests: Demo: titles first, Stopped, 2026-11-26 to 2026-12-10, with an Edit action; Titles first, Draft, with no dates, with Edit and Delete actions](assets/images/admin/ab-tests-listing.png)

The listing shows the index's tests with their **Name**, **Status**, **Variants** (the traffic split, such as *Control 50% · B 50%*) and **Dates (UTC)**: *2026-11-26 to 2026-12-10* for a test that ended, *Since 2026-12-01* for a running test, and nothing for a Draft. The newest start comes first, Drafts last. **Search** keeps the tests whose name contains the text, 25 per page.

Select a row to open the test's **Results**; **Edit** (the pencil) opens its **Settings**. While a test runs, a message above the list says *Running on this index: (test), since (date) (UTC). Only one test can run on an index at a time.* An index without tests shows *No A/B tests yet* and *Compare up to three changes to this index's search with how it searches today, on real visitors.*

| Action | Permission |
|---|---|
| See the tests, their settings and results, and use **View as variant** | Site search → View |
| Create, edit, stop and delete tests | Site search → **Manage A/B tests** |
| Save or start a test whose variants change index settings, the ranking method or rules, and apply a variant | **Manage A/B tests**, and also **Manage index settings** when a variant changes index settings or the ranking method, and **Manage rules** when it turns rules off or on |

Without **Manage A/B tests**, the listing has no **New test** button and no delete action, the test's settings open read-only, and the **Start test**, **Stop test**, **Delete test** and **Apply** buttons are disabled with *Requires Site search → Manage A/B tests*.

A running variant serves its changes to its visitors, so saving and starting a test need the same permissions as applying it. Without them, saving is refused with *The test wasn't saved. Its variants' changes need Site search → Manage index settings, which you don't have.*, and **Start test** is disabled with *Requires Site search → Manage index settings* (or the permission that's missing). A test whose variants change nothing, an A/A test, needs only **Manage A/B tests**.

A test has one of four statuses:

| Status | Meaning |
|---|---|
| **Draft** | Saved but not started. Visitors are not split. |
| **Running** | Visitors are split between the variants and their searches are counted. |
| **Stopped** | Ended without applying a variant. Everyone searches with the index as it is; the results stay, and a variant can still be applied. |
| **Applied: B** | Ended by applying a variant, here variant B, to the index. |

A stopped or applied test can't run again. To test again, create a new test.

## Who is counted

Only the visitors the test splits are counted, and each visitor keeps the variant they got:

- **Visitors at the cookie level for A/B tests.** A visitor is given a variant only when their cookie level is at least the site's level for A/B tests, **Visitor** or higher unless your developers changed it. That is the level the visitor chose in the cookie consent, or, for a visitor who hasn't chosen, the site's default cookie level. When the default is **Visitor** or higher, visitors get a variant before they choose. The **Start** dialog and the **Results** page name the level. Visitors below it search with the control and aren't counted.
- **The same variant on every visit.** The variant is kept in a cookie for 90 days, so a returning visitor searches with the same variant while the test runs. Another browser or device is another visitor.
- **Not counted:** searches from apps on other domains, searches made while the index was being rebuilt, searches where a variant's ranking method failed, and the searches of the admin's query tester and of Kentico's preview. A visitor who is already in 8 running tests, on other indexes, is not given a variant for a ninth.

The **Results** page says how many of the index's searches were counted. Every search, counted or not, still appears in [Search reports](search-reports) as before.

The cookie level for A/B tests is a site setting, and what the cookie holds is described for developers.
[Ask a developer to check the cookie level for A/B tests](search-endpoint#the-ab-test-variant-cookie)
{: .developer }

## Create a test

![The New test form: the Test section with a required Name and a Description; under Variants, the line "Traffic split: Control 50% · B 50% · Total 100%" with Split evenly; a Control block with Name Control and Traffic (%) 50; a Variant B block with View as variant B and a delete button, Name Variant B, Traffic (%) 50, Ranking method Standard ranking, Index settings "Uses this index's settings." with Change a setting, Rules with the pickers Turn off for this variant and Turn on for this variant only, and the line "Variant B changes nothing, so it searches like the control. Use this to check that the split is even (an A/A test)."; then Add variant](assets/images/admin/ab-test-create.png)

1. On **A/B tests**, select **New test**.
2. Type a **Name** (required, at most 200 characters) and, in **Description**, what the test checks and why, for whoever reads the results later.
3. Under **Variants**, the form starts with the **Control** and **Variant B**, 50% each. Give each variant a **Name** (at most 100 characters) and its **Traffic (%)**, a whole number from 1 to 100. The line above the variants adds them up; they must make 100%. **Split evenly** shares the traffic equally.
4. To test more than one change, select **Add variant**: a test has up to 4 variants, the control included (B, C and D). The bin on a variant removes it; a test needs the control and at least one variant.
5. Set each variant's changes. The control has none: it searches with the index as it is now.
   - **Ranking method**: how the variant scores results. **Standard ranking** is the one the index uses today; the list also holds the methods your developers registered, each with its description. With only the standard ranking, the field says *Your developers can add ranking methods to compare.*
   - **Index settings**: select **Change a setting**, choose the setting and type its value. *This index: …* next to it shows the index's value now. A variant can change these settings, with the ranges of the [Index settings](index-settings) page: **Field weights**, **Typo tolerance**, **Words this long get one typo**, **Words this long get two typos**, **Typo match strength**, **Synonym match strength**, **Most synonym variants per search**, **Strongest rule boost**, **Suggestions shown**, **Start suggesting after (characters)**, **Offer Did you mean below (results)** and **Values per filter**. Each setting once per variant; the × removes it. Settings you don't change stay as the index has them.
   - **Rules**: in **Turn off for this variant**, find a published rule of the index by name; it doesn't fire for the variant's visitors. In **Turn on for this variant only**, find a rule that is not published (a draft, scheduled or unpublished rule); it fires for the variant's visitors and stays unpublished for everyone else. Each picker lists up to 20 rules whose name contains the text you type.

   A variant without changes searches like the control, and the form says so: such a test (an A/A test) checks that the split is even.
6. Select **Save**. The page shows *Test created.* and opens the test's **Settings**, with the status **Draft**.

Edit a Draft on its **Settings** page the same way and save; the page shows *Test saved.*

Nothing is saved when a field has a problem. The page shows *The test wasn't saved. Fix the fields marked below.*, and the reason is under the field:

| Message | What to do |
|---|---|
| *Enter a name for the test.* | Type a name. |
| *The traffic must add up to 100% (it adds up to 90%).* | Change the traffic, or select **Split evenly**. |
| *This ranking method is not registered on the site. Choose another, or ask a developer to register (identifier).* | The method was removed from the site. Choose another. |
| *This rule is no longer published, so it can't be turned off. Remove it from this list.* | Someone unpublished the rule since, or its unpublish date passed. Remove it from **Turn off for this variant**. |
| *This rule is now published for everyone, so it can't be turned on for this variant only. Remove it from this list.* | Someone published the rule since, or its scheduled publish date came. Remove it from **Turn on for this variant only**. |
| *This rule is in both lists. Remove it from one.* | Keep the rule in one picker. |
| *This rule was deleted. Remove it from this list.* | Remove the rule. |

A setting value outside the range of the [Index settings](index-settings) page shows the allowed range under the field.

## Check a variant in the query tester

![The query tester searching "skew sharpening" in the Compare view with the applied filter chip "Variant: B (Titles first)": the line "Variant B: Titles first changed 3 of the top 20 · top 3 changed" and the Control column listing Ironbark 1" Oval Skew, Taming the skew chisel and Sharpening a bowl gouge on a jig first](assets/images/admin/query-tester-test-variant.png)

See what a variant does to a search before visitors get it:

1. Save the test. **View as variant** uses the saved variant; on a test that was never saved it is disabled with *Save the test to view its variants in the query tester.*
2. On the test's **Settings**, select **View as variant B** on the variant's block.
3. The [query tester](rules-and-synonyms#testing-in-the-admin) opens in the **Compare** view, searching as the variant: **Applied filters:** shows a chip such as *Variant: B (Titles first)*, and **Test variant** in **Search settings** (the gear button at the right end of the row with **Results** and **Compare**) is set to it. Type a search visitors really use and press Enter.
4. The left column, **Control**, searches with the index as it is; the right column, named after the variant (*Variant B: Titles first*), searches with the variant's changes. Both start with the same settings, those of a visitor's search, so the variant's changes are the only difference. The line above the columns sums up the difference, such as *Variant B: Titles first changed 3 of the top 20 · top 3 changed*, and the variant's column shows how far each result moved ([Compare](rules-and-synonyms#compare)).

These searches give nobody a variant and are never counted. While a test runs, you can also choose a variant when you open the query tester directly: open **Search settings**, choose it under **Test variant** and select **Apply**. **Test variant** offers *None (the index as it is)*, the control and each variant, such as *Titles first: B "Titles first"*. In the **Results** view the chosen variant's search is shown alone. The chip's × goes back to the index as it is ([Rules and synonyms › Search settings](rules-and-synonyms#search-settings)).

- *Variant B's ranking method failed, so this search used the standard ranking.* The developers' ranking method could not rank this search; tell them the test and the variant.
- *This test variant can no longer be viewed: the test ended or was deleted, or its variants changed. Reload the page.* Reload, and choose the variant again.

## Start the test

1. Open the test's **Settings** and select **Start test**.
2. The dialog **Start "(test)"?** states the split and the cookie level, for example *Visitors are split between the variants: Control 50%, B "Titles first" 50%. Visitors whose cookie level is below Visitor (the site's default level counts for visitors who never chose) get the control and aren't counted. While the test runs, its variants and traffic split are locked. The test starts as it was last saved.* Select **Start test**.
3. The page shows *Test started.* and the status **Running since (date) (UTC)**.

Changes you haven't saved are not started: save first. Only one test can run on an index at a time. When another one runs, the test doesn't start, and the page says *"(other test)" is already running on this index. Only one test can run on an index at a time; stop it before starting this one.* with a button that opens it. When a saved variant is no longer valid, for example because a rule it turns off was unpublished since, the test doesn't start: the page shows *The test can't start. Fix the fields marked below, save, and start again.* with the reasons under the fields.

**While the test runs**, its variants and traffic split are locked, because changing them would mix results from different setups. You can still change the test's name and description and the variants' names. In **Rules**, each rule the test turns off or on has an *In test: (test)* tag ([The rules list](rules-and-synonyms#the-rules-list)).

## Read the results

![The Results page of the stopped test "Demo: titles first": "Ran 2026-11-26 to 2026-12-10 (UTC) · Stopped on 2026-12-10 without applying a variant."; the counted-searches message for 2,200 searches; the card Enough data to compare? with Enough searches for Variant B "Titles first" and 7 full days reached; and the table Variants compared with the control: Searches 1,104 and 1,096, Session-days 690 and 680, Click-through rate 31.0% and 36.0% (+5.1 pp, Significantly higher), No-result rate 6.0% and 5.8% (−0.1 pp, No significant difference), Conversion rate 0.5% and 1.3% (+0.7 pp, Too few conversions to compare), Avg. click position 2.6 and 1.9 (−0.7, Not tested); below it the significance note and "Counts up to 2026-12-09 (UTC)."](assets/images/admin/ab-test-results.png)

Select the test on **A/B tests**, or open its **Results** tab. A Draft's results say *This test hasn't started.* with **Open settings**.

**When the numbers come in.** A day's searches are added after the day ends (UTC), between 02:05 and 02:20 UTC with the default settings, so results appear the day after the test starts. Until then the page says *No searches counted yet.* The line under the table says up to which day the counts go, such as *Counts up to 2026-12-09 (UTC).* The results always cover the whole run; there is no date range to choose.

**The heading** names the test and its run: *Running since (date) (UTC) · 9 days*, *Ran (start) to (end) (UTC) · Stopped on (end) without applying a variant.*, or *… · Applied variant B "(name)" on (end).*

**Counted searches.** The message under the heading says how many searches were counted and what share of the index's searches that is, for example *Counted 2,200 of 9,800 searches on this index since the test started (22.4%).*, and which searches aren't counted ([Who is counted](#who-is-counted)). When the index's daily totals for those days are missing, it names only the counted searches, as in the screenshot.

**Enough data to compare?** No difference is called significant until the control and the variant each have **1,000 searches** and the test has run **7 full days** (UTC). The day the test started and the day it stopped don't count as full days. The card shows each variant's progress, such as *640 of 1,000 searches*, until it reads **Enough searches**, and *4 of 7 full days* until **7 full days reached**.

**Variants compared with the control.** One column per variant, the control first:

| Metric | What it is |
|---|---|
| **Searches** | The counted searches of the variant's visitors |
| **Session-days** | The variant's visitor sessions, counted once per day and added up over the days |
| **Click-through rate** | Share of searches with at least one result click |
| **No-result rate** | Share of searches that found nothing. Lower is better. |
| **Conversion rate** | Share of searches followed by a conversion |
| **Avg. click position** | Average position of clicked results; lower means visitors click nearer the top. Not tested for significance, because it averages positions instead of counting searches. |

Under each rate of a variant, the difference from the control in percentage points (*+5.1 pp*) and the verdict:

| Verdict | Meaning |
|---|---|
| *Not enough data yet* | The minimum sample (1,000 searches on each side and 7 full days) isn't reached. No test was made. |
| *Too few clicks to compare*, *Too few conversions to compare*, *Too few no-result searches to compare* | The sample is reached, but the control or the variant has fewer than 10 searches with that event, or fewer than 10 without it. Such a rate can't be compared reliably. |
| *No significant difference* | The difference could well be chance. |
| *Significantly higher* | The variant's rate is higher, and a difference this large would happen by chance less than 5 times in 100. For the no-result rate, higher is worse. |
| *Significantly lower* | The variant's rate is lower, with the same certainty. For the no-result rate, lower is better. |

The note under the table says what significant means: *Significant means a difference this large would happen by chance less than 5 times in 100 if the variants searched equally well. It doesn't make a variant better on every measure. Checking often and stopping at the first significant result makes a false result more likely.* With two or three variants, the test is stricter, and the note adds *adjusted for comparing (n) variants with the control*.

**Decide when the test ends before it starts**, for example after two full weeks, and read the verdicts then. Every look at a running test is another chance for a difference that is only chance to cross the line; stopping at the first *Significantly higher* makes a false result more likely. No variant is marked as the winner: weigh the rates together.

**Warnings.** Above the results, the page warns when the index changed under a running or stopped test:

| Warning | What it means |
|---|---|
| *Variant B's ranking method "(identifier)" is not registered on the site. Its searches use the standard ranking and aren't counted.* | The method was removed from the site, so the variant now searches like the control. |
| *Rule "(rule)", which variant B turns off, is no longer published, so B and the control no longer differ in it.* | Someone unpublished the rule after the test started, or its unpublish date passed. |
| *Rule "(rule)", which variant B turns on, is now published for everyone, so B and the control no longer differ in it.* | Someone published the rule after the test started, or its scheduled publish date came. |
| *A rule that variant B changes was deleted.* | The rule no longer exists. |

## Stop the test

1. Select **Stop test**, in the **End the test** card of **Results** or on **Settings**.
2. The dialog **Stop "(test)"?** says *Visitors stop being split, and everyone gets the index as it is now. No variant is applied. The results stay, and you can still apply a variant from them.* Select **Stop test**, or **Keep running** to cancel.
3. The page shows *Test stopped.* and the status **Stopped**.

## Apply a variant

![The dialog Apply variant B "Titles first" to Heartwood?, listing under "These changes are made to the index:" the change "Ranking method: Standard ranking → Titles first", then "The test ends and is marked Applied. Every visitor then searches with these changes." with Cancel and Apply variant B](assets/images/admin/ab-test-apply-dialog.png)

Applying copies a variant's changes to the index for every visitor and ends the test. Nothing is applied automatically. You can apply a variant of a running test or of a stopped one.

1. On **Results**, in **End the test**, select **Apply variant B "(name)"**. Every variant has its own button, and none is highlighted, because the results don't make one variant the winner on every measure.
2. The dialog **Apply variant B "(name)" to (index)?** lists the changes under *These changes are made to the index:*, against the index's values now:
   - each setting, as *(setting): (now) → (variant's value)*, such as *Ranking method: Standard ranking → Titles first*;
   - *Turn off rule "(rule)"* and *Turn on rule "(rule)" for every visitor*;
   - *1 rule it changes no longer exists and is skipped.* when a rule was deleted since.

   It also warns when the evidence is thin: *The test hasn't reached the minimum sample, so no difference has been tested yet.*, or *None of variant B's differences from the control is significant.* A variant without changes shows *None: this variant changes nothing on the index.*
3. Select **Apply variant B**. The page shows *Variant B applied. The index now searches with its changes, and the test has ended.* and the status **Applied: B**.

**What it changes:**

- **Index settings**: each setting the variant changes is saved on the index's [Index settings](index-settings) page, as if you had saved it there; the other settings stay as they are.
- **Ranking method**: the index's [Ranking method](index-settings#ranking) becomes the variant's.
- **Rules**: a rule the variant turns off is unpublished now, and a rule it turns on is published now, for everyone. The rule's **Status** shows it ([Rules and synonyms › Publishing](rules-and-synonyms#publishing)).

To undo an applied variant, change the setting back on **Index settings**, or publish or unpublish the rule again on its [rule form](rules-and-synonyms#publishing). Each apply is written to the Kentico event log (source `LuceneSuite`, event code `TEST_APPLY`) with the values before and after. Creating and saving (`TEST_SAVE`), starting (`TEST_START`), stopping (`TEST_STOP`) and deleting (`TEST_DELETE`) a test are written there too, each as one line naming the test, its ID and its index.

**Permissions.** Applying needs the permissions of what it changes, as editing it directly would: **Manage index settings** for settings and the ranking method, **Manage rules** for rules, on top of **Manage A/B tests**. Without them, the button is disabled and its tooltip names what's missing, for example *Requires Site search → Manage index settings*. When a permission was taken away after the page loaded, applying is refused with *You don't have the permissions this variant's changes need. Nothing was applied.*

When the variant's changes can't be saved together with the index's other settings now, nothing is applied and the dialog says *Variant B could not be applied, and nothing was changed. Try again.*

## Delete a test

A test that has started has results, so it is deleted from its own page, where the Suite can tell whether someone else changed it since you opened it. A Draft can also be deleted from the list.

1. Open the test's **Settings** and select **Delete test** next to the status. A running test has no **Delete test**: stop it first. For a Draft, you can instead select **Delete** (the bin) on its row on **A/B tests**; stopped and applied tests have no bin there.
2. The dialog **Delete test "(test)"?** says *Its results are deleted with it. Rules and index settings stay as they are now.*; for an applied test it adds *The changes it applied stay on the index.* Select **Delete test** (or **Delete** in the list).
3. The **A/B tests** list opens with *Test deleted.*

When a Draft was started after the list loaded, its bin answers *(test) was started after the list loaded. Open the test to stop or delete it.* and nothing is deleted.

## When someone else changed the test

Two people can have the same test open. When the other one saves, starts, stops, applies or deletes first:

- Your save is refused with *Someone else changed this test after you opened it. Reload to see their changes.*, and the top of the form shows *This test was changed by someone else.* with **Reload**. Reloading drops your unsaved changes.
- **Start test** and **Delete test** answer *Someone else changed this test. Reload to see it.*, and **Stop test** or **Apply** answer *Someone else already ended this test. Reload to see it.* Nothing is changed.

### Related pages

- [Index settings](index-settings)
- [Rules and synonyms › Testing in the admin](rules-and-synonyms#testing-in-the-admin)
- [Search reports](search-reports)
- [Ranking methods](ranking-methods)
- [Example store scenarios › An A/B test of a ranking method](example-store-scenarios#an-ab-test-of-a-ranking-method)
