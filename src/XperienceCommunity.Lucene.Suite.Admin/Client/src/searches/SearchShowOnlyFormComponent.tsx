import { useMemo, useRef, useState } from "react";
import { Button, ButtonColor, ButtonSize, FormItemWrapper, MenuItem, Select, Spacing, Stack, Tag } from "@kentico/xperience-admin-components";
import { returnFocus } from "../query-tester/focus";
import { InlineError, isEditable, keepEnterInside } from "../rules/shared";
import { removeAt, replaceAt } from "../rules/state";
import { AddRow, LOW_EMPHASIS, RowBlock, TEXT, UnregisteredCallout, grid, useRowErrors, useRowFocus, useVisibleErrors, type SearchRowsProps }  from "./shared";
import { fieldOptions, listMessages, parseShowOnly, rowMessages, rowName, rowTitle, serializeShowOnly, showOnlyLimit, type ShowOnlyRow } from "./state";
import { ValuePicker } from "./ValuePicker";

/** Edits a search's show-only rows ({Field} is any of {values}; rows joined by AND), with values picked from the index. */
export const SearchShowOnlyFormComponent = (props: SearchRowsProps) => {
  const rows = useMemo(() => (props.unregistered ? [] : parseShowOnly(props.value)), [props.value, props.unregistered]);
  const json = useMemo(() => serializeShowOnly(rows), [rows]);
  const editable = isEditable(props) && !props.unregistered;
  const errors = useRowErrors(props, "showOnly", json);
  // Show-only problems are reported per row, each naming its field.
  const { touch, visible, leaveGroup } = useVisibleErrors(props);
  const { buttonRef, inputRef, focus } = useRowFocus();
  const [picking, setPicking] = useState<number>();
  const pickerOpener = useRef<HTMLButtonElement | null>(null);
  const id = (suffix: string) => `${props.name}-${suffix}`;

  const update = (next: readonly ShowOnlyRow[]) => props.onChange?.(serializeShowOnly(next));
  const label = (field: string) => props.fields.find((f) => f.name === field)?.displayName ?? field;

  const closePicker = () => {
    setPicking(undefined);
    returnFocus(() => pickerOpener.current);
  };

  const row = (item: ShowOnlyRow, i: number) => {
    const path = `showOnly[${i}]`;
    const message = visible(path) ? rowMessages(errors, path) : "";
    const shown = message !== "";
    const name = rowName("condition", i, item.field, props.fields);
    return (
      <RowBlock
        key={i}
        id={id(`s${i}`)}
        title={rowTitle("Condition", i, item.field, props.fields)}
        name={name}
        index={i}
        count={rows.length}
        editable={editable}
        buttonRef={buttonRef}
        onBlur={leaveGroup(path)}
        onRemove={() => {
          update(removeAt(rows, i));
          focus(i > 0 ? `remove-${i - 1}` : "add");
        }}
      >
        <div style={grid("minmax(0,1fr) minmax(0,2fr)")}>
          <Select
            id={id(`s${i}-field`)}
            label="Field"
            value={item.field}
            readOnly={!editable}
            inputRef={inputRef(`field-${i}`)}
            invalid={shown}
            onBlur={() => touch(path)}
            onChange={(selected) => {
              touch(path);
              if ((selected ?? "") !== item.field) {
                // Another field's values don't apply.
                update(replaceAt(rows, i, { field: selected ?? "", values: [] }));
              }
            }}
          >
            {fieldOptions(props.fields, item.field).map((option) => (
              <MenuItem key={option.value} primaryLabel={option.primary} secondaryLabel={option.secondary} value={option.value} selected={option.value === item.field} />
            ))}
          </Select>
          <Stack spacing={Spacing.S}>
            <span style={TEXT}>is any of</span>
            {item.values.length > 0 ? (
              <ul aria-label={`Values of ${name}`} style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S, listStyle: "none", margin: 0, padding: 0 }}>
                {item.values.map((value, j) => (
                  <li key={`${value}-${j}`}>
                    <Tag
                      label={value}
                      readOnly={!editable}
                      onRemoveClick={editable ? () => update(replaceAt(rows, i, { ...item, values: removeAt(item.values, j) })) : undefined}
                    />
                  </li>
                ))}
              </ul>
            ) : (
              <span style={LOW_EMPHASIS}>No values chosen.</span>
            )}
            {editable && (
              <div>
                <Button
                  label="Choose values"
                  aria-label={`Choose values for ${name}`}
                  size={ButtonSize.S}
                  color={ButtonColor.Secondary}
                  disabled={item.field === ""}
                  buttonRef={buttonRef(`values-${i}`)}
                  onClick={() => {
                    pickerOpener.current = buttonRef(`values-${i}`).current;
                    setPicking(i);
                  }}
                />
              </div>
            )}
          </Stack>
        </div>
        <InlineError id={id(`s${i}-errors`)}>{message}</InlineError>
      </RowBlock>
    );
  };

  const picked = picking === undefined ? undefined : rows[picking];

  return (
    // The category heading already names the section, so the group carries the label for assistive tech only.
    <FormItemWrapper invalid={props.invalid} validationMessage={props.validationMessage} editMode={props.editMode}>
      <div role="group" aria-label={props.label} onBlur={leaveGroup("")} onKeyDown={keepEnterInside()}>
        <Stack spacing={Spacing.M}>
          {props.unregistered && <UnregisteredCallout text={props.unregistered} />}
          {rows.length === 0 && <span style={LOW_EMPHASIS}>All documents in this index.</span>}
          {rows.length > 1 && <span style={LOW_EMPHASIS}>A document must match every condition.</span>}
          <InlineError id={id("errors")}>{visible("") || visible("showOnly") ? listMessages(errors) : ""}</InlineError>
          {rows.map(row)}
          {editable && (
            <AddRow
              label="Add condition"
              count={rows.length}
              max={props.maxRows}
              reason={showOnlyLimit}
              buttonRef={buttonRef("add")}
              onClick={() => {
                update([...rows, { field: "", values: [] }]);
                focus(`field-${rows.length}`);
              }}
            />
          )}
        </Stack>
      </div>
      <ValuePicker
        field={picked?.field || undefined}
        fieldLabel={picked ? label(picked.field) : ""}
        initial={picked?.values ?? []}
        maxValues={props.maxValues}
        maxValueLength={props.maxValueLength}
        onClose={closePicker}
        onApply={(values) => {
          if (picking !== undefined && picked) {
            update(replaceAt(rows, picking, { ...picked, values }));
          }
          closePicker();
        }}
      />
    </FormItemWrapper>
  );
};
