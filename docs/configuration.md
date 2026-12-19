---
title: Configuration
parent: Developers
nav_order: 80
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
    "Rules": { "MaxBoostFactor": 10, "CacheMinutes": 60, "CustomConditionBudget": "00:00:00.050" },
    "Synonyms": { "Weight": 0.8, "MaxExpansions": 20, "CacheMinutes": 60 },
    "Stopwords": { "CacheMinutes": 60 },
    "Typos": { "Enabled": false, "MinWordLength": 4, "TwoEditMinLength": 8, "Weight": 0.5, "MaxCandidatesPerWord": 50 },
    "IndexSettings": { "CacheMinutes": 60 },
    "Tests": { "CookieLevel": 200 },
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
- **Per-index defaults.** Twelve tuning settings, and the index's ranking method, can also be saved per index in the database (module class `LuceneSuite.IndexSettings`, one row per index). For each of the twelve settings, a valid saved value wins; otherwise the appsettings value below is used. See [Per-index settings](#per-index-settings).
- **Widgets settings** (`SuiteWidgetsOptions`) are **not** read from configuration. Set them in the `AddLuceneSuiteWidgets(options => …)` delegate. They are validated on start too.

## Search

| Key | Default | Range | Meaning |
|---|---|---|---|
| `CMSLuceneSearch:IncludeSecuredItems` | false | true/false | Kentico Lucene's setting: index secured pages and items too. Suite searches show each visitor only the documents they may see; see [Secured content](secured-content). With it on, an index built before the access field returns nothing until rebuilt. |
| `LuceneSuite:SearchFields:{index}:{field}` | none | float boost | Fields the query text is matched against, per index, with their boosts. Index names are case-insensitive. Needed for any search with query text through the default `ISearchQueryFactory`, unless the index has saved field weights; see [Getting started](getting-started#search-fields-are-required) and [Per-index settings](#per-index-settings). |
| `LuceneSuite:FacetValuesPerDimension` | 10 | 1 – 100 | Most values returned per facet dimension; per-index default |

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

Marketers edit the row in the admin. What each setting does to the results, the allowed values, the permissions and the messages are described in [Index settings](index-settings). Clearing the field weights list stores NULL, so the index searches the `SearchFields` entry again. The fields the editor offers, and checks a changed list against, are read from the index files, so they change with each rebuild.

**Trying settings before saving.** **Try in query tester** ([Change the field weights](index-settings#change-the-field-weights)) and the query tester's **Apply typo tolerance** switch in **Search settings** ([Rules and synonyms › Results](rules-and-synonyms#results)) apply to the tester's own searches only: nothing is written, the settings cache is not touched, and other searches are unaffected. Unsaved field weights are checked on the server with the same rules as a save, including the index's fields. Comparing them needs the default `ISearchQueryFactory`: when the host registers its own, the **Draft field weights** switch is disabled.

| Appsettings default | Saved column | Field in the admin |
|---|---|---|
| `LuceneSuite:SearchFields:{index}` | `FieldWeights` (JSON object, field → weight, in list order) | **Field weights** |
| `LuceneSuite:Synonyms:Weight` | `SynonymWeight` | **Synonym match strength** |
| `LuceneSuite:Synonyms:MaxExpansions` | `SynonymMaxExpansions` | **Most synonym variants per search** |
| `LuceneSuite:Rules:MaxBoostFactor` | `RuleMaxBoostFactor` | **Strongest rule boost** |
| `LuceneSuite:FacetValuesPerDimension` | `FacetValuesPerDimension` | **Values per filter** |
| `LuceneSuite:Suggestions:MaxResults` | `SuggestionMaxResults` | **Suggestions shown** |
| `LuceneSuite:Suggestions:MinInputLength` | `SuggestionMinInputLength` | **Start suggesting after (characters)** |
| `LuceneSuite:Suggestions:DidYouMeanBelow` | `SuggestionDidYouMeanBelow` | **Offer Did you mean below (results)** |
| `LuceneSuite:Typos:Enabled` | `TypoEnabled` (NULL for **Site default**) | **Typo tolerance** |
| `LuceneSuite:Typos:MinWordLength` | `TypoMinWordLength` | **Words this long get one typo** |
| `LuceneSuite:Typos:TwoEditMinLength` | `TypoTwoEditMinLength` | **Words this long get two typos** |
| `LuceneSuite:Typos:Weight` | `TypoWeight` | **Typo match strength** |
| none: the standard ranking | `RankingMethod` (a [ranking method](ranking-methods) identifier; NULL for the standard ranking) | **Ranking method** |

- **Saved values have the ranges of the admin page** ([Index settings](index-settings)), whether they come from the admin, code or a CI/CD restore. In the `FieldWeights` JSON, names are also non-blank, at most 200 characters and unique ignoring case.
- **Saved field weights replace the appsettings list** for that index; they are not merged. A field that is only in `LuceneSuite:SearchFields` is not searched while the index has saved field weights. An index with saved field weights needs no `SearchFields` entry.
- **Invalid saved values fall back one at a time.** A value outside its range, or field weights that cannot be read, uses the appsettings value for that setting only; a warning naming the index and the setting (never the value) is logged at most once a minute per index.
- **The typo pair is checked together.** `TypoTwoEditMinLength` must be at least the minimum word length in force. When the saved pair conflicts, the saved two-edit length falls back first, then the saved minimum if it still conflicts with the default two-edit length. The editor refuses such a pair, counting an empty field as its appsettings value: **Words this long get one typo** at 10 with an empty **Words this long get two typos** (default 8) needs 10 or more in the second field.
- **Fail-open.** When the settings cannot be read (for example, a database error), searches, suggestions and insights use the appsettings values, and a warning is logged at most once a minute.
- **Custom query factory.** The field weights are applied by the default `ISearchQueryFactory`. When the host registers its own, before or after `AddLuceneSuite`, that one is used (the Suite adds its default only when none is registered, and the last registration wins), and it decides which fields are searched; the other settings still apply.
- **The ranking method has no appsettings default.** An empty `RankingMethod` uses the standard ranking. A saved identifier that is not registered also searches with the standard ranking, with a warning ([Ranking methods › Failures fall back to the standard ranking](ranking-methods#failures-fall-back-to-the-standard-ranking)). Applying an A/B test variant writes the variant's settings and ranking method into this row ([A/B tests › Apply a variant](ab-tests#apply-a-variant)).
- Every create, update and delete of a settings row writes an event-log entry (source `LuceneSuite`, codes `INDEX_SETTINGS_CREATE` / `_UPDATE` / `_DELETE`) naming the index and each saved value.

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:IndexSettings:CacheMinutes` | 60 | 0 – 1 440 | How long the effective settings of an index are cached. Any settings change clears the cache at once on every web-farm node; 0 disables caching. |

### Indexes shared by several website channels

A Kentico Lucene index can include pages from several website channels. The Suite treats such an index as one search:

- **Results are not filtered by channel.** A search on one channel's site also returns the other channels' pages. To limit results to the current channel, write the channel name into a field in your indexing strategy and filter on it in your search.
- **Analytics, suggestions and tuning are combined.** Reports, suggestions, rules, synonyms, stopwords and these settings are stored per index, then per endpoint and language, never per channel. Channels that search in different languages or through different endpoints can be told apart by those filters; otherwise their numbers are added together.

Use one index per website channel when each site should have its own results, reports and tuning. Share an index only when searching across channels is what you want.

## Rules

How rules behave is described in [Rules and synonyms](rules-and-synonyms).

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Rules:MaxBoostFactor` | 10 | > 1 and ≤ 1 000 | Score multiplier of a +100 boost. A strength *s* multiplies by MaxBoostFactor^(*s*/100), so +50 multiplies by about 3.16 and −100 divides by 10. |
| `LuceneSuite:Rules:CacheMinutes` | 60 | 0 – 1 440 | How long the rules of an index are cached. Any rule change clears the cache at once on every web-farm node (cache dependency `lucenesuite.rule|all`); 0 disables caching. |
| `LuceneSuite:Rules:CustomConditionBudget` | `00:00:00.050` (50 ms) | > 0 | Total time one search may spend in the rule conditions and actions developers add; built-in ones do not count. When it runs out, the rules still waiting on that code are skipped and the search goes on without them. See [Rules in code › Time budget](rules-in-code#time-budget). |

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

- **Words the index ignores already.** Kentico's default `StandardAnalyzer` drops common English words such as `the` and `a` when it builds the query. Stopword sets matter for domain words, and for indexes whose analyzer has no stop filter.
- **Presets.** A stopword set created with **Start from: Language preset** copies the default stop sets of Lucene.Net.Analysis.Common's language analyzers. Comment lines and blank entries in those lists are skipped, and words that differ only in edge punctuation are kept once (Hungarian has both "ill" and "ill."). A list whose words do not make a valid set after a Lucene.Net upgrade is not offered. Hindi is left out because the comparison drops trailing vowel signs, so its words would match unrelated query words.
- **Damaged sets.** A set whose `Words` column is not a list of words, for example after it was written by SQL, is skipped by searches and shows *Invalid words: fix or delete this set* in the admin.

## Asset text

Limits on reading the text of asset files, such as PDFs, for indexing ([Searching PDF documents](documents-index)).

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:AssetText:MaxBytes` | 20 971 520 | at least 1 | Largest file read, in bytes. A larger file is indexed without its text. |
| `LuceneSuite:AssetText:MaxCharacters` | 200 000 | at least 1 | Most characters of a file's text kept; longer text is cut. |
| `LuceneSuite:AssetText:MaxDecodedBytes` | 3 145 728 | at least 1 | Most bytes one file's compressed parts may decompress to. A file that needs more is indexed without its text. Reading a PDF holds about 80 times this in memory ([Limits](documents-index#limits)). |
| `LuceneSuite:AssetText:Timeout` | 00:00:30 | above zero | Longest time reading one file may take. A slower file is indexed without its text. |

## Semantic search

The `LuceneSuite:Semantic` settings of the Hybrid ranking method (query embedding timeout, candidate counts, similarity floor and fusion constant) are listed with their defaults in [Semantic search › Settings](semantic-search#settings).

## Chat features

The `LuceneSuite:Chat` settings of natural-language filters (answer timeout, fewest words, most values per filter) are listed with their defaults in [Chat features › Settings](chat-features#settings). Each index turns the feature on in its Index settings; there is no site-wide switch.

## Typo tolerance

Typo tolerance is **off until an index turns it on**: the appsettings default is `Enabled = false`, and an index opts in by setting Typo tolerance to On in its Index settings (or a site turns it on for every index with `LuceneSuite:Typos:Enabled`). How corrections are made and ranked is described in [Rules and synonyms](rules-and-synonyms#typo-tolerance).

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Typos:Enabled` | false | true / false | Whether searches also search a typo-corrected variant of the text; per-index default |
| `LuceneSuite:Typos:MinWordLength` | 4 | 3 – 20 | Shortest typed word (characters) that is corrected; per-index default |
| `LuceneSuite:Typos:TwoEditMinLength` | 8 | MinWordLength – 30 | Shortest typed word corrected within two edits instead of one; per-index default |
| `LuceneSuite:Typos:Weight` | 0.5 | > 0 and ≤ 1 | Score weight of the corrected variant relative to the original text; below 1 keeps exact matches first; per-index default |
| `LuceneSuite:Typos:MaxCandidatesPerWord` | 50 | 1 – 500 | Most dictionary terms examined per word and searched field, a cost cap. Appsettings only, not saved per index. |

- **Fixed caps.** At most 10 words are looked up and at most 2 000 terms examined per query; words left when a cap is reached stay as typed. Terms are examined in dictionary order, so on a very large index a better candidate beyond the cap can be missed.
- **The index's analyzer decides.** Each word is analyzed as the searched field would be, and a word that yields no token, or several (`e-mail`), is not corrected. With an analyzer that lower-cases, `SHOEES` is corrected like `shoees`. On a field whose analyzer stems words, the correction may be the stem (`shoe` for `shoes`).
- **Ties.** Terms in equally many documents with equally many edits are chosen in ordinal order.

## Suggestions

Which queries these settings let through is described in [Query suggestions](suggestions#which-queries-are-suggested). The same candidates are the popular-search source of [Did you mean](suggestions#did-you-mean). The endpoint's options (`SuggestionIndexes`, `SuggestionsPerMinute`, `SuggestionsMaxAgeSeconds`, `SuggestionStyles`) are in [Widgets](#widgets-suitewidgetsoptions).

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Suggestions:WindowDays` | 90 | 1 – `Analytics:Retention:DailyRetention` days | Complete UTC days, ending yesterday, whose searches feed suggestions |
| `LuceneSuite:Suggestions:MaxNoResultRate` | 0.5 | 0 – 1 | A query whose no-result searches are at least this share of its searches is not suggested. 1 drops only queries that never found anything; 0 drops everything. Counted per language when suggestions are limited to one ([Query suggestions › On an index with several languages](suggestions#on-an-index-with-several-languages)) |
| `LuceneSuite:Suggestions:MinSearches` | 5 | ≥ 1 | Fewest searches inside the window, on top of the surfacing threshold (`Analytics:Surfacing`); per language when suggestions are limited to one |
| `LuceneSuite:Suggestions:MaxCandidates` | 2 000 | 1 – 20 000 | Most query texts loaded per index, the most searched first; per index and language when suggestions are limited to one |
| `LuceneSuite:Suggestions:MinInputLength` | 2 | 1 – 20 | Shortest input (after normalization) that gets suggestions; per-index default |
| `LuceneSuite:Suggestions:MaxResults` | 8 | 1 – 20 | Suggestions returned when the caller does not ask for a number; per-index default |
| `LuceneSuite:Suggestions:DidYouMeanBelow` | 1 | 0 – 1 000 | A search with text that finds fewer results than this gets a [Did you mean](suggestions#did-you-mean) correction (`SuiteSearchResponse.DidYouMean`). 1 covers searches without results only; 0 turns Did you mean off. The [endpoint](endpoints#did-you-mean-endpoint) and `DidYouMeanAsync` ignore it. Per-index default |
| `LuceneSuite:Suggestions:CacheMinutes` | 60 | 0 – 1 440 | How long the candidates of an index (new popular queries, changed no-result rates) are cached, per language; 0 disables caching |
| `LuceneSuite:Suggestions:ExcludedSources` | none | each name non-blank, at most 100 characters | Sources whose searches never feed suggestions, Did you mean's popular searches or the popular searches your site reads with `SuiteSearchSource.Suggestible` ([Read search metrics](analytics-from-code#read-search-metrics)), nor count toward their thresholds (`MinSearches`, `MaxNoResultRate` and the surfacing threshold). A name is the source a search is recorded under: an endpoint's name, or the `Source` site code sets on `SuiteSearchRequest` ([Search reports › Source](search-reports#source)); matched trimmed and ignoring case. Page searches always feed suggestions. Search reports still show the excluded searches |

`MinInputLength`, `MaxResults` and `DidYouMeanBelow` are per-index defaults: an index's saved Index settings override them (see [Per-index settings](#per-index-settings)). The other settings apply to every index.

Did you mean takes index terms only from fields whose analyzer does no more than lower-case words. A field with a stemming analyzer (`running` becomes `run`) is skipped, so an index whose searched fields all stem gets corrections from popular searches only.

Blocklist and curated suggestion changes do not wait for `CacheMinutes`: the blocklist is cached with the `lucenesuite.blockedsuggestion|all` dependency and the curated suggestions, per index and language, with `lucenesuite.curatedsuggestion|all`, so any change clears them at once on every web-farm node. Browsers and CDNs can still show the old answer for up to `SuggestionsMaxAgeSeconds` (default 60), because endpoint answers are publicly cacheable for that long; set it to 0 where a change must apply at once. How curated suggestions are merged with the popular ones is described in [Query suggestions › Suggestions you add](suggestions#suggestions-you-add).

### Suggestion privacy

Every suggestion is a query that many searches typed, with emails and long numbers already replaced at capture. Personal text that is typed repeatedly (a name, an address fragment, a short ID) can still pass the thresholds and be shown to every visitor. To lower that risk: raise `Suggestions:MinSearches` or `Analytics:Surfacing:MinSearches` / `MinDistinctDays`, shorten `WindowDays`, or leave the index out of `SuggestionIndexes`. Marketers can also block the text in the admin ([Blocking suggestions in the admin](suggestions#blocking-suggestions-in-the-admin)).

Searches whose recorded text is not a typed search, such as a chat assistant's searches recorded with the visitor's whole question, should never reach other visitors. List their source in `ExcludedSources`:

```json
"LuceneSuite": {
  "Suggestions": {
    "ExcludedSources": [ "Burl" ]
  }
}
```

When it worked, a question asked through that source still appears in [Search reports](search-reports#source) under its source, and never in the search box's suggestions, as a Did you mean correction or in a popular searches list read with `SuiteSearchSource.Suggestible`.

## A/B tests

Which visitors an [A/B test](ab-tests) splits and counts depends on the Kentico cookie level they allowed. How the variant cookie works is described in [Search endpoint › The A/B test variant cookie](search-endpoint#the-ab-test-variant-cookie).

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Tests:CookieLevel` | 200 (*Visitor*) | -100 (*System*), 0 (*Essential*), 100 (*Editor*), 200 (*Visitor*) or 1000 (*All*) | The Kentico cookie level the variant cookie `lucenesuite.test` is registered at and needs. A visitor whose current cookie level is lower is never given a variant: they search with the control and aren't counted. The admin's Start dialog and Results page name the level. |

To give variants only to visitors who allowed all cookies, set it in `appsettings.json`:

```json
{
  "LuceneSuite": {
    "Tests": { "CookieLevel": 1000 }
  }
}
```

or in code, with Kentico's constants (namespace `CMS.Websites`):

```csharp
builder.Services.AddLuceneSuite(options => options.Tests.CookieLevel = CookieLevelConstants.ALL);
```

**What you see when it worked:** the **Start test** dialog says *Visitors whose cookie level is below All (the site's default level counts for visitors who never chose) get the control and aren't counted.*

A level below *Visitor* gives variants to visitors who have not consented to visitor cookies; whether that is allowed depends on your consent policy. Any other number, Kentico's *None* (-1000) included, stops the application at startup with:

```
LuceneSuite:Tests:CookieLevel must be one of -100 (System), 0 (Essential), 100 (Editor), 200 (Visitor) or 1000 (All) (was -1000).
```

## Analytics

The client-facing settings (`Merge`, `Attribution`) must match what your search UI does. They are explained in [Analytics client contract](analytics-client-contract#settings).

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Analytics:Enabled` | `true` | | Whether searches and interactions are recorded and the rollup job runs. `false` records nothing (no [search activities](activities) either) and stops the rollup job, including retention: rows already stored are kept, not pruned. Reports and suggestions keep using the days already rolled up. |
| `LuceneSuite:Analytics:QueueCapacity` | 10 000 | ≥ 1 | Most events buffered in memory. Further events are dropped until the writer catches up. Read once at startup. |
| `LuceneSuite:Analytics:FlushInterval` | `00:00:02` | > 0 | Longest time an event waits in the buffer before it is written |
| `LuceneSuite:Analytics:BatchSize` | 500 | ≥ 1 | Most events per bulk insert |
| `LuceneSuite:Analytics:MinSegmentRowSearches` | 5 | ≥ 1 | Fewest searches a search term or finding, or clicked searches an item, needs in a [report segment](segments#read-a-segments-numbers)'s period to be named in its reports; smaller ones count in *(other)* and the totals only |
| `LuceneSuite:Analytics:SegmentBudget` | `00:00:00.030` | > 0 | Total time developers' conditions of the [report segments](segments) may take per recorded search; a segment still undecided then counts as unmatched |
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
| `LuceneSuite:Analytics:Job:RollupInterval` | `00:15:00` | > 0 | How often the rollup job runs. The first run is as soon as Kentico has started the application. |
| `LuceneSuite:Analytics:Job:MaxDaysPerRun` | 7 | ≥ 1 | Most UTC days one run rolls up, so a catch-up after downtime spreads over several runs |

### Insights

Thresholds for [Search insights](insights); they apply to every index of the site.

| Key | Default | Range | Meaning |
|---|---|---|---|
| `LuceneSuite:Analytics:Insights:MinSearches` | 20 | ≥ 1 | Fewest searches in the range a query needs to be considered |
| `LuceneSuite:Analytics:Insights:ContentGapMinNoResultRate` | 0.3 | 0 – 1 | A query whose no-result rate is at least this gets the **No results** finding |
| `LuceneSuite:Analytics:Insights:RelevanceMissMaxCtr` | 0.1 | 0 – 1 | A query without the **No results** finding whose click-through rate is at most this gets the **Results not clicked** finding |
| `LuceneSuite:Analytics:Insights:BuriedMinClickedSearches` | 5 | ≥ 1 | Fewest clicked searches before the **Answer buried** finding is reported |
| `LuceneSuite:Analytics:Insights:BuriedMinAvgPosition` | 5 | > 1 | A query whose average click position is at least this gets the **Answer buried** finding |
| `LuceneSuite:Analytics:Insights:SlowMinP95Ms` | 1000 | ≥ 1 | A query is slow when its whole 95th-percentile latency range (latency is stored in ranges such as 500 ms–1 s) is at or above this many ms: the **Slow** finding |
| `LuceneSuite:Analytics:Insights:RegressionMinPoints` | 0.10 | 0 – 1 | A rise of the no-result rate, or a fall of the click-through rate, of at least this (absolute) against the previous period gets the **Got worse** finding |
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
| `PageSize` | 10 | 1 – 100 | Results per page of every [declared search](components#declare-a-search) and search endpoint that sets no `PageSize` of its own, the Page Builder widgets' searches included |
| `SearchOnEmptyQuery` | `false` | | Whether a declared search or endpoint whose own `SearchOnEmptyQuery` is not set searches when the visitor has entered no text and chosen no filter (browse all) |
| `EventsPerMinute` | 60 | 0 – 10 000 | Click and conversion events accepted per client IP on the events endpoint: bursts of up to this many, then this many a minute ([how the limits count](search-endpoint#rate-limit)); 0 turns the limit off |
| `SuggestionIndexes` | empty | index names, case-insensitive; not null | Indexes the suggest endpoint serves; a search box, the widget's included, offers suggestions when its search's index is listed. Empty turns the endpoint off. |
| `SuggestionsPerMinute` | 300 | 0 – 10 000 | Suggest and Did you mean requests per client IP: bursts of up to this many, then this many a minute; 0 turns the limit off |
| `SuggestionsMaxAgeSeconds` | 60 | 0 – 3 600 | `Cache-Control: public, max-age=N` on suggest answers; 0 sends `no-store` |
| `SuggestionStyles` | `true` | | Whether a search box with suggestions references the shipped `lucene-suite-suggest.css` |
| `AssetsInLayout` | `false` | | Whether the widgets leave their `<link>` and `<script>` tags to the layout's `<lucene-suite-styles />` and `<lucene-suite-scripts />` ([Load them from the layout](components#load-them-from-the-layout)) |
| `SortSubmitsOnChange` | `false` | | Whether the shipped sort form submits as soon as its select changes, on a page that loads the search core; fails WCAG 3.2.2 for keyboard users ([Sort that submits on change](components#sort-that-submits-on-change)) |
| `ScopeToLanguage` | `true` | | Whether searches and the suggest endpoint on an index with more than one language show only the visitor's language: Kentico's preferred language of the request, or an endpoint request's `lang` ([Localization › Indexes with several languages](localization#indexes-with-several-languages)); `false` searches and suggests from every language |
| `SearchesPerMinute` | 120 | 0 – 10 000 | Searches per client IP: bursts of up to this many, then this many a minute, shared by all [search endpoints](search-endpoint) mapped without `UseTypeAhead` and every page that runs a declared search (one per request, none in Page Builder edit mode); above it the endpoints answer 429 ([Rate limit](search-endpoint#rate-limit)) and a page's search is unavailable ([Browser endpoints › Rate limits and proxies](endpoints#rate-limits-and-proxies)); 0 turns the limit off |
| `TypeAheadPerMinute` | 600 | 0 – 10 000 | [Type-ahead](search-endpoint#type-ahead) requests per client IP: bursts of up to this many, then this many a minute, shared by all endpoints mapped with `UseTypeAhead` and separate from `SearchesPerMinute`, so typing never uses up a search page's budget; above it they answer 429; 0 turns the limit off |

How the components and endpoints use these options is described in [Widgets](widgets). The Page Builder widgets have no index, field or label settings of their own: those come from the declared search each widget names ([Widgets › Page Builder widgets](widgets#page-builder-widgets)), set in its [endpoint options](search-endpoint#endpoint-options).

## Moving tuning between environments

A Continuous Deployment repository that includes every object type (an empty `<IncludedObjectTypes>` in a v1 `repository.config`, or `<IncludeAll />` in v2) also carries the search tuning of the instance it was stored from. Deploy it to production and the tuning made in development comes with it. With `<RestoreMode>` set to `CreateUpdate` or `Full`, the restore overwrites the rules, synonyms, stopword sets, blocked suggestions, curated suggestions, index settings, searches and A/B tests that marketers edited in production.
{: .warning }

Kentico's Continuous Integration and Continuous Deployment (CI/CD) serialize these nine Suite object types:

| Object type | What it holds |
|---|---|
| `lucenesuite.rule` | [Rules](rules-and-synonyms#rules) |
| `lucenesuite.synonym` | [Synonyms](rules-and-synonyms#synonyms) |
| `lucenesuite.stopwordset` | [Stopword sets](rules-and-synonyms#stopwords) |
| `lucenesuite.indexsettings` | [Per-index settings](#per-index-settings) |
| `lucenesuite.blockedsuggestion` | [Blocked suggestions](suggestions#blocklist) |
| `lucenesuite.curatedsuggestion` | [Suggestions added for an index](suggestions#suggestions-you-add), with their order |
| `lucenesuite.searchdefinition` | [Searches](searches) set up in the admin |
| `lucenesuite.test` | [A/B tests](ab-tests), with their status, start and end |
| `lucenesuite.testvariant` | The variants of A/B tests: name, traffic and changes |

**Analytics never serialize.** Raw searches, raw interactions and the daily rollups (`lucenesuite.searchevent`, `lucenesuite.searchinteraction`, `lucenesuite.searchdaily`, `lucenesuite.itemdaily`, and the A/B test counts `lucenesuite.testdaily`) have CI/CD turned off. Each environment keeps its own search history, reports, suggestions and test results.

**Tests travel with their status.** A test that runs in the environment the repository was stored from also runs on the target after a restore that writes it, and splits the target's visitors; its results there start from nothing.

### Keep production tuning out of deployments

When marketers tune search in production, exclude the nine types from the Continuous Deployment repository:

1. Open the `repository.config` file in the root of the CD repository folder (for SaaS deployments, `$CDRepository/repository.config`).
2. List the nine types in `<ExcludedObjectTypes>`, next to the elements already in the file:

   ```xml
   <ExcludedObjectTypes>
     <ObjectType>lucenesuite.rule</ObjectType>
     <ObjectType>lucenesuite.synonym</ObjectType>
     <ObjectType>lucenesuite.stopwordset</ObjectType>
     <ObjectType>lucenesuite.indexsettings</ObjectType>
     <ObjectType>lucenesuite.blockedsuggestion</ObjectType>
     <ObjectType>lucenesuite.curatedsuggestion</ObjectType>
     <ObjectType>lucenesuite.searchdefinition</ObjectType>
     <ObjectType>lucenesuite.test</ObjectType>
     <ObjectType>lucenesuite.testvariant</ObjectType>
   </ExcludedObjectTypes>
   ```

3. Store the repository again from the project's root directory, so that it matches the changed file:

   ```bash
   dotnet run --no-build -- --kxp-cd-store --repository-path "<CD repository folder>"
   ```

**What you see when it worked:** the CD repository folder has no `lucenesuite.rule`, `lucenesuite.synonym`, `lucenesuite.stopwordset`, `lucenesuite.indexsettings`, `lucenesuite.blockedsuggestion`, `lucenesuite.curatedsuggestion`, `lucenesuite.searchdefinition`, `lucenesuite.test` or `lucenesuite.testvariant` folders, and a restore leaves the target's tuning as it was.

The element names and the store command are Kentico's: [Kentico: Configure CI/CD repositories](https://docs.kentico.com/documentation/developers-and-admins/ci-cd/configure-ci-cd-repositories) and [Kentico: Continuous Deployment](https://docs.kentico.com/documentation/developers-and-admins/ci-cd/continuous-deployment).

### What each restore mode does to tuning

When the nine types stay in the CD repository, the repository's `<RestoreMode>` decides what happens to the target's tuning:

| `RestoreMode` | Effect on the target's rules, synonyms, stopword sets, blocked suggestions, curated suggestions, index settings, searches and A/B tests |
|---|---|
| `Create` | Adds tuning objects that the target does not have. Never changes or deletes existing ones, so edits made on the target stay. Kentico's default for a newly generated CD configuration file. |
| `CreateUpdate` | Adds new objects and overwrites existing ones with the repository's version. Edits made on the target are lost; nothing is deleted. |
| `Full` | Adds, overwrites, and deletes every tuning object that is not in the repository, including the ones marketers created on the target. |

**Index settings restore onto the index's existing row.** Each index has at most one settings row, and a row the admin creates gets a GUID derived from the index name, the same in every database. A restore therefore updates the target's row for that index instead of adding a second row for the same index.

### Continuous Integration in development

Continuous Integration is for development environments: with CI on, every change to the nine types in the admin is written to the CI repository folder (`App_Data/CIRepository` by default), so developers share tuning through source control like any other object. Tuning that existed before CI started tracking these types is not in the repository until you store it: run `dotnet run --no-build --kxp-ci-store` once in the project's root directory ([Kentico: Continuous Integration](https://docs.kentico.com/documentation/developers-and-admins/ci-cd/continuous-integration)).

## Read-only deployments

Kentico can run an application in read-only mode: SaaS zero-downtime deployments switch it on by themselves, and private-cloud sites switch it on with Kentico's `ReadOnlyModeOptions` ([Kentico: Read-only deployments](https://docs.kentico.com/documentation/developers-and-admins/deployment/read-only-deployments)). Every database write is refused while it is on. There is nothing to configure in the Suite: it follows Kentico's own switch and skips its own writes.

**Skipped while the application is read-only**

- **Installation and upgrades.** The analytics installer does not run; the application log (`ILogger`) records one *Information* entry, "Lucene Suite skipped analytics installation: the application runs in read-only mode." The next writable start installs or upgrades as usual.
- **Analytics capture.** Searches, clicks and conversions are not recorded, so reports have no data for that time. Capture resumes as soon as the application is writable again; nothing is queued for later.
- **Search activities.** *Search performed*, *Search without results* and *Search result clicked* are not logged.
- **Background services.** Kentico stops the event writer and the rollup job; they start again when the application is writable. Days that were not rolled up meanwhile are rolled up on the next runs.

**Keeps working:** searching, rules, synonyms, stopwords, typo tolerance, suggestions and Did you mean, all read from data already stored. Kentico disables the admin UI in read-only mode, so the Suite's admin pages are unavailable too.

## Search page privacy

A results page has the visitor's search text in its URL, in the parameter `q` (`SuiteSearchUrl.QueryParameter`), for example `/search?q=jane%20doe%20invoice`. This section says where that text is stored, how it is removed, and how to store less of it.

### Where search text is stored

| Where | What it holds | When it is deleted |
|---|---|---|
| Kentico's *Page visit* and *Landing page* activities of the results page | The page's URL with `q`, as the visitor typed it | With the contact, or when the activity is deleted |
| The same activities of the page the visitor opens from the results | The results page's URL with `q`, as the referrer | As above |
| The Suite's activities (*Search performed*, *Search without results*, *Search result clicked*) | The search text with emails and long numbers replaced; the results page's URL without its query string | As above |
| The Suite's raw searches and clicks | The same replaced text, and a random session id from a 30-minute cookie that is not linked to the contact | After `LuceneSuite:Analytics:Retention:RawRetention`, 48 hours by default; after `RawHardLimit`, 7 days by default, even when the daily rollup is stuck |
| The Suite's daily rows for [Search reports](search-reports) | Counts per replaced search text; no session id | After `DailyRetention`, 762 days by default |

- **Activities exist only for tracked contacts**: the visitor's cookie level is *Visitor* or *All*, by consent or by the channel's default ([Activities](activities#who-is-tracked)).
- **Only emails and long numbers are replaced.** A name typed into the search box stays in the Suite's rows, without any link to who typed it.
- **Chat questions are search text too.** A chat assistant whose searches set `SuiteSearchRequest.RecordedQuery` to the visitor's question ([Custom search code › request fields](custom-search-code#a-json-endpoint)) has that question stored in these rows like the search box's text, replaced and deleted the same way.
- **Other services.** Scripts that the site adds to its pages, such as an analytics tag, can read the page's URL and so the search text. What they send is set up in the site; the Suite does not control it.

### Removing a contact's search text

The Suite stores no contact, member or user ID in its own tables, so there is nothing to remove there. Its activities are Kentico activities, and Kentico deletes a contact's activities with the contact.

Xperience has no ready-made removal of personal data: each site writes its own eraser ([Kentico: Personal data erasure](https://docs.kentico.com/documentation/developers-and-admins/data-protection/personal-data-erasure)). An eraser that deletes the contact, or deletes activities by `ActivityContactID` as Kentico's example does, removes the Suite's activities too. It needs no call to the Suite.

### Leaving out visits of the results page

To store fewer copies of the search text, stop Kentico from logging *Page visit* and *Landing page* for search result URLs. In the site's main layout (and every other layout used by pages that show search results), replace the plain activity logging call:

```cshtml
@using Kentico.Activities.Web.Mvc
@using Kentico.Web.Mvc

@* No Page visit or Landing page for requests that carry a search query in q *@
@Html.Kentico().ActivityLoggingScriptV2(logPageVisit: !Context.Request.Query.ContainsKey("q"))
```

- **What it does not cover.** The next page's activity still holds the results page's URL, with `q`, as its referrer.
- **What `logPageVisit` does.** Kentico's API reference: it indicates whether the page visit and landing page should be logged. Its default is `true`. `logCustomActivity` keeps its default `true`, so the script's custom-activity API stays available to other code on the page. Kentico throws `ArgumentException` when both are `false`.
- **The Suite's search activities are unaffected.** *Search performed* and *Search without results* are logged on the server when the search runs, and *Search result clicked* when the click beacon reaches `POST /lucenesuite/events`. Neither uses this script.
- **Other parameter names.** If your own search page uses another parameter, test for that name instead of `q`.

**What you see when it works:** a contact who searches on the site has *Search performed* activities, but no *Page visit* or *Landing page* activity whose own URL is a results page with `?q=`, in **Contact management → Contacts → (contact) → Activities**. Pages without `q` keep logging both.

### Related pages

- [Getting started](getting-started)
- [Rules and synonyms](rules-and-synonyms)
- [Query suggestions](suggestions)
- [Analytics client contract](analytics-client-contract)
