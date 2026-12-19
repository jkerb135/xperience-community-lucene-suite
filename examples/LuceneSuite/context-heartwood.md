# Heartwood Supply: Lucene Suite showcase store

## Users
- **Xperience developers evaluating the Suite.** They clone the repo, run the sample on localhost and read the code beside the running page. They need each Suite feature in exactly one place in the code, without a framework of their own built around it: the search box and its suggestions, results, facets, Did you mean, click tracking, and the autocomplete with custom views built on `ISuiteSearchService`.
- **Marketers evaluating the Site search application.** They search the storefront, then open the admin to pin, hide, boost or bury a result, add a synonym, block a suggestion, and read search reports. They need a realistic catalog and journal so that a rule changes a result they can see.
- **Visitors of the demo store, as role-played by both groups.** They come for a specific tool or supply, a kind of tool (gouge, chuck, blank), or a technique article. They usually type a partial product name, a category, or a misspelling.
- **Visitors who ask instead of search.** They describe a need in a sentence ("a gouge for bowls under $60", "what do I need to start turning pens") and expect an answer with links, not a results page. They open Burl, the store's chat assistant, from any page, ask one to a few questions, and leave for a product or a filtered search page. Some use it with a screen reader or the keyboard alone, and some on a phone.
- **Developers evaluating chat on the Suite.** They read Burl's code as one sample of wiring a chat bot to the Suite's public search API: one read-only search tool, the declared search's filters as its parameters, and guards they replace with their own.

## Product
- A web storefront for a fictional woodturning supply store, running as the sample host `examples/LuceneSuite` (Xperience by Kentico 31.11, `Kentico.Xperience.Lucene` 15.0.6, port 41413, database `xbyk_lucene_suite`).
- A catalog of about 24 products in 6 categories, listed and browsed but not sold: no cart, no checkout, no accounts.
- A journal of about 12 articles: techniques, first projects and tool notes that link to products.
- One global search page and a global search box in the header, both on the Suite's widgets. A dropdown under the box completes items: products show an image, price and category; pages show a title, content type and summary.
- Content, pages and Page Builder widgets are created through the Xperience Management API. Images are stock photos licensed for free use.
- Burl: a chat bubble in the bottom-right corner of every store page. Each answer comes only from the store's search index (products and journal articles), through one read-only search tool whose parameters are the store search's text and its category, brand, price, in-stock, project and sort filters. Answers link to the products and articles found and to the store's search page with the same filters applied. Claude Haiku answers when its key is configured, a local Ollama model otherwise.

## Constraints
- It is sample code inside a library repository: no new packages beyond Kentico's, Lucene's and the Suite's, and none of the sample's code ships in a package.
- Each Suite feature or change is shown on this site and documented in `docs/`.
- Plain ES modules and CSS, with no bundler, matching the Suite's widget assets.
- It runs on localhost only, against a local SQL database. The Management API is enabled in Development only.
- Burl is sample code, not a production recipe: model choice, rate limits, authentication and privacy rules are the site developer's decisions, and the docs say so.
- Burl's guards: 20 messages per visitor per hour, 500 characters per message, 10 visitor turns per conversation; a request over a limit gets a plain message saying which limit and when it resets.

## Ethical stance
- Prices are fixed and shown in full on the card, in the autocomplete and on the detail page. There are no sale badges, countdowns, stock counts or "people viewing" counters.
- Search analytics record queries and clicks under the Suite's defaults: emails and long numbers are masked at capture, and no contact data is created in the sample.
- Autocomplete suggests past queries and catalog items only. Suggestions never show in preview or edit mode, and blocked texts are respected.
- Ranking is never presented as personal. Results pinned or boosted by a rule look the same as other results, and the store claims no "recommended for you".
- Burl is labeled as an AI assistant everywhere it speaks, and the open panel names the model provider that answers (Anthropic or a local model). It has no avatar face, no feelings, no first-person claims of liking or caring, and never pretends to have used a product.
- Burl answers only from documents its search returned, links each product or article it names, and says plainly when the search found nothing, offering the search page instead of guessing.
- Burl never opens itself, never pulses, badges or nudges, and asks nothing the visitor did not prompt. Closing it is one action and it stays closed for the rest of the visit.
- Conversations are not stored or logged on the server; the visitor's messages go to the model provider only to produce the answer, and the panel says so before the first message.
- Burl's questions are recorded in first-party search analytics like the search box's: each search Burl runs is recorded under the source Burl with the visitor's question as its text, masked at capture (emails and long numbers) and kept and erased like any search text, and the panel's first-open note says so. Its result rows count clicks like the search page's.
- Burl's search runs with the visitor's own access, as the search page does: a signed-in member can get their members-only items, and those items' text goes to the model provider only for that member's answer. Burl never reads search reports, rules or other admin data.

## Success
- A developer finds the code for any Suite feature from the page where it appears, in one hop.
- A marketer changes one rule or synonym in the admin and sees the storefront result change on the next search.
- A visitor who misspells a product name ("gogue", "scrol chuck") still reaches the product, through typo tolerance or Did you mean.
- Typing two letters into the header box shows matching products and articles, each in its own view, usable with the keyboard alone and announced by screen readers.
- A visitor who asks Burl for a kind of tool with a price limit gets an answer naming matching products with links, and a link to the search page showing the same filtered results.
- Every Burl reply is announced by screen readers once, the panel works with the keyboard alone, and focus returns to the bubble when it closes.
- A visitor who asks for something the store does not carry is told so, with no invented product.

## Open questions
- Should the journal also appear as a separate index, to show searching more than one index?
