---
name: update-docs
description: Update and ship the GitHub Pages docs (docs/) after a PAUL phase completes. Run during UNIFY of every phase, or when the user asks to refresh/publish docs.
---

# update-docs

Keeps `docs/` (Jekyll + just-the-docs, deployed by `.github/workflows/docs.yml` on push to `main`) in step with the code.

## Steps

1. **Scope the change.** Read the phase's PLAN/SUMMARY under `.paul/phases/` and `git diff --stat <phase-start>..HEAD -- src/`. List user-visible changes: new/changed public API, `LuceneSuite:*` settings, admin UI pages, widgets/endpoints, DB schema version, activity types. Internal-only phases: report "no doc impact" and stop.
2. **Map to pages.** `getting-started`, `configuration`, `rules-and-synonyms`, `widgets`, `samples`, `suggestions`, `activities`, `search-reports`, `analytics-client-contract`. Edit the existing page; add a new page only for a new feature area (front matter `title`, `nav_order`).
3. **Write from source.** Delegate to the `doc-specialist` agent for anything beyond a few lines. Document only what the code does; verify signatures and defaults by reading source. Samples must compile; check in `project-sidecar/scratch/` (gitignored) and delete afterwards. Update `analytics-test-vectors.json` only if the contract changed.
4. **Check.** Every `docs/*.md` has front matter; relative links resolve; no page documents a setting or API that no longer exists (grep the names).
5. **Ship.** Commit only `docs/` (and `.github/workflows/docs.yml` if touched) as `docs(<phase>): <summary>`. Never push; the user pushes. Tell them the commit is ready and that Pages redeploys once it reaches `main`. Never include unrelated files.
6. **Record.** Note "docs updated" (pages touched) or "no doc impact" in the phase SUMMARY / STATE.md.

## Writing rules

Every page follows these. Check each touched page against them before step 5.

1. **No instruction without its steps.** A sentence that tells the reader to do something ("exclude", "customize", "configure", "consider", "either … or …") says exactly how, on the page or through a link to the section that does:
   - where the change is made (file and member, or admin application → tab → field);
   - the exact code, setting or clicks, with the real API name checked against the Kentico API reference or the Suite source;
   - what the reader sees when it worked.

   Offer two options only when both have steps; otherwise give one. If no supported mechanism exists, say so plainly. Do not hint at one.
   - Wrong: "If visitors might type personal data into the search box, either exclude the results page from page-visit logging or customize Kentico's activity URL handling for it."
   - Right: name the mechanism (`ActivityLoggingScriptV2(logPageVisit: false)` when the request carries the search query parameter `q`), show the layout code, and say what stops being logged (*Page visit* and *Landing page* for those requests).
2. **Marketers pages hold no code.** Pages under `parent: Marketers` describe admin screens, report meanings and outcomes. When a marketer task needs code, configuration files or commands, the code lives on a Developers page. The marketer page says in plain words what a developer changes and why, in a callout:

   ```markdown
   Hiding this from the activity log needs a change in the site's code.
   [Ask a developer to set up search-page privacy](configuration#search-page-privacy).
   {: .developer }
   ```

   The link goes to the exact section, never to a page top.
3. **One home per fact.** A setting, API or procedure is documented once. Other pages link to that section.
4. **Defaults and limits are exact.** Write the value (`30 days`, `250 characters`), never "a while" or "reasonable".

## Do not
- Rewrite pages the phase did not affect.
- Push, or publish `.paul/` or `project-sidecar/` content.
