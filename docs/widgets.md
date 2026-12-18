---
title: Widgets
parent: Developers
nav_order: 50
---

# Widgets

Put a tracked search page on the site without writing search code. The `XperienceCommunity.Lucene.Suite.Widgets` package renders a [declared search](components#declare-a-search): a search box, filters, hits, a result count, Did you mean, rule output, pagination and related items, as [server components](components) (tag helpers and HTML helpers) and as four Page Builder widgets. It also provides the browser endpoints for click tracking and suggestions.

```cshtml
@addTagHelper *, XperienceCommunity.Lucene.Suite.Widgets

<lucene-suite-search-box search="Store" placeholder="Search the store" />
<div class="search-layout">
    <aside><lucene-suite-filters search="Store" /></aside>
    <main>
        <lucene-suite-stats search="Store" />
        <lucene-suite-hits search="Store" />
        <lucene-suite-pagination search="Store" />
    </main>
</div>
```

With the registration from [Getting started](getting-started) and a search declared as `Store` ([Declare a search](components#declare-a-search)), that view renders:

- a search form that submits `?q=` to the same page;
- the search's filters;
- results with paging;
- click beacons;
- suggestions as the visitor types (when the search's index is listed in `SuggestionIndexes`).

The components' text is English by default and follows the page's language once the site translates it: see [Localization](localization).

## Setup

```csharp
builder.Services.AddLuceneSuite(options => options.SearchFields["SiteSearch"] = new() { ["Title"] = 3f, ["Body"] = 1f });
builder.Services.AddLuceneSuiteWidgets(options => options.SuggestionIndexes = ["SiteSearch"]);

// after app.Kentico().MapRoutes():
app.MapLuceneSuiteEvents();       // click beacons + client settings
app.MapLuceneSuiteSuggestions();  // as-you-type suggestions
```

`app.UseStaticFiles()` must run, because the scripts and styles are served from `/_content/XperienceCommunity.Lucene.Suite.Widgets/`. The options of `AddLuceneSuiteWidgets` are listed in [Configuration](configuration#widgets-suitewidgetsoptions).

## Page Builder widgets

The package registers four widgets. Its assembly is `AssemblyDiscoverable`, so no registration code is needed. All of them have `AllowCache = false`. Each renders a [declared search](components#declare-a-search) or a [search stored in the admin](#searches-stored-in-the-admin) through the [server components](components), so the search's filters, fields, page size and projectors come from the search, not from the widget.

| Widget | Identifier | Properties | Renders |
|---|---|---|---|
| Lucene Suite search box | `XperienceCommunity.LuceneSuite.SearchBox` | **Search** (drop-down: *Use the page's search*, the default, then the declared and stored searches), **Results page** (page selector, one page; empty = this page), **Label** (also the button text; empty: the [`SearchBox.Label`](localization#keys) string, `Search` in English), **Placeholder** | The [search box](components#search-box-and-hits), submitting to the results page. It offers [suggestions](suggestions-ui#search-box-suggestions) when the search's index is in `SuggestionIndexes` |
| Lucene Suite search results | `XperienceCommunity.LuceneSuite.SearchResults` | **Search** (as the box), **Show rule output**, **Show Did you mean**, **Show result count**, **Show pagination** (check boxes, all on by default) | The [search root](components#search-root) holding, in this order, the [rule output](components#rule-output), the [Did you mean line](components#result-count-did-you-mean-and-pagination), the [natural-language notice](chat-features#the-notice) (always, when the search was turned into filters), the [result count](components#result-count-did-you-mean-and-pagination), the [hits](components#search-box-and-hits) and the pagination. A cleared check box leaves its part out; the hits always render. **Show rule output** hides the whole rule output component, a site's own banner in an [override](components#overriding-the-component-markup) included |
| Lucene Suite search filters | `XperienceCommunity.LuceneSuite.SearchFilters` | **Search** (as the box) | The search's [filters](components#filters) |
| Lucene Suite related items | `XperienceCommunity.LuceneSuite.RelatedItems` | **Search** (as the box), **Related to** (page selector, one page; empty = this page), **Heading** (text; empty = none), **Number of items** (1 to 20, default 4) | The [related items](components#related-items) of the chosen page, or of the page the widget is on, under the heading as `<h2 class="lucene-suite-related__heading">`. With none it renders nothing |

The **Search** drop-down (`LuceneSuiteWidgetSearchOptionsProvider`, namespace `XperienceCommunity.Lucene.Suite.Widgets.PageBuilder`) offers *Use the page's search* (an empty value) first, then `SuiteSearchPages.Names`, sorted ignoring case: the name of every declared search and of every [stored search](#searches-stored-in-the-admin) that can be served. `LuceneSuiteSearchOptionsProvider`, in the same namespace, lists the names alone, for a page template's own Search property. Code that needs the names reads them from `SuiteSearchPages` ([Your own component](components#your-own-component)); the list's order is not promised.

### The page's search

A page sets its search once, and every widget on it left on *Use the page's search* uses it. Wrap the editable area of the page's view, usually a page template, in `<lucene-suite-page-search search="…">`:

```cshtml
@addTagHelper *, XperienceCommunity.Lucene.Suite.Widgets
@model TemplateViewModel<SearchPageTemplateProperties>

<lucene-suite-page-search search="@Model.Properties.Search">
    <editable-area area-identifier="main" />
</lucene-suite-page-search>
```

- The tag writes no markup; it sets the search for the widgets rendered inside it. A widget whose **Search** names a search uses its own, so a page with two searches keeps one on the page and names the other in its widgets.
- An inner `<lucene-suite-page-search>` applies inside it; after it closes, the outer one applies again.
- Widgets that end up on the same search, through the page or their own **Search**, run and record it once.
- A new widget starts on *Use the page's search*; a widget that already names a search keeps it.
- Give the template's own Search property `LuceneSuiteSearchOptionsProvider` as its drop-down provider; the widgets' provider would offer *Use the page's search*, which a template cannot use.
- A widget on *Use the page's search* outside any scope, or in one naming no declared or servable stored search, is a widget with **No search** (below).

To put a search page together:

1. Declare the search in `Program.cs` ([Declare a search](components#declare-a-search)), then build and start the site. Or create it in the admin instead ([Searches › Create a search](searches#create-a-search)); it is listed in the drop-down once saved.
2. Make sure the results page's content type can use Page Builder: it is listed in `ContentTypeNames` ([Getting started › Register the services](getting-started#register-the-services)). In the Page Builder, add the **Lucene Suite search results** and **Lucene Suite search filters** widgets to the results page and pick the search in each widget's **Search** drop-down.
3. Add a **Lucene Suite search box** to that page, or to any other page with **Results page** pointing at the results page, and pick the same search.
4. Open the results page as a visitor and search. The box, filters and results show the one search, and Search reports record it once, under the search's name.

The results page URL is resolved in the current page's language. When it cannot be resolved the box submits to the current page; a lookup that throws also logs a warning, at most once a minute. Two results widgets with different searches on one page run, and record, two searches.

The widgets render through the same views as the tag helpers, so a site's [component view overrides and hit templates](components#overriding-the-component-markup) apply to the widgets too.

If a page template restricts widgets per editable area or section, allow the `XperienceCommunity.LuceneSuite.` identifiers there.

In the Page Builder:

- **Edit mode:** the results and filters show their placeholders, and the result count, Did you mean, rule output and pagination render nothing. The related items widget shows the related items, untracked; with none it shows "Related items appear here when the search finds items like this page. Visitors see nothing until it does." (`lucenesuite.widget.related.placeholder`).
- **No search:** a widget whose search (its own, or the page's when it is on *Use the page's search*) is empty or names no declared search and no servable stored search (for example a stored search that was renamed, deleted or is *Not served*) shows a message in Page Builder edit mode, in the editor's admin UI language, and renders nothing elsewhere, preview included. A name that is not found also logs a warning, at most once a minute. The message depends on where the search comes from:
  - a widget whose own **Search** names no search: "Lucene Suite: choose a search in this widget's properties." (`lucenesuite.widget.unconfigured`);
  - a widget on *Use the page's search* whose page sets none, or one that is not a search: "Lucene Suite: this widget uses the page's search, and the page sets none or one that is not a search. Choose a search in this widget's properties, or put the page on a page template that sets one." (`lucenesuite.widget.unconfigured.page`).
- **Preview:** the search box is disabled, because Kentico signs preview URLs and a submitted query would fail.
- **Never tracked:** searches in preview and edit mode record no analytics, match no *Contact group* rule conditions and render no click beacons.

The widgets' names, descriptions, property labels and explanations are resource strings (`lucenesuite.widget.*`), registered in English for the Page Builder as the fallback for every admin UI language.

### Searches stored in the admin

Marketers can set up searches in the admin, per index, under **Site search → Indexes → (index) → Searches** ([Searches](searches)). The widgets pick them by name in the same **Search** drop-down as declared searches:

- **Pages and widgets only.** A stored search runs on pages: the widgets, the [server components](components) and `SuiteSearchPages.GetAsync` take its name like a declared one. It has no JSON endpoint: `MapLuceneSuiteSearch(pattern, searchName)` with a stored search's name throws `InvalidOperationException` (*Lucene Suite search '(name)' is stored in the admin; stored searches are served by pages and widgets, not by mapped endpoints.*).
- **The code wins.** Names are unique ignoring case across declared and stored searches, and the admin refuses a declared name. When a declared name matches a stored search anyway (a search declared after the stored one was saved, or one restored through CI/CD), pages get the declared search, the stored one shows as *Shadowed by code* in the admin, and each time the stored searches are loaded one warning is logged: *Lucene Suite stored search (name) on index (index) is shadowed by a search declared in code with the same name; the code search is served.*
- **Problems are logged, never values.** A stored search that cannot be served is left out of `SuiteSearchPages.Names` with a warning naming the search, its index and the JSON paths of its problems (*Lucene Suite stored search (name) on index (index) is not served: problems at (paths).*). One served without some filters or sort options logs *…is served without the filters or sort options with problems at: (paths).*
- **Changes apply at once.** The stored searches are cached for 60 minutes and dropped whenever one is saved or deleted on any web-farm node, so the drop-down and the pages pick up a change on the next request, without a restart. One request resolves each name once, so every widget on a page uses the same version of a search.
- **Renaming or deleting changes what widgets render.** A widget names its search; after a rename or delete it renders nothing for visitors and shows editors the **No search** message above until its **Search** is picked again ([Searches › Renaming and deleting](searches#renaming-and-deleting)). Search reports record a stored search under its name, so a rename starts a new source.
- **Settings come from the admin.** A stored search's results per page, tracking, result fields, show only restriction, filters and sort options are set in the admin; its other [endpoint options](search-endpoint#endpoint-options) keep their defaults. Which fields the admin offers depends on the [document registered for the index's strategy](typed-documents#fields-in-the-search-editor).

### Related pages

- [Getting started](getting-started)
- [Server components](components)
- [Suggestions and Did you mean UI](suggestions-ui)
- [Browser endpoints](endpoints)
- [Searches](searches)
- [Query suggestions](suggestions)
- [Query suggestions › Did you mean](suggestions#did-you-mean)
- [Search activities](activities)
- [Analytics client contract](analytics-client-contract)
- [Custom search code](custom-search-code)
