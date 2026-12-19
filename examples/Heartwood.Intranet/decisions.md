## 2026-12-18 · The intranet is a working sibling of End Grain
- Decided by: Claude, default
- Why: Both sites belong to one fictional company; sharing palette and type makes that legible, while denser spacing and no photography mark it as a staff tool.
- Rejected: Reusing the storefront layout unchanged (reads as a shop); a separate visual identity (two brands for one company).
- Rests on: examples/LuceneSuite/DESIGN.md; context-intranet.md, Users.

## 2026-12-18 · The header shows the signed-in member's own roles
- Decided by: Claude, default
- Why: Secured search is only explainable when the member can see which roles the site applied to their results.
- Rejected: User name only, as before (the difference between members stays invisible on the page).
- Rests on: context-intranet.md, Success.

## 2026-12-18 · The search page states whose results they are, instead of labeling each item's access
- Decided by: Claude, default
- Why: Hits carry only title, summary and URL, and a page's member roles are not read in the page view; a scope line under the search box ("pages and documents open to hr.admin", or "public pages only" when signed out) plus the roles in the header explain the difference between members without new index fields.
- Rejected: An access label on every hit and page (needs the access projected into hits and the page's roles read per request, a change to the search code rather than the design).
- Rests on: Search/IntranetDocument.cs and wwwroot/js/intranet-search.js (hit fields); context-intranet.md, Success.

## 2026-12-18 · Artifacts for this pass
- Decided by: Claude, default
- Why: The intranet has five screens on existing markup; an impeccable shape and build covers them without a separate journey or wireframe.
- Rejected: Journey and wireframe artifacts (no new flow; the routes exist).
- Rests on: the user's request, 2026-12-18 ("run the design pass").
