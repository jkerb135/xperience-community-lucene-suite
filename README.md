# Xperience Community: Lucene Suite

[![Community project](https://img.shields.io/badge/Community_project-grey?labelColor=orange)](#support) [![CI: Build and Test](https://github.com/jkerb135/xperience-community-lucene-suite/actions/workflows/ci.yml/badge.svg)](https://github.com/jkerb135/xperience-community-lucene-suite/actions/workflows/ci.yml)

> [!IMPORTANT]
> This is a **community project**. It is not built, maintained or supported by Kentico, and it is **not covered by Kentico's bug-fix policy** or any Kentico support agreement. See [Support](#support).

> [!WARNING]
> **Preview, not for production.** These packages are in preview and should not be used on production sites. Public APIs, settings, database tables and administration screens may change in future releases, including in ways that break existing sites. Pin an exact package version and read the release notes before you upgrade.

## Description

Search tuning, analytics and ready-made widgets for Xperience by Kentico sites that already use [Kentico.Xperience.Lucene](https://github.com/Kentico/xperience-by-kentico-lucene). The Suite searches the Kentico Lucene indexes you already have; it does not index anything itself, but gives your indexing strategies typed documents and, with the PDF package, the text of PDF files.

## Overview

The screenshots show Heartwood Supply, the [example store](https://jkerb135.github.io/xperience-community-lucene-suite/example-store) in this repository.

### Search on the live site

Search box, results, filters, sorting and pagination come as tag helpers and as Page Builder widgets. See [Widgets](https://jkerb135.github.io/xperience-community-lucene-suite/widgets) and [Server components](https://jkerb135.github.io/xperience-community-lucene-suite/components).

![A search for "lathe" on the example store: Section and Price filters on the left, 8 product and journal results on the right](https://raw.githubusercontent.com/jkerb135/xperience-community-lucene-suite/main/docs/assets/images/example-store/filter-search-desktop.png)

[Autocomplete](https://jkerb135.github.io/xperience-community-lucene-suite/autocomplete) offers searches from your own traffic and suggestions you add yourself, next to matching products and pages. A [blocklist](https://jkerb135.github.io/xperience-community-lucene-suite/suggestions) keeps unwanted ones out.

![The header autocomplete after typing "bow": suggested searches on the left, products with image and price and matching pages on the right](https://raw.githubusercontent.com/jkerb135/xperience-community-lucene-suite/main/docs/assets/images/example-store/autocomplete-desktop.png)

### Search tuning

Editors change results in the administration, without a deployment: [rules](https://jkerb135.github.io/xperience-community-lucene-suite/rules-and-synonyms) that pin, boost, bury or hide items, synonyms, stopwords, and [field weights and typo tolerance](https://jkerb135.github.io/xperience-community-lucene-suite/index-settings) per index. Rules, synonyms, stopwords and suggestions start as drafts and can be published now or on a schedule.

![The actions of a rule: an article pinned at position 1, and custom data with the text of a banner](https://raw.githubusercontent.com/jkerb135/xperience-community-lucene-suite/main/docs/assets/images/admin/rule-editor-action-cards.png)

The query tester runs a search as a visitor would and shows which synonyms, stopwords and rules applied.

![The query tester after a search for "chisel": two fired rules above the two results with their scores](https://raw.githubusercontent.com/jkerb135/xperience-community-lucene-suite/main/docs/assets/images/admin/query-tester-developer-rule.png)

### Reports and insights

[Search reports](https://jkerb135.github.io/xperience-community-lucene-suite/search-reports) show what visitors search for, what they click and which searches find nothing, for any period, source, segment and language.

![The Search reports tab: metric cards, the no-result rate per day and the search funnel](https://raw.githubusercontent.com/jkerb135/xperience-community-lucene-suite/main/docs/assets/images/admin/search-reports-overview.png)

[Insights](https://jkerb135.github.io/xperience-community-lucene-suite/insights) rank the queries to fix first, each with buttons for the fixes that suit it.

![The Fix these first table: queries with their issue, the share of searches affected, the rules that already apply and the actions](https://raw.githubusercontent.com/jkerb135/xperience-community-lucene-suite/main/docs/assets/images/admin/search-insights.png)

## Requirements

### Library Version Matrix

| Xperience Version | Kentico.Xperience.Lucene Version | Library Version |
| ----------------- | -------------------------------- | --------------- |
| >= 32.0.2         | >= 16.0.1                        | 0.x (preview)   |

### Dependencies

- [ASP.NET Core 10.0](https://dotnet.microsoft.com/en-us/download)
- [Xperience by Kentico](https://docs.kentico.com)
- [Kentico.Xperience.Lucene](https://github.com/Kentico/xperience-by-kentico-lucene) with at least one index

## Package Installation

Add the packages to your application using the .NET CLI

```powershell
dotnet add package XperienceCommunity.Lucene.Suite --prerelease
dotnet add package XperienceCommunity.Lucene.Suite.Widgets --prerelease
dotnet add package XperienceCommunity.Lucene.Suite.Admin --prerelease
```

To search the text of PDF files in the Content hub, also add `XperienceCommunity.Lucene.Suite.Pdf`. To let an AI assistant read search reports, synonyms and rules over MCP, add `XperienceCommunity.Lucene.Suite.Mcp`. To show search numbers on dashboards of `XperienceCommunity.Reporting`, add `XperienceCommunity.Lucene.Suite.Reporting`.

| Package | Install into |
| ------- | ------------ |
| `XperienceCommunity.Lucene.Suite` | the live site |
| `XperienceCommunity.Lucene.Suite.Widgets` | the live site |
| `XperienceCommunity.Lucene.Suite.Admin` | the project that hosts the administration |
| `XperienceCommunity.Lucene.Suite.Pdf` | every project that indexes PDF files, optional ([Searching PDF documents](https://jkerb135.github.io/xperience-community-lucene-suite/documents-index)) |
| `XperienceCommunity.Lucene.Suite.Mcp` | the project that serves the MCP endpoint, optional ([MCP server](https://jkerb135.github.io/xperience-community-lucene-suite/mcp-server)) |
| `XperienceCommunity.Lucene.Suite.Reporting` | the project that hosts the administration, optional; needs `XperienceCommunity.Reporting` ([Search dashboard](https://jkerb135.github.io/xperience-community-lucene-suite/search-dashboard)) |

## Quick Start

See [Getting started](https://jkerb135.github.io/xperience-community-lucene-suite/getting-started) for service registration and the first search.

## Full Instructions

View the [documentation site](https://jkerb135.github.io/xperience-community-lucene-suite/) for configuration, widgets, analytics, samples and the public API.

## Related Projects

- [XperienceCommunity.Reporting](https://github.com/jkerb135/xperience-community-reporting-suite) (preview): dashboards and reports for the Xperience administration. The **Search overview** dashboard and the search tiles in `XperienceCommunity.Lucene.Suite.Reporting` are built with it.

## Contributing

Instructions and technical details for contributing to this project can be found in [Contributing Setup](./docs/Contributing-Setup.md).

## License

Distributed under the MIT License. See [`LICENSE.md`](./LICENSE.md) for more information.

## Support

This is a community project, maintained on a best-effort basis by its contributors. It is **not** an official Kentico product: Kentico's [support policy and bug-fix policy](https://github.com/Kentico/.github/blob/main/SUPPORT.md) do not apply, and Kentico support cannot help with it.

Report bugs and request features through [GitHub issues](https://github.com/jkerb135/xperience-community-lucene-suite/issues). There is no guaranteed response or fix time.

Report security issues privately through [GitHub security advisories](https://github.com/jkerb135/xperience-community-lucene-suite/security/advisories/new), not in a public issue.
