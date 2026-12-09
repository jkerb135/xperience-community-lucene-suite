# Heartwood Supply: Lucene Suite showcase store

## Users
- **Xperience developers evaluating the Suite.** They clone the repo, run the sample on localhost and read the code beside the running page. They need each Suite feature in exactly one place in the code, without a framework of their own built around it: the search box and its suggestions, results, facets, Did you mean, click tracking, and the autocomplete with custom views built on `ISuiteSearchService`.
- **Marketers evaluating the Site search application.** They search the storefront, then open the admin to pin, hide, boost or bury a result, add a synonym, block a suggestion, and read search reports. They need a realistic catalog and journal so that a rule changes a result they can see.
- **Visitors of the demo store, as role-played by both groups.** They come for a specific tool or supply, a kind of tool (gouge, chuck, blank), or a technique article. They usually type a partial product name, a category, or a misspelling.

## Product
- A web storefront for a fictional woodturning supply store, running as the sample host `examples/LuceneSuite` (Xperience by Kentico 31.11, `Kentico.Xperience.Lucene` 15.0.6, port 41413, database `xbyk_lucene_suite`).
- A catalog of about 24 products in 6 categories, listed and browsed but not sold: no cart, no checkout, no accounts.
- A journal of about 12 articles: techniques, first projects and tool notes that link to products.
- One global search page and a global search box in the header, both on the Suite's widgets. A dropdown under the box completes items: products show an image, price and category; pages show a title, content type and summary.
- Content, pages and Page Builder widgets are created through the Xperience Management API. Images are stock photos licensed for free use.

## Constraints
- It is sample code inside a library repository: no new packages beyond Kentico's, Lucene's and the Suite's, and none of the sample's code ships in a package.
- Each Suite feature or change is shown on this site and documented in `docs/`.
- Plain ES modules and CSS, with no bundler, matching the Suite's widget assets.
- It runs on localhost only, against a local SQL database. The Management API is enabled in Development only.

## Ethical stance
- Prices are fixed and shown in full on the card, in the autocomplete and on the detail page. There are no sale badges, countdowns, stock counts or "people viewing" counters.
- Search analytics record queries and clicks under the Suite's defaults: emails and long numbers are masked at capture, and no contact data is created in the sample.
- Autocomplete suggests past queries and catalog items only. Suggestions never show in preview or edit mode, and blocked texts are respected.
- Ranking is never presented as personal. Results pinned or boosted by a rule look the same as other results, and the store claims no "recommended for you".

## Success
- A developer finds the code for any Suite feature from the page where it appears, in one hop.
- A marketer changes one rule or synonym in the admin and sees the storefront result change on the next search.
- A visitor who misspells a product name ("gogue", "scrol chuck") still reaches the product, through typo tolerance or Did you mean.
- Typing two letters into the header box shows matching products and articles, each in its own view, usable with the keyboard alone and announced by screen readers.

## Open questions
- Should the journal also appear as a separate index, to show searching more than one index?
