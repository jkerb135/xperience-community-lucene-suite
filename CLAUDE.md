# XperienceCommunity.Lucene.Suite

Add-on NuGet packages for Xperience by Kentico sites that use `Kentico.Xperience.Lucene`. To implement a feature, use the `kentico-build:implement` skill with the code facts below. Each rule file's **Library mode** section applies.

## Code
Mode: library
Prefix: `XperienceCommunity.LuceneSuite` (widget identifiers `XperienceCommunity.LuceneSuite.<Name>`; CSS classes and data attributes `lucene-suite-*`)
Projects:
- Core `src/XperienceCommunity.Lucene.Suite`
- Admin `src/XperienceCommunity.Lucene.Suite.Admin` (React client in `Client/`, embedded in non-Debug builds)
- Widgets `src/XperienceCommunity.Lucene.Suite.Widgets` (Razor class library)
- Pdf `src/XperienceCommunity.Lucene.Suite.Pdf` (PDF text reading for `SuiteAssetText`, on PdfPig)
- Reporting `src/XperienceCommunity.Lucene.Suite.Reporting` (search data sources, widgets, filter and the **Search overview** dashboard for XperienceCommunity.Reporting)
- Tests `tests/XperienceCommunity.Lucene.Suite.Tests` (xUnit, TestServer; `*DatabaseTests` need a local SQL database)
- Seeder `tools/XperienceCommunity.Lucene.Suite.Seeder` (dev-only console app, not packed: demo search history, `-- --heartwood-example` for the example store)
Resources: widget admin strings use `{$lucenesuite.widget.<name>.<prop>.label|explain$}` keys from `src/XperienceCommunity.Lucene.Suite.Widgets/Resources/LuceneSuiteWidgetResources.resx` (registered for the builder in English); `WidgetConventionTests` checks every key exists and none is unused.
Foundation: n/a (library mode)
Exemplars:
- layout: one folder per component (widget, section, page template, view component, tag helper, admin form component) holding its class, properties, view model and view; never several components in one file. `PageBuilder/LuceneSuiteWidgets.cs`, `Components/LuceneSuiteSearchTagHelpers.cs` and the Admin `Rules/RuleFormComponents.cs` still pack several and are split by a backlog task; don't copy that shape
- widget registration, properties and wrapper `src/XperienceCommunity.Lucene.Suite.Widgets/PageBuilder/LuceneSuiteWidgets.cs` (the search box widget)
- tag helper + model `src/XperienceCommunity.Lucene.Suite.Widgets/Components/LuceneSuiteSearchTagHelpers.cs` (`LuceneSuiteSearchBoxTagHelper`) with `Components/LuceneSuiteSearchBoxModel.cs`
- view `src/XperienceCommunity.Lucene.Suite.Widgets/Views/Shared/LuceneSuite/SearchBox.cshtml`
- options provider `src/XperienceCommunity.Lucene.Suite.Widgets/PageBuilder/LuceneSuiteSearchOptionsProvider.cs`
- rendering tests `tests/XperienceCommunity.Lucene.Suite.Tests/SuiteSearchComponentsTests.cs` and goldens `SuiteSearchGoldenMarkupTests.cs`
Assets: TypeScript and SCSS sources in `src/XperienceCommunity.Lucene.Suite.Widgets/Client/src`, compiled per file by `npm run build` in `Client` (and by every build except Debug without `Client/node_modules`) to plain ES modules, typings and CSS in `src/XperienceCommunity.Lucene.Suite.Widgets/wwwroot` (no bundler; committed, never edited by hand), served from `~/_content/XperienceCommunity.Lucene.Suite.Widgets/`; node tests in `src/XperienceCommunity.Lucene.Suite.Widgets/Client/test/*.test.ts`
Admin UI: @docs/design-system.md governs `src/XperienceCommunity.Lucene.Suite.Admin/Client/src` (rule `.claude/rules/ui-standards.md`); run `/design-review` after every change there. Not the Widgets client.
Public API: `PublicAPI.Shipped.txt` / `PublicAPI.Unshipped.txt` per project; new public members go in Unshipped
Docs: `docs/` (GitHub Pages); the `update-docs` skill maps each change to its page (widget changes span `widgets`, `components`, `suggestions-ui` and `endpoints`)
Limitations: `project-sidecar/docs/KNOWN-LIMITATIONS.md` (not in source control)
Checks: build `dotnet build XperienceCommunity.Lucene.Suite.slnx`; test `dotnet test XperienceCommunity.Lucene.Suite.slnx`; js `node --test "src/XperienceCommunity.Lucene.Suite.Widgets/Client/test/*.test.ts" "src/XperienceCommunity.Lucene.Suite.Admin/Client/src/**/*.test.ts" "examples/LuceneSuite/wwwroot/js/*.test.mjs" "examples/Heartwood.Intranet/wwwroot/js/*.test.mjs"`
