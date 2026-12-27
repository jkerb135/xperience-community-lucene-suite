---
name: update-docs
description: Update and ship the GitHub Pages docs (docs/) after a PAUL phase completes. Run during UNIFY of every phase, or when the user asks to refresh/publish docs.
---

# update-docs

Keeps `docs/` (Jekyll + just-the-docs, deployed by `.github/workflows/docs.yml` on push to `main`) in step with the code.

## Steps

1. **Scope the change.** Read the phase's PLAN/SUMMARY under `.paul/phases/` and `git diff --stat <phase-start>..HEAD -- src/`. List user-visible changes: new/changed public API, `LuceneSuite:*` settings, admin UI pages, widgets/endpoints, DB schema version, activity types. Internal-only phases: report "no doc impact" and stop.
2. **Map to pages.** Edit the page that owns the change; add a new page only for a new feature area (front matter `title`, `parent`, `nav_order`), and add it to this list.
   - Setup and the overview: `getting-started`, `layers` (How the pieces fit: update its snippet when a quoted Heartwood file changes), `example-store`, `example-store-scenarios`.
   - Indexing and searches in code: `typed-documents`, `registered-filters`, `search-endpoint`, `custom-search-code`. Meaning and recommendations: `semantic-search`, `related-items`.
   - Rules in code and custom rule types: `rules-in-code`. Ranking methods for A/B tests and Index settings: `ranking-methods`.
   - Page Builder widgets: `widgets`. Tag helpers, HTML helper, markup overrides, scripts and styles: `components`. Search box suggestions and Did you mean UI: `suggestions-ui`. Events, suggest and Did you mean endpoints: `endpoints`.
   - Browser: `javascript`, `javascript-server-pages`, `autocomplete`.
   - Settings and languages: `configuration`, `localization`.
   - Analytics: `analytics-from-code`, `analytics-client-contract`, `public-api`, `demo-data`. Dashboards of XperienceCommunity.Reporting: `search-dashboard`.
   - Chat models: `ai-functions` (the `SuiteAiFunctions` list, its privacy and its errors), `chat-features` (natural-language filters: conditions, what is sent, the interpretation notice; AI review: what each review sends and keeps; `LuceneSuite:Chat` settings), `mcp-server` (the MCP package: register and map with a policy, startup checks, other MCP servers, client setup, rate limiting, privacy, the example store's endpoint).
   - Marketers: `marketers` (the task list), `rules-and-synonyms`, `index-settings` (every field of the Index settings page, its default and range), `searches`, `suggestions`, `activities`, `ab-tests` (A/B tests: create, query tester variant, start, results, stop, apply, delete), `search-reports`, `insights`.
3. **Write from source.** Delegate to the `doc-specialist` agent for anything beyond a few lines. Document only what the code does; verify signatures and defaults by reading source. Samples must compile; check in `project-sidecar/scratch/` (gitignored) and delete afterwards. Update `analytics-test-vectors.json` only if the contract changed.
4. **Screenshots.** Retake storefront screenshots with `node .claude/skills/update-docs/capture.mjs .claude/skills/update-docs/shots/<page>.json --profile-root <scratch folder>` while the example site runs (`--only <name>` retakes one). Shot lists live in `.claude/skills/update-docs/shots/`, one per page; each shot names its URL, its PNG under `docs/assets/images/<page>/` and its viewport: `desktop` (1440×900, saved at 0.75 scale) for every scenario, `mobile` (390×844) where the layout changes. The script runs headless Chrome or Edge with a throwaway profile, accepts only `localhost` and `*.localhost` URLs, and exits non-zero naming the shot whose selector is missing or whose page answered with an HTTP status of 400 or more. Open every PNG before embedding it; keep each under 400 KB, embed it once in the section that describes it with alt text that says what it shows, and delete PNGs no page uses. Shots show demo data only: no signed-in user, no real names, no admin chrome. Steps never click a consent, cookie or tracking control; a banner covering the page is reported, not accepted.
   - **Admin screens** (`shots/admin.json`) need a signed-in user. Add `--sign-in <admin URL> <selector>`: the script opens a visible browser window on that localhost URL and waits up to 10 minutes for the selector, which only a signed-in admin page has. Tell the user the window is up; **the user signs in themselves**. For the local Heartwood site, add `--sign-in-as administrator HEARTWOOD_ADMIN_PASSWORD` instead: the script runs headless and types that environment variable's value into the local sign-in form. Name the variable only; never print, store or ask for its value, and never use it on another site. No agent or script reads, stores or logs a cookie or token. The window starts with password saving, autofill and sync off, no shot is taken before the selector appears, and the profile with the session is deleted at the end, also after a failure or a timeout (the run then exits non-zero naming the wait) and when the console window is closed. If the script is killed (Task Manager, `kill -9`), the browser closes by itself and the folder `capture-profile-…` stays until the next run with the same `--profile-root`, which deletes it; delete it by hand when no run follows. To load the variable in PowerShell: `$env:HEARTWOOD_ADMIN_PASSWORD = [Environment]::GetEnvironmentVariable('HEARTWOOD_ADMIN_PASSWORD', 'User')`. The URLs in `admin.json` hold the ids of the database the shots were last taken from, so check them before a run: after a fresh restore, open the same page in the admin and copy its ids from the address bar. The index id is the number in `/admin/site-search/indexes/<index id>/…` (**Site search → Indexes → Heartwood**), the search id the last number in `/admin/site-search/indexes/<index id>/searches/<search id>` (its **Searches** tab → *Journal finder*), and the role id the number in `/admin/roles/list/<role id>/permissions` (**Role management** → **Search editor**). Every admin shot clips to the content area below the admin's top bar and right of its application menu (`clip` with `"descendants": false` on the content container, or a form section or panel), so the signed-in user's name and avatar never appear; the user menu is listed under `redact` as a fallback, which paints matched elements over. A shot that would still show a user name, email or avatar is retaken or left out.
5. **Check.** Run `python .claude/skills/update-docs/check-links.py docs` and fix everything it reports until it prints "no findings" (exit 0). It checks front matter (`title`, `parent` naming a page title, unique `nav_order` within a parent) and every relative link, image and heading anchor in the exact letter case GitHub Pages needs, links that leave `docs/`, and images under `docs/assets/` that nothing uses; `--self-test` checks its rules. Then make sure no page documents a setting or API that no longer exists (grep the names).
6. **Ship.** Commit only `docs/` (and `.github/workflows/docs.yml` if touched) as `docs(<phase>): <summary>`. Never push; the user pushes. Tell them the commit is ready and that Pages redeploys once it reaches `main`. Never include unrelated files.
7. **Record.** Note "docs updated" (pages touched) or "no doc impact" in the phase SUMMARY / STATE.md.

## Writing rules

Every page follows these. Check each touched page against them before step 6.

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
