import { useState } from "react";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Checkbox,
  Headline,
  HeadlineSize,
  Inline,
  Input,
  MenuItem,
  Select,
  SidePanel,
  SidePanelSize,
  Spacing,
  Stack,
} from "@kentico/xperience-admin-components";
import {
  allValid,
  conditions,
  emptyRow,
  nextKey,
  noDeveloperFilters,
  rowErrors,
  valueTypes,
  type Condition,
  type DeveloperFilters,
  type FilterRow,
  type ValueType,
} from "./filters";

interface DeveloperFiltersPanelProps {
  /** The panel's working copy; undefined while the panel is closed. */
  readonly draft: DeveloperFilters | undefined;
  /** The index's indexed fields; empty when they could not be read. */
  readonly fields: readonly string[];
  /** False when the index files could not be read, so fields are typed. */
  readonly fieldsReadable: boolean;
  /** Most rows the server accepts. */
  readonly maxFilters: number;
  readonly onChange: (draft: DeveloperFilters) => void;
  /** Closes the panel; true applies the draft. */
  readonly onClose: (apply: boolean) => void;
}

const LOW_EMPHASIS = { color: "var(--color-text-low-emphasis)" } as const;

// Module-level so the callback ref is stable: it focuses the panel content once, when it mounts.
const focusOnMount = (element: HTMLElement | null) => element?.focus();

const typeHint = "The type must match the field your indexing strategy adds: " + valueTypes.map((t) => `${t.label} reads a ${t.fieldClass}`).join(", ") + ".";

/** A field picker: the index's fields when they could be read, a text box otherwise. */
const FieldPicker = ({ label, value, fields, readable, error, clearable, onChange }: {
  readonly label: string;
  readonly clearable?: boolean;
  readonly value: string;
  readonly fields: readonly string[];
  readonly readable: boolean;
  readonly error?: string;
  readonly onChange: (value: string) => void;
}) =>
  readable ? (
    <Select
      label={label}
      value={value}
      clearable={clearable}
      clearButtonTooltip="Clear"
      invalid={error !== undefined}
      validationMessage={error}
      onChange={(next) => onChange(next ?? "")}
    >
      {fields.map((field) => (
        <MenuItem key={field} value={field} primaryLabel={field} selected={field === value} />
      ))}
    </Select>
  ) : (
    <Input
      label={label}
      value={value}
      explanationText="The index fields could not be read; type the field name."
      invalid={error !== undefined}
      validationMessage={error}
      onChange={(event) => onChange(event.target.value)}
    />
  );

/** A type picker whose explanation names the Lucene field class each type reads. */
const TypePicker = ({ label, value, onChange }: { readonly label: string; readonly value: ValueType; readonly onChange: (value: ValueType) => void }) => (
  <Select label={label} value={value} labelIcon="xp-i-circle" labelIconTooltip={typeHint} onChange={(next) => next && onChange(next as ValueType)}>
    {valueTypes.map((type) => (
      <MenuItem key={type.value} value={type.value} primaryLabel={type.label} secondaryLabel={type.fieldClass} selected={type.value === value} />
    ))}
  </Select>
);

/**
 * The Developer filters side panel: filter rows (field, condition, values, visitor access) and one sort, edited as a draft.
 * Problems are shown under their fields after the first Apply; Apply closes the panel only when every row is valid.
 */
export const DeveloperFiltersPanel = ({ draft, fields, fieldsReadable, maxFilters, onChange, onClose }: DeveloperFiltersPanelProps) => {
  const [showErrors, setShowErrors] = useState(false);
  const current = draft ?? noDeveloperFilters;
  const full = current.rows.length >= maxFilters;

  const close = (apply: boolean) => {
    if (apply && !allValid(current.rows)) {
      setShowErrors(true);
      return;
    }
    setShowErrors(false);
    onClose(apply);
  };

  const update = (key: number, changes: Partial<FilterRow>) =>
    onChange({ ...current, rows: current.rows.map((row) => (row.key === key ? { ...row, ...changes } : row)) });

  return (
    <SidePanel
      headline="Developer filters"
      size={SidePanelSize.Stackable}
      isVisible={draft !== undefined}
      tooltips={{ close: "Close" }}
      onClose={() => close(false)}
      footer={
        <div style={{ display: "flex", justifyContent: "space-between", width: "100%" }}>
          <Button label="Clear all" icon="xp-times-circle" destructive color={ButtonColor.Secondary} onClick={() => onChange(noDeveloperFilters)} />
          <Inline spacingX={Spacing.S}>
            <Button label="Cancel" color={ButtonColor.Secondary} onClick={() => close(false)} />
            <Button label="Apply" color={ButtonColor.Primary} onClick={() => close(true)} />
          </Inline>
        </div>
      }
    >
      {draft && (
        <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
          <Stack spacing={Spacing.XL}>
            <span style={LOW_EMPHASIS}>
              Add the filters and sort your site's code sends, to see the results its visitors get. Nothing is saved.
            </span>
            <section aria-labelledby="developer-filters-heading">
              <Stack spacing={Spacing.M}>
                <div role="heading" aria-level={2} id="developer-filters-heading">
                  <Headline size={HeadlineSize.S}>Filters</Headline>
                </div>
                {current.rows.length === 0 && <span style={LOW_EMPHASIS}>No filters. Every document the query matches is returned.</span>}
                {current.rows.map((row, index) => {
                  const errors = showErrors ? rowErrors(row) : {};
                  const name = row.field.trim() || `filter ${index + 1}`;
                  return (
                    <div key={row.key} role="group" aria-label={`Filter ${index + 1}`}>
                      <Stack spacing={Spacing.S}>
                        <div style={{ display: "grid", gridTemplateColumns: "minmax(0,1fr) minmax(0,1fr) auto", gap: Spacing.M, alignItems: "start" }}>
                          <FieldPicker
                            label={`Field ${index + 1}`}
                            value={row.field}
                            fields={fields}
                            readable={fieldsReadable}
                            error={errors.field}
                            onChange={(field) => update(row.key, { field })}
                          />
                          <Select
                            label="Condition"
                            value={row.condition}
                            labelIcon="xp-i-circle"
                            labelIconTooltip="“equals” matches an exact text term. To match a number, use “between” with the same From and To."
                            onChange={(next) => next && update(row.key, { condition: next as Condition })}
                          >
                            {conditions.map((condition) => (
                              <MenuItem key={condition.value} value={condition.value} primaryLabel={condition.label} selected={condition.value === row.condition} />
                            ))}
                          </Select>
                          <div style={{ paddingTop: Spacing.XL }}>
                            <Button
                              icon="xp-bin"
                              size={ButtonSize.S}
                              color={ButtonColor.Tertiary}
                              borderless
                              aria-label={`Remove ${name}`}
                              title="Remove"
                              onClick={() => onChange({ ...current, rows: current.rows.filter((other) => other.key !== row.key) })}
                            />
                          </div>
                        </div>
                        {row.condition === "equals" && (
                          <Input
                            label={`Value of ${name}`}
                            value={row.value}
                            invalid={errors.value !== undefined}
                            validationMessage={errors.value}
                            onChange={(event) => update(row.key, { value: event.target.value })}
                          />
                        )}
                        {row.condition === "between" && (
                          <div style={{ display: "grid", gridTemplateColumns: "minmax(0,1fr) minmax(0,1fr) minmax(0,1fr)", gap: Spacing.M, alignItems: "start" }}>
                            <TypePicker label={`Type of ${name}`} value={row.type} onChange={(type) => update(row.key, { type })} />
                            <Input
                              label="From"
                              value={row.from}
                              placeholder="No minimum"
                              invalid={errors.from !== undefined}
                              validationMessage={errors.from}
                              onChange={(event) => update(row.key, { from: event.target.value })}
                            />
                            <Input
                              label="To"
                              value={row.to}
                              placeholder="No maximum"
                              invalid={errors.to !== undefined}
                              validationMessage={errors.to}
                              onChange={(event) => update(row.key, { to: event.target.value })}
                            />
                          </div>
                        )}
                        <Checkbox
                          label="Visitor access (applies to pinned items too)"
                          checked={row.access}
                          onChange={(_, checked) => update(row.key, { access: checked })}
                        />
                      </Stack>
                    </div>
                  );
                })}
                <div>
                  <Button
                    label="Add filter"
                    icon="xp-plus"
                    size={ButtonSize.S}
                    color={ButtonColor.Tertiary}
                    disabled={full}
                    aria-describedby={full ? "developer-filters-full" : undefined}
                    onClick={() => onChange({ ...current, rows: [...current.rows, emptyRow(nextKey(current.rows))] })}
                  />
                  {full && (
                    <div id="developer-filters-full" style={LOW_EMPHASIS}>
                      {`A search takes at most ${maxFilters} filters.`}
                    </div>
                  )}
                </div>
              </Stack>
            </section>
            <section aria-labelledby="developer-sort-heading">
              <Stack spacing={Spacing.M}>
                <div role="heading" aria-level={2} id="developer-sort-heading">
                  <Headline size={HeadlineSize.S}>Sort</Headline>
                </div>
                <div style={{ display: "grid", gridTemplateColumns: "minmax(0,1fr) minmax(0,1fr) minmax(0,1fr)", gap: Spacing.M, alignItems: "start" }}>
                  <FieldPicker
                    label="Sort by"
                    clearable
                    value={current.sort.field}
                    fields={fields}
                    readable={fieldsReadable}
                    onChange={(field) => onChange({ ...current, sort: { ...current.sort, field } })}
                  />
                  <TypePicker label="Sort type" value={current.sort.type} onChange={(type) => onChange({ ...current, sort: { ...current.sort, type } })} />
                  <Select
                    label="Direction"
                    value={current.sort.descending ? "desc" : "asc"}
                    onChange={(next) => onChange({ ...current, sort: { ...current.sort, descending: next === "desc" } })}
                  >
                    <MenuItem value="asc" primaryLabel="Lowest first" selected={!current.sort.descending} />
                    <MenuItem value="desc" primaryLabel="Highest first" selected={current.sort.descending} />
                  </Select>
                </div>
                <span style={LOW_EMPHASIS}>Leave Sort by empty to order by relevance. Sort on untokenized, single-value fields only.</span>
              </Stack>
            </section>
          </Stack>
        </div>
      )}
    </SidePanel>
  );
};
