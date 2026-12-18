import { type RefObject } from "react";
import { useGlobalization } from "@kentico/xperience-admin-base";
import { ConditionOperatorLine, MenuItem, NotificationBarAlert, Select, Spacing, Stack } from "@kentico/xperience-admin-components";
import type { ContactGroup } from "../query-tester/compare";
import type { EntryControlProps } from "./conditions";
import { AddButton, ROW_ACTION_STYLE, RemoveButton, grid, useFocusTargets } from "./shared";
import { limitText, nameOptions, operatorText, removeAt, replaceAt, type LimitedList } from "./state";
import { text } from "../text.ts";

const ROW = "minmax(0,10fr) auto";

/** The names a list condition offers: undefined while loading, null when they could not be loaded. */
export interface NameChoices {
  /** False when the user may not see them; `items` is then empty. */
  readonly allowed: boolean;
  /** True when more exist than are listed. */
  readonly truncated: boolean;
  readonly items: readonly ContactGroup[];
}

/** The words of a list condition, in the admin's language. */
export interface NameListTexts {
  /** Each picker's label. */
  readonly label: string;
  /** The explanation shown when the list is truncated. */
  readonly truncated: string;
  /** The remove button's label for row `number` (1-based). */
  readonly remove: (number: number) => string;
  /** The add button's label. */
  readonly add: string;
}

/**
 * The controls of a condition that holds a list of code names (contact groups or member roles): one row per name, any of which must match,
 * each picked from the site's names, with "Or" between rows and an add button below. Says why nothing can be picked when `unavailable` is set.
 * @param member The settings member holding the names, such as `contactGroups`.
 * @param idPrefix The prefix of each row's id and focus target, such as `contactgroup`.
 * @param choices The names to pick from: undefined while loading, null when they could not be loaded.
 * @param unavailable Why no name can be picked, or undefined.
 * @param max The most names the server accepts.
 * @param list What the add button's limit text names.
 * @param texts The words of the controls.
 */
export const NameListCondition = ({
  properties,
  onChange,
  editable,
  id,
  error,
  touch,
  member,
  idPrefix,
  choices,
  unavailable,
  max,
  list,
  texts,
}: EntryControlProps & {
  readonly member: string;
  readonly idPrefix: string;
  readonly choices: NameChoices | null | undefined;
  readonly unavailable: string | undefined;
  readonly max: number;
  readonly list: LimitedList;
  readonly texts: NameListTexts;
}) => {
  const { uiLocale: locale } = useGlobalization();
  const { ref, focus } = useFocusTargets();
  const stored = properties[member];
  const names = Array.isArray(stored) ? stored.map((name) => (typeof name === "string" ? name : "")) : [];
  const items = choices?.allowed ? choices.items : [];
  const loading = choices === undefined;
  /** Saves the settings with `next` as the names. */
  const setNames = (next: readonly string[]) => onChange({ ...properties, [member]: next });
  /** The focus target `key` as an input's ref. */
  const inputRef = (key: string) => ref(key) as RefObject<HTMLInputElement>;
  /** The focus target `key` as a button's ref. */
  const buttonRef = (key: string) => ref(key) as RefObject<HTMLButtonElement>;

  /** Name `j`: its picker, the remove button, and "Or" before it. */
  const row = (name: string, j: number) => {
    const field = `${member}[${j}]`;
    return (
      <div key={j}>
        {/* Any of the names must match, so "Or" stands between them. */}
        {j > 0 && <ConditionOperatorLine operator={operatorText("Or")} />}
        <div style={grid(ROW)}>
          <Select
            id={id(`${idPrefix}-${j}`)}
            label={texts.label}
            value={name}
            readOnly={!editable}
            disabled={loading}
            explanationText={loading ? text("lucenesuite.client.common.loading") : choices?.truncated ? texts.truncated : undefined}
            inputRef={inputRef(`${idPrefix}-${j}`)}
            {...error(field)}
            onChange={(selected) => {
              touch(field);
              if ((selected ?? "") !== name) {
                setNames(replaceAt(names, j, selected ?? ""));
              }
            }}
          >
            {nameOptions(items, name).map((option) => (
              <MenuItem key={option.value} primaryLabel={option.primary} secondaryLabel={option.secondary} value={option.value} selected={option.value === name} />
            ))}
          </Select>
          {editable && names.length > 1 ? (
            <div style={ROW_ACTION_STYLE}>
              <RemoveButton
                label={texts.remove(j + 1)}
                buttonRef={buttonRef(`remove-${j}`)}
                onClick={() => {
                  setNames(removeAt(names, j));
                  focus(j > 0 ? `remove-${j - 1}` : "add");
                }}
              />
            </div>
          ) : (
            <span />
          )}
        </div>
      </div>
    );
  };

  return (
    <Stack spacing={Spacing.M}>
      {unavailable !== undefined && <NotificationBarAlert>{unavailable}</NotificationBarAlert>}
      {names.map(row)}
      {editable && (
        <AddButton
          id={id(`${idPrefix}s-limit`)}
          label={texts.add}
          limit={limitText(names.length, max, list, locale)}
          buttonRef={buttonRef("add")}
          onClick={() => {
            setNames([...names, ""]);
            focus(`${idPrefix}-${names.length}`);
          }}
        />
      )}
    </Stack>
  );
};
