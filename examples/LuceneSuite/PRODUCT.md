# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Stack

ASP.NET Core 10 MVC with Razor views on Xperience by Kentico 31.11 (Page Builder, web page routing), `Kentico.Xperience.Lucene` 15.0.6, and the Lucene Suite widgets. Plain ES modules and plain CSS served from `wwwroot`, with no bundler and no CSS framework.

## Users

- Xperience developers evaluating the Lucene Suite. They run the sample locally and read each feature's code beside the page that shows it.
- Marketers evaluating the Suite's **Site search** application. They search the store, change a rule or synonym in the admin, and look for the effect on the storefront.
- Shoppers of the fictional store, role-played by both groups. They look for a specific tool or supply, a kind of tool, or a turning technique article.

## Product Purpose

Heartwood Supply is a fictional woodturning supply store that demonstrates every Lucene Suite feature on realistic content. The catalog and journal give search something real to rank: products that facet by category, project type, brand and price range, names that get misspelled, and articles that mention products. Success: every Suite feature is visible on a page, and each one leads to its code in a single step.

## Positioning

A storefront whose search is the product: the header search box completes queries and items (products with image, price and category; articles with type and summary), and a visitor who misspells a name still reaches the product.

## Operating Context

The site runs on localhost from the repository (`examples/LuceneSuite`) against a local SQL database. Content is created through the Xperience Management API. The Site search application in the Xperience admin, on the same host, changes ranking live.

## Capabilities and Constraints

- A catalog of about 24 products in 6 categories. Products are listed but not sold: there is no cart, checkout or account.
- A journal of about 12 articles.
- One Lucene index (`Heartwood`) covers products and articles. A content-type facet separates them.
- Suite features in use: the search box with query suggestions, results, facets, typo tolerance, Did you mean, click tracking, rules, synonyms, and the reports in the admin.
- The item autocomplete is custom sample code built on `ISuiteSearchService`, with separate Razor views for product hits and page hits.

## Brand Commitments

- The name Heartwood Supply (fictional).
- Prices are fixed and shown in full. There are no sale badges, urgency, stock counts or social-proof counters.

## Evidence on Hand

All product names, prices, brands and articles are synthetic sample content, stated in the site footer. Photography is free-license stock photos from Unsplash, credited in `seed/images/CREDITS.md`.

## Product Principles

- The search must make sense from the storefront: every Suite feature is something a visitor can see or use there.
- The content is realistic enough that a ranking change is visible.
- The sample code stays readable: one feature in one place, with no framework of its own.

## Accessibility & Inclusion

WCAG 2.2 AA. The search box, suggestions and autocomplete work with the keyboard alone, follow the ARIA combobox pattern, and are announced by screen readers.
