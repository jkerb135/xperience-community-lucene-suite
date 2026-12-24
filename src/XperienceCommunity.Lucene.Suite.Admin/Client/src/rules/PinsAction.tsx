import { useEffect, type RefObject } from "react";
import { BorderRadius, Checkbox, Icon, Input, Spacing, Stack, Tag } from "@kentico/xperience-admin-components";
import { ACTION, integerOrText, ofType, respectFilters, setRespectFilters, type ActionCardProps } from "./actions";
import { record } from "./conditions";
import { itemLabel } from "./ItemPicker";
import { AddButton, InlineError, RemoveButton, useFocusTargets } from "./shared";
import { limitText, removeAt, type RuleItem } from "./state";
import { text } from "../text.ts";

/** Centers a part of a pin row on the Position input's line: as tall as the input box, so an error under the input never moves it. */
const ON_INPUT_LINE = { display: "flex", alignItems: "center", gap: Spacing.M, minHeight: Spacing.XXXL } as const;

/**
 * The pin card's body: each pinned item with its title and a Position input, the "must match the applied filters" checkbox, and Pin items,
 * which opens the item picker. The checkbox shows mixed while pins differ and leaves each pin's setting alone until it is changed, which
 * then sets every pin. An item's own errors show under the rows, named after the item.
 * @param title An item's title: null for an item no longer in the index, undefined while loading.
 * @param maxPins Most pins per rule.
 * @param maxPosition Highest position.
 * @param onPick Opens the item picker.
 */
export const PinsAction = ({
  entries,
  update,
  editable,
  id,
  error,
  message,
  focusLater,
  card,
  locale,
  title,
  maxPins,
  maxPosition,
  onPick,
}: ActionCardProps & {
  readonly title: (guid: string) => RuleItem | null | undefined;
  readonly maxPins: number;
  readonly maxPosition: number;
  readonly onPick: () => void;
}) => {
  const { ref } = useFocusTargets();
  const pins = ofType(entries, ACTION.pin);
  const respect = respectFilters(entries);
  const guidOf = (properties: unknown) => String(record(properties).itemGuid ?? "");

  // npm Input takes no aria-label; each position input is named after its item.
  useEffect(() => {
    pins.forEach(({ entry }) =>
      (ref(`position-${entry.key}`).current as HTMLInputElement | null)?.setAttribute(
        "aria-label",
        text("lucenesuite.client.rules.pins.position.name", { item: itemLabel(title(guidOf(entry.properties))) }),
      ),
    );
  });

  /** Removes pin `p` and focuses the previous pin's Remove button, or Pin items for the first. */
  const remove = (p: number) => {
    update(removeAt(entries, pins[p].index));
    focusLater(p > 0 ? `#${id(pins[p - 1].entry.key, "remove")} button` : `${card} [data-add] button`, `[data-add="actions"] button`);
  };

  // An item's own errors have no control to sit on, so they show under the rows, named after the item.
  const itemErrors = pins
    .flatMap(({ entry, index }) => {
      const messages = [message(index, ""), message(index, "properties"), message(index, "properties.itemGuid")].filter(Boolean).join(" ");
      return messages ? [`${itemLabel(title(guidOf(entry.properties)))}: ${messages}`] : [];
    })
    .join(" ");

  return (
    <Stack spacing={Spacing.M}>
      <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.rules.pins.explanation")}</span>
      {pins.map(({ entry, index }, p) => {
        const item = title(guidOf(entry.properties));
        const position = record(entry.properties).position;
        return (
          <div
            key={entry.key}
            style={{
              display: "flex",
              alignItems: "flex-start",
              gap: Spacing.M,
              border: `${Spacing.Micro} solid var(--color-paper-border)`,
              borderRadius: BorderRadius.RadiusM,
              padding: `${Spacing.S} ${Spacing.S} ${Spacing.S} ${Spacing.L}`,
            }}
          >
            {/* The title always stays readable: it wraps rather than shrinking away, and the tag moves below it when the row is narrow. */}
            <div style={{ ...ON_INPUT_LINE, flex: 1, minWidth: 0, flexWrap: "wrap", rowGap: Spacing.XS }}>
              <span aria-hidden="true" style={{ display: "inline-flex", color: "var(--color-text-default-on-light)" }}>
                <Icon name="xp-pin" />
              </span>
              <span title={guidOf(entry.properties)} style={{ flex: "1 1 auto", minWidth: 0, fontWeight: 600, color: "var(--color-text-default-on-light)", overflowWrap: "anywhere" }}>
                {itemLabel(item)}
              </span>
              <span style={{ maxWidth: "100%", overflow: "hidden" }}>
                {item === null ? <Tag label={text("lucenesuite.client.rules.pins.notinindex")} /> : item?.contentType && <Tag label={item.contentType} />}
              </span>
            </div>
            {/* The label sits beside its input, on the row's one line, rather than above it. */}
            <label htmlFor={id(entry.key, "position")} style={{ ...ON_INPUT_LINE, flexShrink: 0, color: "var(--color-text-default-on-light)" }}>
              {text("lucenesuite.client.rules.pins.position")}
            </label>
            <div style={{ width: "120px", flexShrink: 0 }}>
              <Input
                id={id(entry.key, "position")}
                type="number"
                min={1}
                max={maxPosition}
                value={position === undefined ? "" : String(position)}
                readOnly={!editable}
                inputRef={ref(`position-${entry.key}`) as RefObject<HTMLInputElement>}
                {...error(index, "properties.position")}
                onChange={(event) =>
                  update(entries.map((existing, i) => (i === index ? { ...existing, properties: { ...record(existing.properties), position: integerOrText(event.target.value) } } : existing)))
                }
              />
            </div>
            {editable && (
              <div id={id(entry.key, "remove")} style={ON_INPUT_LINE}>
                <RemoveButton label={text("lucenesuite.client.rules.pins.remove", { number: p + 1 })} onClick={() => remove(p)} />
              </div>
            )}
          </div>
        );
      })}
      <InlineError id={id(0, "pins-items")}>{itemErrors || undefined}</InlineError>
      <Checkbox
        label={text("lucenesuite.client.rules.pins.respectfilters")}
        checked={respect === true}
        indetermined={respect === null}
        disabled={!editable}
        onChange={(_, checked) => update(setRespectFilters(entries, checked))}
      />
      {editable && (
        <div data-add>
          <AddButton
            id={id(0, "pins-limit")}
            label={text("lucenesuite.client.rules.pins.add")}
            limit={limitText(pins.length, maxPins, "pins", locale)}
            buttonRef={ref("add") as RefObject<HTMLButtonElement>}
            onClick={onPick}
          />
        </div>
      )}
    </Stack>
  );
};
