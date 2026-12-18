import { type RefObject } from "react";
import { useGlobalization } from "@kentico/xperience-admin-base";
import { ConditionOperatorLine, MenuItem, NotificationBarAlert, Select, Spacing, Stack } from "@kentico/xperience-admin-components";
import { unavailableGroups } from "../query-tester/compare";
import type { ContactGroupsState } from "../query-tester/ContactGroupsPanel";
import type { EntryControlProps } from "./conditions";
import { AddButton, ROW_ACTION_STYLE, RemoveButton, grid, useFocusTargets } from "./shared";
import { contactGroupOptions, limitText, operatorText, removeAt, replaceAt } from "./state";
import { text } from "../text.ts";

const ROW = "minmax(0,10fr) auto";

/**
 * The contact group condition's controls: one row per contact group, any of which the visitor's contact must be in, each picked from the
 * site's contact groups, with "Or" between rows and "Add contact group" below. Says why no group can be picked under the customer data
 * platform or without Contact groups access.
 * @param groups The contact groups to pick from: undefined while loading, null when they could not be loaded.
 * @param maxContactGroups The most contact groups the server accepts.
 */
export const ContactGroupCondition = ({
  properties,
  onChange,
  editable,
  id,
  error,
  touch,
  groups: result,
  maxContactGroups,
}: EntryControlProps & { readonly groups: ContactGroupsState | null | undefined; readonly maxContactGroups: number }) => {
  const { uiLocale: locale } = useGlobalization();
  const { ref, focus } = useFocusTargets();
  const names = Array.isArray(properties.contactGroups) ? properties.contactGroups.map((name) => (typeof name === "string" ? name : "")) : [];
  const groups = result?.allowed ? result.groups : [];
  const loading = result === undefined;
  const unavailable = unavailableGroups(result);
  /** Saves the settings with `next` as the contact groups. */
  const setNames = (next: readonly string[]) => onChange({ ...properties, contactGroups: next });
  /** The focus target `key` as an input's ref. */
  const inputRef = (key: string) => ref(key) as RefObject<HTMLInputElement>;
  /** The focus target `key` as a button's ref. */
  const buttonRef = (key: string) => ref(key) as RefObject<HTMLButtonElement>;

  /** Contact group `j`: its picker, the remove button, and "Or" before it. */
  const row = (name: string, j: number) => {
    const field = `contactGroups[${j}]`;
    return (
      <div key={j}>
        {/* Any of the contact groups must match, so "Or" stands between them. */}
        {j > 0 && <ConditionOperatorLine operator={operatorText("Or")} />}
        <div style={grid(ROW)}>
          <Select
            id={id(`contactgroup-${j}`)}
            label={text("lucenesuite.client.rules.contactgroup")}
            value={name}
            readOnly={!editable}
            disabled={loading}
            explanationText={
              loading ? text("lucenesuite.client.common.loading") : result?.truncated ? text("lucenesuite.client.rules.contactgroup.truncated", { max: 500 }) : undefined
            }
            inputRef={inputRef(`contactgroup-${j}`)}
            {...error(field)}
            onChange={(selected) => {
              touch(field);
              if ((selected ?? "") !== name) {
                setNames(replaceAt(names, j, selected ?? ""));
              }
            }}
          >
            {contactGroupOptions(groups, name).map((option) => (
              <MenuItem key={option.value} primaryLabel={option.primary} secondaryLabel={option.secondary} value={option.value} selected={option.value === name} />
            ))}
          </Select>
          {editable && names.length > 1 ? (
            <div style={ROW_ACTION_STYLE}>
              <RemoveButton
                label={text("lucenesuite.client.rules.contactgroup.remove", { number: j + 1 })}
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
          id={id("contactgroups-limit")}
          label={text("lucenesuite.client.rules.contactgroup.add")}
          limit={limitText(names.length, maxContactGroups, "contactGroups", locale)}
          buttonRef={buttonRef("add")}
          onClick={() => {
            setNames([...names, ""]);
            focus(`contactgroup-${names.length}`);
          }}
        />
      )}
    </Stack>
  );
};
