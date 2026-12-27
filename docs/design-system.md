# Admin UI design system

Scope: the Admin React client `src/XperienceCommunity.Lucene.Suite.Admin/Client/src/**`. Not the Widgets client (`src/XperienceCommunity.Lucene.Suite.Widgets/Client`): that styles live sites, not the Kentico admin.

Sources of truth, in order:
1. `@kentico/xperience-admin-components` as installed (`Client/node_modules/@kentico/xperience-admin-components/dist/entry.d.ts`). Only names exported there are importable.
2. Reference repo `F:\Personal\xperience-by-kentico-admin-design-components`: `registry.json` (index), `src/components/<Name>/*.stories.tsx` (usage), `previews/<Name>.webp` (look), `src/styles/tokens.css` (tokens).

The admin runtime (32.0.2) defines only the `--color-*` and `--gradient-*` CSS custom properties. The `--font-size-*`, `--weight-*`, `--line-*`, `--spacing-*`, `--radius-*`, `--shadow-*`, `--z-index-*`, `--transition-*` and other tokens in the reference repo resolve to nothing here: use the enums and the `layout.ts` constants instead. Never copy or import `tokens.css` / `index.css` into this client.

## Tokens

### Bans
- No raw hex, `rgb()`, `hsl()`, named colors.
- No raw `px`/`rem`/`em` for spacing, radius, font size, line height, shadow, z-index.
- No new CSS files, `<style>` blocks or CSS-in-JS libraries.
- Inline `style={{}}` only when no prop exists, and only with `var(--token)` or a `Colors` / `Spacing` / `BorderRadius` enum value.
- Known exceptions: `Client/src/layout.ts` (`pageStyle` 104px gutter; `FontSize`, `LineHeight`, `Shadow` mirroring the kit) and the amCharts setup in `reports/TrendChart.tsx`. Do not add more.
- Allowed: `width` / `minWidth` / `maxWidth` / `flex-basis` in `px` or `rem` that size a control or a text column (a `Select` wrapper, search box, label column). No width tokens exist. Keep them on a wrapper `div`, never on library components, and prefer `rem`.

### Color (prefer the `Colors` enum; it resolves to `var(--color-*)`)
| Use | Token |
|---|---|
| Body text | `--color-text-default-on-light` (`Colors.TextDefaultOnLight`) |
| Secondary text | `--color-text-low-emphasis` |
| Strong text | `--color-text-high-emphasis` |
| Hint / disabled text | `--color-text-hint`, `--color-text-disabled` |
| Text on dark | `--color-text-default-on-dark` |
| Brand / primary | `--color-product`, `--color-product-hover`, `--color-product-selected` |
| Links | `--color-link`, `--color-link-hover`, `--color-link-visited` |
| Borders | `--color-border-default`, `-hover`, `-active`, `-disabled`, `-alert`, `-warning`; dividers `--color-divider-default` |
| Surfaces | `--color-paper-background`, `--color-paper-border`, `--color-background-selected`, `--color-background-highlighted`, `--color-background-disabled`, `--color-background-shelf-solid` |
| Status (×`-text`, `-icon`, `-background-low-emphasis`, `-background-high-emphasis`) | `--color-alert-*`, `--color-warning-*`, `--color-success-*`, `--color-info-*` |
| Icons | `--color-icon-default`, `-low-emphasis`, `-highlighted`, `-disabled` |
| Focus | `--color-focus`, `--focus-default`, `--focus-alert` |
| Skeleton | `--color-skeleton-background`, `--color-skeleton-content` |
| Tags | `Colors.BackgroundTag*` (Grey, WarmGrey, KenticoOrange, SkyBlue, NeonGreen, Rose, Yellow, ...) |

Never use `--palette-*` or `--grey-*` primitives directly.

### Spacing (`Spacing` enum, plain px values, 8px grid)
`Micro` 1 · `XXS` 2 · `XS` 4 · `S` 8 · `M` 12 · `L` 16 · `XL` 24 · `XXL` 32 · `XXXL` 40 · `XXXXL` 48.

### Typography (`layout.ts` constants; the kit's own px values)
- `FontSize.S` 12 (captions, chart text in legends), `FontSize.M` 14 (body, chart axes and tooltips), `FontSize.XL` 24 (card figures).
- `LineHeight.L` 20, `LineHeight.XXL` 32.
- Weights: numbers `400` / `600` / `700`.
- Headings: `<Headline size={HeadlineSize.S|M|L}>` only. No raw `<h1>`–`<h6>` with custom font styles.

### Radius (`BorderRadius` enum, plain px)
`RadiusS` 4 · `RadiusM` 8 · `RadiusL` 16 (cards) · `RadiusPill`.

### Elevation
- Surfaces: `<Paper elevation={PaperElevation.XS|S|M|L}>`. When Paper cannot be used (a card that is a button, a dragged row): `Shadow.XS` / `Shadow.M` from `layout.ts`, copies of Paper's shadows.
- Layering: `Zindex` enum (`Number(Zindex.StickyHeader)` etc.).

### Sizes and motion
- Icons: `<Icon size={IconSize.*}>`. Controls: `ButtonSize` and the other component size enums.
- No transition variables exist; keep library motion, add none of your own.

## Shared composites
- `SortableList.tsx`: the only ordering pattern for lists whose order matters (field weights, search filters, sort options). Drag handle with keyboard dragging and announcements; keep the ▲/▼ buttons beside it as the single-pointer alternative. A value that is an absolute slot (pin positions) stays a number input.
- `reports/dashboard.tsx`: `CARD`, `FIGURE`, `CARD_NOTE`, `StatCard` for figure cards; `MetricTile` is the selectable variant.
- `reports/ReportTile.tsx`: a tile of a report page, with title, "Show as table" and "Export as CSV" buttons.
- `reports/TrendChart.tsx`: `TrendChart` (daily line with its average), and `chartRoot`, `tokenColor`, `PALETTE`, `plain` for every chart. `reports/BarChart.tsx`: horizontal bars.
- `reports/FilterButton.tsx`, `FiltersPanel.tsx`, `AppliedFilters.tsx`: the filter pattern: round sticky button, side panel that edits a draft, removable tags for the filters in use.

## Charts
- amCharts 5 (free linkware license; its logo stays visible; its license is in `THIRD-PARTY-NOTICES.md`, packed with the Admin package). Build every chart through `chartRoot` and color it with `tokenColor(element, "var(--color-*)")`.
- A canvas chart is one image to assistive technology: give it `role="img"` plus a summary, or `aria-hidden` plus a visually hidden `Table`, and a table view (`ReportTile` `table`) where the exact values matter.
- Hover tooltips on every bar and point, in the caller's number format.
- Keep charts short: 14rem for a line chart or funnel, 1.75rem per row for a bar chart. A chart needs at least 150 px of width, or amCharts leaves out its logo.

## Components

Import everything from one module:
```ts
import { Stack, Inline, Box, Paper, Headline, Button, Input, Select, MenuItem, ... } from "@kentico/xperience-admin-components";
```
Admin framework hooks/types (`usePageCommand`, `FormComponentProps`, templates) come from `@kentico/xperience-admin-base`.

### Inventory (exported by 32.0.2)
| Area | Components (key props) |
|---|---|
| Layout | `Stack` (`spacing`, `align: LayoutAlignment`, `fullHeight`), `Inline` (`spacing`, `spacingX`, `spacingY`), `Box` (`spacing*`), `Row`/`Column`/`Grid` (`Cols`), `Paper` (`elevation`, `borderRadius`, `fullHeight`), `Card`, `Divider` (`orientation`), `SubheaderDivider`, `Shelf`, `StickyHeader`, `ResizableBox` |
| Text | `Headline` (`size`*, `labelColor: Colors`), `TextWithLabel`, `LabelWithTooltip`, `Link`, `LinkButton` |
| Actions | `Button` (`label`, `color: ButtonColor`, `size: ButtonSize`, `icon`, `destructive`, `inProgress`, `disabled`, `type: ButtonType`), `SplitButton`, `ActionTile`, `BrowseButton`, `DropDownActionMenu`, `ActionMenu`, `MenuItem`, `HorizontalActionMenu`, `NameToggleButtons`, `IconToggleButtons` |
| Forms | `Input`, `Select` (`children: MenuItem`, `onChange(value?)`, `clearable`), `TextArea`, `Checkbox`, `RadioGroup`/`RadioButton`, `Switch`, `DateTimeInput`, `DateTimePicker`, `DateTimeRangeInput`, `FileInput`, `CodeEditor`, `RichTextEditor`, `FormItemWrapper`. Shared: `label`, `markAsRequired`, `invalid`, `validationMessage`, `explanationText`, `disabled` |
| Feedback | `NotificationBarAlert` / `NotificationBarWarning` / `NotificationBarInfo` (`children`, `onDismiss`, `actions`), `Callout` (`type: CalloutType`*, `placement`*), `Spinner`, `ProgressBar`, `SkeletonBody` (`rowCount`*, `columns`*), `AssetTileSkeleton`, `ContentItemTileSkeleton`, `SnackbarProvider` + `useSnackbar`, `SimpleStatusDefault|Success|Warning|Error`, `Tooltip`, `OptionalTooltip` |
| Overlays | `Dialog` (`isOpen`*, `headline`*, `onClose`*, `headerCloseButton`*, `isDismissable`*, `confirmAction`*, `cancelAction`*, `children`*), `SidePanel` (`headline`*, `size: SidePanelSize`*, `isVisible`*, `onClose`*, `footer`) |
| Data | `Table` (`columns`*, `rows`*, `sortModel`, `onSortChange`, `onRowClick`, `renderFooter`), `Pagination`, `Tag` (`label`, `background`), `Icon` (`name: IconName`), `Avatar`, `TreeView`, `ConditionBuilder` family, `FunnelChart` |

`*` = required.

### Reference-only (in repo, NOT in the npm package)
`ActionButtons`, `ActionSplitButtons`, `AppLinkButton`, `ApplicationMenu`, `BaseTile`, `Cell`, `ConfirmationDialog`, `EditableHeader`, `Filters`, `InfoCardGroup`, `Layout`, `NavigationBlockerDialog`, `OverviewCard(Group)`, `Placeholders`, `PromptDialog`, `SearchInput`, `SecondaryMenu`, `SmallStatusBar`, `StatusBar`, `StickyBanner`, `TableComponent`, `TileSelector`, `UnsavedChangesWrapper`, `VersionDialog`, `VerticalMenu`, `VirtualGrid`, `Window`.
Importing them fails. Copying them (repo `/add-component`) needs explicit approval. Compose from exported primitives first (e.g. the local `ConfirmDialog.tsx` composes `Dialog`).

### Do / Don't

**Stack / Inline (layout)**
```tsx
// Do
<Stack spacing={Spacing.L}><Inline spacing={Spacing.S}>{buttons}</Inline></Stack>
// Don't
<div style={{ display: "flex", flexDirection: "column", gap: 16 }}>…</div>
```

**Paper (surface)**
```tsx
// Do
<Paper elevation={PaperElevation.S} borderRadius={BorderRadius.RadiusM}>…</Paper>
// Don't
<div style={{ background: "#fff", boxShadow: "0 8px 14px rgba(0,0,0,.08)", borderRadius: 8 }}>…</div>
```

**Headline / text color**
```tsx
// Do
<Headline size={HeadlineSize.M}>Top searches</Headline>
<span style={{ color: Colors.TextLowEmphasis }}>3 results</span>
// Don't
<h2 style={{ fontSize: 20, fontWeight: 600 }}>Top searches</h2>
<span style={{ color: "#6f6f6f" }}>3 results</span>
```

**Button**
```tsx
// Do
<Button label="Save" color={ButtonColor.Primary} inProgress={saving} onClick={save} />
<Button label="Delete" color={ButtonColor.Secondary} destructive />
// Don't
<button className="my-btn" disabled={saving}>{saving ? "Saving…" : "Save"}</button>
```

**Form field**
```tsx
// Do
<Input label="Name" markAsRequired value={name} invalid={!!error} validationMessage={error} onChange={e => setName(e.target.value)} />
<Select label="Index" value={index} onChange={v => setIndex(v)}>{opts.map(o => <MenuItem key={o} primaryLabel={o} value={o} />)}</Select>
// Don't
<label>Name<input value={name} /></label>{error && <span style={{ color: "red" }}>{error}</span>}
```

**Notification / Callout**
```tsx
// Do
{error && <NotificationBarAlert onDismiss={clear}>{error}</NotificationBarAlert>}
// Don't
{error && <div style={{ background: "#fde", padding: 8 }}>{error}</div>}
```

**Dialog / SidePanel**
```tsx
// Do
<Dialog isOpen={open} headline="Delete rule?" onClose={close} headerCloseButton={{ tooltipText: "Close" }}
  isDismissable={!busy} actionInProgress={busy}
  confirmAction={{ label: "Delete", onClick: confirm, destructive: true }} cancelAction={{ label: "Cancel", onClick: close }}>…</Dialog>
// Don't
{open && <div className="modal-backdrop"><div className="modal">…</div></div>}
```
Dialog required: `isOpen`, `headline`, `onClose`, `headerCloseButton`, `isDismissable`, `confirmAction`, `cancelAction`, `children`. Reuse local `ConfirmDialog.tsx` for confirmations.

**Table**
```tsx
// Do
<Table columns={columns} rows={loading ? undefined : rows} sortModel={sort} onSortChange={setSort} />
// Don't
<table><tr><td style={{ padding: 12 }}>…</td></tr></table>
```

## States (every data view)

| State | Required |
|---|---|
| Loading (list/table) | `SkeletonBody` with real `columns` and `rowCount`; tiles use `*TileSkeleton` |
| Loading (action) | `Button inProgress`; inline `Spinner` only for small async regions |
| Loading (page) | `Spinner`, never a blank page |
| Empty | Text in `--color-text-low-emphasis` inside the same container, plus the primary action (`Button`) when one exists. No empty `Table` with no message |
| Error (request) | `NotificationBarAlert` with the message and a retry `actions` element; keep the user's input |
| Warning | `NotificationBarWarning` or `Callout type={CalloutType.FriendlyWarning}` |
| Success (transient) | `useSnackbar` |
| Validation | Per field: `invalid` + `validationMessage`; required: `markAsRequired`. Validate on blur/submit, not per keystroke. Disable submit only while `inProgress` |
| Destructive | Confirm via `Dialog` with a `destructive` action |
| Error boundary | Not provided by the library. Every page template is exported from `Client/src/entry.tsx` through `withPageErrorBoundary` (`PageErrorBoundary.tsx`): `NotificationBarAlert` + Retry. A new template must be wrapped there too |

## Accessibility and keyboard

- Use library controls: they carry focus rings (`--focus-default`), ARIA and keyboard handling (react-aria). No clickable `<div>`/`<span>`; use `Button`, `Link`, `LinkButton`.
- Every input has `label` (visible) or an `aria-label`. Icon-only `Button` sets `label` or tooltip text.
- Never remove focus outlines. Never set `tabIndex` > 0.
- `Dialog` / `SidePanel` handle focus trap, Escape and return focus; do not reimplement.
- Status must not rely on color alone: pair color with text or an icon.
- Use `--color-text-*` tokens only on their intended surfaces (`-on-light` vs `-on-dark`) to keep contrast.
- No custom long animations; amCharts animates only when the user does not ask for reduced motion.
