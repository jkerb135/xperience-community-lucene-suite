---
name: design-review
description: Audit changed Admin client UI files against docs/design-system.md (tokens, imports, states, accessibility), fix violations, then typecheck and test. Run after any change under src/XperienceCommunity.Lucene.Suite.Admin/Client/src.
---

# design-review

Scope: `src/XperienceCommunity.Lucene.Suite.Admin/Client/src/**/*.{tsx,ts,css}`. Skip `*.test.ts` and logic-only `*.ts`.

## 1. Load the standard
Read `docs/design-system.md` and `.claude/rules/ui-standards.md`.

## 2. Collect files
```bash
git diff --name-only HEAD -- src/XperienceCommunity.Lucene.Suite.Admin/Client/src
git ls-files --others --exclude-standard -- src/XperienceCommunity.Lucene.Suite.Admin/Client/src
```
Argument given (path or `all`) overrides this list. None in scope: report "no UI changes" and stop.

## 3. Scan (run per file; every hit is a candidate)
| Check | Pattern | Violation unless |
|---|---|---|
| Raw color | `#[0-9a-fA-F]{3,8}\b`, `rgba?\(`, `hsla?\(`, `color: ?"(red\|white\|black…)"` | none |
| Dead token | `var\(--(?!color-\|gradient-)` | none: the runtime defines only `--color-*` and `--gradient-*` |
| Raw size | `\b\d+(px\|rem\|em)\b`, numeric `gap\|padding\|margin\|fontSize\|fontWeight\|borderRadius\|zIndex` in `style` | `layout.ts`; amCharts setup in `reports/TrendChart.tsx`/`SearchFunnel.tsx` (numbers amCharts needs); chart heights in `rem`; `0`; `minWidth: 0`; `visuallyHidden` 1px; `TableColumn` `minWidth`/`maxWidth` (not CSS); control/column widths on a wrapper `div` |
| Primitive tokens | `--palette-`, `--grey-` | none |
| Imports | `from "` not `@kentico/xperience-admin-components`, `@kentico/xperience-admin-base`, `react`, relative | justified non-UI lib |
| Unexported name | each imported name absent from `Client/node_modules/@kentico/xperience-admin-components/dist/entry.d.ts` | none |
| Native controls | `<button`, `<input`, `<select`, `<textarea`, `<table`, `<dialog`, `<h[1-6]` | no library equivalent |
| Clickable non-control | `<div[^>]*onClick`, `<span[^>]*onClick` | handler only calls `stopPropagation` |
| Styling | new `.css`/`.scss`, `<style`, `styled\.`, own `className=` styling | none |
| Literal copy | JSX text or `label="…"` not via `text(` | none |
| Focus | `outline: ?(0\|none)`, `tabIndex=\{?[1-9]` | `outline: "none"` on a `tabIndex={-1}` programmatic focus target |

## 4. States (read each changed component that fetches or submits)
- Loading: `SkeletonBody` / `*TileSkeleton` / `Spinner` / `Button inProgress`.
- Empty: message + primary action; `Table` never silently empty.
- Error: `NotificationBarAlert` with retry; input kept.
- Validation: `invalid` + `validationMessage`; `markAsRequired` on required fields.
- Destructive: confirmed through `ConfirmDialog` / `Dialog` with `destructive`.
- Page template: exported from `entry.tsx` through `withPageErrorBoundary`.
- A11y: every field labeled; icon-only buttons labeled; status not color-only.

## 5. Fix
- Replace each violation with the component/token mapped in `docs/design-system.md` (Do/Don't).
- Missing pattern (no component, no token): do not invent; stop and ask with the file:line and the closest existing component.
- Keep behavior identical; no unrelated edits.

## 6. Verify (from `src/XperienceCommunity.Lucene.Suite.Admin/Client`)
```bash
npm run typecheck
npm test
npm run build
```
No ESLint config exists in this client or the design repo; typecheck is the lint gate. All three must pass; fix and rerun on failure.

## 7. Report
Table: file:line · rule · fix (or `asked`). Then the three command results. Note pre-existing violations in untouched lines separately; do not fix them unasked.
