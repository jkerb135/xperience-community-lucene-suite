import { useMemo, type ReactNode } from "react";
import { FormItemWrapper, Input, MenuItem, Select, Spacing, Stack } from "@kentico/xperience-admin-components";
import { InlineError, isEditable, keepEnterInside } from "../rules/shared";
import { partitionErrors, removeAt, replaceAt } from "../rules/state";
import { AddRow, BLOCK, LOW_EMPHASIS, RowBlock, STACKING, TEXT, UnregisteredCallout, grid, useRowErrors, useRowFocus, useVisibleErrors, type SearchRowsProps }  from "./shared";
import {
  fieldOptions,
  listMessages,
  parseSorts,
  rowMessages,
  rowName, rowTitle,
  serializeSorts,
  sortDirections,
  sortLimit,
  type SortDirection,
  type SortRow,
} from "./state";
import { moveTo } from "../order.ts";
import { SortableList } from "../SortableList";
import { text } from "../text.ts";

const CONTROLS = ["field", "direction", "label"] as const;

/** Edits the sort options visitors get after the fixed relevance option: per row the field, the direction and a label. */
export const SearchSortsFormComponent = (props: SearchRowsProps) => {
  const rows = useMemo(() => parseSorts(props.value), [props.value]);
  const json = useMemo(() => serializeSorts(rows), [rows]);
  // Sorting needs no document definition for relevance, but every other option needs a field of it.
  const editable = isEditable(props) && !props.unregistered;
  const errors = useRowErrors(props, "sorts", json);
  const { byPath, unmatched } = partitionErrors(errors, rows.flatMap((_, i) => CONTROLS.map((control) => `sorts[${i}].${control}`)));
  const { touch, visible, leaveGroup } = useVisibleErrors(props);
  const { buttonRef, inputRef, focus, afterMove } = useRowFocus();
  const id = (suffix: string) => `${props.name}-${suffix}`;
  const shownRows = props.unregistered ? [] : rows;

  const update = (next: readonly SortRow[]) => props.onChange?.(serializeSorts(next));
  const set = (i: number, change: Partial<SortRow>) => update(replaceAt(rows, i, { ...rows[i], ...change }));
  const error = (path: string) => {
    const shown = visible(path) && byPath.has(path);
    return { invalid: shown, validationMessage: shown ? byPath.get(path) : undefined, onBlur: () => touch(path) };
  };

  const row = (item: SortRow, i: number, handle: ReactNode) => {
    const path = `sorts[${i}]`;
    const field = props.fields.find((f) => f.name === item.field);
    const name = rowName("sort", i, item.field, props.fields, item.label);
    return (
      <RowBlock
        key={i}
        id={id(`o${i}`)}
        title={rowTitle("sort", i, item.field, props.fields, item.label)}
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
            id={id(`o${i}-field`)}
            label={text("lucenesuite.client.searches.field")}
            value={item.field}
            readOnly={!editable}
            inputRef={inputRef(`field-${i}`)}
            {...error(`${path}.field`)}
            onChange={(selected) => {
              touch(`${path}.field`);
              set(i, { field: selected ?? "" });
            }}
          >
            {fieldOptions(props.fields, item.field).map((option) => (
              <MenuItem key={option.value} primaryLabel={option.primary} secondaryLabel={option.secondary} value={option.value} selected={option.value === item.field} />
            ))}
          </Select>
          <Select
            id={id(`o${i}-direction`)}
            label={text("lucenesuite.client.filters.direction")}
            value={item.direction}
            readOnly={!editable}
            {...error(`${path}.direction`)}
            onChange={(selected) => {
              touch(`${path}.direction`);
              set(i, { direction: (selected ?? "ascending") as SortDirection });
            }}
          >
            {sortDirections.map((direction) => (
              <MenuItem key={direction.value} primaryLabel={direction.label} value={direction.value} selected={direction.value === item.direction} />
            ))}
          </Select>
          <Input
            id={id(`o${i}-label`)}
            label={text("lucenesuite.client.searches.label")}
            value={item.label}
            readOnly={!editable}
            placeholder={field?.displayName}
            explanationText={field ? text("lucenesuite.client.searches.label.explanation", { name: field.displayName }) : undefined}
            {...error(`${path}.label`)}
            onChange={(event) => set(i, { label: event.target.value })}
          />
        </div>
        <InlineError id={id(`o${i}-errors`)}>{visible(path) ? rowMessages(unmatched, path) : ""}</InlineError>
      </RowBlock>
    );
  };

  return (
    // The category heading already names the section, so the group carries the label for assistive tech only.
    <FormItemWrapper invalid={props.invalid} validationMessage={props.validationMessage} editMode={props.editMode}>
      <div role="group" aria-label={props.label} onBlur={leaveGroup("")} onKeyDown={keepEnterInside()}>
        <Stack spacing={Spacing.M}>
          {props.unregistered && <UnregisteredCallout message={props.unregistered} />}
          <div style={BLOCK}>
            <span style={TEXT}>{text("lucenesuite.client.searches.sorts.relevance")}</span>
          </div>
          {shownRows.length === 0 && <span style={LOW_EMPHASIS}>{text("lucenesuite.client.searches.sorts.none")}</span>}
          <InlineError id={id("errors")}>{visible("") || visible("sorts") ? listMessages(unmatched) : ""}</InlineError>
          <SortableList
            items={shownRows}
            editable={editable}
            spacing={Spacing.M}
            name={(i) => rowName("sort", i, shownRows[i].field, props.fields, shownRows[i].label)}
            onMove={(from, to) => {
              update(moveTo(rows, from, to));
              focus(`field-${to}`);
            }}
          >
            {row}
          </SortableList>
          {editable && (
            <AddRow
              label={text("lucenesuite.client.searches.sorts.add")}
              count={rows.length}
              max={props.maxRows}
              reason={sortLimit}
              buttonRef={buttonRef("add")}
              onClick={() => {
                update([...rows, { field: "", direction: "ascending", label: "" }]);
                focus(`field-${rows.length}`);
              }}
            />
          )}
        </Stack>
      </div>
    </FormItemWrapper>
  );
};
