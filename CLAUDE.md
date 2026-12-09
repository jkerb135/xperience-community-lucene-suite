# XperienceCommunity.Lucene.Suite

Add-on NuGet packages for Xperience by Kentico sites that use `Kentico.Xperience.Lucene`. To implement a feature, use the `kentico-build:implement` skill with the code facts below. Each rule file's **Library mode** section applies.

## Code
Mode: library
Prefix: `XperienceCommunity.LuceneSuite` (widget identifiers `XperienceCommunity.LuceneSuite.<Name>`; CSS classes and data attributes `lucene-suite-*`)
Projects:
- Core `src/XperienceCommunity.Lucene.Suite`
- Admin `src/XperienceCommunity.Lucene.Suite.Admin` (React client in `Client/`, embedded in non-Debug builds)
- Widgets `src/XperienceCommunity.Lucene.Suite.Widgets` (Razor class library)
- Tests `tests/XperienceCommunity.Lucene.Suite.Tests` (xUnit, TestServer; `*DatabaseTests` need a local SQL database)
Resources: none yet. New widget admin strings use `{$lucenesuite.widget.<name>.<prop>.label|explain$}` from a `.resx` in the Widgets project. The existing widgets are exempted in `WidgetConventionTests`.
Foundation: n/a (library mode)
Exemplars:
- widget registrations and wrappers `src/XperienceCommunity.Lucene.Suite.Widgets/PageBuilder/LuceneSuiteWidgets.cs`
- public view component + builder `src/XperienceCommunity.Lucene.Suite.Widgets/Components/LuceneSuiteSearchBoxViewComponent.cs`
- view `src/XperienceCommunity.Lucene.Suite.Widgets/Views/Shared/Components/LuceneSuiteSearchBox/Default.cshtml`
- options provider `src/XperienceCommunity.Lucene.Suite.Widgets/PageBuilder/LuceneIndexOptionsProvider.cs`
- rendering tests `tests/XperienceCommunity.Lucene.Suite.Tests/SuiteWidgetsRenderingTests.cs`
Assets: plain ES modules and CSS in `src/XperienceCommunity.Lucene.Suite.Widgets/wwwroot` (no bundler), served from `~/_content/XperienceCommunity.Lucene.Suite.Widgets/`; node tests in `src/XperienceCommunity.Lucene.Suite.Widgets/js/*.test.mjs`
Public API: `PublicAPI.Shipped.txt` / `PublicAPI.Unshipped.txt` per project; new public members go in Unshipped
Docs: `docs/` (GitHub Pages); widget changes update `docs/widgets.md` (see the `update-docs` skill)
Limitations: `project-sidecar/docs/KNOWN-LIMITATIONS.md` (not in source control)
Checks: build `dotnet build XperienceCommunity.Lucene.Suite.slnx`; test `dotnet test XperienceCommunity.Lucene.Suite.slnx`; js `node --test "src/XperienceCommunity.Lucene.Suite.Widgets/js/*.test.mjs"`
