# Lucene Suite Search reports: Did you mean measurement

## Users
- **Who:** marketers or search owners of an Xperience by Kentico site. They open **Site search → Indexes → (index) → Search reports**, usually weekly or after a content or rules change, on a desktop browser inside the Kentico admin.
- **Their job here:** answer "is site search helping visitors find things?", then act in the same admin. The actions are adding a synonym, blocking a suggestion, fixing content, or changing an index setting. They are not analysts: they read tiles, trends and a ranked table, not raw data.
- **Today:**
  - Did you mean has been live since 18-01, but marketers cannot see whether it is ever shown, clicked, or leads to results.
  - The only signal is a later ordinary search for the suggested text, which the reports cannot tell apart from a typed one [docs/suggestions.md, "Nothing is recorded about suggestions"].
- **Conditions that change a decision:**
  - Low traffic per query: most typed misspellings occur a few times a month. Rates on small counts swing, and queries below the surfacing threshold fold into "(other)".
  - The marketer cannot see visitors, only aggregates.

## Product
- **The page:** Search reports already holds:
  - a Key metrics panel with a Volume group (searches, session days) and a Quality group (no-result rate, click-through rate, conversion rate, average click position); selecting a tile charts it on the trend with deltas against the previous period;
  - a queries table with per-query rates;
  - Needs attention insights;
  - Top items.
- **The data** comes from the daily rollup (SearchDaily). The admin UI is a React client built on Kentico's admin components (`@kentico/xperience-admin-components`, reference kit https://github.com/Kentico/xperience-by-kentico-admin-design-components).

## Constraints
- **Native look:** the change must look like the rest of the Kentico admin. Use only admin components and tokens, and reuse the existing tile, trend and table patterns of this page.
- **Daily aggregates only:** raw events are kept 48 hours, daily rows 762 days. Low-volume queries fold into "(other)", so every new counter must survive that fold.
- **One schema step** (installer version 13), with add-only columns on SearchEvent and SearchDaily.
- **Custom UIs:** a site with its own search UI must be able to report Did you mean too, through a documented public request flag and URL parameter.

## Ethical stance
- **Privacy:** nothing new identifies a visitor. Only a boolean and, at most, a suggestion text passed through the existing query scrubber. No IP, no user agent, no new cookie [docs/analytics-client-contract.md §4].
- **Measure success, not engagement:** the headline rate rewards suggestions that help visitors find something, not clicks for their own sake. A suggestion that is clicked but leads nowhere counts against quality.
- **Honest small numbers:** a rate is shown with the counts it comes from, so a 100 % rate from one click is not read as a trend.

## Success
- **The headline answer:** within one screen, a marketer can say whether Did you mean helps visitors on this index, from a rate and its trend.
- **Per-query action:** they can find the typed queries that got a suggestion and see whether visitors took it, and so decide per query: add a synonym, block the suggestion, or fix content.
- **For the Suite:** the data is enough to decide later whether index-term spelling corrections need a quality floor.

## Open questions
- Should shown and accepted be split by source (popular searches against index terms)? It doubles the counters, and only the split shows whether index-term corrections such as "Colom bia" → "color bia" are ever taken.
