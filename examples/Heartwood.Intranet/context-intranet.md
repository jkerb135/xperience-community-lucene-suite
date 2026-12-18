# Heartwood intranet: secured search example

## Users
- **Xperience developers evaluating secured search.** They run the intranet beside Heartwood, sign in as each demo member in turn and compare what the same query returns. They need each member's view of the site to differ visibly, and the reason for the difference (the member's roles, the item's access) to be readable on the page without opening the admin.
- **Staff of Heartwood Supply, as role-played by those developers.** Three members: `hr.admin` (role HRAdmin), `billing.admin` (role BillingAdmin) and `staff` (no role). They come to find a procedure, a policy page or a document such as the grievance procedure or the workshop safety checklist, usually by typing a topic word ("payroll", "sabbatical", "spindle lock").
- **Visitors who are not signed in.** They see only public pages and are sent to sign in when they open a secured page.

## Product
- A second example site in the Lucene Suite repository, `examples/Heartwood.Intranet` (port 41435, website channel `HeartwoodIntranet`), on the same database as Heartwood.
- Screens: sign-in, a content page, the search page with a Pages section and a Documents section from one federated request, the paged single-search pages `/search/pages` and `/search/documents`, and the access denied page (status 403).
- Content: eight pages secured by member role and two Content hub documents with PDF files, created by `examples/LuceneSuite/seed/intranet.py` [example-store.md, Intranet example].
- The look is a working sibling of Heartwood's End Grain storefront: the same palette and type families, set denser, with no product photography [examples/LuceneSuite/DESIGN.md].

## Constraints
- Sample code inside a library repository: no new packages, plain CSS and ES modules, no bundler.
- Each Suite feature the intranet shows stays in one place in the code, readable beside the page that shows it.
- The pages render with the Suite's tag helpers and the existing scripts `intranet-search.js` and `intranet-federated.js`; markup hooks (`data-intranet-*`) and the tag helpers' output stay as they are.
- Localhost only. Screenshots in `docs/assets/images/intranet/` show the demo members only.

## Ethical stance
- A member sees which of their own roles the site knows, so the results they get are explainable; nothing about another member is shown.
- The search page states whose results they are (the signed-in member, or public pages only when signed out); a secured item the member may not open is never listed, counted or hinted at in search.
- The access denied page says what happened and offers the next step (sign in as another member, go to search, go home); it never reveals the title or contents of the page that was refused.
- The sign-in form states the attempt limit only when it is reached, in plain words, with the wait time.

## Success
- Signing in as `hr.admin` and then `staff`, a developer sees the same search for "mediation panel" return the grievance procedure for the first and nothing for the second, and can tell why from the roles in the header and the scope line under the search box.
- Every screen reads as part of one product with Heartwood, and as a staff tool rather than a shop.
- Sign-in, search, the Did you mean link and paging work with the keyboard alone and are announced by screen readers (WCAG 2.2 AA).
- Every screen holds at 360 px and at 1280 px.

## Open questions
- Should the intranet home page list the pages the member can open, as a second way in besides search?
