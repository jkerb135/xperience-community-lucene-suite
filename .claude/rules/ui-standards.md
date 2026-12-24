---
paths:
  - "src/XperienceCommunity.Lucene.Suite.Admin/Client/src/**/*.tsx"
  - "src/XperienceCommunity.Lucene.Suite.Admin/Client/src/**/*.ts"
  - "src/XperienceCommunity.Lucene.Suite.Admin/Client/src/**/*.css"
---

# Admin UI standards

Reference: `docs/design-system.md`. Read it before editing UI in these paths.
Not in scope: Widgets client (`src/XperienceCommunity.Lucene.Suite.Widgets/Client`), pure logic `*.ts` with no JSX or styles.

## Must
- Import UI only from `@kentico/xperience-admin-components` (and framework APIs from `@kentico/xperience-admin-base`). Confirm the name is exported in `Client/node_modules/@kentico/xperience-admin-components/dist/entry.d.ts`.
- Layout with `Stack` / `Inline` / `Box` / `Paper` and the `Spacing`, `BorderRadius`, `PaperElevation` enums.
- Color with `Colors.*` or `var(--color-*)` semantic tokens.
- Headings with `Headline`; actions with `Button`; fields with `Input` / `Select` / `TextArea` / `Checkbox` / `RadioGroup` / `FormItemWrapper`.
- Every data view handles loading, empty, error and validation states per the States table.
- Reuse local composites before writing new ones: `ConfirmDialog.tsx`, `layout.ts` (`pageStyle`, `FontSize`, `LineHeight`, `Shadow`), `query-tester/PickerBox.tsx`, `SortableList.tsx` (ordering), `reports/dashboard.tsx` cards, `reports/TrendChart.tsx` charts.
- Only `var(--color-*)` and `var(--gradient-*)` exist at runtime; any other `var(--…)` renders nothing.
- User-facing strings go through `text("lucenesuite.client.…")` (`Client/src/text.ts`), never literals.

## Never
- Raw hex / rgb / hsl / named colors; raw px/rem for spacing, radius, font, shadow, z-index.
- New `.css`/`.scss` files, `<style>`, CSS-in-JS, Tailwind, or `className` styling of your own.
- Native `<button>`, `<input>`, `<select>`, `<table>`, `<dialog>`, `<h1>`–`<h6>` where a library component exists.
- Clickable `<div>`/`<span>`; `tabIndex` > 0; removed focus outlines.
- Importing reference-only components (list in the design system doc) or `--palette-*` / `--grey-*` primitives.

## Stop and ask
Before writing any custom CSS, inline style without a token, a new primitive component, or copying a reference-only component from `F:\Personal\xperience-by-kentico-admin-design-components`: stop, name the missing pattern and the closest existing component, and ask.

## After editing
Run `/design-review`.
