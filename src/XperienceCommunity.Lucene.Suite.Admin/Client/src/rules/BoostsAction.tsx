import type { RefObject } from "react";
import { Input, Spacing, Stack } from "@kentico/xperience-admin-components";
import { ACTION, integerOrText, newBoost, ofType, type ActionCardProps } from "./actions";
import { record, settingPath } from "./conditions";
import { AddButton, ROW_ACTION_STYLE, RemoveButton, grid, useFocusTargets } from "./shared";
import { limitText, removeAt } from "./state";
import { text } from "../text.ts";

/**
 * The boost card's body: rows of field, value and strength, each error on its input (a row already boosted shows on its value), and Add
 * boost.
 * @param maxBoosts Most boosts per rule.
 */
export const BoostsAction = ({ entries, update, editable, id, error, focusLater, card, locale, maxBoosts }: ActionCardProps & { readonly maxBoosts: number }) => {
  const { ref } = useFocusTargets();
  const boosts = ofType(entries, ACTION.boost);

  /** Appends an empty boost and focuses its field. */
  const add = () => {
    const boost = newBoost();
    update([...entries, boost]);
    focusLater(`#${id(boost.key, "field")}`);
  };
  /** Removes boost `b` and focuses the previous boost's Remove button, or Add boost for the first. */
  const remove = (b: number) => {
    update(removeAt(entries, boosts[b].index));
    focusLater(b > 0 ? `#${id(boosts[b - 1].entry.key, "remove")} button` : `${card} [data-add] button`, `[data-add="actions"] button`);
  };

  return (
    <Stack spacing={Spacing.M}>
      <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.rules.boosts.explanation")}</span>
      {boosts.map(({ entry, index }, b) => {
        const properties = record(entry.properties);
        /** One of the row's inputs; `name` is the setting it edits. */
        const field = (name: "field" | "value" | "strength", label: string, extra: object = {}) => {
          const stored = properties[name];
          // A row already boosted has no control of its own; its error shows on the value.
          const own = error(index, settingPath(name));
          const row = name === "value" ? error(index, "") : undefined;
          const message = [own.validationMessage, row?.validationMessage].filter(Boolean).join(" ") || undefined;
          return (
            <Input
              id={id(entry.key, name)}
              label={label}
              value={stored === undefined ? "" : String(stored)}
              readOnly={!editable}
              {...own}
              invalid={message !== undefined}
              validationMessage={message}
              onChange={(event) =>
                update(
                  entries.map((existing, i) =>
                    i === index ? { ...existing, properties: { ...record(existing.properties), [name]: name === "strength" ? integerOrText(event.target.value) : event.target.value } } : existing,
                  ),
                )
              }
              {...extra}
            />
          );
        };
        return (
          <div key={entry.key} style={grid("minmax(0,4fr) minmax(0,4fr) minmax(0,2fr) auto")}>
            {field("field", text("lucenesuite.client.rules.boosts.field"))}
            {field("value", text("lucenesuite.client.rules.facet.value"))}
            {field("strength", text("lucenesuite.client.rules.boosts.strength"), { type: "number", min: -100, max: 100 })}
            {editable ? (
              <div id={id(entry.key, "remove")} style={ROW_ACTION_STYLE}>
                <RemoveButton label={text("lucenesuite.client.rules.boosts.remove", { number: b + 1 })} onClick={() => remove(b)} />
              </div>
            ) : (
              <span />
            )}
          </div>
        );
      })}
      {editable && (
        <div data-add>
          <AddButton
            id={id(0, "boosts-limit")}
            label={text("lucenesuite.client.rules.boosts.add")}
            limit={limitText(boosts.length, maxBoosts, "boosts", locale)}
            buttonRef={ref("add") as RefObject<HTMLButtonElement>}
            onClick={add}
          />
        </div>
      )}
    </Stack>
  );
};
