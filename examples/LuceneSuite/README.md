# Heartwood Supply: Lucene Suite example store

An invented woodturning supply shop with a journal, built on Xperience by Kentico to show every Lucene Suite feature. The guide is [Example store](../../docs/example-store.md) in the docs.

## Run it

1. Create the database and restore the objects and content from `App_Data/CIRepository`. The database name comes from `ConnectionStrings:CMSConnectionString` in `appsettings.json` (`xbyk_lucene_suite`).

   ```powershell
   ./restore.ps1 -LicenseFile <path to license.txt> -AdminPassword <password>
   ```

   To restore into a database that already exists, run `./restore.ps1` without parameters. The restore deletes objects that are not in the repository.
2. Add `127.0.0.1 heartwood.localhost` to your hosts file if your system does not resolve `*.localhost` names.
3. Run the site and open `http://heartwood.localhost:41413`. The admin is at `/admin`.

   ```bash
   dotnet run
   ```

The Heartwood index is rebuilt on first start when it is empty.

To use the Management API and the Component Registry MCP endpoint (`/mcp`), which the `seed/` scripts and coding agents call, set the `XBYK_MANAGEMENT_SECRET` environment variable (32+ characters) and run in Development. Without it both stay off.

## Folders

| Folder | Holds |
|---|---|
| `Search/` | The indexing strategy, Suite registration, prefix query factory and the startup index rebuild |
| `Features/` | Page controllers, the four coded search interfaces, the autocomplete and Page Builder components |
| `Views/` | Razor views, including the override of the Suite's results view |
| `wwwroot/` | The End Grain stylesheet, fonts and the autocomplete and search-page scripts |
| `seed/` | Python scripts that built the content model and content through the Management API |
| `App_Data/CIRepository` | The Continuous Integration repository the database is restored from |

## Design records

- `PRODUCT.md` and `context-heartwood.md`: who the store is for and what it must show.
- `DESIGN.md`: the End Grain design system.
- `decisions.md`: decisions someone might reopen.
- `DOCS-BRIDGE.md`: where the Kentico or Suite docs were missing or wrong while building this.
