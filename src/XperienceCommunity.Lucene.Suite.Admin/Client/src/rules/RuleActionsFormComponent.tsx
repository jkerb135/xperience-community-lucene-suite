import { useEffect, useId, useRef, useState } from "react";
import { useGlobalization, type FormComponentProps } from "@kentico/xperience-admin-base";
import { FormItemWrapper, NotificationBarAlert, NotificationBarWarning, Spacing, Stack } from "@kentico/xperience-admin-components";
import { clear, peek } from "../reports/handoff";
import { visuallyHidden } from "../reports/dashboard";
import {
  ACTION,
  actionCards,
  addHides,
  addPins,
  builtIn,
  newAction,
  newBoost,
  ofType,
  parseActions,
  partitionActionErrors,
  serializeActions,
  type ActionCard,
  type ActionCardProps,
  type ActionEntry,
} from "./actions";
import { BoostsAction } from "./BoostsAction";
import { record } from "./conditions";
import { CustomDataAction } from "./CustomDataAction";
import { DeveloperEntry } from "./DeveloperEntry";
import { EntryCard } from "./EntryCard";
import { HidesAction } from "./HidesAction";
import { ItemPicker, useItemTitles } from "./ItemPicker";
import { PinsAction } from "./PinsAction";
import { findType, type RuleType } from "./ruleTypes";
import { RuleTypesStatus, fieldError, firstControl, isEditable, keepEnterInside, useFocusLater, useRuleTypes, useServerErrors, useTouched } from "./shared";
import { sameGuid } from "./state";
import { TypeMenu } from "./TypeMenu";
import { text } from "../text.ts";

/** Props the server sends to the actions component (RuleActionsClientProperties). */
export interface RuleItemsFormComponentProps extends FormComponentProps<string> {
  readonly maxPins: number;
  readonly maxPosition: number;
  readonly maxHides: number;
  readonly maxBoosts: number;
}

/** The paths below a built-in action that its card's controls show errors for; developers' actions show every setting's own. */
const OWNED: Readonly<Record<string, RegExp>> = {
  [ACTION.pin]: /^(|properties|properties\.(position|itemGuid))$/,
  [ACTION.hide]: /^(|properties|properties\.itemGuid)$/,
  [ACTION.boost]: /^(|properties\.(field|value|strength))$/,
  [ACTION.customData]: /^properties\.data$/,
};

/** Where an item picker adds items: as pins or as hides. */
type Picking = typeof ACTION.pin | typeof ACTION.hide;

/**
 * The rule's actions: one card per built-in action type present (pins and hides with the item picker, boosts, custom data), one card per
 * developer's action with its settings form, and a notice card for a type this site does not register (kept as saved). Editors add actions
 * from the type menu and remove cards; viewers see the same layout without inputs.
 */
export const RuleActionsFormComponent = (props: RuleItemsFormComponentProps) => {
  const { uiLocale: locale } = useGlobalization();
  const editable = isEditable(props);
  const labelId = useId();
  const errorId = useId();
  const root = useRef<HTMLDivElement>(null);
  const focusLater = useFocusLater(root);
  const { types, reload } = useRuleTypes();

  // The list keeps editor keys between renders; a value the component did not write (a reload) is read again.
  const [state, setState] = useState(() => ({ value: props.value, entries: parseActions(props.value) }));
  let entries = state.entries;
  if (props.value !== state.value) {
    entries = parseActions(props.value);
    setState({ value: props.value, entries });
  }
  // Unreadable stored actions show as none and stay as stored until the editor adds one; the field lists their errors.
  const shown = entries ?? [];
  /** Shows and posts new actions. */
  const update = (next: ActionEntry[]) => {
    const value = serializeActions(next);
    setState({ value, entries: next });
    props.onChange?.(value);
  };

  // An item handed over by a Search reports or query tester row action becomes the first pin or hide; only an empty editor on Create rule takes it.
  const [handed] = useState(() =>
    editable && shown.length === 0 ? { pin: peek("rulePin", window.location.pathname), hide: peek("ruleHide", window.location.pathname) } : null,
  );
  useEffect(() => {
    clear("rulePin", window.location.pathname);
    clear("ruleHide", window.location.pathname);
    if (handed?.pin) {
      update(addPins([], [handed.pin]));
    } else if (handed?.hide) {
      update(addHides([], [handed.hide]));
    }
    // Runs once on mount: the handoff is a one-time prefill.
  }, []);

  const guids = shown.flatMap((entry) => (builtIn(entry.type) === ACTION.pin || builtIn(entry.type) === ACTION.hide ? [String(record(entry.properties).itemGuid ?? "")] : []));
  const { title, error: titlesError, remember } = useItemTitles(props, guids);
  const [picking, setPicking] = useState<Picking>();

  const errors = partitionActionErrors(useServerErrors(props, props.value ?? "", "Actions"));
  const { visible, leave } = useTouched(props);
  const [announcement, setAnnouncement] = useState("");

  /** A page-unique id for a part of the action with editor key `key`. */
  const id = (key: number, suffix: string) => `${props.name}-a${key}-${suffix}`;
  // Left fields are remembered per action rather than per position, so removing one never shows errors on the one that moves up.
  /** The path a left field of the action at `index` is remembered under. */
  const touchedPath = (index: number, field: string) => [`a${shown[index].key}`, field].filter(Boolean).join(".");
  /** The visible errors of the action at `index` whose path below it passes `test`. */
  const visibleErrors = (index: number, test: (field: string) => boolean) =>
    errors.entry(index).filter((error) => test(error.field) && visible(touchedPath(index, error.field)));
  /** The visible messages at `field` of the action at `index`, or undefined. */
  const message = (index: number, field: string) =>
    visibleErrors(index, (path) => path === field)
      .map((error) => error.message)
      .join(" ") || undefined;
  /** The selector of a card. */
  const selector = (card: ActionCard) => `[data-entry="${card.key}"]`;
  /** What a built-in action's card body gets. */
  const cardProps = (card: ActionCard): ActionCardProps => ({
    entries: shown,
    update,
    editable,
    id,
    error: (index, field) => {
      const shownMessage = message(index, field);
      return { invalid: shownMessage !== undefined, validationMessage: shownMessage, onBlur: leave(touchedPath(index, field)) };
    },
    message,
    focusLater,
    card: selector(card),
    locale,
  });
  const cards = actionCards(shown);

  /** Starts adding the picked type: the item picker for pins and hides, a new row for boosts, a new card for any other type. */
  const add = (type: RuleType) => {
    const preset = builtIn(type.identifier);
    if (preset === ACTION.pin || preset === ACTION.hide) {
      setPicking(preset);
      return;
    }

    const entry = preset === ACTION.boost ? newBoost() : newAction(type.identifier, preset === ACTION.customData ? { data: {} } : undefined);
    update([...shown, entry]);
    const card = `[data-entry="${preset ?? entry.key}"]`;
    focusLater(preset === ACTION.boost ? `#${id(entry.key, "field")}` : firstControl(card), `${card} [data-heading]`);
  };

  /** Removes a card's actions, announces it and focuses the previous card's Remove button, or Add action for the first. */
  const remove = (card: ActionCard, name: string) => {
    const position = cards.indexOf(card);
    update(shown.filter((_, index) => !card.indexes.includes(index)));
    setAnnouncement(text("lucenesuite.client.rules.removed.action", { name }));
    focusLater(position > 0 ? `${selector(cards[position - 1])} [data-remove] button` : `[data-add="actions"] button`);
  };

  /** Closes the item picker; focus returns to the card's add button, or to Add action when no card was made. */
  const closePicker = (preset: Picking) => {
    setPicking(undefined);
    focusLater(`[data-entry="${preset}"] [data-add] button`, `[data-add="actions"] button`);
  };

  /** A card: its type's controls, a developer's settings form, or the unknown-type notice. */
  const cardView = (card: ActionCard) => {
    const preset = builtIn(card.type);
    const type = types ? findType(types, "action", card.type) : undefined;
    const name = type?.displayName ?? text("lucenesuite.client.rules.unknown.action");
    const controls = cardProps(card);
    const [first] = card.indexes;
    const owned = preset ? OWNED[preset] : type ? /^properties\.[^.[]+$/ : /^$/;
    const unowned = card.indexes
      .flatMap((index) => visibleErrors(index, (field) => !owned.test(field)))
      .map((error) => error.message)
      .join(" ");

    let body;
    switch (preset) {
      case ACTION.pin:
        body = <PinsAction {...controls} title={title} maxPins={props.maxPins} maxPosition={props.maxPosition} onPick={() => setPicking(ACTION.pin)} />;
        break;
      case ACTION.hide:
        body = <HidesAction {...controls} title={title} maxHides={props.maxHides} onPick={() => setPicking(ACTION.hide)} />;
        break;
      case ACTION.boost:
        body = <BoostsAction {...controls} maxBoosts={props.maxBoosts} />;
        break;
      case ACTION.customData:
        body = <CustomDataAction {...controls} />;
        break;
      default:
        body = type ? (
          <DeveloperEntry
            kind="action"
            type={card.type}
            name={type.displayName}
            properties={shown[first].properties}
            onChange={(properties) => update(shown.map((entry, index) => (index === first ? { ...entry, properties } : entry)))}
            editable={editable}
            idPrefix={id(shown[first].key, "settings")}
            serverError={(member) => message(first, ["properties", member].join("."))}
          />
        ) : (
          <NotificationBarWarning>{text("lucenesuite.client.rules.unknown.action.text", { type: card.type })}</NotificationBarWarning>
        );
    }

    return (
      <EntryCard
        key={card.key}
        entryKey={card.key}
        level={3}
        headingId={id(first === undefined ? 0 : shown[first].key, "heading")}
        name={name}
        icon={type?.iconName ?? "xp-exclamation-triangle"}
        removeLabel={editable ? text("lucenesuite.client.rules.action.remove", { name }) : undefined}
        onRemove={() => remove(card, name)}
        errors={unowned || undefined}
      >
        {body}
      </EntryCard>
    );
  };

  // Errors no action owns, such as "add at least one action" or an unreadable value, show under the field.
  const { invalid, validationMessage } = fieldError(props, errors.field.filter((error) => visible(error.path)).map((error) => error.message));
  const pinned = new Set(ofType(shown, ACTION.pin).map(({ entry }) => sameGuid(String(record(entry.properties).itemGuid ?? ""))));
  const hidden = new Set(ofType(shown, ACTION.hide).map(({ entry }) => sameGuid(String(record(entry.properties).itemGuid ?? ""))));

  return (
    // The Actions section heading above already names the field, so its label is for screen readers only.
    <FormItemWrapper invalid={invalid} validationMessage={validationMessage} validationMessageId={errorId} editMode={props.editMode}>
      <div ref={root} role="group" aria-labelledby={labelId} aria-describedby={invalid ? errorId : undefined} onKeyDown={keepEnterInside()}>
        <span id={labelId} style={visuallyHidden}>
          {props.label}
        </span>
        <Stack spacing={Spacing.M}>
          {titlesError && <NotificationBarAlert>{titlesError}</NotificationBarAlert>}
          <div role="status" style={visuallyHidden}>
            {announcement}
          </div>
          {!types ? (
            <RuleTypesStatus types={types} onRetry={() => void reload()} />
          ) : (
            <>
              {cards.length === 0 && <span style={{ color: "var(--color-text-default-on-light)" }}>{text("lucenesuite.client.rules.noactions")}</span>}
              {cards.map(cardView)}
              {editable && (
                <div data-add="actions">
                  <TypeMenu
                    types={types}
                    kind="action"
                    label={text("lucenesuite.client.rules.action.add")}
                    limit={null}
                    unavailable={(type) =>
                      builtIn(type.identifier) === ACTION.customData && ofType(shown, ACTION.customData).length > 0 ? text("lucenesuite.client.rules.action.once") : undefined
                    }
                    onPick={add}
                  />
                </div>
              )}
            </>
          )}
        </Stack>
      </div>
      {editable && (
        <ItemPicker
          componentProps={props}
          isVisible={picking !== undefined}
          headline={text(picking === ACTION.hide ? "lucenesuite.client.rules.hides.picker" : "lucenesuite.client.rules.pins.picker")}
          added={picking === ACTION.hide ? hidden : pinned}
          excluded={picking === ACTION.hide ? pinned : hidden}
          excludedNote={text(picking === ACTION.hide ? "lucenesuite.client.rules.hides.pinned" : "lucenesuite.client.rules.pins.hidden")}
          onAdd={(items) => {
            remember(items);
            const chosen = items.map((item) => item.itemGuid);
            update(picking === ACTION.hide ? addHides(shown, chosen) : addPins(shown, chosen));
            closePicker(picking ?? ACTION.pin);
          }}
          onClose={() => closePicker(picking ?? ACTION.pin)}
        />
      )}
    </FormItemWrapper>
  );
};
