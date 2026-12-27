---
title: Search dashboard
parent: Developers
nav_order: 96
---

# Search dashboard

Put search numbers on a dashboard beside the site's other reports. The optional `XperienceCommunity.Lucene.Suite.Reporting` package adds search data to [XperienceCommunity.Reporting](https://jkerb135.github.io/xperience-community-reporting-suite/), a library for dashboards in the Xperience administration, and defines a ready-made **Search overview** dashboard.

The [Search reports](search-reports) page stays as it is. The dashboard doesn't have its [Fix these first](insights) findings, [Review with AI](search-reports#ai-review), [segments](search-reports#segment) or the paged list of every search term.

> **Preview:** The dashboard isn't created by itself yet. That needs a version of XperienceCommunity.Reporting in which a package can install a dashboard. Until then, [create it in code](#create-the-dashboard). The data sources, the widgets and the filter work without it.

## Install

The site needs [the Suite](getting-started#register-the-services) and XperienceCommunity.Reporting. Add the package to the project that hosts the administration:

```powershell
dotnet add package XperienceCommunity.Lucene.Suite.Reporting --prerelease
```

`Program.cs` needs no call for this package. It is found by the call that turns dashboards on:

```csharp
builder.Services.AddXperienceReporting();
```

After a restart, **Add tile** on a dashboard offers what the package adds.

## Create the dashboard

`SearchOverviewDashboard.Define()` returns the definition. Pass it to Reporting's `DashboardProvisioner` after the application has started, for example from a command of your own admin page:

```csharp
using XperienceCommunity.Lucene.Suite.Reporting;
using XperienceCommunity.Reporting;

/// <summary>Creates the Search overview dashboard.</summary>
/// <param name="provisioner">Creates dashboards in code.</param>
public sealed class SearchDashboardSetup(DashboardProvisioner provisioner)
{
    /// <summary>Creates the dashboard, unless it exists. Writes to the database.</summary>
    /// <param name="cancellationToken">Cancels the read and the write.</param>
    /// <returns>The dashboard's ID and whether it was created now.</returns>
    public Task<DashboardProvisionResult> Create(CancellationToken cancellationToken) =>
        provisioner.Ensure(SearchOverviewDashboard.Define(), cancellationToken);
}
```

`Ensure` changes nothing when the dashboard exists, and checks no permissions, so protect the code that calls it. See [Provisioning dashboards](https://jkerb135.github.io/xperience-community-reporting-suite/provisioning-dashboards) in Reporting's docs. The titles are stored in the language of the thread that calls `Define()`.

## What is on the dashboard

![The Search overview dashboard for the last 30 days: four number tiles with 2,110 searches and 14% without results, the daily chart beside the search funnel, the tables Top search terms and Terms without results, the bars Searches by index and Response times, and the round Filter button at the bottom left]({{ "/assets/images/admin/search-dashboard.png" | relative_url }})

| Tile | Shows |
|---|---|
| **Searches** | All searches, compared with the previous period |
| **Searches without results** | The share of searches that found nothing, compared with the previous period. A rising share shows in red |
| **Click-through rate** | The share of searches with a click on a result, compared with the previous period |
| **Conversions** | Conversions that followed a search, compared with the previous period |
| **Searches over time** | Searches and searches without results per day |
| **Search funnel** | Searches, those with results, those with a click, and those that converted |
| **Top search terms** | The 50 terms searched most, with their click-through rate and conversions |
| **Terms without results** | The 50 terms that found nothing most often |
| **Searches by index** | Searches per Lucene index. Select a bar to filter the dashboard to that index. |
| **Response times** | How many searches took how long |

The **Search index** filter narrows every tile. Open it with **Filter**, the round button with a funnel at the bottom left. The numbers mean the same as in [Search reports](search-reports#counts).

## Build your own tiles

| Name in **Add tile** | Kind | Identifier |
|---|---|---|
| **Searches** | Data source | `SuiteReporting.SearchesSource` |
| **Search terms** | Data source | `SuiteReporting.SearchTermsSource` |
| **Search funnel** | Custom widget | `SuiteReporting.SearchFunnelWidget` |
| **Search response times** | Custom widget | `SuiteReporting.ResponseTimesWidget` |

Both data sources have the same fields. **Search terms** also has **Search term** and the setting **Only terms without results**, which lists the terms that found nothing at least once in the period; their numbers still count all their searches.

| Field | Constant in `SuiteReporting.Fields` | Meaning |
|---|---|---|
| Day | `Day` | The UTC day the search started on |
| Index | `Index` | The searched index |
| Language | `Language` | The content language; *No language recorded* for searches [recorded without one](search-reports#language) |
| Source | `Source` | The search or endpoint, as in [Source](search-reports#source); *Page searches* for searches recorded without a name |
| Searches | `Searches` | All searches |
| Searches without results | `NoResultSearches` | Searches that found nothing |
| No-result rate | `NoResultRate` | Searches without results ÷ searches |
| Click-through rate | `ClickThroughRate` | Searches with a click ÷ searches |
| Conversions | `Conversions` | Conversions that followed a search |

A rate is worked out from the totals of its group, never by adding up or averaging other rates. A group without searches has no rate.

A tile in code names them by these constants:

```csharp
new TileDefinition(SuiteReporting.SearchTermsSource, "Terms without results", 0, 0, 6, 5)
{
    View = ReportView.Table([SuiteReporting.Fields.Term], [SuiteReporting.Fields.NoResultSearches]),
    Properties = new SearchTermsSettings { OnlyWithoutResults = true },
}
```

To add fields to either data source, [extend it](https://jkerb135.github.io/xperience-community-reporting-suite/extending-data-sources) by its identifier. In an extender, the Info class of the daily totals is `SearchDailyInfo`.

### Limit which indexes a person sees

Derive from `SearchIndexFilter`, override `GetAllowedValues` and register the class under the same identifier. It then replaces the package's filter, on every tile of this package:

```csharp
using Kentico.Xperience.Lucene.Core.Indexing;

using XperienceCommunity.Lucene.Suite.Reporting;
using XperienceCommunity.Reporting;

[assembly: RegisterReportFilter<StoreIndexFilter>(SuiteReporting.IndexFilter, "Search index")]

/// <summary>The Search index filter, limited to the store's index for everyone.</summary>
/// <param name="indexes">The site's Lucene indexes.</param>
public sealed class StoreIndexFilter(ILuceneIndexManager indexes) : SearchIndexFilter(indexes)
{
    /// <summary>Limits everyone to the store's index.</summary>
    /// <param name="context">Whom the limit is for; not used here.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>The names of the indexes the person may see.</returns>
    public override Task<IReadOnlyList<string>?> GetAllowedValues(ReportFilterContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>?>(["Store"]);
}
```

`context.UserId` is the person the limit is for. [Limit what a person may see](https://jkerb135.github.io/xperience-community-reporting-suite/filters#limit-what-a-person-may-see) in Reporting's docs has an example by role.

## Who sees it

The tiles need the **Marketing data** permission of the **Dashboards** application, not a permission of **Site search**. Someone with it sees search terms on a dashboard without being able to open Search reports.

**Search terms** lists a term only when Search reports would name it: by default after 5 searches on 2 different days, counted per index over all kept days, whatever range the dashboard shows. Terms that reach the threshold only when several indexes are added up stay out. When no term qualifies, the tables say that a term is listed once visitors have searched for it often enough. You change the threshold for both at once, with [`LuceneSuite:Analytics:Surfacing`](configuration#analytics). No assistant in the administration can read the data of this package's tiles.

## Known limits

- **Today reads 0.** A day's searches appear once the [nightly summary](analytics-from-code#how-the-numbers-are-computed) has run, just after 02:05 UTC the next day by default.
- **Days are UTC days.** The dashboard's range follows the server's time zone. On a server in another time zone, searches near midnight can fall on the day before or after.
- **No warning about a partial previous period.** When the previous period starts before the first day with data, the change looks larger than it is. Search reports hides the change then.
- **Terms below the threshold aren't summed.** Search reports adds them up as *(other)*; here they are missing, so the terms don't add up to **Searches**.
- **The funnel's last step isn't part of the step before it.** A conversion counts with or without a click, so **Converted** can be larger than **Clicked**. Read its share of the first step, not of the previous one.
- **A deleted index** keeps its bar in **Searches by index** while its searches are kept, but it is no longer a choice of the filter, so it can't be selected.
- **Top clicked items** isn't available on a dashboard. See it in [Search reports](search-reports#top-clicked-items).

## Related projects

The dashboard, its tiles and its filter are built with [XperienceCommunity.Reporting](https://github.com/jkerb135/xperience-community-reporting-suite), a separate community project that is also in preview. Its repository has the source code and the issue list.
