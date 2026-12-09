---
title: Example store
parent: Developers
nav_order: 15
---

# Example store

`examples/LuceneSuite` is a complete Xperience by Kentico site that uses every Lucene Suite feature: Heartwood Supply, an invented woodturning supply shop with a journal. It shows working code for the setup the rest of these pages describe, and it is where the screenshots in these docs come from.

![The Heartwood Supply home page](assets/images/example-store/home-desktop.png)

## What it shows

| Feature | Where to look |
|---|---|
| Suite registration, search fields and boosts | `Search/HeartwoodSearchRegistration.cs` |
| An indexing strategy with facets (Section, Category, Brand, Price range, Project) | `Search/HeartwoodIndexingStrategy.cs` |
| Prefix matching as you type, by decorating `ISearchQueryFactory` | `Search/PrefixSearchQueryFactory.cs` |
| The search page from the Page Builder widgets | the `/search` page in the admin |
| The same search page built four more ways | `Features/Search/SearchController.cs` and `Views/Search/` |
| A global autocomplete with separate product and page views | `Features/Autocomplete/AutocompleteController.cs`, `Views/Autocomplete/`, `wwwroot/js/heartwood-search.js` |
| Query suggestions and Did you mean | the autocomplete's "Searches" group and `/search?q=gogue` |
| Overriding a Suite widget view | `Views/Shared/Components/LuceneSuiteResults/Default.cshtml` |

## One search page, five interfaces

Every interface reads the same query string (`q`, `f.<facet>`, `page`), so a search keeps its text and filters when you switch between them with the switcher under the heading.

| Interface | Path | Built with |
|---|---|---|
| Widgets | `/search` | The Suite's search box, facets and results widgets on a Page Builder page |
| MVC | `/search/mvc` | A controller that builds the model from `SuitePageSearch` and Razor partials |
| Tag helpers | `/search/tag-helpers` | The Suite's view components placed as tag helpers; the controller passes nothing |
| htmx | `/search/htmx` | The MVC page, with the results region swapped by htmx on filter and page links |
| JavaScript | `/search/js` | An empty shell; a script reads `/search/api` (JSON) and renders in the browser |

![Search results with the Product section selected](assets/images/example-store/search-widget-desktop.png)

## Global autocomplete

The header search box shows three groups once two characters are typed:

- **Searches:** query-text suggestions from the Suite's suggestion endpoint (`MapLuceneSuiteSuggestions`).
- **Shop:** product hits, rendered by `Views/Autocomplete/_ProductHit.cshtml` with image, price and category.
- **Pages:** journal hits, rendered by `Views/Autocomplete/_PageHit.cshtml` with type, title and summary.

The item hits come from `ISuiteSearchService`, so rules, synonyms and typo tolerance apply to them as they do on the search page.

![The header autocomplete after typing "bow"](assets/images/example-store/autocomplete-desktop.png)

## Did you mean

A search with no results offers a correction from past searches and index words. "gogue" suggests "gouge".

![Did you mean on a search for "gogue"](assets/images/example-store/search-dym-desktop.png)

## Run it

Requirements: the .NET 10 SDK, a local SQL Server and an Xperience license key in a text file.

1. Create the database and restore the example's objects and content into it:

   ```powershell
   pwsh examples/LuceneSuite/restore.ps1 -LicenseFile <path to license.txt> -AdminPassword <password>
   ```

2. Add `127.0.0.1 heartwood.localhost` to your hosts file if your system does not resolve `*.localhost` names.
3. Run the site:

   ```bash
   dotnet run --project examples/LuceneSuite
   ```

4. Open `http://heartwood.localhost:41413`. The admin is at `/admin`; sign in as `administrator` with the password you gave.

The index is rebuilt on first start when it is empty. To fill the Search reports, insights and suggestions, seed history with the [seed runner](demo-data) using `LUCENESUITE_SEED_INDEX=Heartwood`.

## Restore the example database

The example keeps its objects and content in `examples/LuceneSuite/App_Data/CIRepository` with Kentico Continuous Integration. `restore.ps1` does two things:

- With `-LicenseFile`, it installs a new database named in `appsettings.json` with `kentico-xperience-dbmanager`, using the example's hash salt.
- It runs `dotnet run -- --kxp-ci-restore`.

Run it without parameters to restore into a database that already exists. The restore deletes objects in the database that are not in the repository, so use a database that holds only the example.

### Related pages

- [Getting started](getting-started)
- [Samples](samples)
- [Widgets](widgets)
- [Demo search history](demo-data)
