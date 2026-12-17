import { useGlobalization } from "@kentico/xperience-admin-base";
import { useId, useMemo } from "react";
import { FormItemWrapper, Input, Spacing, Stack } from "@kentico/xperience-admin-components";
import { AddButton, ROW_ACTION_STYLE, RemoveButton, fieldError, isEditable, keepEnterInside, useFocusTargets, useServerErrors, useTouched, type RuleJsonFormComponentProps } from "./shared";
import { boostAlias, boostControlPaths, emptyBoost, limitText, parseBoosts, partitionErrors, removeAt, replaceAt, serializeBoosts, type BoostRow } from "./state";
import { text } from "../text.ts";

/** Edits a rule's boosts as rows of field, value and strength; each error shows on its input. */
export const RuleBoostsFormComponent = (props: RuleJsonFormComponentProps) => {
  const { uiLocale: locale } = useGlobalization();
  const rows = useMemo(() => parseBoosts(props.value), [props.value]);
  const json = useMemo(() => serializeBoosts(rows), [rows]);
  const editable = isEditable(props);
  const errors = useServerErrors(props, json, "Boosts");
  const { byPath, unmatched } = partitionErrors(errors, boostControlPaths(rows), boostAlias);
  const { ref, focus } = useFocusTargets();
  const { visible, leave, leaveGroup } = useTouched(props);
  const labelId = useId();
  const errorId = useId();
  const { invalid, validationMessage } = fieldError(props, visible("") ? unmatched.map((e) => e.message) : []);

  const update = (next: readonly BoostRow[]) => props.onChange?.(serializeBoosts(next));
  const add = () => {
    update([...rows, emptyBoost]);
    focus(`field-${rows.length}`);
  };
  const remove = (index: number) => {
    update(removeAt(rows, index));
    focus(index > 0 ? `remove-${index - 1}` : "add");
  };
  const field = (index: number, name: keyof BoostRow, label: string, extra: object = {}) => {
    const path = `actions.boosts[${index}].${name}`;
    return (
      <Input
        id={`${props.name}-boost-${index}-${name}`}
        label={label}
        value={rows[index][name]}
        readOnly={!editable}
        invalid={visible(path) && byPath.has(path)}
        validationMessage={visible(path) ? byPath.get(path) : undefined}
        onBlur={leave(path)}
        inputRef={ref(`${name}-${index}`) as React.RefObject<HTMLInputElement>}
        onChange={(event) => update(replaceAt(rows, index, { ...rows[index], [name]: event.target.value }))}
        {...extra}
      />
    );
  };

  return (
    <FormItemWrapper
      label={props.label}
      explanationText={text("lucenesuite.client.rules.boosts.explanation")}
      labelId={labelId}
      invalid={invalid}
      validationMessage={validationMessage}
      validationMessageId={errorId}
      editMode={props.editMode}
    >
      <div role="group" aria-labelledby={labelId} aria-describedby={invalid ? errorId : undefined} onBlur={leaveGroup("")} onKeyDown={keepEnterInside()}>
        <Stack spacing={Spacing.M}>
          {rows.map((_, index) => (
            <div key={index} style={{ display: "grid", gridTemplateColumns: "minmax(0,4fr) minmax(0,4fr) minmax(0,2fr) auto", gap: Spacing.L, alignItems: "start" }}>
              {field(index, "field", text("lucenesuite.client.rules.boosts.field"))}
              {field(index, "value", text("lucenesuite.client.rules.facet.value"))}
              {field(index, "strength", text("lucenesuite.client.rules.boosts.strength"), { type: "number", min: -100, max: 100 })}
              {editable ? (
                <div style={ROW_ACTION_STYLE}>
                  <RemoveButton
                    label={text("lucenesuite.client.rules.boosts.remove", { number: index + 1 })}
                    buttonRef={ref(`remove-${index}`) as React.RefObject<HTMLButtonElement>}
                    onClick={() => remove(index)}
                  />
                </div>
              ) : (
                <span />
              )}
            </div>
          ))}
          {editable && (
            <AddButton
              id={`${props.name}-boosts-limit`}
              label={text("lucenesuite.client.rules.boosts.add")}
              limit={limitText(rows.length, props.maxBoosts, "boosts", locale)}
              buttonRef={ref("add") as React.RefObject<HTMLButtonElement>}
              onClick={add}
            />
          )}
        </Stack>
      </div>
    </FormItemWrapper>
  );
};
