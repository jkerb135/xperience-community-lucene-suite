# Heartwood Supply: Lucene Suite example store

An invented woodturning supply shop with a journal, built on Xperience by Kentico to show every Lucene Suite feature. The guide is [Example store](../../docs/example-store.md) in the docs.

## Run it

You need the .NET 10 SDK, Node.js, a local SQL Server and an Xperience license key in a text file. [Run it](../../docs/example-store.md#run-it) in the docs has every step, including the admin client's dev server, which the Site search admin pages need. In short, in Windows PowerShell from this folder:

1. Create the database and restore the objects and content from `App_Data/CIRepository`. The server and the database name come from `ConnectionStrings:CMSConnectionString` in `appsettings.json`.

   ```powershell
   powershell -ExecutionPolicy Bypass -File restore.ps1 -LicenseFile "<path to license.txt>" -AdminPassword "<password>"
   ```

2. Run the site and wait until `http://heartwood.localhost:41413/search?q=bowl` lists products. The first start builds the Heartwood index in the background.

   ```powershell
   dotnet run
   ```

3. Add 60 days of demo search history (the site may keep running).

   ```powershell
   dotnet run --project ../../tools/XperienceCommunity.Lucene.Suite.Seeder -- --heartwood-example
   ```

The admin is at `/admin`; sign in as `administrator` with the password you gave. To restore into a database that already exists, see [Restore the example database](../../docs/example-store.md#restore-the-example-database): the restore deletes objects that are not in the repository.

To use the Management API and the Component Registry MCP endpoint (`/mcp`), which the `seed/` scripts and coding agents call, set the `XBYK_MANAGEMENT_SECRET` environment variable (32+ characters) and run in Development. Without it both stay off.

To try semantic search and the chat features with local models, start Ollama with Docker from this folder:

```powershell
docker compose up -d
```

It serves Ollama on `localhost:11434` (this machine only) and pulls `nomic-embed-text` and `qwen3:8b` (about 5.5 GB together; the first start waits for the download). With an NVIDIA GPU, start it with `docker compose -f docker-compose.yml -f docker-compose.gpu.yml up -d` instead, so the models run on the GPU; this needs Docker Desktop's WSL 2 backend on Windows. Without it Ollama runs on the CPU. The models stay in the `heartwood-ai_ollama` volume. Then start the store with `Heartwood__Ollama__Enabled=true` and rebuild the Heartwood index ([Semantic search › Example: Ollama](../../docs/semantic-search.md#example-ollama)). To pull other models, set `EMBEDDING_MODEL` or `CHAT_MODEL` before `docker compose up -d`, and set `Heartwood__Ollama__Model` or `Heartwood__Ollama__ChatModel` to match. Stop it with `docker compose down`; add `-v` to delete the models too.

With Ollama on, the store also registers a chat client for `qwen3:8b` ([Chat features › Example: Ollama](../../docs/chat-features.md#example-ollama)). The chat features stay off until you turn them on for the index: in the admin, open **Site search → Indexes → Heartwood → Index settings** and turn on

- **Turn sentence-like searches into filters** (section **Filters**) for searches such as *a hart mallet under 50 dollars*, and
- **Allow AI review in Search reports** (section **AI review**) for **Review with AI** in Search reports and **Draft with AI** on the Relevance page.

Saving writes the index settings to the CI repository, so don't commit that change unless the example should ship with them on. A local model is slow: its first answer waits while the model loads, and an AI review on llama3.2 on a CPU takes about 45 seconds. Raise the timeouts when you start the store, for example `LuceneSuite__Chat__Timeout=00:00:10` (a search waits this long before running as typed) and `LuceneSuite__Chat__ReviewTimeout=00:02:00` (AI review and Draft with AI).

To answer the chat features with Claude Haiku 5.5 instead of `qwen3:8b`, also set `Heartwood__Anthropic__Enabled=true` and your Anthropic API key in user secrets as `Heartwood:Anthropic:ApiKey` (or in `ANTHROPIC_API_KEY`); Ollama keeps making the embeddings. Masked search text and public page text then go to Anthropic ([Example store scenarios › Chat features from Claude](../../docs/example-store-scenarios.md#chat-features-from-claude)).

To let an AI assistant read the Suite's search reports, synonyms and rules, set `Heartwood__Mcp__Key` and run in Development: the Suite's MCP endpoint is then at `/lucene-suite/mcp`, behind that key as a bearer token ([MCP server › On the example store](../../docs/mcp-server.md#on-the-example-store)).

## German pages

A demo German translation, not reviewed by a native speaker, runs at the `/de/` prefix:

- `/de/search` and `/de/find-an-article`
- `/de/journal`, `/de/journal/your-first-bowl` and `/de/journal/sharpening-a-bowl-gouge`
- `/de/shop/turning-blanks` and its four products

Every other `/de/` URL, such as `/de/shop`, falls back to the English page, with German strings, prices and dates. The walkthrough is [Localization › Heartwood in German](../../docs/localization.md#heartwood-in-german).

## British English pages

British English (`en-GB`) has its own index, `HeartwoodUK`, with prices in pounds and British spelling synonyms. On a restored database run `seed/model.py` first: it adds the GBP price field to the product type and leaves the rest as it is. Then `seed/british.py` creates the language, the `en-GB` variants of the products, product pages, journal articles and search page; restart the site afterwards so it creates the index. Every `/en-GB/` page without a variant falls back to the English page. The footer's language switch moves a page, and its search text, to another language. The walkthrough is [British English store](../../docs/example-store-scenarios.md#british-english-store).

## Folders

| Folder | Holds |
|---|---|
| `Indexing/` | The typed document, the indexing strategy and the startup index rebuild |
| `Features/` | Page controllers, the five coded search interfaces (MVC, tag helpers, htmx, JavaScript and sections), filter search, quick order, the wishlist and the Page Builder components; `Features/Search/Setup/` holds the Suite registration, the declared searches, the search service, the hit projectors and the year filter; `Features/Search/Rules/` holds the store's own rule condition and action and the rule it creates on startup |
| `Development/` | Management API and MCP registration, on in Development only |
| `Resources/` | The German wording of the Suite's visitor strings, and the English admin strings of the store's rule condition and action |
| `Models/` | Content type classes and the reusable field schema interface generated by Kentico |
| `Views/` | Razor views, including the rule output view, the hit templates and the year filter the Suite renders (`Views/Shared/LuceneSuite/`) |
| `wwwroot/` | The End Grain stylesheet, fonts and the autocomplete and search-page scripts |
| `seed/` | Python scripts that built the content model and content through the Management API; `restore.ps1` restores the result, so a restored database does not need them, except for the British English pages; `intranet.py` creates the intranet example's channel, page type and pages, and its staff document type with two PDF documents; `british.py` creates the British English language and its variants |
| `App_Data/CIRepository` | The Continuous Integration repository the database is restored from |

## Regenerate the content type classes

Stop the site, then run Kentico's code generator from this folder. The content types are named `Heartwood.*`, so without `--namespace` the generator would put the classes in the `Heartwood` namespace and the default folder; the site expects `Heartwood.Models` under `Models/`.

```bash
dotnet run --no-build -- --kxp-codegen --type "PageContentTypes" --namespace "Heartwood.Models" --location "Models/{type}/{name}" --skip-confirmation
dotnet run --no-build -- --kxp-codegen --type "ReusableContentTypes" --namespace "Heartwood.Models" --location "Models/{type}/{name}" --skip-confirmation
dotnet run --no-build -- --kxp-codegen --type "ReusableFieldSchemas" --namespace "Heartwood.Models" --location "Models/{type}/{name}" --skip-confirmation
```

## Design records

- `PRODUCT.md` and `context-heartwood.md`: who the store is for and what it must show.
- `DESIGN.md`: the End Grain design system.
- `decisions.md`: decisions someone might reopen.
- `DOCS-BRIDGE.md`: what Kentico's docs left out while building this.
