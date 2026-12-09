# Search reports: Did you mean

## Job and audience
- **Who:** a marketer reading **Site search → Indexes → (index) → Search reports** weekly or after a change, on a desktop in the Kentico admin.
- **Mode:** Operate.
- **The job:**
  1. Tell from the Key metrics panel whether Did you mean helps visitors on this index.
  2. Find the typed queries that got a suggestion and act on them: test the query, add a synonym, block the suggestion. Each action stays one click away, as for every other query on the page [context-did-you-mean-reports.md].

## Outcome and proof
- **Helped:** a search that showed a Did you mean, after which the visitor clicked the suggestion and the suggested search found at least one result.
- **Headline:** "Did you mean helped", the share of searches with a suggestion that were helped. It is the only new tile, because it measures the visitor's success rather than the click [decisions.md].
- **Per query:** typed query → suggested text → shown, accepted, helped. A suggestion that is often shown but rarely accepted is the cue to block it or add a synonym. One that is accepted but not helped is the cue to fix content.

## Selected direction
The page keeps its existing patterns and gains nothing visually new.

### 1. Key metrics, Quality group
- **The tile:** one new `MetricTile` after Avg. click position, built from the `METRICS` entry below. Like the other rate tiles, it draws its trend, delta and sparkline from the same entry. Selecting it charts the rate on `TrendChart`, and the day table below the chart gets the same columns as for any rate.

  | Field | Value |
  |---|---|
  | id | `didYouMeanHelped` |
  | caption | "Did you mean helped" |
  | kind | `"rate"` |
  | higherIsBetter | `true` |
  | numerator | `didYouMeanHelpedSearches` |
  | denominator | `didYouMeanShownSearches` |
  | definition (also the tile's `title`) | "Share of searches with a Did you mean suggestion where the visitor took the suggestion and found results." |

- **Small numbers are shown as counts:** below the rate, where the delta sits, a low-emphasis line reads "{helped} of {shown} searches" whenever shown is under 30. At 30 or more, the delta shows as on the other tiles.
- **This is the only per-tile exception.** It needs one optional `detail` hook on `MetricTile`. Other metrics do not use it.
- **No suggestions shown in the period:** the value is "—", as the page already does for a rate with a zero denominator. The low-emphasis line reads "No suggestions shown".

### 2. Search terms card, new view
- **Toggle:** `NameToggleButtons` gains a fifth item after Slowest: label "Did you mean", title "Queries that got a Did you mean". It is sorted by Shown, highest first.
- **Columns for this view only.** The other four views keep their columns.

  | Column | Content |
  |---|---|
  | Query | The typed text, as in other views. |
  | Suggested | The suggestion shown most often for it in the period. If more than one was shown, append " +{n} more", with a `LabelWithTooltip` that lists them. |
  | Shown | Count, with a product-tone data bar scaled to the page's largest value. |
  | Accepted | "{rate}" over a good-tone bar, as accepted ÷ shown. |
  | Helped | "{rate}" over a good-tone bar, as helped ÷ shown. |
  | Actions | `RowActions`, the same menu as other views, plus "Block suggestion", which opens the existing block flow prefilled with the suggested text. |

- **Rates on small rows:** when Shown is under 10, the Accepted and Helped cells show counts ("2 of 3") instead of a bar.
- **"(other)" line:** it stays under the table and gains, in this view only, "{shown} more searches with a suggestion from queries below the reporting threshold".

### 3. States
- **Loading:** the existing `Spinner`, and the existing alerts for a failed or errored load.
- **No suggestion shown in the period:** the view's empty text reads "No search got a Did you mean suggestion in this period."
- **Did you mean is off for the index** (Did you mean below = 0): the empty text reads "Did you mean is off for this index. Turn it on in Index settings → Did you mean below." "Index settings" links to that page. The tile still reports past periods.
- **Period starts before measurement existed:** days before the upgrade have no shown searches, so the tile and trend show no value for them (null rate), never 0 %. The tile's tooltip adds "Measured since {first day with data}." when the period starts earlier.

## Scope and boundaries
- **Unchanged:** existing tiles, existing table views and their columns, Needs attention, Top items, Response time.
- **Visual rules:** only `@kentico/xperience-admin-components` components and tokens already used on this page (`MetricTile`, `NameToggleButtons`, `Table`, `LabelWithTooltip`, `RowActions`, `Spinner`, `NotificationBarAlert`). No new colors, no new chart type, no modal.
- **Anti-goals:**
  - no "Did you mean clicks" volume tile, which would reward clicks over success;
  - no per-source split in the UI;
  - no new page.

## Region and component map
```
Search reports (existing template)
├─ Key metrics (Card)
│  ├─ Volume group: Searches, Session-days (unchanged)
│  └─ Quality group: No-result rate, CTR, Conversion rate, Avg. click position, + Did you mean helped (MetricTile, optional detail line)
│     └─ TrendChart + day Table (unchanged components; charts the selected tile)
├─ Search terms (Card)
│  ├─ NameToggleButtons: Top · No results · Lowest CTR · Slowest · + Did you mean
│  ├─ Table, Did you mean view: Query · Suggested · Shown · Accepted · Helped · Actions
│  ├─ empty text / NotificationBarAlert / Spinner (existing)
│  ├─ RangeFooter (existing)
│  └─ LabelWithTooltip "(other)" line (+ suggestion count in this view)
└─ Needs attention, Top items, Response time (unchanged)
```

## Constraints for the builder
- **Data the UI needs from the server:**
  - per day: shown, accepted and helped counts in `KpiDay`/`SearchReportsDay`;
  - per typed query: the suggested text or texts plus the three counts.
  - Acceptance must therefore be attributed to the typed query that showed the suggestion, not to the suggested query's own row.
- **Accessibility:**
  - The tile keeps `aria-pressed` and the visually hidden definition.
  - The new column headers are plain text.
  - The " +{n} more" tooltip is reachable by keyboard, through `LabelWithTooltip`'s existing behavior.
- **Copy:** US English, sentence case, "Did you mean" without a question mark in labels.

## Open questions
- Should shown, accepted and helped also be split by source (popular searches against index terms) in the data, so this view can later filter by source?
