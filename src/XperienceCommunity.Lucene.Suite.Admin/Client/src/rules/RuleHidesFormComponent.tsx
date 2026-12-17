import { useGlobalization } from "@kentico/xperience-admin-base";
import { useEffect, useId, useMemo, useState } from "react";
import { FormItemWrapper, NotificationBarAlert, Spacing, Stack, Tag } from "@kentico/xperience-admin-components";
import { clear, peek } from "../reports/handoff";
import { ItemPicker, itemLabel, useItemTitles } from "./ItemPicker";
import type { RuleItemsFormComponentProps } from "./RulePinsFormComponent";
import { AddButton, fieldError, isEditable, useFocusTargets, useServerErrors, useTouched } from "./shared";
import { addHides, fieldValue, hideControlPaths, limitText, parseHides, parsePins, partitionErrors, removeAt, sameGuid, serializeHides } from "./state";
import { text } from "../text.ts";

/**
 * Edits a rule's hidden items as removable tags; Hide items opens the item picker. An item's errors show under the field, named
 * after the item; a Search reports handoff prefills the hidden item on Create rule.
 */
export const RuleHidesFormComponent = (props: RuleItemsFormComponentProps) => {
  const { uiLocale: locale } = useGlobalization();
  const hides = useMemo(() => parseHides(props.value), [props.value]);
  const json = useMemo(() => serializeHides(hides), [hides]);
  const editable = isEditable(props);
  const errors = useServerErrors(props, json, "Hides");
  const { visible, leaveGroup } = useTouched(props);
  const { byPath, unmatched } = partitionErrors(errors, hideControlPaths(hides));
  const { ref, focus } = useFocusTargets();
  const { title, error, remember } = useItemTitles(props, hides);
  const [picking, setPicking] = useState(false);
  const labelId = useId();
  const errorId = useId();

  const pinned = new Set(parsePins(fieldValue(props.fieldValues as Record<string, unknown>, "Pins")).map((pin) => sameGuid(pin.itemGuid)));
  const update = (next: readonly string[]) => props.onChange?.(serializeHides(next));
  // An item handed over by a Search reports row action becomes the hidden item; only an empty list on Create rule takes it.
  const [handedItem] = useState(() => (editable && hides.length === 0 ? peek("ruleHide", window.location.pathname) : null));
  useEffect(() => {
    clear("ruleHide", window.location.pathname);
    if (handedItem !== null) {
      update([handedItem]);
    }
    // Runs once on mount: the handoff is a one-time prefill.
  }, []);
  // The tags' own remove buttons take no ref, so focus goes to the button that adds items.
  const remove = (index: number) => {
    update(removeAt(hides, index));
    focus("add");
  };
  // A tag has no error slot of its own, so an item's errors show under the field, named after the item.
  const itemErrors = hides.flatMap((guid, index) => {
    const path = `actions.hides[${index}]`;
    return visible(path) && byPath.has(path) ? [`${itemLabel(title(guid))}: ${byPath.get(path)}`] : [];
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
      explanationText={text("lucenesuite.client.rules.hides.explanation")}
      labelId={labelId}
      invalid={invalid}
      validationMessage={validationMessage}
      validationMessageId={errorId}
      editMode={props.editMode}
    >
      <div role="group" aria-labelledby={labelId} aria-describedby={invalid ? errorId : undefined} onBlur={leaveGroup("")}>
        <Stack spacing={Spacing.M}>
          {error && <NotificationBarAlert>{error}</NotificationBarAlert>}
          {hides.length > 0 && (
            <div style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S }}>
              {hides.map((guid, index) => {
                const item = title(guid);
                return (
                  <Tag
                    key={`${guid}-${index}`}
                    label={item === null ? text("lucenesuite.client.items.notinindex", { item: itemLabel(item) }) : itemLabel(item)}
                    tooltipText={guid}
                    readOnly={!editable}
                    onRemoveClick={editable ? () => remove(index) : undefined}
                  />
                );
              })}
            </div>
          )}
          {editable && (
            <AddButton
              id={`${props.name}-hides-limit`}
              label={text("lucenesuite.client.rules.hides.add")}
              limit={limitText(hides.length, props.maxHides, "hides", locale)}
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
          headline={text("lucenesuite.client.rules.hides.picker")}
          added={new Set(hides.map(sameGuid))}
          excluded={pinned}
          excludedNote={text("lucenesuite.client.rules.hides.pinned")}
          onAdd={(items) => {
            remember(items);
            update(addHides(hides, items.map((item) => item.itemGuid)));
            closePicker();
          }}
          onClose={closePicker}
        />
      )}
    </FormItemWrapper>
  );
};
