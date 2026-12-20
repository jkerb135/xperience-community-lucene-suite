---
title: Registered filters
parent: Developers
nav_order: 35
---

# Registered filters

Declare a search's filters once, on the fields of a [typed document](typed-documents), and let the Suite turn request values such as `brand=Hart&price=10..200&sort=price` into an ordinary search request. Filter types are registered the way Kentico registers widgets, so you can write your own next to the shipped ones.

Registered filters only build a `SuiteSearchRequest`: pins, [access filters](custom-search-code#decide-what-visitors-may-see), rules and Did you mean treat them exactly like filters you set on a request yourself.

## Declare a search

Create a `SuiteSearchDefinition<TDocument>` (namespace `XperienceCommunity.Lucene.Suite.Filters`) once, for example in a static field, and declare each filter with a name and a document property. The samples on this page use the [`StoreDocument`](typed-documents#declare-a-document-class) of Typed documents:

```csharp
public static class ProductSearch
{
    public static readonly SuiteSearchDefinition<StoreDocument> Definition = SuiteSearchDefinition<StoreDocument>.Create("Store", b => b
        .Filter<FacetFilter>("brand", d => d.Brand)
        .Filter<RangeFilter>("price", d => d.Price, new RangeFilterProperties { Min = 0, Max = 1000 })
        .Filter<RangeFilter>("released", d => d.Released)
        .Filter<SortFilter>("sort", new SortFilterProperties()
            .Option("price", nameof(StoreDocument.Price))
            .Option("newest", nameof(StoreDocument.Released), descending: true)));
}
```

Rules for a declaration:
- **The name** is the filter's URL key: lowercase letters, digits and hyphens, starting with a letter, at most 40 characters, unique in the definition. `q`, `page`, `sid`, `seq`, `dym`, `sr`, `submit` and `lang` are reserved, because the Suite's page search uses them.
- **The field** is written as a direct property access (`d => d.Price`) of a property the document indexes.
- **The settings** are the filter type's properties object; leave them out for its defaults.

### Labels

Give each filter the heading people see with `.Label(filterName, heading)`, and each sort option its text with the `label` argument of `SortFilterProperties.Option`:

```csharp
public static readonly SuiteSearchDefinition<StoreDocument> Definition = SuiteSearchDefinition<StoreDocument>.Create("Store", b => b
    .Filter<FacetFilter>("brand", d => d.Brand)
    .Filter<BooleanFilter>("in-stock", d => d.InStock)
    .Filter<SortFilter>("sort", new SortFilterProperties { RelevanceLabel = "Best match" }
        .Option("price", nameof(StoreDocument.Price), label: "Price: low to high")
        .Option("newest", nameof(StoreDocument.Released), descending: true, label: "Newest first"))
    .Label("brand", "Brand")
    .Label("in-stock", "In stock")
    .Label("sort", "Sort"));
```

- `.Label` may come before or after its filter, and inside or outside a [group](#filters-for-some-content-types). Without one, the heading is the filter name (`brand`).
- A sort option without `label` is labeled with its key (`price`). Relevance order, the option with the empty value, is labeled with `SortFilterProperties.RelevanceLabel`. When it is not set (the default), `Describe` labels the option `Relevance`, and the Widgets package's pages and endpoints show the [`Sort.Relevance`](localization#keys) string in the page's language instead.
- A `BooleanFilter` has one option, `true`, labeled with the filter's heading, like a checkbox. Declare a heading for it, or the option reads `in-stock`.
- Facet values are shown as stored in the index. There is no table that renames them.
- The Widgets package's pages and search endpoints show headings, sort option labels and `RelevanceLabel` in the page's language, from your string resource; see [Localization › Translate your labels](localization#translate-your-labels).
- A label for a name no filter has, a blank label, a second label for the same filter, a blank sort option label or a blank `RelevanceLabel` is a definition error, listed with the others at the first bind.

Labels reach the manifest ([below](#bind-a-request)) and the [search endpoint](search-endpoint#response). They are plain text: clients render them as text, never as HTML.

**A site in several languages needs one definition.** The Suite's pages and search endpoints translate the labels themselves ([Localization › Translate your labels](localization#translate-your-labels)), and code that calls the binder gets the same labels by passing the manifest through `LuceneSuiteText.Filters`. Only code that binds filters without the Widgets package needs its own way, for example one definition per language:

```csharp
public static class LocalizedProductSearch
{
    public static readonly IReadOnlyDictionary<string, SuiteSearchDefinition<StoreDocument>> ByLanguage =
        new Dictionary<string, SuiteSearchDefinition<StoreDocument>>(StringComparer.OrdinalIgnoreCase)
        {
            ["en"] = Define("Brand", "Sort"),
            ["es"] = Define("Marca", "Ordenar"),
        };

    private static SuiteSearchDefinition<StoreDocument> Define(string brand, string sort) => SuiteSearchDefinition<StoreDocument>.Create("Store", b => b
        .Filter<FacetFilter>("brand", d => d.Brand)
        .Filter<SortFilter>("sort", new SortFilterProperties().Option("price", nameof(StoreDocument.Price)))
        .Label("brand", brand)
        .Label("sort", sort));
}
```

In the controller, inject Kentico's `IPreferredLanguageRetriever` and bind `LocalizedProductSearch.ByLanguage.GetValueOrDefault(preferredLanguageRetriever.Get(), LocalizedProductSearch.ByLanguage["en"])`. The headings in the manifest are then in the request's language. Each definition is checked on its own first bind.

**Errors.** `Create` does not throw for a bad declaration. The first bind throws an `InvalidOperationException` that lists every problem: the declarations' own, a filter type that is not registered, and each filter type's checks (for example a range on a text field). It throws the same error each time; fix the definition and restart.

## Bind a request

See it in the example store: [shop category pages](example-store-scenarios#shop-category-pages).

Inject `ISuiteSearchBinder`, bind the request's values, and run the resulting request with `ISuiteSearchService`:

```csharp
public sealed class ProductSearchController(ISuiteSearchBinder binder, ISuiteSearchService search, ILogger<ProductSearchController> logger) : Controller
{
    [HttpGet("/products/search")]
    public async Task<IActionResult> Index([FromQuery] string? q, CancellationToken cancellationToken)
    {
        var bound = binder.Bind(ProductSearch.Definition, Request.Query,
            new SuiteSearchRequest { IndexName = ProductSearch.Definition.IndexName, Query = q });
        var response = await search.SearchAsync(bound.Request, cancellationToken);

        return Json(new { hits = response.Hits.Bind<StoreDocument>(logger), filters = binder.Describe(bound, response), response.Facets, response.TotalHits });
    }
}
```

What `Bind` does:
- Each declared filter reads the values under its name; other keys are ignored. Keys match case-insensitively.
- The base request supplies the query text, paging and anything else. Its index is replaced by the definition's. Its own filters, facet selections, sort and filter query are kept; registered filters add to them.
- `bound.Filters` is the manifest. It has one entry per declared filter with:
  - its name, and the filter type's identifier and display name;
  - the field, and the content types it applies to (empty for all);
  - the bound value, null when the request has none;
  - the filter type's data: a range's declared bounds, a sort's option keys;
  - `Active`: false when the filter's condition does not hold; see [Filters that depend on other filters](#filters-that-depend-on-other-filters);
  - `Visible`, which equals `Active` here;
  - `Label`: the declared heading, else the filter name ([Labels](#labels));
  - `Options`: null here, because there are no results yet; `Describe` fills it ([Filter options](#filter-options)).
- `bound.State` holds the request values of each filter that took effect, by filter name in declaration order. It is visitor input: encode it when you write it into HTML. Build filter links from it with `StateWith` and `StateToggled` ([below](#link-to-a-changed-search)), so a value the search ignored never comes back into a URL.
- `binder.Describe(bound, response)` returns the same manifest with `Options` set ([Filter options](#filter-options)) and `Visible` set from the results ([Filters for some content types](#filters-for-some-content-types)).

To serve a definition as JSON without a controller, map it with [`MapLuceneSuiteSearch`](search-endpoint).

### Filter options

`Describe` sets `Options` on each active filter whose type offers choices. Each option is a `SuiteFilterOption` with `Value` (the request value that selects it), `Label`, `Count` and `Selected`:

| Filter type | Options |
|---|---|
| `FacetFilter` | The values of the field's facet in the response, in the facet's order, with their counts; then each selected value the facet no longer lists, with count 0, so a visitor can always clear it. The label is the value as stored. |
| `SortFilter` | Relevance order first (value empty, label `RelevanceLabel`), then the declared options in declaration order, each labeled with its label or key. Count is null. The current sort is selected; relevance when the request has none. |
| `BooleanFilter` | One option, `true`, labeled with the filter's heading and selected when the request asks for `true`. Count is null. |
| `RangeFilter`, `TermFilter`, `CustomFilter` | None: `Options` is null. |

`Options` is null for inactive filters too. A filter type of your own can offer options; see [Write your own filter type](#write-your-own-filter-type).

### Link to a changed search

`SuiteBoundSearch` builds the filter part of a link that changes one filter and keeps the others:

| Method | Returns |
|---|---|
| `StateWith(string name, IEnumerable<string>? values)` | `State` with the values of filter `name` replaced by `values`; null or empty removes the filter |
| `StateToggled(string name, string value)` | `State` with `value` removed from filter `name` when it is selected, otherwise appended after the filter's values |

Both return `IEnumerable<KeyValuePair<string, string?>>` for `Microsoft.AspNetCore.Http.QueryString.Create`, and leave `State` unchanged:
- `name` is a declared filter's name, matched ignoring case; the pairs use the name as declared. A name the definition does not declare throws `ArgumentException`. `StateToggled` throws `ArgumentNullException` for a null `value`.
- Values are compared ordinally, as the binder does, so `Hart` and `hart` are different values.
- Filters come in declaration order, one pair per value.
- Values are raw visitor input; `QueryString.Create` encodes them.
- The pairs hold filters only. Add the query text yourself, and leave out the page so the changed search starts at page 1.

On a page that renders a declared search, use the page model's `LinkWith`, `LinkToggled` and `LinkWithoutFilters` instead: they add the query text and continue a tracked search ([Server components › Your own component](components#your-own-component)).

`Search/ProductSearchLinks.cs`, for the `ProductSearch` definition above:

```csharp
using XperienceCommunity.Lucene.Suite.Filters;

namespace MySite.Search;

/// <summary>Links for a product search bound with ISuiteSearchBinder.</summary>
public static class ProductSearchLinks
{
    /// <summary>Selects or clears one value of a filter, for example one brand.</summary>
    public static QueryString Toggle(SuiteBoundSearch bound, string? q, string filter, string value) =>
        WithQueryText(bound.StateToggled(filter, value), q);

    /// <summary>Removes every value of a filter, for example the price range.</summary>
    public static QueryString Clear(SuiteBoundSearch bound, string? q, string filter) =>
        WithQueryText(bound.StateWith(filter, null), q);

    // q goes first; page is left out, so the changed search starts again at page 1.
    private static QueryString WithQueryText(IEnumerable<KeyValuePair<string, string?>> state, string? q) =>
        QueryString.Create(string.IsNullOrWhiteSpace(q) ? state : state.Prepend(new("q", q)));
}
```

In the controller, `Request.Path + ProductSearchLinks.Toggle(bound, q, "brand", "Crown & Co")` is the link of a brand option. For a request with `q=chisel set`, `brand=Hart` and `price=10..200`:

| Call | Query string |
|---|---|
| `Toggle(bound, q, "brand", "Crown & Co")` | `?q=chisel%20set&brand=Hart&brand=Crown%20%26%20Co&price=10..200` |
| `Toggle(bound, q, "Brand", "Hart")` | `?q=chisel%20set&price=10..200` |
| `Clear(bound, q, "price")` | `?q=chisel%20set&brand=Hart` |
| `Toggle(bound, q, "colour", "red")` | throws `ArgumentException`: `"colour" is not a declared filter of this search.` |

## Filters for some content types

See it in the example store: [filter search](example-store-scenarios#filter-search).

An index often holds several content types, for example products and articles. Declare filters that only make sense for some of them in a `ForContentTypes` group:

```csharp
public static readonly SuiteSearchDefinition<StoreDocument> Definition = SuiteSearchDefinition<StoreDocument>.Create("Store", b => b
    .Filter<FacetFilter>("section", d => d.Section)
    .ForContentTypes([ProductPage.CONTENT_TYPE_NAME], products => products
        .Filter<RangeFilter>("price", d => d.Price)
        .Filter<FacetFilter>("brand", d => d.Brand)));
```

The rules for a group:
- List content type code names; the generated `CONTENT_TYPE_NAME` constants are the safe choice. At least one is required, none blank or listed twice.
- A group declares at least one filter, and groups do not nest. Names stay unique across the whole definition.

**How a scoped filter narrows the results:**
- Range, term, boolean and custom filters narrow documents of the group's types and let every other type through: `price=10..50` returns the products in that range and all the articles.
- Facet selections narrow to the documents that have the chosen value. Only the group's types have it, so `brand=Hart` returns Hart products only. The other brands' counts stay available.
- A sort is not scoped. Documents without the sort field, such as articles when sorting by price, come after every document that has it, in both directions.

### Filters for a reusable field schema

See it in the example store: [Listing card schema](example-store-scenarios#listing-card-schema).

When the content types that need a filter share a reusable field schema, scope the group to the schema instead of listing the types. A `ForSchema` group is a `ForContentTypes` group whose types are the ones that use the schema, so new types with the schema get the filter without a code change:

```csharp
public static readonly SuiteSearchDefinition<StoreDocument> Definition = SuiteSearchDefinition<StoreDocument>.Create("Store", b => b
    .Filter<FacetFilter>("section", d => d.Section)
    .ForSchema(IPriced.REUSABLE_FIELD_SCHEMA_NAME, priced => priced
        .Filter<RangeFilter>("price", d => d.Price)));
```

`IPriced` is the schema's interface generated by Kentico's code generator. Everything in [Filters for some content types](#filters-for-some-content-types) applies: how the filters narrow the results, the manifest entry's `contentTypes` (the schema's types), and [visibility](#show-only-the-filters-that-can-match).

The rules for a `ForSchema` group:
- Name the schema's code name; the generated `REUSABLE_FIELD_SCHEMA_NAME` constant is the safe choice. It is matched ignoring case.
- The Suite finds the schema's content types in the site's generated content type classes and schema interfaces when the definition first binds. A schema that no generated class uses is a definition error that names the schema and the code generator. The requirements on the generated code are in [Search endpoint › Projectors for a reusable field schema](search-endpoint#projectors-for-a-reusable-field-schema).
- It follows the `ForContentTypes` rules: at least one filter, and it does not nest in a `ForContentTypes` or another `ForSchema` group. An `AppliesWhen` group can sit inside it and the other way round.

### Show only the filters that can match

Call `binder.Describe(bound, response)` after the search. It sets `Visible` on each manifest entry:
- **Unscoped filters** are always visible.
- **A scoped filter with a value** is visible, so the visitor can always clear it.
- **When the visitor chose content types** (a `ContentTypeName` facet selection), a scoped filter is visible only if one of its types is chosen.
- **Otherwise** a scoped filter is visible when the results contain at least one document of its types.

Counting results per type needs the `ContentTypeName` facet. Turn it on in your indexing strategy:

```csharp
private readonly SuiteDocumentWriter<StoreDocument> writer = new() { IncludeContentTypeFacet = true };
```

Then rebuild the index. The facet appears in every search's facet list, so the query tester and the rule editor's facet pickers list it too.

Without the facet, scoped filters are always visible, and the log shows one warning per index that names `IncludeContentTypeFacet`. A scoped filter also stays visible when the facet lists as many values as the index's facet value limit (`FacetValuesPerDimension`, 10 by default), because the list may be cut short.

## Filters that depend on other filters

See it in the example store: [shop category pages](example-store-scenarios#shop-category-pages).

Some filters only make sense once another filter has a value, for example a size filter once the visitor chose shoes. Declare them in an `AppliesWhen` group:

```csharp
using static XperienceCommunity.Lucene.Suite.Filters.SearchFilterCondition;

public static readonly SuiteSearchDefinition<StoreDocument> Definition = SuiteSearchDefinition<StoreDocument>.Create("Store", b => b
    .Filter<FacetFilter>("category", d => d.Category)
    .AppliesWhen(Is("category", "Shoes"), shoes => shoes
        .Filter<FacetFilter>("size", d => d.Size)));
```

The conditions, all in `SearchFilterCondition`:

| Condition | Holds when |
|---|---|
| `Is("category", "Shoes")` | The `category` filter applied and its request values include `Shoes`. |
| `AnyOf("category", "Shoes", "Boots")` | The filter applied and its values include any of them. |
| `HasValue("price")` | The filter applied with any value. |
| `All(condition, …)` | Every condition holds. |
| `Any(condition, …)` | At least one condition holds. |

Values are compared exactly as the visitor sent them, case included. A range filter's values are strings such as `10..200`, so use `HasValue` for it. A filter has no value when it is inactive itself, when its values did not bind, or when the [20-filter limit](#values-that-do-not-bind) left it out.

The rules for conditions:
- A condition can name a filter declared before or after it. The Suite applies the named filter first.
- Naming a filter that is not declared, or conditions that depend on each other in a loop (including a filter that names itself), is a definition error.
- An `AppliesWhen` group can sit inside a `ForContentTypes` or `ForSchema` group and the other way round. Two `AppliesWhen` groups do not nest; combine their conditions with `All`.

**What "inactive" means.** When its condition does not hold, a filter:
- ignores its request values and adds nothing to the search, and is not logged;
- is missing from `bound.State`, so links built from the state drop its value;
- has `Active` and `Visible` false and `Value`, `Data` and `Options` null in the manifest. `Describe` keeps it hidden.

Filters that depend on an inactive filter are inactive too, so a chain of conditions switches off together. Facet selections and filters that your own code put on the base request stay, even on an inactive filter's field.

## Shipped filter types

| Filter type | Field | URL value | Adds to the request |
|---|---|---|---|
| `FacetFilter` | A facet field (`[SuiteKeywordField(Facet = true)]`) | `brand=Hart&brand=Anvil` | Facet selections. Values are OR'd, and the counts of the other values stay available (drill sideways). |
| `TermFilter` | A `Keyword` field | `sku=A1&sku=B2` | Exact values, OR'd. |
| `BooleanFilter` | A `bool` field | `true` or `false` (any case) | An exact `true` or `false` match. |
| `RangeFilter` | A single-valued `Number` field | `10..200`, `10..` or `..200`; dates as ISO 8601, read as UTC (`2026-01-01..2026-06-30`); a maximum written as a date alone includes that whole day, so `..2026-06-30` keeps all of June 30, UTC | The range type the field needs: `decimal` and `double` → `DoubleRange`, `DateTime` → `LongRange` on UTC ticks. |
| `SortFilter` | None; each option names a single-valued `Keyword` or `Number` field | An option key, for example `sort=price` | The option's sort; documents without the field come last. Without a value, results stay in relevance order. |
| `CustomFilter` | Optional | Any | Whatever `CustomFilterProperties.Apply` returns for the raw values; see [Custom filters](#custom-filters). |

See it in the example store: [Stock, SKU and new arrivals](example-store-scenarios#stock-sku-and-new-arrivals) uses `TermFilter`, `BooleanFilter` and `CustomFilter`.

### Custom filters

`CustomFilterProperties.Apply` is a `Func<CustomFilterContext, SearchFilterContribution?>`. Return `null` when the values do not bind. The context holds:

- `Values`: the filter's raw request values, at least 1 and at most 20, none longer than 256 characters;
- `TimeProvider`: the application's registered clock. Read the date from it, not from `DateTime.UtcNow`, so a test that registers its own `TimeProvider` fixes the date;
- `Services`: the application's root service provider. Resolve singleton services only: request-scoped services are not available to filters, and resolving one throws when scope validation is on.

```csharp
.Filter<CustomFilter>("new", new CustomFilterProperties { Apply = NewArrivals })

static SearchFilterContribution? NewArrivals(CustomFilterContext context)
{
    if (context.Values is not ["1"])
    {
        return null;
    }

    long cutoff = context.TimeProvider.GetUtcNow().UtcDateTime.Date.AddDays(-90).Ticks;
    return new SearchFilterContribution { Filters = [SuiteFilter.LongRange("AddedOn", cutoff, null)] };
}
```

`Apply` runs on every bind, from many requests at once, so it must be thread-safe.

`RangeFilterProperties.Min` and `Max` limit what a visitor can ask for: a bound outside them is moved to the nearest limit, and an open side ends at the limit, so `10..` with `Max = 1000` finds 10 to 1000. The filter's value keeps the open side, and a request without the filter is not limited. On a whole-number field both must be whole numbers the field can hold; otherwise the definition is invalid. Numbers use the invariant culture (`129.99`).

## Values that do not bind

A filter does not bind, and adds nothing to the request, when it has:
- a value of the wrong form, such as `price=abc`;
- `NaN` or `Infinity`;
- a minimum above the maximum, or `..` with no bounds;
- a fraction on a whole-number field;
- an unknown sort key;
- a filter type that throws.

What happens to the search then depends on who bound it:
- **The Suite's pages and widgets** do not run it. The results show "This search could not be run. Try different words or remove some filters."
- **The Suite's search endpoints** answer 400 ([Requests that get 400](search-endpoint#requests-that-get-400)).
- **Your own code that calls `ISuiteSearchBinder`** gets a request without that filter, and decides: run it, or refuse it when `Rejected` has names.

Such a filter logs a warning with its name and identifier, at most once every 5 minutes per filter. Request values are never logged.

**Limits on request values.** These apply before any filter type sees them:
- A filter reads at most 20 values. A value longer than 256 characters is dropped.
- A request holds at most 20 typed filters, the site's own included. A filter whose contribution would go past 20 is left out, with a warning.

**Which filters lost values.** `SuiteBoundSearch.Rejected` lists, in evaluation order, the active filters whose values were not all used: values that did not bind, a contribution left out by the filter limit, more than 20 values, or a value over 256 characters. Inactive filters are never listed. The Suite's pages and endpoints refuse a search with any filter in the list, also when some of its values bound.

## Write your own filter type

See it in the example store: [journal](example-store-scenarios#journal).

Derive from `SearchFilterType<TValue, TProperties>`:
- `TValue` is what the filter binds from the request.
- `TProperties` is a settings class with a parameterless constructor. Use `NoFilterProperties` when there are none.

1. Mark the site's assembly as discoverable. Put this in once per assembly, for example at the top of `Program.cs` after the `using` lines; skip it when the project already has it:

   ```csharp
   [assembly: CMS.AssemblyDiscoverable]
   ```

2. Add the filter type in its own file, for example `Search/StartsWithFilter.cs`, with its registration above the namespace:

   ```csharp
   using Lucene.Net.Index;
   using Lucene.Net.Search;

   using MySite.Search;

   using XperienceCommunity.Lucene.Suite.Documents;
   using XperienceCommunity.Lucene.Suite.Filters;
   using XperienceCommunity.Lucene.Suite.Search;

   [assembly: RegisterSearchFilter(StartsWithFilter.Identifier, typeof(StartsWithFilter), "Starts with")]

   namespace MySite.Search;

   /// <summary>Keeps documents whose exact-value field starts with the text in the request, matching case.</summary>
   public sealed class StartsWithFilter : SearchFilterType<string, NoFilterProperties>
   {
       /// <summary>The identifier the filter is registered under.</summary>
       public const string Identifier = "Acme.StartsWith";

       /// <summary>Accepts only a Keyword field.</summary>
       public override void Validate(SearchFilterDeclaration<NoFilterProperties> declaration, ICollection<string> errors)
       {
           if (declaration.Field is not { Kind: SuiteFieldKind.Keyword })
           {
               errors.Add("StartsWithFilter needs a Keyword field.");
           }
       }

       /// <summary>Reads the first value, trimmed; a blank one does not bind.</summary>
       public override bool TryBind(SearchFilterDeclaration<NoFilterProperties> declaration, IReadOnlyList<string> raw, out string value)
       {
           value = raw[0].Trim();
           return value.Length > 0;
       }

       /// <summary>A prefix query on the field.</summary>
       public override SearchFilterContribution Apply(SearchFilterDeclaration<NoFilterProperties> declaration, string value) =>
           new() { Query = new PrefixQuery(new Term(declaration.Field!.Name, value)) };
   }
   ```

3. Declare it on a search like a shipped type, for example `.Filter<StartsWithFilter>("sku", d => d.Sku)`. `?sku=HW-LA` then lists the products whose number starts with `HW-LA`.

The methods:
- **`Validate`** runs when a definition is first bound. Add a sentence for each problem.
- **`TryBind`** gets the filter's raw values: at least one, at most 20, none over 256 characters. Return `false` when they don't bind.
- **`Apply`** returns a `SearchFilterContribution`. Its typed `Filters`, `Facets` selections, a `Sort`, or a Lucene `Query` (AND'd with the request's filter query) are what the filter adds. It can't show what the site's [access filters](custom-search-code#decide-what-visitors-may-see) hide.
- **`Data`** (optional) returns static data for the manifest.
- **`Options`** (optional) returns the choices for the manifest after a search ([Filter options](#filter-options)). It gets the declaration, the bound value (the type's default when the request has none) and the response. Return `null` for none. An exception leaves the filter without options. For example, in `StartsWithFilter`:

```csharp
/// <summary>The text in use as one selected option.</summary>
public override IReadOnlyList<SuiteFilterOption>? Options(SearchFilterDeclaration<NoFilterProperties> declaration, string? value, SuiteSearchResponse response) =>
    value is null ? null : [new SuiteFilterOption(value, $"Starts with {value}", null, true)];
```

The label is plain text that clients render as text: never put markup in it.

The Suite creates each filter type once, through dependency injection, so constructor dependencies are resolved. The same instance serves every request: keep filter types stateless, and never change `declaration.Properties`. Two registrations with one identifier, or a registered type that is not a filter type, fail when the binder is first created, with every problem listed.
