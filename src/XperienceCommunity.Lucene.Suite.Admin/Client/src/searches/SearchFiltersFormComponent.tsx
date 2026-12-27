import { useMemo, type ReactNode } from "react";
import { FormItemWrapper, Input, MenuItem, Select, Spacing, Stack } from "@kentico/xperience-admin-components";
import { InlineError, isEditable, keepEnterInside } from "../rules/shared";
import { partitionErrors, removeAt, replaceAt } from "../rules/state";
import { DateBoundInput } from "./DateBoundInput";
import { AddRow, LOW_EMPHASIS, RowBlock, STACKING, UnregisteredCallout, grid, useRowErrors, useRowFocus, useVisibleErrors, type SearchRowsProps }  from "./shared";
import { defaultKind, fieldOptions, listMessages, rowMessages, filterLimit, kindsOf, parseFilters, rowName, rowTitle, serializeFilters, type FilterKind, type FilterRow } from "./state";
import { moveTo } from "../order.ts";
import { SortableList } from "../SortableList";
import { text } from "../text.ts";

const CONTROLS = ["field", "kind", "label", "min", "max"] as const;

/** A range's two bounds, labeled and explained in the admin's language. */
const bounds = () =>
  [
    { side: "min", label: text("lucenesuite.client.searches.bound.min"), explanation: text("lucenesuite.client.searches.bound.min.explanation") },
    { side: "max", label: text("lucenesuite.client.searches.bound.max"), explanation: text("lucenesuite.client.searches.bound.max.explanation") },
  ] as const;

/** Edits the filters visitors get: per row the field, its kind (only the kinds the field supports), a label and a range's bounds. */
export const SearchFiltersFormComponent = (props: SearchRowsProps) => {
  const rows = useMemo(() => (props.unregistered ? [] : parseFilters(props.value)), [props.value, props.unregistered]);
  const json = useMemo(() => serializeFilters(rows), [rows]);
  const editable = isEditable(props) && !props.unregistered;
  const errors = useRowErrors(props, "filters", json);
  const { byPath, unmatched } = partitionErrors(errors, rows.flatMap((_, i) => CONTROLS.map((control) => `filters[${i}].${control}`)));
  // Row-level problems, and the hidden key's, show under their row.
  const rowMessage = (i: number) => rowMessages(unmatched, `filters[${i}]`);
  const { touch, visible, leaveGroup } = useVisibleErrors(props);
  const { buttonRef, inputRef, focus, afterMove } = useRowFocus();
  const id = (suffix: string) => `${props.name}-${suffix}`;

  const update = (next: readonly FilterRow[]) => props.onChange?.(serializeFilters(next));
  const set = (i: number, change: Partial<FilterRow>) => update(replaceAt(rows, i, { ...rows[i], ...change }));
  const error = (path: string) => {
    const shown = visible(path) && byPath.has(path);
    return { invalid: shown, validationMessage: shown ? byPath.get(path) : undefined, onBlur: () => touch(path) };
  };

  const row = (item: FilterRow, i: number, handle: ReactNode) => {
    const path = `filters[${i}]`;
    const field = props.fields.find((f) => f.name === item.field);
    const name = rowName("filter", i, item.field, props.fields, item.label);
    const kinds = kindsOf(field);
    const message = visible(path) ? rowMessage(i) : "";
    return (
      <RowBlock
        key={i}
        id={id(`f${i}`)}
        title={rowTitle("filter", i, item.field, props.fields, item.label)}
        name={name}
        index={i}
        count={rows.length}
        editable={editable}
        buttonRef={buttonRef}
        dragHandle={handle}
        onBlur={leaveGroup(path)}
        onMove={(delta) => {
          update(moveTo(rows, i, i + delta));
          afterMove(i, delta, rows.length);
        }}
        onRemove={() => {
          update(removeAt(rows, i));
          focus(i > 0 ? `remove-${i - 1}` : "add");
        }}
      >
        <div style={grid(STACKING)}>
          <Select
            id={id(`f${i}-field`)}
            label={text("lucenesuite.client.searches.field")}
            value={item.field}
            readOnly={!editable}
            inputRef={inputRef(`field-${i}`)}
            {...error(`${path}.field`)}
            onChange={(selected) => {
              touch(`${path}.field`);
              if ((selected ?? "") !== item.field) {
                const next = props.fields.find((f) => f.name === selected);
                // A kind or bounds of another field may not apply; the kind is preselected when the field supports only one.
                set(i, { field: selected ?? "", kind: defaultKind(next), min: "", max: "" });
              }
            }}
          >
            {fieldOptions(props.fields, item.field).map((option) => (
              <MenuItem key={option.value} primaryLabel={option.primary} secondaryLabel={option.secondary} value={option.value} selected={option.value === item.field} />
            ))}
          </Select>
          <Select
            id={id(`f${i}-kind`)}
            label={text("lucenesuite.client.searches.kind")}
            value={item.kind}
            readOnly={!editable}
            disabled={item.field === ""}
            {...error(`${path}.kind`)}
            onChange={(selected) => {
              touch(`${path}.kind`);
              const kind = (selected ?? "") as FilterKind | "";
              set(i, kind === "range" ? { kind } : { kind, min: "", max: "" });
            }}
          >
            {(kinds.length > 0 || item.kind === "" ? kinds : [{ value: item.kind, label: item.kind }]).map((kind) => (
              <MenuItem key={kind.value} primaryLabel={kind.label} value={kind.value} selected={kind.value === item.kind} />
            ))}
          </Select>
          <Input
            id={id(`f${i}-label`)}
            label={text("lucenesuite.client.searches.label")}
            value={item.label}
            readOnly={!editable}
            placeholder={field?.displayName}
            explanationText={field ? text("lucenesuite.client.searches.label.explanation", { name: field.displayName }) : undefined}
            {...error(`${path}.label`)}
            onChange={(event) => set(i, { label: event.target.value })}
          />
        </div>
        {item.kind === "range" && (
          <div style={grid(STACKING)}>
            {bounds().map(({ side, label, explanation }) => {
              const bound = { id: id(`f${i}-${side}`), label, value: item[side], readOnly: !editable, explanationText: explanation };
              const problem = error(`${path}.${side}`);
              return field?.isDate ? (
                <DateBoundInput
                  key={side}
                  {...bound}
                  validationMessage={problem.validationMessage}
                  onBlur={leaveGroup(`${path}.${side}`)}
                  onChange={(value) => set(i, { [side]: value })}
                />
              ) : (
                <Input key={side} {...bound} {...problem} onChange={(event) => set(i, { [side]: event.target.value })} />
              );
            })}
          </div>
        )}
        <InlineError id={id(`f${i}-errors`)}>{message}</InlineError>
      </RowBlock>
    );
  };

  return (
    // The category heading already names the section, so the group carries the label for assistive tech only.
    <FormItemWrapper invalid={props.invalid} validationMessage={props.validationMessage} editMode={props.editMode}>
      <div role="group" aria-label={props.label} onBlur={leaveGroup("")} onKeyDown={keepEnterInside()}>
        <Stack spacing={Spacing.M}>
          {props.unregistered && <UnregisteredCallout message={props.unregistered} />}
          {rows.length === 0 && <span style={LOW_EMPHASIS}>{text("lucenesuite.client.searches.filters.none")}</span>}
          <InlineError id={id("errors")}>
            {visible("") || visible("filters") ? listMessages(unmatched) : ""}
          </InlineError>
          <SortableList
            items={rows}
            editable={editable}
            spacing={Spacing.M}
            name={(i) => rowName("filter", i, rows[i].field, props.fields, rows[i].label)}
            onMove={(from, to) => {
              update(moveTo(rows, from, to));
              focus(`field-${to}`);
            }}
          >
            {row}
          </SortableList>
          {editable && (
            <AddRow
              label={text("lucenesuite.client.filters.add")}
              count={rows.length}
              max={props.maxRows}
              reason={filterLimit}
              buttonRef={buttonRef("add")}
              onClick={() => {
                update([...rows, { field: "", kind: "", label: "", min: "", max: "" }]);
                focus(`field-${rows.length}`);
              }}
            />
          )}
        </Stack>
      </div>
    </FormItemWrapper>
  );
};
