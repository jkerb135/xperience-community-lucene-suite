---
title: Configuration
parent: Developers
nav_order: 20
---

# Configuration

Every setting of the Suite, with its default, allowed range and effect.

```json
{
  "LuceneSuite": {
    "SearchFields": {
      "SiteSearch": { "Title": 3, "Body": 1 }
    },
    "FacetValuesPerDimension": 10,
    "Rules": { "MaxBoostFactor": 10, "CacheMinutes": 60 },
    "Synonyms": { "Weight": 0.8, "MaxExpansions": 20, "CacheMinutes": 60 },
    "Stopwords": { "CacheMinutes": 60 },
    "Typos": { "Enabled": false, "MinWordLength": 4, "TwoEditMinLength": 8, "Weight": 0.5, "MaxCandidatesPerWord": 50 },
    "IndexSettings": { "CacheMinutes": 60 },
    "Suggestions": { "WindowDays": 90, "MinSearches": 5 },
    "Analytics": {
      "Enabled": true,
      "Retention": { "RawRetention": "2.00:00:00", "DailyRetention": "762.00:00:00" },
      "Job": { "RollupInterval": "00:15:00" }
    }
  }
}
```

## How settings are read

- **Core settings** (`SuiteSearchOptions`) are bound from the `LuceneSuite` configuration section (`appsettings.json`, environment variables, any configuration provider), then the `AddLuceneSuite(options => …)` delegate runs. The delegate wins.
- **Validated on start.** An invalid value stops the application with every failure listed, each naming its key, for example:

  ```
  LuceneSuite:Rules:MaxBoostFactor must be greater than 1 and at most 1000 (was 1).
  LuceneSuite:Analytics:Retention:RawRetention must be at least 1 day + 3 × Attribution:AttributionWindow + FlushInterval + 5 min + Job:RollupInterval + 1 h = 1.04:20:02, so every day stays rollable for at least one run (was 1.00:00:00).
  ```

- **Time spans** use the .NET format: `"00:00:30"` (30 s), `"2.00:00:00"` (2 days).
- **Per-index defaults.** Eleven tuning settings can also be saved per index in the database (module class `LuceneSuite.IndexSettings`, one row per index). For each setting, a valid saved value wins; otherwise the appsettings value below is used. See [Per-index settings](#per-index-settings).
- **Widgets settings** (`SuiteWidgetsOptions`) are **not** read from configuration. Set them in the `AddLuceneSuiteWidgets(options => …)` delegate. They are validated on start too.

## Search

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:SearchFields:{index}:{field}` | none | float boost | Fields the query text is matched against, per index, with their boosts. Index names are case-insensitive. Needed for any search with query text through the default `ISearchQueryFactory`, unless the index has saved field weights; see [Getting started](getting-started#search-fields-are-required) and [Per-index settings](#per-index-settings). |
| `LuceneSuite:FacetValuesPerDimension` | 10 | not validated; use ≥ 1 | Most values returned per facet dimension; per-index default |

In code:

```csharp
builder.Services.AddLuceneSuite(options =>
{
    options.SearchFields["SiteSearch"] = new() { ["Title"] = 3f, ["Body"] = 1f };
    options.FacetValuesPerDimension = 20;
});
```

## Per-index settings

These appsettings keys are the defaults of every index. An index's saved Index settings row overrides each of them separately; a setting left empty (NULL) in the row uses the appsettings value.

Marketers edit the row in the admin: **Site search → Indexes → (index) → Index settings**. Saving needs the **Manage index settings** permission; users with View see the page read-only. Every field may be left empty, which means "use the appsettings default"; the explanation under each field names the current default. Clearing the field weights list stores NULL, so the index searches the `SearchFields` entry again. The editor offers only fields the index actually holds (read from the index files) and refuses a field the index does not have; while the index is empty, rebuilding or unreadable, a changed field list is refused until it is rebuilt, but the other settings, and an unchanged field list, still save. Two editors saving the same index refuse the later save with a message instead of overwriting.

**Trying field weights before saving.** "Try in query tester" opens the index's query tester in Compare mode with the unsaved field weights: the Tuned column searches as if they were saved ("Draft field weights" switch), the Baseline column uses the saved settings. Nothing is written, the settings cache is not touched, and other searches are unaffected. The draft changes only the field weights; every other setting is the saved one. The server checks the draft with the same rules as a save, including the index's fields. Draft comparison needs the default `ISearchQueryFactory`: when the host registers its own, the switch is disabled. "Try in query tester" hands over the field weights only: unsaved typo tolerance values in the editor are not previewed, and Tuned starts with the saved typo tolerance state.

**Previewing typo tolerance.** The query tester's "Typo tolerance" switch starts at the index's saved state. Turning it on runs the tester's searches with typo tolerance on, using the saved (or default) lengths and weight, even when the index has it off; a hint then says it is a preview and links to Index settings. Turning it off searches without corrections. Nothing is saved and live searches are unaffected. The "Corrections" section lists each correction as "typed → corrected". In Compare mode each column has its own switch: Baseline starts off, Tuned at the saved state.

| Appsettings default | Saved column | Saved range |
|---|---|---|
| `LuceneSuite:SearchFields:{index}` | `FieldWeights` (JSON object, field → weight, in priority order) | 1 – 50 fields; names non-blank, at most 200 characters, unique ignoring case; weights > 0 and ≤ 100 |
| `LuceneSuite:Synonyms:Weight` | `SynonymWeight` | > 0 and ≤ 1 |
| `LuceneSuite:Synonyms:MaxExpansions` | `SynonymMaxExpansions` | 1 – 50 |
| `LuceneSuite:Rules:MaxBoostFactor` | `RuleMaxBoostFactor` | > 1 and ≤ 1 000 |
| `LuceneSuite:FacetValuesPerDimension` | `FacetValuesPerDimension` | 1 – 100 |
| `LuceneSuite:Suggestions:MaxResults` | `SuggestionMaxResults` | 1 – 20 |
| `LuceneSuite:Suggestions:MinInputLength` | `SuggestionMinInputLength` | 1 – 20 |
| `LuceneSuite:Suggestions:DidYouMeanBelow` | `SuggestionDidYouMeanBelow` | 0 – 1 000 |
| `LuceneSuite:Typos:Enabled` | `TypoEnabled` | true / false |
| `LuceneSuite:Typos:MinWordLength` | `TypoMinWordLength` | 3 – 20 |
| `LuceneSuite:Typos:TwoEditMinLength` | `TypoTwoEditMinLength` | at least the effective minimum word length, at most 30 |
| `LuceneSuite:Typos:Weight` | `TypoWeight` | > 0 and ≤ 1 |

- **Saved field weights replace the appsettings list** for that index; they are not merged. A field that is only in `LuceneSuite:SearchFields` is not searched while the index has saved field weights. An index with saved field weights needs no `SearchFields` entry. The first field is the item title in the rule editor and the first result column in the query tester.
- **Invalid saved values fall back one at a time.** A value outside its range, or field weights that cannot be read, uses the appsettings value for that setting only; a warning naming the index and the setting (never the value) is logged at most once a minute per index.
- **The typo pair is checked together.** `TypoTwoEditMinLength` must be at least the minimum word length in force. When the saved pair conflicts, the saved two-edit length falls back first, then the saved minimum if it still conflicts with the default two-edit length.
- **Typo tolerance in the editor.** The "Typo tolerance" section has four fields: **Typo tolerance** (Site default, On or Off; the site default option names the appsettings value, for example "Site default (Off)", and stores NULL), **Minimum word length**, **Two-edit minimum length** and **Correction weight** (empty uses the appsettings value named under the field). The editor refuses a pair the settings would discard when read: the two-edit minimum length must be at least the minimum word length, and an empty field counts as its appsettings value. For example, a minimum word length of 10 with an empty two-edit field (default 8) is refused under Minimum word length; set a two-edit minimum length of 10 or more with it.
- **Did you mean below in the editor.** The field is in the **Suggestions** category, after **Suggestion min input length**. It takes 0 to 1 000; 0 turns Did you mean off for the index, and the explanation under the field names the appsettings value used when it is empty. Step-by-step instructions for marketers are in [Query suggestions › Setting when suggestions appear](suggestions#setting-when-suggestions-appear).
- **Fail-open.** When the settings cannot be read (for example, a database error), searches, suggestions and insights use the appsettings values, and a warning is logged at most once a minute.
- **Custom query factory.** The field weights are applied by the default `ISearchQueryFactory`. A host that registers its own factory before `AddLuceneSuite` keeps it, and that factory decides which fields are searched; the other settings still apply.
- Every create, update and delete of a settings row writes an event-log entry (source `LuceneSuite`, codes `INDEX_SETTINGS_CREATE` / `_UPDATE` / `_DELETE`) naming the index and each saved value.

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:IndexSettings:CacheMinutes` | 60 | 0 – 1 440 | How long the effective settings of an index are cached. Any settings change clears the cache at once on every web-farm node; 0 disables caching. |

## Rules

How rules behave is described in [Rules and synonyms](rules-and-synonyms).

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Rules:MaxBoostFactor` | 10 | > 1 and ≤ 1 000 | Score multiplier of a +100 boost. A strength *s* multiplies by MaxBoostFactor^(*s*/100), so +50 multiplies by about 3.16 and −100 divides by 10. |
| `LuceneSuite:Rules:CacheMinutes` | 60 | 0 – 1 440 | How long the rules of an index are cached. Any rule change clears the cache at once on every web-farm node (cache dependency `lucenesuite.rule|all`); 0 disables caching. |

## Synonyms

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Synonyms:Weight` | 0.8 | > 0 and ≤ 1 | Score weight of a synonym variant relative to the original text. A preference, not a guarantee. |
| `LuceneSuite:Synonyms:MaxExpansions` | 20 | 1 – 50 | Most query variants built from synonyms per search |
| `LuceneSuite:Synonyms:CacheMinutes` | 60 | 0 – 1 440 | How long the synonyms of an index are cached. Any synonym change clears the cache at once on every web-farm node (cache dependency `lucenesuite.synonym|all`); 0 disables caching. |

## Stopwords

How stopwords are applied is described in [Rules and synonyms](rules-and-synonyms#stopwords).

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Stopwords:CacheMinutes` | 60 | 0 – 1 440 | How long the stopwords of an index are cached. Any stopword set change clears the cache at once on every web-farm node (cache dependency `lucenesuite.stopwordset|all`); 0 disables caching. |

## Typo tolerance

Typo tolerance is **off until an index turns it on**: the appsettings default is `Enabled = false`, and an index opts in by setting Typo tolerance to On in its Index settings (or a site turns it on for every index with `LuceneSuite:Typos:Enabled`). How corrections are made and ranked is described in [Rules and synonyms](rules-and-synonyms#typo-tolerance).

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Typos:Enabled` | false | true / false | Whether searches also search a typo-corrected variant of the text; per-index default |
| `LuceneSuite:Typos:MinWordLength` | 4 | 3 – 20 | Shortest typed word (characters) that is corrected; per-index default |
| `LuceneSuite:Typos:TwoEditMinLength` | 8 | MinWordLength – 30 | Shortest typed word corrected within two edits instead of one; per-index default |
| `LuceneSuite:Typos:Weight` | 0.5 | > 0 and ≤ 1 | Score weight of the corrected variant relative to the original text; below 1 keeps exact matches first; per-index default |
| `LuceneSuite:Typos:MaxCandidatesPerWord` | 50 | 1 – 500 | Most dictionary terms examined per word and searched field, a cost cap. Appsettings only, not saved per index. |

## Suggestions

Which queries these settings let through is described in [Query suggestions](suggestions#which-queries-are-suggested). The same candidates are the popular-search source of [Did you mean](suggestions#did-you-mean). The endpoint's options (`SuggestionIndexes`, `SuggestionsPerMinute`, `SuggestionsMaxAgeSeconds`, `SuggestionStyles`) are in [Widgets](#widgets-suitewidgetsoptions).

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Suggestions:WindowDays` | 90 | 1 – `Analytics:Retention:DailyRetention` days | Complete UTC days, ending yesterday, whose searches feed suggestions |
| `LuceneSuite:Suggestions:MaxNoResultRate` | 0.5 | 0 – 1 | A query whose no-result searches are at least this share of its searches is not suggested. 1 drops only queries that never found anything; 0 drops everything. |
| `LuceneSuite:Suggestions:MinSearches` | 5 | ≥ 1 | Fewest searches inside the window, on top of the surfacing threshold (`Analytics:Surfacing`) |
| `LuceneSuite:Suggestions:MaxCandidates` | 2 000 | 1 – 20 000 | Most query texts loaded per index, the most searched first |
| `LuceneSuite:Suggestions:MinInputLength` | 2 | 1 – 20 | Shortest input (after normalization) that gets suggestions; per-index default |
| `LuceneSuite:Suggestions:MaxResults` | 8 | 1 – 20 | Suggestions returned when the caller does not ask for a number; per-index default |
| `LuceneSuite:Suggestions:DidYouMeanBelow` | 1 | 0 – 1 000 | A search with text that finds fewer results than this gets a [Did you mean](suggestions#did-you-mean) correction (`SuiteSearchResponse.DidYouMean`). 1 covers searches without results only; 0 turns Did you mean off. The [endpoint](widgets#did-you-mean-endpoint) and `DidYouMeanAsync` ignore it. Per-index default |
| `LuceneSuite:Suggestions:CacheMinutes` | 60 | 0 – 1 440 | How long the candidates of an index (new popular queries, changed no-result rates) are cached; 0 disables caching |

`MinInputLength`, `MaxResults` and `DidYouMeanBelow` are per-index defaults: an index's saved Index settings override them (see [Per-index settings](#per-index-settings)). The other settings apply to every index.

Blocklist changes do not wait for `CacheMinutes`: the blocklist is cached with the `lucenesuite.blockedsuggestion|all` dependency, so a block or unblock clears it at once on every web-farm node. Browsers and CDNs can still show a blocked text for up to `SuggestionsMaxAgeSeconds` (default 60), because endpoint answers are publicly cacheable for that long; set it to 0 where a block must apply at once.

### Suggestion privacy

Every suggestion is a query that many searches typed, with emails and long numbers already replaced at capture. Personal text that is typed repeatedly (a name, an address fragment, a short ID) can still pass the thresholds and be shown to every visitor. To lower that risk: raise `Suggestions:MinSearches` or `Analytics:Surfacing:MinSearches` / `MinDistinctDays`, shorten `WindowDays`, or leave the index out of `SuggestionIndexes`. Marketers can also block the text in the admin ([Blocking suggestions in the admin](suggestions#blocking-suggestions-in-the-admin)).

## Analytics

The client-facing settings (`Merge`, `Attribution`) must match what your search UI does. They are explained in [Analytics client contract](analytics-client-contract#settings).

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Analytics:Enabled` | `true` | | Whether searches and interactions are recorded and the rollup job runs. `false` records nothing (no [search activities](activities) either) and stops the rollup job, including retention: rows already stored are kept, not pruned. Reports and suggestions keep using the days already rolled up. |
| `LuceneSuite:Analytics:QueueCapacity` | 10 000 | ≥ 1 | Most events buffered in memory. Further events are dropped until the writer catches up. Read once at startup. |
| `LuceneSuite:Analytics:FlushInterval` | `00:00:02` | > 0 | Longest time an event waits in the buffer before it is written |
| `LuceneSuite:Analytics:BatchSize` | 500 | ≥ 1 | Most events per bulk insert |
| `LuceneSuite:Analytics:Merge:TextChangeWindow` | `00:00:30` | > 0 | A text change after a longer gap starts a new logical search |
| `LuceneSuite:Analytics:Merge:TypoOneEditMinLength` | 4 | ≥ 1 | Shortest query that tolerates a one-edit typo |
| `LuceneSuite:Analytics:Merge:TypoTwoEditMinLength` | 8 | > `TypoOneEditMinLength` | Shortest query that tolerates a two-edit typo |
| `LuceneSuite:Analytics:Merge:DeepBackspaceRatio` | 0.5 | > 0 and < 1 | Backspacing below this share of the original text, then typing something else, starts a new search |
| `LuceneSuite:Analytics:Attribution:AttributionWindow` | `01:00:00` | > 0 | A click or conversion counts only within this time of the response it refers to. Also the longest a logical search lasts. |
| `LuceneSuite:Analytics:Retention:RawRetention` | `2.00:00:00` (48 h) | ≥ 1 day + 3 × `AttributionWindow` + `FlushInterval` + 5 min + `RollupInterval` + 1 h (1.04:20:02 with the defaults) | How long raw search and interaction rows are kept |
| `LuceneSuite:Analytics:Retention:RawHardLimit` | `7.00:00:00` | ≥ `RawRetention` | Raw rows older than this are deleted even when the rollup is stuck, so query text is never kept indefinitely |
| `LuceneSuite:Analytics:Retention:DailyRetention` | `762.00:00:00` (25 months) | ≥ 1 day | How long daily rollup rows are kept, both the per-query rows and the per-item popularity rows. Also the longest report range and the upper bound of `Suggestions:WindowDays`. |
| `LuceneSuite:Analytics:Retention:SubThresholdPruneAfter` | `30.00:00:00` | > 0 | Daily rows of a query still below the surfacing threshold are folded into the day's "(other)" row this long after it was last seen |
| `LuceneSuite:Analytics:Surfacing:MinSearches` | 5 | ≥ 1 | Fewest logical searches before a query is named in reports and can be suggested |
| `LuceneSuite:Analytics:Surfacing:MinDistinctDays` | 2 | ≥ 1 | Fewest distinct UTC days with a search, on top of `MinSearches` |
| `LuceneSuite:Analytics:Job:RollupInterval` | `00:15:00` | > 0 | How often the rollup job runs. The first run is one minute after start. |
| `LuceneSuite:Analytics:Job:MaxDaysPerRun` | 7 | ≥ 1 | Most UTC days one run rolls up, so a catch-up after downtime spreads over several runs |

### Insights

Thresholds for [Search insights](insights); they apply to every index of the site.

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Analytics:Insights:MinSearches` | 20 | ≥ 1 | Fewest searches in the range a query needs to be considered |
| `LuceneSuite:Analytics:Insights:ContentGapMinNoResultRate` | 0.3 | 0 – 1 | A query whose no-result rate is at least this is a content gap |
| `LuceneSuite:Analytics:Insights:RelevanceMissMaxCtr` | 0.1 | 0 – 1 | A query that is not a content gap and whose click-through rate is at most this is a relevance miss |
| `LuceneSuite:Analytics:Insights:BuriedMinClickedSearches` | 5 | ≥ 1 | Fewest clicked searches before a buried answer is reported |
| `LuceneSuite:Analytics:Insights:BuriedMinAvgPosition` | 5 | > 1 | A query whose average click position is at least this has a buried answer |
| `LuceneSuite:Analytics:Insights:SlowMinP95Ms` | 1000 | ≥ 1 | A query is slow when its whole 95th-percentile latency range (latency is stored in ranges such as 500 ms–1 s) is at or above this many ms |
| `LuceneSuite:Analytics:Insights:RegressionMinPoints` | 0.10 | 0 – 1 | A rise of the no-result rate, or a fall of the click-through rate, of at least this (absolute) against the previous period is a regression |
| `LuceneSuite:Analytics:Insights:MinAffected` | 5 | ≥ 1 | Fewest affected searches a finding needs, against small-sample noise |
| `LuceneSuite:Analytics:Insights:MaxQueries` | 1000 | 1 – 10 000 | Most queries evaluated per call, the most searched first |
| `LuceneSuite:Analytics:Insights:MaxFindings` | 200 | 1 – 1 000 | Most findings returned per call, the most searches affected first |

#### A small site

Few searches per query, so lower the bar for checking a query, but keep `MinAffected` so single searches don't create findings:

```json
{
  "LuceneSuite": {
    "Analytics": {
      "Insights": {
        "MinSearches": 5,
        "MinAffected": 3
      }
    }
  }
}
```

#### A large site

Thousands of searches per query, so raise the bar to keep the list short and focused on what matters. With many searches, a 5-point change is already a real trend, so `RegressionMinPoints` can be lower than on a small site:

```json
{
  "LuceneSuite": {
    "Analytics": {
      "Insights": {
        "MinSearches": 200,
        "MinAffected": 50,
        "RegressionMinPoints": 0.05,
        "MaxQueries": 5000
      }
    }
  }
}
```

What the report numbers mean is described in [Search reports](search-reports).

## Widgets (`SuiteWidgetsOptions`)

Set in code only:

```csharp
builder.Services.AddLuceneSuiteWidgets(options =>
{
    options.PageSize = 20;
    options.SuggestionIndexes = ["SiteSearch"];
    options.EventsPerMinute = 0; // the CDN rate-limits already
});
```

| Option | Default | Range | Meaning |
|---|---|---|---|
| `PageSize` | 10 | 1 – 100 | Results per page for the search components. Site-wide, because all components of one index on a page share one search. |
| `SearchOnEmptyQuery` | `false` | | Whether the components search when the visitor has entered no text and chosen no filter (browse all) |
| `ContactGroupContexts` | `true` | | Whether the current contact's contact group code names are sent as rule contexts. A contact is never created for this. |
| `EventsPerMinute` | 60 | 0 – 10 000 | Click and conversion events accepted per client IP per minute on the events endpoint; 0 turns the limit off |
| `SuggestionIndexes` | empty | index names, case-insensitive; not null | Indexes the suggest endpoint serves. Empty turns the endpoint off. |
| `SuggestionsPerMinute` | 300 | 0 – 10 000 | Suggest requests per client IP per minute; 0 turns the limit off |
| `SuggestionsMaxAgeSeconds` | 60 | 0 – 3 600 | `Cache-Control: public, max-age=N` on suggest answers; 0 sends `no-store` |
| `SuggestionStyles` | `true` | | Whether a search box with suggestions references the shipped `lucene-suite-suggest.css` |

How the components and endpoints use these options is described in [Widgets](widgets).

## Search page privacy

Stop Kentico from logging *Page visit* and *Landing page* activities for search result URLs, so the raw query text never reaches a contact's activity log. In the site's main layout (and every other layout used by pages that show search results), replace the plain activity logging call:

```cshtml
@using Kentico.Activities.Web.Mvc

@* No Page visit or Landing page for requests that carry a search query in q *@
@Html.Kentico().ActivityLoggingScriptV2(logPageVisit: !Context.Request.Query.ContainsKey("q"))
```

- **Why it is needed.** `ActivityLoggingScriptV2` (namespace `Kentico.Activities.Web.Mvc`) logs *Page visit* and *Landing page* with the page's full URL. The Widgets search components carry the query in the URL parameter `q` (`SuiteSearchUrl.QueryParameter`), so `/search?q=jane%20doe%20invoice` would be stored unscrubbed.
- **What `logPageVisit` does.** Kentico's API reference: it indicates whether the page visit and landing page should be logged. Its default is `true`. `logCustomActivity` keeps its default `true`, so the script's custom-activity API stays available to other code on the page. Kentico throws `ArgumentException` when both are `false`.
- **The Suite's search activities are unaffected.** *Search performed* and *Search without results* are logged on the server when the search runs, and *Search result clicked* when the click beacon reaches `POST /lucenesuite/events`. Neither uses this script. Their URL is the results page without its query string.
- **Other parameter names.** If your own search page uses another parameter, test for that name instead of `q`.

**What you see when it works:** a contact who searches on the site has *Search performed* activities, but no *Page visit* or *Landing page* activity for any results page URL with `?q=` in **Contact management → Contacts → (contact) → Activities**. Pages without `q` keep logging both.

### Related pages

- [Getting started](getting-started)
- [Rules and synonyms](rules-and-synonyms)
- [Query suggestions](suggestions)
- [Analytics client contract](analytics-client-contract)
