# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Stack

Docs site: open. The current site is Jekyll with the Just the Docs remote theme, built by `actions/jekyll-build-pages` (`.github/workflows/docs.yml`) and published to GitHub Pages at `/xperience-community-lucene-suite`. The generator and theme may change, with a new Pages workflow if needed. No local Ruby is installed.

## Users

- **Site developers** on Xperience by Kentico projects that already use `Kentico.Xperience.Lucene`. They install the three NuGet packages, register services in `Program.cs`, configure `appsettings` (`LuceneSuite` section), place widgets or build a custom search UI against the public API, and feed analytics from their own UI through the client contract.
- **Marketers and content editors** working in the Xperience administration. They use the **Site search** application to test queries, write rules (pin, hide, boost, bury), manage synonyms, stopwords and blocked suggestions, adjust index settings, and read search reports and insights.

Both audiences are first-class in the docs, each with its own path from the home page.

## Product Purpose

Lucene Suite is a set of add-on packages for Xperience by Kentico sites that use Kentico's Lucene integration. It lets marketers tune, test and measure site search without a developer, and gives developers ready-made search widgets and a search API. Success: a developer goes from install to a working, tracked search page from the docs alone, and a marketer can find and fix a bad search result without asking a developer.

## Positioning

Search tuning and measurement that runs inside the Xperience administration on the Lucene indexes the site already has. Nothing is reindexed or hosted elsewhere, and search analytics are identity-free (no visitor data in reports).

## Operating Context

- Developers read the docs while editing `Program.cs`, `appsettings.json` and Razor views; they copy commands, JSON and C# samples.
- Marketers read the docs beside the **Site search** admin screens (Query tester, Rules, Synonyms, Stopwords, Blocked suggestions, Index settings, Search reports).
- Packages: `XperienceCommunity.Lucene.Suite` (core, live site), `XperienceCommunity.Lucene.Suite.Widgets` (live site, optional), `XperienceCommunity.Lucene.Suite.Admin` (admin host).

## Capabilities and Constraints

- Built against .NET 10, Xperience by Kentico 31.11.0, Kentico Lucene 15.0.5.
- Kentico's customer data platform (preview) is supported with search activities off.
- Existing docs pages: getting started, configuration, rules and synonyms, widgets, samples, query suggestions, search activities, search reports, search insights, analytics client contract (+ `analytics-test-vectors.json`, which tests read and must stay at its path), public API.
- Docs are written in US English. Widget changes update `docs/widgets.md`.

## Brand Commitments

- Product name: **Lucene Suite**. "Lucene Insights" is a retired name and is replaced.
- A community package (XperienceCommunity), not a Kentico product: the docs must not use Kentico's logo, colors or visual identity, and must not read as official Kentico documentation.
- No logo or brand assets exist yet.

## Evidence on Hand

- Admin screenshots: `docs/assets/images/activities/`.
- No testimonials, customer names, benchmarks or download counts exist; none may be invented.

## Product Principles

1. The marketer's job is done in the admin; the docs explain screens and numbers in the marketer's words.
2. Every developer page ends in something that runs: a command, a config block or a sample that compiles.
3. Numbers in reports are defined exactly once, in the docs, and the reports match them.
4. Visitor privacy is a feature: analytics stay identity-free and activities are consent-gated.
