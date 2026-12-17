import type { RefObject } from "react";
import { Spacing, Stack, Tag } from "@kentico/xperience-admin-components";
import { ACTION, ofType, type ActionCardProps } from "./actions";
import { record } from "./conditions";
import { itemLabel } from "./ItemPicker";
import { AddButton, InlineError, useFocusTargets } from "./shared";
import { limitText, removeAt, type RuleItem } from "./state";
import { text } from "../text.ts";

/**
 * The hide card's body: the hidden items as removable tags, and Hide items, which opens the item picker. An item's errors show under the
 * tags, named after the item.
 * @param title An item's title: null for an item no longer in the index, undefined while loading.
 * @param maxHides Most hides per rule.
 * @param onPick Opens the item picker.
 */
export const HidesAction = ({
  entries,
  update,
  editable,
  id,
  message,
  focusLater,
  card,
  locale,
  title,
  maxHides,
  onPick,
}: ActionCardProps & {
  readonly title: (guid: string) => RuleItem | null | undefined;
  readonly maxHides: number;
  readonly onPick: () => void;
}) => {
  const { ref } = useFocusTargets();
  const hides = ofType(entries, ACTION.hide).map(({ entry, index }) => ({ entry, index, guid: String(record(entry.properties).itemGuid ?? "") }));

  // A tag has no error slot of its own, so an item's errors show under the tags, named after the item.
  const itemErrors = hides
    .flatMap(({ index, guid }) => {
      const messages = [message(index, ""), message(index, "properties"), message(index, "properties.itemGuid")].filter(Boolean).join(" ");
      return messages ? [`${itemLabel(title(guid))}: ${messages}`] : [];
    })
    .join(" ");

  return (
    <Stack spacing={Spacing.M}>
      <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.rules.hides.explanation")}</span>
      <div style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S }}>
        {hides.map(({ entry, index, guid }) => {
          const item = title(guid);
          return (
            <Tag
              key={entry.key}
              label={item === null ? text("lucenesuite.client.items.notinindex", { item: itemLabel(item) }) : itemLabel(item)}
              tooltipText={guid}
              readOnly={!editable}
              onRemoveClick={
                editable
                  ? () => {
                      update(removeAt(entries, index));
                      // The tags' own remove buttons take no ref, so focus goes to the button that adds items.
                      focusLater(`${card} [data-add] button`, `[data-add="actions"] button`);
                    }
                  : undefined
              }
            />
          );
        })}
      </div>
      <InlineError id={id(0, "hides-items")}>{itemErrors || undefined}</InlineError>
      {editable && (
        <div data-add>
          <AddButton
            id={id(0, "hides-limit")}
            label={text("lucenesuite.client.rules.hides.add")}
            limit={limitText(hides.length, maxHides, "hides", locale)}
            buttonRef={ref("add") as RefObject<HTMLButtonElement>}
            onClick={onPick}
          />
        </div>
      )}
    </Stack>
  );
};
