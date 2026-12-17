import { useEffect, useId, useMemo, useState } from "react";
import { useGlobalization, type FormComponentProps } from "@kentico/xperience-admin-base";
import {
  BorderRadius,
  FormItemWrapper,
  Icon,
  Input,
  NotificationBarAlert,
  Spacing,
  Stack,
  Tag,
} from "@kentico/xperience-admin-components";
import { clear, peek } from "../reports/handoff";
import { ItemPicker, useItemTitles } from "./ItemPicker";
import { AddButton, RemoveButton, fieldError, isEditable, keepEnterInside, useFocusTargets, useServerErrors, useTouched } from "./shared";
import {
  addPins,
  fieldValue,
  limitText,
  parseHides,
  parsePins,
  partitionErrors,
  pinAlias,
  pinControlPaths,
  removeAt,
  replaceAt,
  sameGuid,
  serializePins,
  type PinRow,
} from "./state";
import { text } from "../text.ts";

/** Props the server sends to the pins and hides components (RuleItemsClientProperties). */
export interface RuleItemsFormComponentProps extends FormComponentProps<string> {
  readonly maxPins: number;
  readonly maxPosition: number;
  readonly maxHides: number;
}

/** A stored item's title; null is an item no longer in this index, undefined one still loading. */
export const itemLabel = (item: { readonly title: string } | null | undefined) =>
  item?.title ?? (item === null ? text("lucenesuite.client.items.unknown") : text("lucenesuite.client.common.loading"));

/** Lines text up with an input that has a label above it: below the label (26 px), as tall as the input box. */
const BESIDE_INPUT = { display: "flex", alignItems: "center", gap: Spacing.M, minHeight: Spacing.XXXL, marginTop: `calc(${Spacing.XL} + ${Spacing.XXS})` } as const;

/**
 * Edits a rule's pinned items: each shows its title and a Position input; Pin items opens the item picker. Errors show on the
 * position input, or under the field for an item; a Search reports handoff prefills the first pin on Create rule.
 */
export const RulePinsFormComponent = (props: RuleItemsFormComponentProps) => {
  const { uiLocale: locale } = useGlobalization();
  const rows = useMemo(() => parsePins(props.value), [props.value]);
  const json = useMemo(() => serializePins(rows), [rows]);
  const editable = isEditable(props);
  const errors = useServerErrors(props, json, "Pins");
  const { byPath, unmatched } = partitionErrors(errors, pinControlPaths(rows), pinAlias);
  const { ref, focus } = useFocusTargets();
  const { visible, leave, leaveGroup } = useTouched(props);
  const { title, error, remember } = useItemTitles(props, rows.map((row) => row.itemGuid));
  const [picking, setPicking] = useState(false);
  const labelId = useId();
  const errorId = useId();

  const hidden = new Set(parseHides(fieldValue(props.fieldValues as Record<string, unknown>, "Hides")).map(sameGuid));
  const update = (next: readonly PinRow[]) => props.onChange?.(serializePins(next));
  // An item handed over by a Search reports row action becomes the first pin; only an empty list on Create rule takes it.
  const [handedItem] = useState(() => (editable && rows.length === 0 ? peek("rulePin", window.location.pathname) : null));
  useEffect(() => {
    clear("rulePin", window.location.pathname);
    if (handedItem !== null) {
      update([{ itemGuid: handedItem, position: "1" }]);
    }
    // Runs once on mount: the handoff is a one-time prefill.
  }, []);
  const remove = (index: number) => {
    update(removeAt(rows, index));
    focus(index > 0 ? `remove-${index - 1}` : "add");
  };
  // npm Input takes no aria-label; the row's position input is named after its item.
  useEffect(() => {
    rows.forEach((row, index) =>
      (ref(`position-${index}`).current as HTMLInputElement | null)?.setAttribute(
        "aria-label",
        text("lucenesuite.client.rules.pins.position.name", { item: itemLabel(title(row.itemGuid)) }),
      ),
    );
  });
  // An item's own errors have no control to sit on, so they show under the field, named after the item.
  const itemErrors = rows.flatMap((row, index) => {
    const path = `actions.pins[${index}].itemGuid`;
    return visible(path) && byPath.has(path) ? [`${itemLabel(title(row.itemGuid))}: ${byPath.get(path)}`] : [];
  });
  const { invalid, validationMessage } = fieldError(props, [...(visible("") ? unmatched.map((e) => e.message) : []), ...itemErrors]);
  const closePicker = () => {
    setPicking(false);
    // Deferred so it runs after the SidePanel has finished moving focus itself.
    requestAnimationFrame(() => ref("add").current?.focus());
  };

  return (
    <FormItemWrapper
      label={props.label}
      explanationText={text("lucenesuite.client.rules.pins.explanation")}
      labelId={labelId}
      invalid={invalid}
      validationMessage={validationMessage}
      validationMessageId={errorId}
      editMode={props.editMode}
    >
      <div role="group" aria-labelledby={labelId} aria-describedby={invalid ? errorId : undefined} onBlur={leaveGroup("")} onKeyDown={keepEnterInside()}>
        <Stack spacing={Spacing.M}>
          {error && <NotificationBarAlert>{error}</NotificationBarAlert>}
          {rows.map((row, index) => {
            const positionPath = `actions.pins[${index}].position`;
            const item = title(row.itemGuid);
            const positionShown = visible(positionPath) && byPath.has(positionPath);
            return (
              <div
                key={`${row.itemGuid}-${index}`}
                style={{
                  display: "flex",
                  alignItems: "flex-start",
                  gap: Spacing.M,
                  border: `${Spacing.Micro} solid var(--color-paper-border)`,
                  borderRadius: BorderRadius.RadiusM,
                  padding: `${Spacing.S} ${Spacing.S} ${Spacing.S} ${Spacing.L}`,
                }}
              >
                <div style={{ ...BESIDE_INPUT, flex: 1, minWidth: 0 }}>
                  <span aria-hidden="true" style={{ display: "inline-flex", color: "var(--color-text-default-on-light)" }}>
                    <Icon name="xp-pin" />
                  </span>
                  <span
                    title={row.itemGuid}
                    style={{ flex: 1, minWidth: 0, fontWeight: 600, color: "var(--color-text-default-on-light)", overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }}
                  >
                    {itemLabel(item)}
                  </span>
                  {item === null ? <Tag label={text("lucenesuite.client.rules.pins.notinindex")} /> : item?.contentType && <Tag label={item.contentType} />}
                </div>
                <div style={{ width: "120px", flexShrink: 0 }}>
                  <Input
                    id={`${props.name}-pin-${index}-position`}
                    label={text("lucenesuite.client.rules.pins.position")}
                    type="number"
                    min={1}
                    max={props.maxPosition}
                    value={row.position}
                    readOnly={!editable}
                    invalid={positionShown}
                    validationMessage={positionShown ? byPath.get(positionPath) : undefined}
                    inputRef={ref(`position-${index}`) as React.RefObject<HTMLInputElement>}
                    onBlur={leave(positionPath)}
                    onChange={(event) => update(replaceAt(rows, index, { ...row, position: event.target.value }))}
                  />
                </div>
                {editable && (
                  <div style={BESIDE_INPUT}>
                    <RemoveButton
                      label={text("lucenesuite.client.rules.pins.remove", { number: index + 1 })}
                      buttonRef={ref(`remove-${index}`) as React.RefObject<HTMLButtonElement>}
                      onClick={() => remove(index)}
                    />
                  </div>
                )}
              </div>
            );
          })}
          {editable && (
            <AddButton
              id={`${props.name}-pins-limit`}
              label={text("lucenesuite.client.rules.pins.add")}
              limit={limitText(rows.length, props.maxPins, "pins", locale)}
              buttonRef={ref("add") as React.RefObject<HTMLButtonElement>}
              onClick={() => setPicking(true)}
            />
          )}
        </Stack>
      </div>
      {editable && (
        <ItemPicker
          componentProps={props}
          isVisible={picking}
          headline={text("lucenesuite.client.rules.pins.picker")}
          added={new Set(rows.map((row) => sameGuid(row.itemGuid)))}
          excluded={hidden}
          excludedNote={text("lucenesuite.client.rules.pins.hidden")}
          onAdd={(items) => {
            remember(items);
            update(addPins(rows, items.map((item) => item.itemGuid)));
            closePicker();
          }}
          onClose={closePicker}
        />
      )}
    </FormItemWrapper>
  );
};
