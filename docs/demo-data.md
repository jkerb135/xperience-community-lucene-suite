---
title: Demo search history
parent: Developers
nav_order: 110
---

# Demo search history

Fill the Search reports, Search insights and suggestions of a development or demo database with plausible history, before real traffic exists. The seeder is a console project in the repository, `tools/XperienceCommunity.Lucene.Suite.Seeder`; nothing from it ships in a package.

## Run the seeder

For the [example store](example-store#restore-the-example-database), from the repository root:

```powershell
dotnet run --project tools/XperienceCommunity.Lucene.Suite.Seeder -- --heartwood-example
```

It reads the connection string from `examples/LuceneSuite/appsettings.json` and the search texts from the Heartwood index.

For any other database, put the connection string in an environment variable, so it never appears on a command line, and confirm the database name:

```powershell
$env:LUCENESUITE_SEED_CONNECTIONSTRING = "Data Source=localhost;Initial Catalog=XbkDemo;Integrated Security=True;TrustServerCertificate=True"
dotnet run --project tools/XperienceCommunity.Lucene.Suite.Seeder -- --index DancingGoatSample --confirm XbkDemo
```

The output names the seeded range and the exact `--clear` value that removes it again. Without options the seeder prints its usage.

## Seeder options

| Option | Meaning |
|---|---|
| `--heartwood-example` | Seed the example store: its database, the Heartwood index and that index's titles. Needs no other option |
| `--index <name>` | Index name the rows are written for |
| `--confirm <database>` | Must equal the target's database name, for seed and clear alike (not needed with `--heartwood-example`) |
| `--index-path <folder>` | Optional: the index folder (e.g. `App_Data/LuceneSearch/<index>`); the newest `i-g*` generation is read, read-only. The seeder stops and writes nothing when the folder holds no index, or when no document in it has a title. Without it, a built-in coffee-shop list is used |
| `--title-field <name>` | Stored title field read from `--index-path` (default `Title`) |
| `--days <n>` | Days to seed (default 60, at most 400) |
| `--per-day <n>` | Searches per weekday (default 150; weekends get half) |
| `--random <n>` | Random seed (default 2026) |
| `--clear <from..to>` | `yyyy-MM-dd..yyyy-MM-dd`: delete the index's rows in that range instead of seeding |

## How the seeder builds the data

- It generates raw searches the way the [Analytics client contract](analytics-client-contract) describes them: as-you-type rows, paging, sessions, clicks weighted toward the top results, conversions, typos, off-topic queries and log-normal latency.
- A typo shows a Did you mean suggestion (its correct text) when the suggestion finds more results, as the live result check requires: 70% from popular searches, 30% from index terms. About 45% of them are followed by a search for the suggestion, so the [Did you mean helped tile and view](search-reports#did-you-mean) have data.
- It rolls each day with the real rollup engine, so the stored numbers are what the same traffic would have produced live.
- Search texts and clicked items come from the stored titles of a Lucene index, or from a built-in coffee-shop list when no index path is given.
- Each search carries a content language, as the site records it. When the index lists several languages in the database (its **Indexed Languages**), a search is in the language of the document its text comes from (the document's stored `LanguageName`). A search whose text comes from no document, such as a browse, an off-topic query or a text of the built-in list, is in one of the listed languages, picked in their shares of the index's documents (in equal shares when no document has a language). So each language gets searches with and without results. When it lists one language, searches carry none. [Query suggestions](suggestions#on-an-index-with-several-languages) on an index with several languages offer only searches that carry a language.

## What the seeder writes

- Only `LuceneSuite_SearchDaily` and `LuceneSuite_ItemDaily` rows for the given index, and only on days that are empty and that the rollup job will never roll. The range is the N days ending before the earliest of: today (UTC), watermark + 1, the earliest raw search day, and the index's first `SearchDaily` day.
- When the rollup job has not rolled any day yet (no watermark), it sets the watermark to the day before the job's first day: the earliest raw search day, or today when there is none. The reports then show every seeded day as final, including history seeded earlier, and the job still rolls every live day. An existing watermark is left as it is.
- It never touches the raw tables or other indexes.
- It holds the rollup lock while it runs and writes in one serializable transaction.
- It does not initialize Kentico against the target database; it uses plain SQL.

## Development and demo databases only

- Seeded rows carry no marker. Clear deletes everything in the range you give it, including "(other)" rows that retention later folds into those days.
- History seeded by an earlier version carries no language, so on an index with several languages it feeds no suggestions. Clear its range with `--clear`, then seed again: the new rows go into the days before the earliest history that remains.
- Seeded history counts toward the surfacing threshold of real queries with the same text, so real queries can surface, and later feed suggestions, on less real evidence.

Never seed a production database.

### Related pages

- [Search reports](search-reports)
- [Analytics client contract](analytics-client-contract)
- [Configuration](configuration#analytics)
