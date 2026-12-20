---
title: Localization
parent: Developers
nav_order: 85
---

# Localization

Show the Suite's search components in your site's languages without copying their views. Every text a visitor sees in the [server components](components) and the [Page Builder widgets](widgets#page-builder-widgets) is a resource string. The package ships English. Your site translates any subset of the strings, per key and per language; keys it leaves out stay English.

This page covers the Razor components and tag helpers, the visitor text of the shipped JavaScript modules ([Strings in JavaScript](#strings-in-javascript)), and the server text of the **Site search** application ([The admin's text](#the-admins-text)).

## How the language is chosen

The strings follow the **page's language**: the Kentico content language of the request, through its **formatting culture** (for example `de-DE` for a German language). The browser's `Accept-Language` header is not used.

For each string, the Suite tries in order:

1. Your strings in the page's formatting culture, then its parent cultures (`de-AT`, then `de`).
2. Your strings in the formatting culture of the website channel's **primary language**, the same way. This step is skipped on an English page, so an English page never shows another language's strings.
3. The shipped English string.

The search endpoint uses the language Kentico resolves for the request URL. A route without a language prefix, such as `/api/store`, gets the channel's primary language.

Numbers in the strings, such as result counts and facet counts, are written in the page culture's format: `1,234` in `en-US`, `1.234` in `de-DE`. Values in URLs, forms and the endpoint's JSON stay culture-invariant ([Numbers and dates](#numbers-and-dates)).

## Translate the strings

1. Add a marker class to your site, for example `SiteStrings.cs`:

   ```csharp
   namespace MySite.Localization;

   public sealed class SiteStrings;
   ```

2. Add a resource file per language next to it, named after the class and the culture: `Localization/SiteStrings.de.resx`. Put in only the keys you translate, with the names from the [key table](#keys):

   ```xml
   <data name="Results.Count.One" xml:space="preserve">
     <value>{count} Ergebnis</value>
   </data>
   <data name="Results.Count.Other" xml:space="preserve">
     <value>{count} Ergebnisse</value>
   </data>
   <data name="Filters.ClearAll" xml:space="preserve">
     <value>Alle Filter entfernen</value>
   </data>
   ```

3. Register the class in `Program.cs`, before or after `AddLuceneSuiteWidgets()`:

   ```csharp
   builder.Services.AddLuceneSuiteStrings<SiteStrings>();
   ```

A visitor on a German page with 1,234 results now sees "1.234 Ergebnisse" and the link "Alle Filter entfernen"; every other text stays English until you add its key.

The resource files are found by ASP.NET Core localization. If your site calls `AddLocalization(o => o.ResourcesPath = "Resources")`, put the files under that folder, in the class's namespace path below the project's root namespace: for `MySite.Localization.SiteStrings` in project `MySite`, `Resources/Localization/SiteStrings.de.resx`. The shipped English strings are read from the package itself, so a `ResourcesPath` never hides them.

An application has one string resource: a second `AddLuceneSuiteStrings` call with another class stops startup with an `InvalidOperationException` naming both classes. Calling it twice with the same class does nothing.

### Missing keys

On the first request in a culture for which your resource has strings, the Suite logs one warning listing the keys that culture lacks, for example:

```text
Lucene Suite site strings for culture de-DE lack 3 keys, which fall back to the site default language or the shipped English: Pagination.Next, Range.To, Results.Count.One
```

Plural keys count for the categories the culture's language uses (`One` and `Other` for German). An English culture and a site without its own strings log nothing. Log text is always English.

### Placeholders and encoding

- Placeholders are names in braces: `{count}`, `{query}`, `{label}`, `{words}` and `{suggestion}`. A string names exactly the ones the [key table](#keys) lists for its key, in any order: none left out and no other. Every category of a plural key names `{count}`. The server components and the scripts apply the same rule.
- A string that leaves out a placeholder of its key or names one the key does not have is not shown: the visitor sees the shipped English string, and the Suite logs one warning per culture and key: `Lucene Suite string Results.Count for culture de-DE has a missing or unknown placeholder; the shipped English string is used.`
- Your text is HTML-encoded, so a string cannot add markup; `<b>` shows as the text `<b>`. Letters and typographic quotes such as „ “ are written as they are.
- The values are encoded too. The query in `{query}` is what the visitor typed, encoded. The suggestion in `{suggestion}` is the Did you mean link.

## Plural forms

A plural key such as `Results.Count` has one entry per CLDR plural category, added to the key: `Results.Count.Zero`, `.One`, `.Two`, `.Few`, `.Many` and `.Other`. The Suite picks the category from the count with the [Unicode CLDR plural rules](https://www.unicode.org/cldr/charts/latest/supplemental/language_plural_rules.html) of the string's language, the same rules the browser's `Intl.PluralRules` uses.

- Every set needs `.Other`. When a set lacks the category a count needs, its `.Other` string is used.
- English and German use `One` (exactly 1) and `Other`. Polish uses `One` (1), `Few` (2–4, 22–24, …), `Many` (0, 5–21, 25–31, …) and `Other`.

German example:

| Count | Category | `Results.CountFor` string | Visitor sees |
|---|---|---|---|
| 1 | One | `{count} Ergebnis für „{query}“` | 1 Ergebnis für „Hobel“ |
| 0, 5, 1234 | Other | `{count} Ergebnisse für „{query}“` | 1.234 Ergebnisse für „Hobel“ |

## Keys

The contract: these keys, their English text and their placeholders. Use the constants in `LuceneSuiteStringKeys` in code.

| Key | English | Placeholders | Shown in |
|---|---|---|---|
| `SearchBox.Label` | Search | | Search box label and button, unless a label is set |
| `SearchBox.SuggestionsLabel` | Suggestions | | Accessible name of the suggestion list |
| `Results.AriaLabel` | Search results | | Accessible name of the results section |
| `Results.Invalid` | This search could not be run. Try different words or remove some filters. | | Hits, when the URL's values were rejected |
| `Results.Unavailable` | Search is unavailable right now. Please try again later. | | Hits, when the search failed |
| `Results.EmptyPage` | No results on this page. | | Hits, on a page past the last result |
| `Results.FirstPage` | Go to the first page | | Hits, the link on that page |
| `Results.Count.One` | {count} result | `{count}` | Result count and hits without query text |
| `Results.Count.Other` | {count} results | `{count}` | Result count and hits without query text |
| `Results.CountFor.One` | {count} result for “{query}” | `{count}`, `{query}` | Result count and hits with query text |
| `Results.CountFor.Other` | {count} results for “{query}” | `{count}`, `{query}` | Result count and hits with query text |
| `DidYouMean` | Did you mean {suggestion}? | `{suggestion}` (the link; in the autocomplete, the highlighted correction) | Did you mean, and the autocomplete's Did you mean option |
| `Interpretation.Showing` | Showing {filters} for “{text}” | `{filters}` (each applied filter's label and values, as in *Brand: Hart; Price: ≤ 50*), `{text}` | [Natural-language filters](chat-features#the-notice) notice |
| `Interpretation.ShowingFilters` | Showing {filters} | `{filters}` | The notice when no words were left |
| `Interpretation.SearchWords` | Search the words instead | | The notice's link that searches the text as typed |
| `Filters.AriaLabel` | Filters | | Accessible name of the filters |
| `Filters.ClearAll` | Clear all filters | | Filters, once one is applied |
| `Filter.Clear` | Clear {label} | `{label}` | Option lists and ranges with a value |
| `Filter.Selected` | selected | | Marker of a selected option |
| `Filter.Count` | ({count}) | `{count}` | An option's count |
| `Range.From` | From | | Range filter, lower bound |
| `Range.To` | To | | Range filter, upper bound |
| `Filter.Apply` | Apply | | Range and sort buttons |
| `Filter.ApplyAriaLabel` | Apply {label} | `{label}` | Accessible name of those buttons |
| `Sort.Relevance` | Relevance | | Sort option of relevance order when the search sets no `RelevanceLabel` |
| `Pagination.AriaLabel` | Search results pages | | Accessible name of the pagination |
| `Pagination.Previous` | Previous | | Pagination |
| `Pagination.Next` | Next | | Pagination |
| `RuleOutput.AlsoSearched` | Also searched: {words} | `{words}` | Rule output, words synonyms added |
| `RuleOutput.Ignored` | Ignored: {words} | `{words}` | Rule output, words the search ignored |
| `List.Separator` | `, ` | | Between the words of `{words}` |
| `Suggestions.Available.One` | {count} suggestion available | `{count}` | Scripts: announcement of the listed suggestions |
| `Suggestions.Available.Other` | {count} suggestions available | `{count}` | Scripts: announcement of the listed suggestions |
| `Autocomplete.Suggestions` | Suggested searches | | Autocomplete: query suggestions group, unless the source sets a `label` |
| `Autocomplete.Results` | Results | | Autocomplete: type-ahead group, unless the source sets a `label` |
| `Autocomplete.DidYouMeanLabel` | Did you mean | | Autocomplete: accessible name of the Did you mean group |
| `Autocomplete.Recent` | Recent searches | | Autocomplete: recent searches group, unless the source sets a `label` |
| `Autocomplete.RecentCleared` | Recent searches cleared | | Autocomplete: announcement after the recent searches are cleared |

`Sort.Relevance` also labels the relevance option in the [search endpoint](search-endpoint)'s filter options. A `RelevanceLabel` set on the sort filter is one of [your labels](#translate-your-labels) instead. Code that calls `ISuiteSearchBinder.Describe` itself gets `Relevance` for a sort without a `RelevanceLabel`, and every label as declared, until it passes the manifest through `LuceneSuiteText.Filters` ([Translate your labels](#translate-your-labels)).

The editor-only placeholders of the filters and results widgets in Page Builder ("Filters appear here when a visitor searches.", "Search results appear here when a visitor searches.") are admin strings: they follow the editor's admin language through Kentico's localization, like the widget property labels.

## Translate your labels

The labels your searches declare are translated in the same resource files as the Suite's strings. The key of an entry is the label as written in your code or in the admin, and the value is the translation:

- the headings of `.Label(filterName, heading)`;
- the sort option texts of `SortFilterProperties.Option(…, label: …)`, and a sort option without a label, which shows its key;
- `SortFilterProperties.RelevanceLabel`;
- the labels of [searches stored in the admin](searches): filter and sort labels, the field names used when a label is empty, and the "Sort by" heading.

The Heartwood example store translates its labels next to its Suite strings, in `examples/LuceneSuite/Resources/HeartwoodSearchStrings.de.resx`:

```xml
<data name="Brand" xml:space="preserve">
  <value>Marke</value>
</data>
<data name="Best match" xml:space="preserve">
  <value>Beste Treffer</value>
</data>
<data name="Price: low to high" xml:space="preserve">
  <value>Preis: aufsteigend</value>
</data>
```

On `/de/search`, the brand filter is headed "Marke", the sort offers "Beste Treffer" and "Preis: aufsteigend", and once a brand is chosen, its clear link reads "Marke entfernen", because `{label}` in `Filter.Clear` and `Filter.ApplyAriaLabel` is the translated label. The [search endpoint](search-endpoint)'s `label` values are translated the same way, in the language described in [How the language is chosen](#how-the-language-is-chosen).

- **Fallback.** A label is looked up in the cultures of [How the language is chosen](#how-the-language-is-chosen): the page's culture and its parents, then the site's primary language unless the page is English. A label no culture has an entry for is shown as written. Without `AddLuceneSuiteStrings`, every label is shown as written.
- **No warning.** The [missing-key warning](#missing-keys) lists the Suite's keys only; a label without an entry is not logged.
- **Plain text.** A label has no placeholders. Its translation is HTML-encoded like every string.
- **Facet values are data.** The values of facet filters are shown as stored in the index, whatever entries the resource has. The options of your own filter types are shown as the type returns them.
- **Your own code.** `ISuiteSearchBinder.Describe` returns the labels as declared. Pass its manifest through `LuceneSuiteText.Filters` to get what the Suite's pages show, the relevance label included:

  ```csharp
  var filters = strings.Filters(bound, binder.Describe(bound, response));
  ```

  `strings` is the injected `LuceneSuiteText`. The example store does this in `Features/Search/FilterSearch.cs`.

## Strings in JavaScript

The suggestions box (`lucene-suite-suggest.js`) and the [autocomplete](autocomplete) (`lucene-suite-autocomplete.js`) show a few texts of their own: the count announcement, the default group names, the Did you mean option and the announcement after clearing recent searches. They are the keys marked *Scripts* or *Autocomplete* in the [key table](#keys), plus `DidYouMean`. The modules contain no English text of their own apart from the shipped fallback.

### What the search box carries

The [search box](components#search-box-and-hits) form, with and without suggestions, carries two attributes:

- `lang`: the page culture's name, such as `de-DE`. For the invariant culture, where the strings are the shipped English, it is `en`.
- `data-lucene-suite-strings`: one JSON object, HTML-attribute-encoded, holding every script key's template in the page language, found as described in [How the language is chosen](#how-the-language-is-chosen). A plural key holds an object of the CLDR categories (lower case, as `Intl.PluralRules` names them) that the language its strings came from defines, for example `{"one":"{count} Vorschlag verfügbar","other":"{count} Vorschläge verfügbar"}`.

So a site that translates the keys in its resource files gets translated scripts without any JavaScript. No other element and no endpoint carries the strings.

### Resolution order

For each key, at every render, the modules use the first source that has a fitting value:

1. The `translations` option for the form's language, then each parent language: a form in `de-CH` takes the key from `de-CH`, then from `de`. Language tags match ignoring case.
2. The form's `data-lucene-suite-strings`.
3. The shipped English.

The form's language is the `lang` of the form or its nearest ancestor, else the document's `lang`, else `en`. A value that does not fit is skipped for the next source, with one console warning per source and key: a template naming other placeholders than the key's, a plural object on a key without a count, or a function that throws or returns neither a string nor a `Node`. An attribute that is not a JSON object is ignored, with one warning. A form of your own without the attribute shows the `translations` you pass, else English.

### The translations option

`createAutocomplete(form, { translations })` and `enhanceSearchBox(form, { translations })` take translations keyed by language. Each value is one of:

- **A template**: the key's placeholders in braces, set as text. A template must name every placeholder of the key, and no other.
- **A plural object** (plural keys only): templates by CLDR category (`zero`, `one`, `two`, `few`, `many`, `other`). A count whose category is missing uses `other`.
- **A function** `(values) => string | Node`, called at every render and never cached. It receives the key's values; for a plural key also `formattedCount` (the count in the form language's number format) and `category`. A string result is set as text; a `Node` is inserted as it is.

```js
import { createAutocomplete } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-autocomplete.js";

createAutocomplete(form, {
  sources: [/* … */],
  translations: {
    de: {
      "Autocomplete.Recent": "Letzte Suchen",
      "Suggestions.Available": { one: "{count} Vorschlag verfügbar", other: "{count} Vorschläge verfügbar" },
    },
    "de-CH": { "Autocomplete.Recent": "Letzte Suchanfragen" },
    fr: { "DidYouMean": ({ suggestion }) => `Vouliez-vous dire « ${suggestion} » ?` },
  },
});
```

Counts are written with `Intl.NumberFormat` and pick their category with `Intl.PluralRules`, both for the form's language: 1,234 options on a `de-DE` form announce "1.234 Vorschläge verfügbar". Templates and values are never parsed as HTML. In the Did you mean option, `{suggestion}` is the highlighted correction (a `mark`), so a template places it; a function receives it as text.

**With i18next.** Pass functions that ask your library at render time, so a language change in your app shows at the next render:

```js
import i18next from "i18next";

const translations = {
  [i18next.language]: {
    "Autocomplete.Recent": () => i18next.t("search.recent"),
    "Suggestions.Available": ({ count }) => i18next.t("search.suggestions", { count }),
  },
};
```

**Headless, without the search box.** A form of your own has no `data-lucene-suite-strings`; give it a `lang` (or rely on the page's) and pass every key you translate:

```html
<form role="search" lang="de" action="/suche">…</form>
```

```js
createAutocomplete(form, { sources, translations: { de: { "Autocomplete.Suggestions": "Vorschläge", "Autocomplete.Results": "Treffer" } } });
```

**Editor completion.** The type `Translations` lists the keys, each key's allowed values, and the values a function receives. Set up the types once as in [JavaScript search › Use the types](javascript#use-the-types-in-typescript-or-checked-javascript). Then annotate the object to get completion of the keys and an error for a misspelled key or a plural object on a key without a count. In JavaScript:

```js
// @ts-check
/** @type {import("/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-autocomplete.js").Translations} */
const translations = { de: { "Autocomplete.Recent": "Letzte Suchen" } };
```

In TypeScript, import the type instead:

```ts
import type { Translations } from "/_content/XperienceCommunity.Lucene.Suite.Widgets/lucene-suite-autocomplete.js";

const translations: Translations = { de: { "Autocomplete.Recent": "Letzte Suchen" } };
```

## Numbers and dates

The shipped range filter uses `type="number"` inputs (`step="any"`, `inputmode="decimal"`) and `type="date"` inputs. The browser shows and accepts their values in the visitor's format (a `de-DE` visitor types `10,5`) and submits them invariant (`10.5`, dates as `2026-06-30`). The form's `value`, `min` and `max` are written invariant for the same reason.

URLs, the endpoint's parameters and its JSON stay culture-invariant: a decimal point, no group separators, ISO dates. The server never parses localized number text, because it is ambiguous: `1.000` is one thousand in `de-DE` and one in `en-US`, and a URL shared between visitors must mean the same search for both. A bound such as `10,50` or `1.000,5` makes the search invalid: the page shows `Results.Invalid` and the endpoint answers `400`.

A site template that replaces the range inputs with text inputs must submit invariant values itself: convert the visitor's text before submitting, or keep `type="number"` and `type="date"`.

## Right-to-left

`lucene-suite-suggest.css` uses logical properties only (`inset-inline`, `inset-block-start`; the box paddings and margins are symmetric), so the suggestion list follows the page direction. Set `dir="rtl"` on the page or the form for a right-to-left language; the markup needs no change.

## Replace the localizer

To keep the strings somewhere else, such as a database, register your own `IStringLocalizer<LuceneSuiteStrings>` instead of calling `AddLuceneSuiteStrings`:

```csharp
builder.Services.AddSingleton<IStringLocalizer<LuceneSuiteStrings>, DatabaseSuiteStrings>();
```

- The Suite asks your localizer for each key with `CultureInfo.CurrentUICulture` set to the culture it wants: the page's culture, then the site default culture.
- Return `ResourceNotFound = true` for a key you don't have; the Suite then tries the next culture and finally the shipped English.
- Plural keys are asked with their category (`Results.Count.Few`), then with `.Other`.
- The missing-key warning applies to `AddLuceneSuiteStrings` resources only.
- Your localizer is also asked for [your labels](#translate-your-labels), with the label as written as the key. Return `ResourceNotFound = true` to show it as written.

## Strings in your own views

A copy of a shipped view, or your own component, gets the same strings through `LuceneSuiteText`:

```cshtml
@using XperienceCommunity.Lucene.Suite.Widgets.Localization
@inject LuceneSuiteText Strings

<p>@Strings.Count(LuceneSuiteStringKeys.ResultsCount, Model.TotalHits)</p>
<a href="@Model.LinkWithoutFilters()">@Strings.Text(LuceneSuiteStringKeys.FiltersClearAll)</a>
```

`Text(key, ("label", value), …)` fills named placeholders; `Count(key, count, …)` picks the plural category; `List(words)` joins words with `List.Separator`. Both return encoded HTML.

## The admin's text

The text the server sends to the **Site search** application follows the editor's **admin UI language**, not the page's language: application and page names, navigation, listing columns, actions, confirmation dialogs, callouts, form labels, explanations and options, validation messages and the messages after a save. Each is a resource string with a `lucenesuite.admin.*` key, registered in English with Kentico's `RegisterLocalizationResource` for `LocalizationTarget.Server`. The package ships English only; an admin UI language without the Suite's strings shows them in English, key by key.

The failure reasons of the stored-value checks (rules, synonyms, stopwords, index settings and searches) have the keys `lucenesuite.admin.validation.<code>`. Developers get the same reasons in English through `RuleError.Message`, and for rules saved from code through `SuiteRuleError.Message` ([Rules in code › Errors](rules-in-code#errors)).

To show the admin in German:

1. Add a marker class to your web project, for example `Localization/AdminStrings.cs`, and register a German resource file for it:

   ```csharp
   using CMS.Localization;

   using MySite.Localization;

   [assembly: RegisterLocalizationResource(typeof(AdminStrings), LocalizationTarget.Server, "de-DE")]

   namespace MySite.Localization;

   public sealed class AdminStrings;
   ```

   Use the culture code of the admin UI language, as Kentico lists it under [Culture codes](https://docs.kentico.com/documentation/developers-and-admins/customization/admin-ui-localization#culture-codes). The web project is discoverable automatically; a class library needs to be [discoverable](https://docs.kentico.com/documentation/developers-and-admins/customization/integrate-custom-code#enable-class-discovery), or Kentico ignores its registration.

2. Add `Localization/AdminStrings.de-DE.resx` next to the class with the keys you translate. Copy the keys and the English text from the package's `Resources/LuceneSuiteAdminResources.resx` ([source](https://github.com/jkerb135/xperience-community-lucene-suite/blob/main/src/XperienceCommunity.Lucene.Suite.Admin/Resources/LuceneSuiteAdminResources.resx)):

   ```xml
   <data name="lucenesuite.admin.application.name" xml:space="preserve">
     <value>Websuche</value>
   </data>
   <data name="lucenesuite.admin.rules.items.toomany" xml:space="preserve">
     <value>Es können höchstens {0} Elemente angezeigt werden.</value>
   </data>
   ```

An editor whose admin UI language is German now sees **Websuche** as the application's name in the menu and on its tile, and the item limit in German; every key you leave out stays English.

- A string with values names them `{0}`, `{1}` and so on, like the English string of its key. A translation that names a value the key does not have is not shown: Kentico formats the English string instead and logs a `LocalizedStringFormatFailed` warning.
- Saving does not depend on the admin UI language: numbers, dates and the choices of option fields are stored in the same form in every language.
- Some text stays English in every admin UI language: entries in the event log, messages of exceptions for developers and the names of the stopword presets.

### The screens' own text

The application's React screens (Search reports, Query tester, the rule listing, and the rule, synonym, stopword, search and index settings editors) read their text from a second resource with `lucenesuite.client.*` keys, registered in English for `LocalizationTarget.Client`. Kentico sends these strings to the browser in the editor's admin UI language and, key by key, in English where a translation is missing. This covers labels, buttons, explanations, empty states, dialogs, notifications, and the names and announcements screen readers use.

To show these screens in German, register a second resource file for the client next to the server one:

1. Add a marker class, for example `Localization/AdminClientStrings.cs`:

   ```csharp
   using CMS.Localization;

   using MySite.Localization;

   [assembly: RegisterLocalizationResource(typeof(AdminClientStrings), LocalizationTarget.Client, "de-DE")]

   namespace MySite.Localization;

   public sealed class AdminClientStrings;
   ```

2. Add `Localization/AdminClientStrings.de-DE.resx` with the keys you translate. Copy the keys and the English text from the package's `Resources/LuceneSuiteAdminClientResources.resx` ([source](https://github.com/jkerb135/xperience-community-lucene-suite/blob/main/src/XperienceCommunity.Lucene.Suite.Admin/Resources/LuceneSuiteAdminClientResources.resx)):

   ```xml
   <data name="lucenesuite.client.reports.title" xml:space="preserve">
     <value>Suchberichte</value>
   </data>
   <data name="lucenesuite.client.querytester.status.results_one" xml:space="preserve">
     <value>{{results}} Ergebnis</value>
   </data>
   <data name="lucenesuite.client.querytester.status.results_other" xml:space="preserve">
     <value>{{results}} Ergebnisse</value>
   </data>
   <data name="lucenesuite.client.queries.empty.didyoumeanoff" xml:space="preserve">
     <value>„Meinten Sie“ ist für diesen Index aus. Schalten Sie es unter &lt;settings&gt;Indexeinstellungen&lt;/settings&gt; ein.</value>
   </data>
   ```

An editor whose admin UI language is German now sees **Suchberichte** as the Search reports heading and "1 Ergebnis" or "36 Ergebnisse" after a Query tester search; every key you leave out stays English.

The client strings follow the rules of [i18next](https://www.i18next.com/), the library Kentico's admin uses, not the `{0}` rules of the server strings:

- A value is named in double braces, such as `{{results}}`, like the English string of its key. Values are inserted as typed: a search text with `&` or `<` shows as typed, so write no HTML entities for them.
- A counted text has one key per plural category of the language, added to the key: `_one` and `_other` in English and German, and `_zero`, `_two`, `_few` or `_many` where the language's [CLDR plural rules](https://www.unicode.org/cldr/charts/latest/supplemental/language_plural_rules.html) have them. Translate every category the language has.
- A tag such as `<settings>…</settings>` marks the words that become a link or a styled part, and a tag such as `<suggestion/>` marks where the screen inserts a part of its own. Keep each tag of the English string, with the same name, around your translated words; in a `.resx` file write `<` as `&lt;` and `>` as `&gt;`.

Numbers, percentages, scores, durations and dates on these screens use the formatting culture of the editor's admin UI language (for German `1.240`, `12,3 %` and `1. Okt. 2030`), whatever language their text is in. Report days are UTC days in every language.

Some text on these screens stays as it is in every language: what the index and its documents hold (search texts, titles, field names, facet values), the unit abbreviations `ms`, `s` and `%`, the percentile names `p95` and `p99`, the `#` of the position column, the .NET type names a developer filter offers (`Int32`, `Int64`, `Single`, `Double`). Messages the server returns, such as why a save or a search failed, come from the server strings above.

## Indexes with several languages

A Kentico Lucene index can hold several languages (its **Indexed Languages** in the Lucene index settings). On such an index, a page's search shows the documents of the page's language only. An endpoint's search shows the language its `lang` tag names, or Kentico's preferred language of the request without one, and every language for a tag the index does not hold (see [Where the language comes from](#where-the-language-comes-from)). An index with one language is searched across its documents as before, and its output does not change.

### What the language limits

- **Hits and the total.** Documents in other languages are not found and not counted.
- **Pins.** A pinned item shows its version in the language. An item without a version in the language is not pinned. This holds whatever the pin's **Pinned items must match the applied filters** option says.
- **Facet counts.** Each count counts documents in the language only.
- **The Did you mean result check.** A correction is offered only when it finds more documents in the language than the visitor's text.
- **Query suggestions and Did you mean's popular searches.** Only searches visitors made in the language are offered, counted in that language. Searches recorded without a language, such as those recorded before the Suite stored it, are not offered in any language ([Query suggestions › On an index with several languages](suggestions#on-an-index-with-several-languages)).

In the admin, **Search reports** read one language at a time with their **Language** choice ([Search reports › Language](search-reports#language)), and the query tester (its **Search settings** → **Language**) and the **Preview** of a stored search search in the language you choose, as a page in it does ([Rules and synonyms › Test in one language](rules-and-synonyms#test-in-one-language), [Searches › Sample and Preview](searches#sample-and-preview)).

### Where the language comes from

- **Pages**: declared searches, [searches stored in the admin](widgets#searches-stored-in-the-admin) and the Page Builder widgets. They use Kentico's preferred language of the request, that is the page's language. A `lang` parameter in the page URL is ignored.
- **Search endpoints** (`MapLuceneSuiteSearch`, type-ahead endpoints included) **and the suggest endpoint** (`MapLuceneSuiteSuggestions`, its Did you mean route included; [Browser endpoints › Language of the suggestions](endpoints#language-of-the-suggestions)). They read the `lang` parameter: a BCP 47 tag such as `de-DE`. The shipped JavaScript sends it ([JavaScript search › The page's language](javascript#the-pages-language)). The endpoint maps the tag to one of the index's languages, ignoring case:
  1. The language whose formatting culture equals the tag.
  2. Otherwise, the language whose formatting culture has the tag's language subtag: `de-CH` finds a language with the culture `de-DE`.
  3. When several languages share that subtag (`en-US` and `en-GB`, for the tag `en-AU`), Kentico's preferred language of the request, when it is one of them.

  A tag that finds no language searches every language, as a page in a language the index does not list does, with the same warning. The endpoint answers `400` naming `lang` when the tag finds several languages without the preferred language among them, is given more than once, is empty or longer than 35 characters, or holds characters other than letters, digits and hyphens. Without `lang`, the endpoint uses Kentico's preferred language of the request; on a route without a language prefix, such as `/api/store`, that is the channel's primary language.
- **Your own code**: set `SuiteSearchRequest.LanguageName` to a Kentico language code name, such as `de`. Null, the default, searches every language. A blank value throws `ArgumentException`. A language the index does not hold finds nothing. A `SuiteSearchService` subclass may change it in `OnSearching`. For suggestions, pass the code name as `languageName` to `ISuiteSuggestions.SuggestAsync` or `DidYouMeanAsync` ([Suggestions and Did you mean UI › Your own endpoint](suggestions-ui#your-own-endpoint)).

When Kentico's preferred language, or an endpoint's `lang` tag, is not one of the index's languages, pages and endpoints search every language. The Suite then logs a warning naming the index and the language, once per index and language until the application restarts. A Kentico content language is always warned. `lang` tags, and preferred language values from the URL that are no Kentico content language, are warned for up to 256 of them, so values visitors send never silence the site's own languages.

The language is a relevance choice, not an access restriction: any visitor can widen an endpoint search to every language by sending a `lang` tag the index does not hold, such as `lang=xx`. To keep content from visitors, restrict the search with an `AccessFilter` ([Custom search code › Filters, access filter and sort](custom-search-code#filters-access-filter-and-sort)), with `ShowOnly` on a code search ([Search endpoint › Show only](search-endpoint#show-only)), or with **Show only** on a search stored in the admin ([Searches › Show only](searches#show-only)). These apply to every language.

### Pages without a translation

The index setting **Use language fallbacks** (**Lucene Search** → the index; selected by default) decides what a rebuild does with a page that has no version in one of the **Indexed Languages**. Selected, the rebuild also indexes the page's version in the fallback language, as a document of that fallback language. Cleared, the index holds only versions in its own languages.

- **An index that lists every language of the site:** leave it selected. The fallback version is in the index anyway, and is stored once.
- **An index of only some languages,** such as one per language: clear it, select **Save**, then select **Rebuild** in the index's row. Left selected, an untranslated page is found in its fallback language, because an index with one language is searched across all its documents.

An index created in code sets `LuceneIndexModel.UseLanguageFallbacks`.

### Turn the scope off

Set `ScopeToLanguage` to `false` (default `true`) in `AddLuceneSuiteWidgets`:

```csharp
builder.Services.AddLuceneSuiteWidgets(options => options.ScopeToLanguage = false);
```

Pages and endpoints then search every language and ignore `lang`, and the suggest endpoint suggests from every search. A `SuiteSearchRequest.LanguageName` or `languageName` your own code sets still applies.

### What stays per index

The language limits which documents a search shows. These work per index, across all its languages:

- **The analyzer.** One analyzer, with one language's stemming and stopwords, reads every language of the index.
- **The terms Did you mean and typo tolerance correct from.** A correction can be a word from another language of the index; only the result check counts documents in the language.
- **The suggestion blocklist.** A blocked text is not offered in any language.
- **Rules, synonyms and stopwords.** They apply in every language of the index.

Use an index per language instead when the languages need different analyzers, or when corrections from index terms must stay inside one language.

## Set per language

Strings are not the only per-language settings. For a site in another language, also check:

- **Query scrubbing.** Stored queries replace e-mail addresses with `{email}` and digit runs with `{number}`: 7 or more digits after `+`, 10 or more digits, or 7 or more digits separated by punctuation. Phone and ID formats shorter than that, common in some countries, stay in the text. See [Activities](activities).
- **Stopword sets.** Create one that starts from the language's preset. See [Rules and synonyms › Managing stopword sets](rules-and-synonyms#managing-stopword-sets).
- **The index analyzer.** Did you mean and typo tolerance compare words through the index's analyzer, so an index of German content needs a German analyzer. See [Rules and synonyms › Typo tolerance](rules-and-synonyms#typo-tolerance).

## Heartwood in German

The [example store](example-store) has a German version at the `/de/` prefix that uses this page end to end: a partial resource file, translated labels, the autocomplete's `translations` option and searches limited to the page's language. The German wording is a demo translation, written to show the feature and not reviewed by a native speaker.

### Pages and fallback

The content language `de` has the formatting culture `de-DE` and falls back to English. German pages exist for:

- Search (`/de/search`) and Find an article (`/de/find-an-article`);
- the Journal (`/de/journal`) and two articles (`/de/journal/your-first-bowl`, `/de/journal/sharpening-a-bowl-gouge`);
- Turning Blanks (`/de/shop/turning-blanks`) and its four products.

Every other `/de/` URL, `/de/shop` included, shows the English page through the fallback, still in the `de-DE` culture: English content with German Suite strings, store strings, prices and dates. In the store's code:

- `Views/Shared/_Layout.cshtml` writes the page culture into `<html lang>` (`de-DE`), which the header autocomplete reads its language from.
- `Features/Pages/PageLanguage.cs` returns the prefix (`/de`) for the layout's links, so the wordmark, Shop, Journal and the header search stay on German URLs. Quick order and the wishlist are routes without a prefix.
- `HeartwoodFormat.cs` writes prices in US dollars with the culture's number style, "$1,234" in `en-US` and "1.234 $" in `de-DE`, and dates as "December 14, 2026" and "14. Dezember 2026". Prices are never converted. The store endpoint's product cards use the culture of each hit's language ([Example store scenarios › Product projector](example-store-scenarios#product-projector)).

### The strings

`Program.cs` registers the store's resource:

```csharp
builder.Services.AddLuceneSuiteStrings<HeartwoodSearchStrings>();
```

`HeartwoodSearchStrings` is the marker class in `Resources/HeartwoodSearchStrings.cs`. `Resources/HeartwoodSearchStrings.de.resx` next to it holds the Suite's keys and, under the label as written, the store's own filter headings and sort labels ([Translate your labels](#translate-your-labels)):

```xml
<data name="Results.CountFor.One" xml:space="preserve">
  <value>{count} Ergebnis für „{query}“</value>
</data>
<data name="Results.CountFor.Other" xml:space="preserve">
  <value>{count} Ergebnisse für „{query}“</value>
</data>
<data name="DidYouMean" xml:space="preserve">
  <value>Meinten Sie {suggestion}?</value>
</data>
<data name="Section" xml:space="preserve">
  <value>Bereich</value>
</data>
```

The header search is the store's own form, without `data-lucene-suite-strings`, so `wwwroot/js/heartwood-search.js` passes its German wording of the script keys to `createAutocomplete` as `translations: TRANSLATIONS` ([Resolution order](#resolution-order)):

```js
export const TRANSLATIONS = {
  de: {
    "Suggestions.Available": { one: "{count} Vorschlag verfügbar", other: "{count} Vorschläge verfügbar" },
    "Autocomplete.Suggestions": "Suchvorschläge",
    "Autocomplete.Results": "Ergebnisse",
    "Autocomplete.DidYouMeanLabel": "Meinten Sie",
    "Autocomplete.Recent": "Letzte Suchen",
    "Autocomplete.RecentCleared": "Letzte Suchen gelöscht",
    "DidYouMean": "Meinten Sie {suggestion}?",
  },
};
```

The header's group names (Suchanfragen, Seiten, Shop, Verlauf löschen) are the store's own words, not Suite keys: the same file picks them from its `LABELS` by the form's `lang` and passes them to the sources as `label` and `clearLabel`.

The Suite's pages limit their searches to the page's language on their own. The store's category pages, journal and filter search run their bound searches in `Features/Search/FilterSearch.cs`, which sets `SuiteSearchRequest.LanguageName` from `IPreferredLanguageRetriever` and translates the panel through `LuceneSuiteText.Filters` ([Example store scenarios › Registered filters](example-store-scenarios#registered-filters)).

### The store's own text

The filter pages are Heartwood's own markup, so they write the Suite's strings themselves. `Views/_ViewImports.cshtml` injects the Suite's text service and the store's localizer into every view:

```cshtml
@inject LuceneSuiteText Strings
@inject IStringLocalizer<HeartwoodSearchStrings> StoreStrings
```

`Views/Shared/_FilterResults.cshtml` takes the count, the clear links and the landmark labels from the Suite's keys, so `/de/journal` reads "2 Ergebnisse" and a chosen price's clear link reads "Preis entfernen":

```cshtml
<p class="hw-results__status">@Strings.Count(LuceneSuiteStringKeys.ResultsCount, Model.TotalHits)</p>
```

The disclosure summary, "Filters (1 selected)" in English and "Filter (1 ausgewählt)" in German, is `Filters.AriaLabel` and `Filter.Selected`. It is one partial, `Views/Shared/_FilterSummary.cshtml`, that the filter pages and every search page render: the filter pages and the MVC, tag helpers and htmx pages with the number of applied filter values, the JavaScript and sections pages with 0, which their scripts rewrite from the summary's `data-label` and `data-selected` attributes as filters change, and the widgets page's sidebar section with 0. The count leaves out the sort, chosen or the journal's default, which has its own clear link; `FilterPanelView.SelectedCount` in `Features/Search/FilterPanel.cs` skips every filter of the Suite's sort type, and `selectedCount` in `wwwroot/js/heartwood-search-page.js` does the same in the browser. The filter pages pass the count like this:

```cshtml
<partial name="_FilterSummary" model="Model.Panel.Selected" />
```

Text that is the store's own, not a Suite string, comes from the same resource through `IStringLocalizer<HeartwoodSearchStrings>`. Its key is the English text, as for [your labels](#translate-your-labels): a culture without an entry shows the key as written. Placeholders are positional (`{0}`), as `IStringLocalizer` formats them. This covers the filter choices, the empty-filter line ("Nothing matches these filters."), the search heading and the interface switcher, the stock text of product cards, the labels of product and article pages, the wishlist button, the home page's shop index, and the header and footer of `Views/Shared/_Layout.cshtml`:

- the skip link ("Zum Inhalt springen"), the header search's label ("Shop und Journal durchsuchen") and placeholder ("Röhren, Futter, Schalenrohlinge"), and the menu's accessible name ("Hauptnavigation");
- the menu links: "Schnellbestellung" and "Merkliste". The layout writes the wishlist's label into the link's `data-label`, and `wwwroot/js/heartwood-wishlist.js` adds the count, "Merkliste (2)". "Shop" and "Journal" have no German entry and show as written;
- the footer's two sentences. The photo credit's key, `Photos from {0}; brands and products are invented.`, takes the Unsplash link as `{0}`: the layout encodes the translated sentence and inserts only that fixed link as markup.

The header's **Search** button is the Suite's `SearchBox.Label` ("Suche"), and the wordmark "Heartwood Supply" is the same in every language. `HeartwoodSearches.Presets` in `Features/Search/Setup/HeartwoodSearches.cs` builds the choices per request, with prices from `HeartwoodFormat.FormatPrice` in the page culture:

```csharp
string Price(decimal price) => HeartwoodFormat.FormatPrice(price, CultureInfo.CurrentCulture);
return new Dictionary<string, IReadOnlyList<(string Label, string Value)>>(StringComparer.OrdinalIgnoreCase)
{
    ["price"] =
    [
        (localizer["Under {0}", Price(50)].Value, "..50"),
        // …
    ],
    ["in-stock"] = [(localizer["In stock only"].Value, "true")],
    // …
};
```

```xml
<data name="Under {0}" xml:space="preserve">
  <value>Unter {0}</value>
</data>
<data name="In stock only" xml:space="preserve">
  <value>Nur vorrätig</value>
</data>
```

Only the label is translated. "Unter 50 $" on `/de/shop/turning-blanks` links to `price=..50`, the same value as "Under $50" on `/shop/turning-blanks`. "$50 – $150" has no German entry: its key `{0} – {1}` reads the same in German once the prices are in German format ("50 $ – 150 $").

The shop index on the home page counts each category's products with two keys, `{0} item` and `{0} items`, the first for exactly 1: English and German have no other plural forms.

### What the German pages show

- `/de/search?q=Rohling`: "3 Ergebnisse für „Rohling“", prices "42 $" and "34 $", the filters Bereich, Preis, Marke and Jahr, and the sort Sortierung with "Beste Treffer", "Preis: aufsteigend" and "Preis: absteigend".
- `/de/search?q=Rohlimg`: "Meinten Sie rohling?", linking to the search for `rohling`.
- `/de/find-an-article?q=Schale`: "1 Ergebnis für „Schale“".
- `/de/journal`: "2 Ergebnisse", the two German articles only, dated in German ("20. November 2026"), and the choices "Sommer 2026" and "Herbst 2026" under Veröffentlicht.
- `/de/shop/turning-blanks`: "4 Ergebnisse" and the choices "Unter 50 $", "50 $ – 150 $", "150 $ – 300 $", "Ab 300 $" and "Nur vorrätig". With a choice applied, the summary reads "Filter (1 ausgewählt)" and the panel offers "Alle Filter entfernen".
- `/de`: the shop index headed "Shop-Übersicht", each category with its product count, "4 Artikel" for Turning Blanks.
- The header autocomplete on `/de/shop`: typing announces, for example, "2 Vorschläge verfügbar", and its type-ahead requests carry `lang=de-DE`.

### The key left out

The resource has every Suite key except `Results.FirstPage`, left out on purpose. `/de/search?q=Rohling&page=9` shows "Keine Ergebnisse auf dieser Seite." with the shipped English link "Go to the first page". On the first request in `de-DE`, the Suite logs one warning ([Missing keys](#missing-keys)):

```text
Lucene Suite site strings for culture de-DE lack 1 keys, which fall back to the site default language or the shipped English: Results.FirstPage
```

### What stays English or shared

- **Suggestions and Did you mean.** They work per index, not per language: the suggestions column can offer English popular searches on a German page, and a correction can be a word from the English content ([What stays per index](#what-stays-per-index)).
- **The other search interfaces.** MVC, tag helpers, htmx, JavaScript and Sections, like quick order and the wishlist page, are routes without a `/de/` URL and show English pages. On `/de/search` the switcher translates its label and descriptions, keeps the interface names, and links to those pages.
- **Data.** Facet values such as brand, project and section names ("Product", "Journal"), category tag titles, and the names of products and categories without a German variant come from the content, not from strings. They show as they are stored, in English.
- **Number inputs.** The price range's number inputs show and accept numbers in the browser's locale, not the page's: in a German browser a visitor types `10,50`, in an English browser `10.50`, on the same German page ([Numbers and dates](#numbers-and-dates)).
