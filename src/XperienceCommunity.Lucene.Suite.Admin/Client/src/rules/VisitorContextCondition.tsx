import { useState, type RefObject } from "react";
import { useGlobalization } from "@kentico/xperience-admin-base";
import { ConditionOperatorLine, Input, MenuItem, Select, Spacing, Stack } from "@kentico/xperience-admin-components";
import { typedContextHelp } from "../query-tester/compare";
import type { ContactGroupsState } from "../query-tester/ContextsPanel";
import type { EntryControlProps } from "./conditions";
import { AddButton, ROW_ACTION_STYLE, RemoveButton, grid, useFocusTargets } from "./shared";
import { contextChoice, contextFromSelect, contextOptions, contextSelectValue, limitText, operatorText, removeAt, replaceAt } from "./state";
import { text } from "../text.ts";

const ROW = "minmax(0,5fr) minmax(0,5fr) auto";

/**
 * The visitor context condition's controls: one row per context, any of which must match, each a contact group or a typed context
 * ("Custom context…"), with "Or" between rows and "Add visitor context" below.
 * @param groups The contact groups to pick from: undefined while loading, null when they could not be loaded.
 * @param maxContexts The most contexts the server accepts.
 */
export const VisitorContextCondition = ({
  properties,
  onChange,
  editable,
  id,
  error,
  touch,
  leave,
  groups: result,
  maxContexts,
}: EntryControlProps & { readonly groups: ContactGroupsState | null | undefined; readonly maxContexts: number }) => {
  const { uiLocale: locale } = useGlobalization();
  const { ref, focus } = useFocusTargets();
  // Rows where the editor chose "Custom context…"; UI state only, forgotten when a row is removed as the rows shift.
  const [typed, setTyped] = useState<ReadonlySet<number>>(new Set());
  const contexts = Array.isArray(properties.contexts) ? properties.contexts.map((context) => (typeof context === "string" ? context : "")) : [];
  const groups = result?.allowed ? result.groups : [];
  const loading = result === undefined;
  /** Saves the settings with `next` as the contexts. */
  const setContexts = (next: readonly string[]) => onChange({ ...properties, contexts: next });
  /** The focus target `key` as an input's ref. */
  const inputRef = (key: string) => ref(key) as RefObject<HTMLInputElement>;
  /** The focus target `key` as a button's ref. */
  const buttonRef = (key: string) => ref(key) as RefObject<HTMLButtonElement>;
  const help = text("lucenesuite.client.rules.context.help");

  /** Context `j`: its group picker or typed input, the remove button, and "Or" before it. */
  const row = (context: string, j: number) => {
    const field = `contexts[${j}]`;
    const choice = contextChoice(context, groups, typed.has(j));
    /** The typed context's input. */
    const input = (label: string, explanationText: string | undefined, focusKey: string) => (
      <Input
        id={id(`context-${j}`)}
        label={label}
        explanationText={explanationText}
        value={context}
        readOnly={!editable}
        inputRef={inputRef(focusKey)}
        {...error(field)}
        onChange={(event) => setContexts(replaceAt(contexts, j, event.target.value))}
      />
    );

    let controls;
    if (!loading && groups.length === 0) {
      controls = <div style={{ gridColumn: "span 2" }}>{input(text("lucenesuite.client.rules.context"), typedContextHelp(result, help), `context-${j}`)}</div>;
    } else {
      const selectValue = contextSelectValue(context, groups, typed.has(j));
      controls = (
        <>
          <Select
            id={id(`context-${j}-choice`)}
            label={text("lucenesuite.client.rules.context")}
            value={selectValue}
            readOnly={!editable}
            disabled={loading}
            explanationText={
              loading ? text("lucenesuite.client.common.loading") : result?.truncated ? text("lucenesuite.client.rules.context.truncated", { max: 500 }) : undefined
            }
            inputRef={inputRef(`context-${j}`)}
            // With "Custom context…" the typed context's input beside it shows the error.
            {...(!loading && choice === "custom" ? { onBlur: leave(field) } : error(field))}
            onChange={(selected) => {
              touch(field);
              const next = contextFromSelect(selected, context, groups);
              setTyped((current) => {
                const updated = new Set(current);
                if (next.typed) {
                  updated.add(j);
                } else {
                  updated.delete(j);
                }
                return updated;
              });
              if (next.value !== context) {
                setContexts(replaceAt(contexts, j, next.value));
              }

              if (next.typed) {
                focus(`context-input-${j}`);
              }
            }}
          >
            {loading && context !== "" ? (
              <MenuItem primaryLabel={context} value={selectValue} selected />
            ) : (
              contextOptions(groups).map((option) => (
                <MenuItem key={option.value} primaryLabel={option.primary} secondaryLabel={option.secondary} value={option.value} selected={option.value === selectValue} />
              ))
            )}
          </Select>
          {!loading && choice === "custom" ? input(text("lucenesuite.client.rules.context.custom"), help, `context-input-${j}`) : <span />}
        </>
      );
    }

    return (
      <div key={j}>
        {/* Any of the contexts must match, so "Or" stands between them. */}
        {j > 0 && <ConditionOperatorLine operator={operatorText("Or")} />}
        <div style={grid(ROW)}>
          {controls}
          {editable && contexts.length > 1 ? (
            <div style={ROW_ACTION_STYLE}>
              <RemoveButton
                label={text("lucenesuite.client.rules.context.remove", { number: j + 1 })}
                buttonRef={buttonRef(`remove-${j}`)}
                onClick={() => {
                  setContexts(removeAt(contexts, j));
                  setTyped(new Set());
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
      {contexts.map(row)}
      {editable && (
        <AddButton
          id={id("contexts-limit")}
          label={text("lucenesuite.client.rules.context.add")}
          limit={limitText(contexts.length, maxContexts, "contexts", locale)}
          buttonRef={buttonRef("add")}
          onClick={() => {
            setContexts([...contexts, ""]);
            focus(`context-${contexts.length}`);
          }}
        />
      )}
    </Stack>
  );
};
