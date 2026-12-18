---
title: Relevance grades
parent: Marketers
nav_order: 74
---

# Relevance grades

Grade the results of the searches that matter to your site, and the Suite tells you how well each ranking method orders them. It gives you one number to compare before you change how the index ranks results or start an [A/B test](ab-tests).

## What the number means

For each graded search, the Suite runs the search again and looks at its top 10 results. The score, **NDCG@10**, runs from 0 to 1:

- **1** means the best results you graded come first, in the order of your grades.
- **Lower** means good results are further down, or missing from the top 10.
- A result you did not grade counts as *Not relevant*.

**Mean NDCG@10** is the average over the graded searches. A search counts only when at least one of its results is graded higher than *Not relevant*; until then its score shows as —.

The score changes only when you change grades or when the search returns other results, for example after new content, a rule or a different ranking method. Grading itself is never recorded in Search reports.

## Open the page

In **Site search → Indexes**, open an index and choose **Relevance**, next to **Search reports**.

| Task | Permission |
|---|---|
| See the graded searches, their scores and their grades | Site search → **View** |
| Grade, add and delete searches, and draft grades with AI | Site search → **Manage relevance grades** |

The header shows the baseline, as in *Mean NDCG@10: 0.71 over 24 graded searches (Standard ranking)*. The table lists each graded search with **Graded results** (the drafts not yet confirmed in brackets), **NDCG@10** and **Last graded**. When the index holds several languages, **Language** chooses whose searches you see; each language has its own grades, and *All languages* has its own too.

![The Relevance page of the Heartwood index: Ranking method Standard ranking, Language All languages, the baseline "Mean NDCG@10: 0.63 over 1 graded search (Standard ranking)", and one row, lathe chisel, with Graded results "1 (8 drafts)", NDCG@10 0.63 and its Last graded date](assets/images/admin/relevance-baseline.png)

## Grade a search

1. Choose **Grade a search**, or **Grade** in a search's row menu.
2. Type the search and choose **Search**. The panel shows the top 10 results a visitor who is not signed in gets, with each result's title and address.
3. Give each result a grade: **Not relevant**, **Somewhat**, **Relevant** or **Perfect**. Grade what a visitor who typed this search wanted, not how good the page is.
4. Choose **Save grades**.

Only the results you graded are saved. **Clear** removes a result's grade when you save. The search is stored as the reports store it: trimmed and lower-cased, so *Lathe* and *lathe* are one search.

Grade a few results of each search, at least the ones that should come first. The more searches you grade, the steadier the mean.

## Add top searches

**Add top searches** lists the 20 searches visitors ran most in the last 30 days that are not graded yet. Tick the ones to grade and choose **Add *n* searches**; nothing is added without a tick. Each added search then waits in the table for its grades.

## Compare ranking methods

**Ranking method** at the top recomputes every score with another method, such as *Hybrid* or a method your developers added ([Ranking methods](ranking-methods)). The index keeps its own method; the page only measures. A method with a higher mean puts the results you graded higher. Use it to pick the variant of an [A/B test](ab-tests), then let the test show whether visitors agree.

## Draft grades with AI

**Draft with AI** in the grading panel asks the site's AI chat service for a first set of grades. It shows only when the index has **Allow AI review in Search reports** on ([Index settings › AI review](index-settings#ai-review)) and the site has an AI chat service.

- Drafts fill only results you have not graded, and each shows a **Drafted** tag.
- A drafted grade stays a draft until you change it or choose **Confirm**.
- **Save grades** saves drafts as drafts. They are listed in **Graded results** in brackets, and they do not count toward the score until a person confirms them.

![The Grade a search panel for "lathe chisel" after Draft with AI: nine results, each with a Drafted tag and a drafted grade, such as Relevant for Stillwater 12x18 Midi Lathe and Perfect for the article Taming the skew chisel, with Confirm and Clear next to each grade, and Save grades, Draft with AI and Close at the bottom](assets/images/admin/relevance-draft.png)

The table under [Open the page](#open-the-page) shows the same search saved with *Taming the skew chisel* graded **Perfect** by hand and the other eight results drafted: **Graded results** reads *1 (8 drafts)*, and the score of 0.63 counts only the hand grade.

The AI service receives the search, with email addresses and long numbers masked, and the titles and summaries of the results the panel shows. Results only signed-in visitors can see are never in the panel, so they are never sent.

Draft with AI needs an AI chat service set up in the site's code.
[Ask a developer to set up AI drafts](chat-features#relevance-drafts)

## Delete grades

**Delete grades** in a search's row menu deletes the search with all its grades, after you confirm. The baseline no longer counts it.

### Related pages

- [Search reports](search-reports): which searches visitors run most.
- [Ranking methods](ranking-methods): what the methods do.
- [A/B tests](ab-tests): try a change on real visitors.
