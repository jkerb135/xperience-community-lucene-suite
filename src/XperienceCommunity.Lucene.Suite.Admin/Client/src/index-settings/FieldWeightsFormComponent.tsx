import { useEffect, useId, useMemo, useRef, useState } from "react";
import type { FormComponentProps } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  FormItemWrapper,
  Input,
  MenuItem,
  Select,
  Spacing,
  Stack,
} from "@kentico/xperience-admin-components";
import { ROW_ACTION_STYLE, RemoveButton, isEditable, useFocusTargets, useTouched } from "../rules/shared";
import { clear as clearHandoff, peek } from "../reports/handoff";
import { openTarget } from "../reports/QueryTable";
import { addRow, isSendable, parseWeights, removeRow, replaceRow, rowErrors, serializeWeights, type WeightLimits, type WeightRow } from "./weights";
import { moveTo } from "../order.ts";
import { SortableList } from "../SortableList";
import { text } from "../text.ts";

/** Props the server sends to the field weights component (FieldWeightsClientProperties). */
export interface FieldWeightsFormComponentProps extends FormComponentProps<string> {
  readonly availableFields: string[];
  readonly testerPath: string | null;
  readonly maxFields: number;
  readonly maxFieldNameLength: number;
  readonly maxWeight: number;
  /** Leaves out "Try in query tester" and the weights it hands back, for weights edited inside another editor (a test variant). */
  readonly withoutTester?: boolean;
}

const LOW_EMPHASIS = { color: "var(--color-text-low-emphasis)" } as const;

/**
 * The rows the editor shows, kept as typed. The form value is re-read only when it changes from outside (load, reload
 * after save), so a weight being typed ("2.0") is never rewritten by its own serialized form ("2").
 * @param value The form value (field weights JSON).
 * @returns The rows, whether the stored value could be read, and a setter that also returns the serialized value.
 */
const useRows = (value: string | undefined) => {
  const [rows, setRows] = useState<WeightRow[]>(() => parseWeights(value) ?? []);
  const sent = useRef(value);
  useEffect(() => {
    if (value !== sent.current) {
      sent.current = value;
      setRows(parseWeights(value) ?? []);
    }
  }, [value]);
  const unreadable = useMemo(() => parseWeights(value) === null, [value]);
  const change = (next: WeightRow[]) => {
    setRows(next);
    sent.current = serializeWeights(next);
    return sent.current;
  };
  return { rows, unreadable, change };
};

/**
 * Ordered field weights editor: one row per searched field (field picker, weight, move and remove), Add field, and
 * "Try in query tester", which hands the unsaved weights to the index's query tester. Weights the tester hands back become
 * the form's value, as an unsaved change. Row errors show after focus leaves the row or a save fails; read-only viewers see
 * the saved rows and can still try them.
 * @param props The form component's props.
 */
export const FieldWeightsFormComponent = (props: FieldWeightsFormComponentProps) => {
  const { rows, unreadable, change } = useRows(props.value);
  const editable = isEditable(props);
  const limits: WeightLimits = { maxFields: props.maxFields, maxFieldNameLength: props.maxFieldNameLength, maxWeight: props.maxWeight };
  const available = props.availableFields ?? [];
  const errors = rowErrors(rows, limits, available);
  const sendable = isSendable(rows, limits, available) && !!props.testerPath;
  const { ref, focus } = useFocusTargets();
  const { visible, leaveGroup } = useTouched(props);

  const labelId = useId();
  const errorId = useId();
  const tooMany = rows.length > props.maxFields;
  const invalid = props.invalid || tooMany;

  const update = (next: WeightRow[]) => props.onChange?.(change(next));
  // Only an editable form takes the weights back: a viewer who cannot save them must not get unsaved changes.
  const [handedDraft] = useState(() => (editable && !props.withoutTester ? peek("indexSettingsDraft", window.location.pathname) : null));
  useEffect(() => {
    if (props.withoutTester) {
      return;
    }
    clearHandoff("indexSettingsDraft", window.location.pathname);
    if (handedDraft !== null) {
      update(parseWeights(handedDraft) ?? []);
    }
    // Runs once on mount: the weights are handed back one time.
  }, []);
  const add = () => {
    update(addRow(rows, props.maxFields));
    focus(`field-${rows.length}`);
  };
  const remove = (index: number) => {
    update(removeRow(rows, index));
    focus(index > 0 ? `remove-${index - 1}` : "add");
  };
  /** Empties a list that could not be read, so saving stores the site defaults. */
  const clearList = () => {
    update([]);
    focus("add");
  };
  const move = (index: number, delta: number) => {
    update(moveTo(rows, index, index + delta));
    focus(`move-${delta < 0 ? "up" : "down"}-${index + delta}`);
  };

  const fieldName = (row: WeightRow, index: number) => row.field || text("lucenesuite.client.weights.row.name", { number: index + 1 });
  const tryReason =
    rows.length === 0
      ? text("lucenesuite.client.weights.try.empty")
      : !props.testerPath
        ? text("lucenesuite.client.weights.try.notester")
        : text("lucenesuite.client.weights.try.invalid");
  const limit = text("lucenesuite.client.weights.limit", { max: props.maxFields });

  return (
    <FormItemWrapper
      label={props.label}
      labelId={labelId}
      explanationText={props.explanationText}
      invalid={invalid}
      validationMessage={props.validationMessage || (tooMany ? limit : undefined)}
      validationMessageId={errorId}
      editMode={props.editMode}
    >
      <div role="group" aria-labelledby={labelId} aria-describedby={invalid ? errorId : undefined}>
        <Stack spacing={Spacing.M}>
          {available.length === 0 && (
            <Callout type={CalloutType.FriendlyWarning} placement={CalloutPlacementType.OnPaper}>
              {text("lucenesuite.client.weights.nofields")}
            </Callout>
          )}
          {unreadable && (
            <Callout
              type={CalloutType.FriendlyWarning}
              placement={CalloutPlacementType.OnPaper}
              actionButton={editable ? <Button label={text("lucenesuite.client.weights.clear")} color={ButtonColor.Secondary} onClick={clearList} /> : undefined}
            >
              {editable ? text("lucenesuite.client.weights.unreadable.editable") : text("lucenesuite.client.weights.unreadable")}
            </Callout>
          )}
          {rows.length === 0 && !unreadable && <span style={LOW_EMPHASIS}>{text("lucenesuite.client.weights.none")}</span>}
          <SortableList
            items={rows}
            editable={editable}
            spacing={Spacing.M}
            name={(index) => fieldName(rows[index], index)}
            onMove={(from, to) => {
              update(moveTo(rows, from, to));
              focus(`field-${to}`);
            }}
          >
          {(row, index, handle) => {
            const rowError = errors[index];
            const shown = visible(`row-${index}`);
            // A saved field the index no longer has stays listed, so the error about it makes sense.
            const options = row.field && !available.includes(row.field) ? [...available, row.field] : available;
            return (
              <div
                onBlur={leaveGroup(`row-${index}`)}
                style={{ display: "grid", gridTemplateColumns: `${handle ? "auto " : ""}minmax(0,6fr) minmax(0,2fr) auto auto auto`, gap: Spacing.L, alignItems: "start" }}
              >
                {handle && <div style={ROW_ACTION_STYLE}>{handle}</div>}
                <Select
                  label={text("lucenesuite.client.filters.field", { number: index + 1 })}
                  value={row.field}
                  disabled={!editable}
                  invalid={shown && rowError.field !== undefined}
                  validationMessage={shown ? rowError.field : undefined}
                  inputRef={ref(`field-${index}`) as React.RefObject<HTMLInputElement>}
                  onChange={(value) => update(replaceRow(rows, index, { ...row, field: value ?? "" }))}
                >
                  {options.map((field) => (
                    <MenuItem
                      key={field}
                      value={field}
                      primaryLabel={available.includes(field) ? field : text("lucenesuite.client.weights.notinindex", { field })}
                    />
                  ))}
                </Select>
                <Input
                  label={text("lucenesuite.client.weights.weight", { name: fieldName(row, index) })}
                  type="number"
                  value={row.weight}
                  readOnly={!editable}
                  invalid={shown && rowError.weight !== undefined}
                  validationMessage={shown ? rowError.weight : undefined}
                  onChange={(event) => update(replaceRow(rows, index, { ...row, weight: event.target.value }))}
                />
                {editable ? (
                  <>
                    <div style={ROW_ACTION_STYLE}>
                      <Button
                        icon="xp-arrow-up"
                        size={ButtonSize.S}
                        color={ButtonColor.Tertiary}
                        borderless
                        aria-label={text("lucenesuite.client.common.moveup.name", { name: fieldName(row, index) })}
                        title={text("lucenesuite.client.common.moveup")}
                        disabled={index === 0}
                        buttonRef={ref(`move-up-${index}`) as React.RefObject<HTMLButtonElement>}
                        onClick={() => move(index, -1)}
                      />
                    </div>
                    <div style={ROW_ACTION_STYLE}>
                      <Button
                        icon="xp-arrow-down"
                        size={ButtonSize.S}
                        color={ButtonColor.Tertiary}
                        borderless
                        aria-label={text("lucenesuite.client.common.movedown.name", { name: fieldName(row, index) })}
                        title={text("lucenesuite.client.common.movedown")}
                        disabled={index === rows.length - 1}
                        buttonRef={ref(`move-down-${index}`) as React.RefObject<HTMLButtonElement>}
                        onClick={() => move(index, 1)}
                      />
                    </div>
                    <div style={ROW_ACTION_STYLE}>
                      <RemoveButton
                        label={text("lucenesuite.client.common.remove.name", { name: fieldName(row, index) })}
                        buttonRef={ref(`remove-${index}`) as React.RefObject<HTMLButtonElement>}
                        onClick={() => remove(index)}
                      />
                    </div>
                  </>
                ) : (
                  <>
                    <span />
                    <span />
                    <span />
                  </>
                )}
              </div>
            );
          }}
          </SortableList>
          {editable && (
            <div style={{ display: "flex", alignItems: "center", gap: Spacing.M }}>
              <Button
                label={text("lucenesuite.client.weights.add")}
                icon="xp-plus"
                color={ButtonColor.Secondary}
                disabled={rows.length >= props.maxFields}
                buttonRef={ref("add") as React.RefObject<HTMLButtonElement>}
                onClick={add}
              />
              {rows.length >= props.maxFields && <span style={LOW_EMPHASIS}>{limit}</span>}
            </div>
          )}
          {!props.withoutTester && (
            <div style={{ display: "flex", alignItems: "center", gap: Spacing.M }}>
              <Button
                label={text("lucenesuite.client.weights.try")}
                icon="xp-magnifier"
                color={ButtonColor.Tertiary}
                disabled={!sendable}
                onClick={() => props.testerPath && openTarget("queryTesterDraft", props.testerPath, serializeWeights(rows))}
              />
              {!sendable && <span style={LOW_EMPHASIS}>{tryReason}</span>}
            </div>
          )}
        </Stack>
      </div>
    </FormItemWrapper>
  );
};
