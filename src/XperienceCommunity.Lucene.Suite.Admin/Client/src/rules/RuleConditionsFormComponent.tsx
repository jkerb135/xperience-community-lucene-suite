import { useEffect, useId, useMemo, useRef, useState, type CSSProperties } from "react";
import { useGlobalization, useFormComponentCommandProvider } from "@kentico/xperience-admin-base";
import {
  BorderRadius,
  ConditionOperatorLine,
  FormItemWrapper,
  Headline,
  HeadlineSize,
  Input,
  MenuItem,
  NotificationBarAlert,
  NotificationBarWarning,
  Select,
  Spacing,
  Stack,
} from "@kentico/xperience-admin-components";
import { typedContextHelp } from "../query-tester/compare";
import type { ContactGroupsState } from "../query-tester/ContextsPanel";
import type { Facet } from "../query-tester/state";
import { clear, peek } from "../reports/handoff";
import { PropertiesPreview, propertiesPreviewEnabled } from "./PropertiesPreview";
import { AddButton, ROW_ACTION_STYLE, RemoveButton, fieldError, isEditable, keepEnterInside, useFocusTargets, useServerErrors, useTouched, type RuleJsonFormComponentProps } from "./shared";
import {
  TYPED,
  anchoringOptions,
  conditionControlPaths,
  conditionOperators,
  conditionsWarning,
  contextChoice,
  contextFromSelect,
  contextOptions,
  contextSelectValue,
  dimensionOptions,
  emptyCondition,
  facetChoice,
  facetFromSelect,
  facetSelectValue,
  facetValueOptions,
  limitText,
  operatorText,
  parseConditions,
  partitionErrors,
  removeAt,
  replaceAt,
  serializeConditions,
  type Anchoring,
  type ConditionOperator,
  type ConditionRow,
} from "./state";
import { text } from "../text.ts";

/** The help under a typed visitor context. */
const contextHelp = () => text("lucenesuite.client.rules.context.help");

const grid = (columns: string): CSSProperties => ({ display: "grid", gridTemplateColumns: columns, gap: Spacing.L, alignItems: "start" });
const ROW = "minmax(0,5fr) minmax(0,5fr) auto";

interface FacetValuesResult {
  readonly facets: Facet[];
  readonly error: string | null;
}

/** Calls a component command once, the first time `needed` is true; undefined while pending, null when it failed. */
const useLazyCommand = <T,>(props: RuleJsonFormComponentProps, name: string, needed: boolean) => {
  const { executeCommand } = useFormComponentCommandProvider();
  const [value, setValue] = useState<T | null>();
  const requested = useRef(false);
  const propsRef = useRef(props);
  propsRef.current = props;

  useEffect(() => {
    if (!needed || requested.current) {
      return;
    }
    requested.current = true;
    void (async () => {
      try {
        setValue((await executeCommand<T>(propsRef.current, name)) ?? null);
      } catch {
        setValue(null);
      }
    })();
  }, [needed, executeCommand, name]);

  return value;
};

export const RuleConditionsFormComponent = (props: RuleJsonFormComponentProps) => {
  const { uiLocale: locale } = useGlobalization();
  const rows = useMemo(() => parseConditions(props.value), [props.value]);
  const json = useMemo(() => serializeConditions(rows), [rows]);
  const editable = isEditable(props);
  const errors = useServerErrors(props, json, "Conditions");
  const { byPath, unmatched } = partitionErrors(errors, conditionControlPaths(rows));
  const { ref, focus } = useFocusTargets();
  const { touch, visible, leave, leaveGroup } = useTouched(props);
  const id = (suffix: string) => `${props.name}-${suffix}`;
  const labelId = useId();
  const errorId = useId();
  const inputRef = (key: string) => ref(key) as React.RefObject<HTMLInputElement>;
  const buttonRef = (key: string) => ref(key) as React.RefObject<HTMLButtonElement>;

  // Picker data only feeds the controls; it never changes the stored value.
  const groupsResult = useLazyCommand<ContactGroupsState>(props, "ContactGroups", rows.some((row) => row.contexts.length > 0));
  const facetsResult = useLazyCommand<FacetValuesResult>(props, "FacetValues", rows.some((row) => row.facets.length > 0));
  const groups = groupsResult?.allowed ? groupsResult.groups : [];
  const pickGroups = groups.length > 0;
  const facets = facetsResult && !facetsResult.error ? facetsResult.facets : undefined;
  const pickFacets = facetsResult === undefined || (facets !== undefined && facets.length > 0);
  const facetsError = facetsResult === null ? text("lucenesuite.client.rules.facets.failed") : facetsResult?.error;
  // Rows where the user chose "Custom context…" / "Other value…" (keys "x{i}-{j}" / "f{i}-{j}"); UI state only.
  const [typed, setTyped] = useState<ReadonlySet<string>>(new Set());
  const setTypedKey = (key: string, on: boolean) =>
    setTyped((current) => {
      const next = new Set(current);
      if (on) {
        next.add(key);
      } else {
        next.delete(key);
      }
      return next;
    });
  // Indexes shift on removal, so the condition's choices are forgotten; stored typed contexts still show as custom.
  const forget = (prefix: string) => setTyped((current) => new Set([...current].filter((key) => !key.startsWith(prefix))));

  const update = (next: readonly ConditionRow[]) => props.onChange?.(serializeConditions(next));
  // A query handed over by a Search reports row action, or the query of an item pinned or hidden from the query tester,
  // becomes an "Is" condition; only an empty editor on Create rule takes it.
  const [handedQuery] = useState(() =>
    editable && rows.length === 0 ? (peek("ruleCreate", window.location.pathname) ?? peek("ruleCondition", window.location.pathname)) : null,
  );
  useEffect(() => {
    clear("ruleCreate", window.location.pathname);
    clear("ruleCondition", window.location.pathname);
    if (handedQuery !== null) {
      update([{ ...emptyCondition, anchoring: "is", pattern: handedQuery }]);
    }
    // Runs once on mount: the handoff is a one-time prefill.
  }, []);
  const set = (index: number, change: Partial<ConditionRow>) => update(replaceAt(rows, index, { ...rows[index], ...change }));
  const error = (path: string) => {
    const shown = visible(path) && byPath.has(path);
    return { invalid: shown, validationMessage: shown ? byPath.get(path) : undefined, onBlur: leave(path) };
  };

  const addCondition = () => {
    update([...rows, emptyCondition]);
    focus(`pattern-${rows.length}`);
  };
  const removeCondition = (index: number) => {
    update(removeAt(rows, index));
    setTyped(new Set());
    focus(index > 0 ? `remove-condition-${index - 1}` : "add-condition");
  };

  const facetRow = (row: ConditionRow, i: number, j: number) => {
    const path = `conditions[${i}]`;
    const facet = row.facets[j];
    const key = `f${i}-${j}`;
    const isTyped = typed.has(key);
    const setFacet = (change: Partial<typeof facet>) => set(i, { facets: replaceAt(row.facets, j, { ...facet, ...change }) });
    const loading = facetsResult === undefined;
    const valuePath = `${path}.facets[${j}].value`;
    const dimensionPath = `${path}.facets[${j}].dimension`;

    const dimension = pickFacets ? (
      <Select
        id={id(`c${i}-f${j}-dimension`)}
        label={text("lucenesuite.client.rules.facet")}
        value={facet.dimension}
        readOnly={!editable}
        disabled={loading}
        explanationText={loading ? text("lucenesuite.client.common.loading") : undefined}
        inputRef={inputRef(`facet-${i}-${j}`)}
        {...error(dimensionPath)}
        onChange={(selected) => {
          touch(dimensionPath);
          if ((selected ?? "") !== facet.dimension) {
            setTypedKey(key, false);
            setFacet({ dimension: selected ?? "", value: "" });
          }
        }}
      >
        {dimensionOptions(facet.dimension, facets).map((option) => (
          <MenuItem key={option.value} primaryLabel={option.primary} secondaryLabel={option.secondary} value={option.value} selected={option.value === facet.dimension} />
        ))}
      </Select>
    ) : (
      <Input
        id={id(`c${i}-f${j}-dimension`)}
        label={text("lucenesuite.client.rules.facet")}
        value={facet.dimension}
        readOnly={!editable}
        inputRef={inputRef(`facet-${i}-${j}`)}
        {...error(dimensionPath)}
        onChange={(event) => setFacet({ dimension: event.target.value })}
      />
    );

    const valueInput = (label: string) => (
      <Input
        id={id(`c${i}-f${j}-value`)}
        label={label}
        value={facet.value}
        readOnly={!editable}
        inputRef={inputRef(`facet-value-${i}-${j}`)}
        {...error(valuePath)}
        onChange={(event) => setFacet({ value: event.target.value })}
      />
    );
    const selectValue = facetSelectValue(facet.dimension, facet.value, facets ?? [], isTyped);
    const value = !pickFacets ? (
      valueInput(text("lucenesuite.client.rules.facet.value"))
    ) : (
      <Stack spacing={Spacing.S}>
        <Select
          id={id(`c${i}-f${j}-value-choice`)}
          label={text("lucenesuite.client.rules.facet.value")}
          value={selectValue}
          readOnly={!editable}
          disabled={loading || facet.dimension === ""}
          explanationText={loading ? text("lucenesuite.client.common.loading") : undefined}
          {...(facetChoice(facet.dimension, facet.value, facets ?? [], isTyped) === "other" ? { onBlur: leave(valuePath) } : error(valuePath))}
          onChange={(selected) => {
            touch(valuePath);
            const next = facetFromSelect(selected, facet.dimension, facet.value, facets ?? []);
            setTypedKey(key, next.typed);
            if (next.value !== facet.value) {
              setFacet({ value: next.value });
            }
            if (next.typed) {
              focus(`facet-value-${i}-${j}`);
            }
          }}
        >
          {facetValueOptions(facet.dimension, facet.value, facets, isTyped, locale).map((option) => (
            <MenuItem key={option.value} primaryLabel={option.primary} secondaryLabel={option.secondary} value={option.value} selected={option.value === selectValue} />
          ))}
        </Select>
        {selectValue === TYPED && valueInput(text("lucenesuite.client.rules.facet.typed"))}
      </Stack>
    );

    return (
      <div style={grid(ROW)}>
        {dimension}
        {value}
        {editable ? (
          <div style={ROW_ACTION_STYLE}>
            <RemoveButton
              label={text("lucenesuite.client.rules.facet.remove", { facet: j + 1, condition: i + 1 })}
              buttonRef={buttonRef(`remove-facet-${i}-${j}`)}
              onClick={() => {
                set(i, { facets: removeAt(row.facets, j) });
                forget(`f${i}-`);
                focus(j > 0 ? `remove-facet-${i}-${j - 1}` : `add-facet-${i}`);
              }}
            />
          </div>
        ) : (
          <span />
        )}
      </div>
    );
  };

  const contextRow = (row: ConditionRow, i: number, j: number) => {
    const path = `conditions[${i}].contexts[${j}]`;
    const context = row.contexts[j];
    const key = `x${i}-${j}`;
    const loading = groupsResult === undefined;
    const choice = contextChoice(context, groups, typed.has(key));
    const setContext = (value: string) => set(i, { contexts: replaceAt(row.contexts, j, value) });
    const input = (label: string, explanationText: string | undefined, focusKey: string) => (
      <Input
        id={id(`c${i}-x${j}`)}
        label={label}
        explanationText={explanationText}
        value={context}
        readOnly={!editable}
        inputRef={inputRef(focusKey)}
        {...error(path)}
        onChange={(event) => setContext(event.target.value)}
      />
    );

    let controls;
    if (!loading && !pickGroups) {
      const help = typedContextHelp(groupsResult, contextHelp());
      controls = <div style={{ gridColumn: "span 2" }}>{input(text("lucenesuite.client.rules.context"), help, `context-${i}-${j}`)}</div>;
    } else {
      const selectValue = contextSelectValue(context, groups, typed.has(key));
      controls = (
        <>
          <Select
            id={id(`c${i}-x${j}-choice`)}
            label={text("lucenesuite.client.rules.context")}
            value={selectValue}
            readOnly={!editable}
            disabled={loading}
            explanationText={
              loading
                ? text("lucenesuite.client.common.loading")
                : groupsResult?.truncated
                  ? text("lucenesuite.client.rules.context.truncated", { max: 500 })
                  : undefined
            }
            inputRef={inputRef(`context-${i}-${j}`)}
            {...(!loading && choice === "custom" ? { onBlur: leave(path) } : error(path))}
            onChange={(selected) => {
              touch(path);
              const next = contextFromSelect(selected, context, groups);
              setTypedKey(key, next.typed);
              if (next.value !== context) {
                setContext(next.value);
              }
              if (next.typed) {
                focus(`context-input-${i}-${j}`);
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
          {!loading && choice === "custom" ? input(text("lucenesuite.client.rules.context.custom"), contextHelp(), `context-input-${i}-${j}`) : <span />}
        </>
      );
    }

    return (
      <div style={grid(ROW)}>
        {controls}
        {editable ? (
          <div style={ROW_ACTION_STYLE}>
            <RemoveButton
              label={text("lucenesuite.client.rules.context.remove", { context: j + 1, condition: i + 1 })}
              buttonRef={buttonRef(`remove-context-${i}-${j}`)}
              onClick={() => {
                set(i, { contexts: removeAt(row.contexts, j) });
                forget(`x${i}-`);
                focus(j > 0 ? `remove-context-${i}-${j - 1}` : `add-context-${i}`);
              }}
            />
          </div>
        ) : (
          <span />
        )}
      </div>
    );
  };

  /** A facet or context row with the operator that joins it to the parts before it; screen readers read the operator in place. */
  const withOperator = (key: string, operator: ConditionOperator, part: JSX.Element) => (
    <div key={key}>
      {operator && <ConditionOperatorLine operator={operatorText(operator)} />}
      {part}
    </div>
  );

  const condition = (row: ConditionRow, i: number) => {
    const path = `conditions[${i}]`;
    const operators = conditionOperators(row);
    return (
      <div
        key={i}
        role="group"
        aria-labelledby={id(`c${i}-title`)}
        onBlur={leaveGroup(path)}
        style={{ border: `${Spacing.Micro} solid var(--color-paper-border)`, borderRadius: BorderRadius.RadiusM, padding: Spacing.L }}
      >
        <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: Spacing.S, marginBottom: Spacing.L }}>
          <div role="heading" aria-level={3} id={id(`c${i}-title`)}>
            <Headline size={HeadlineSize.S}>{text("lucenesuite.client.rules.condition", { number: i + 1 })}</Headline>
          </div>
          {editable && (
            <RemoveButton
              label={text("lucenesuite.client.rules.condition.remove", { number: i + 1 })}
              buttonRef={buttonRef(`remove-condition-${i}`)}
              onClick={() => removeCondition(i)}
            />
          )}
        </div>
        <Stack spacing={Spacing.L}>
          <div style={grid("minmax(0,1fr) minmax(0,2fr)")}>
            <Select
              id={id(`c${i}-anchoring`)}
              label={text("lucenesuite.client.querytester.query")}
              value={row.anchoring}
              readOnly={!editable}
              {...error(`${path}.anchoring`)}
              onChange={(value) => {
                touch(`${path}.anchoring`);
                set(i, { anchoring: (value ?? "any") as Anchoring });
              }}
            >
              {anchoringOptions.map((option) => (
                <MenuItem key={option.value} primaryLabel={option.label} value={option.value} selected={option.value === row.anchoring} />
              ))}
            </Select>
            {row.anchoring !== "any" ? (
              <Input
                id={id(`c${i}-pattern`)}
                label={text("lucenesuite.client.rules.pattern")}
                value={row.pattern}
                readOnly={!editable}
                explanationText={row.anchoring === "is" ? text("lucenesuite.client.rules.pattern.is") : text("lucenesuite.client.rules.pattern.words")}
                inputRef={inputRef(`pattern-${i}`)}
                {...error(`${path}.pattern`)}
                onChange={(event) => set(i, { pattern: event.target.value })}
              />
            ) : (
              <span />
            )}
          </div>

          {row.facets.map((_, j) => withOperator(`facet-${j}`, operators.facets[j], facetRow(row, i, j)))}
          {row.contexts.map((_, j) => withOperator(`context-${j}`, operators.contexts[j], contextRow(row, i, j)))}

          {editable && (
            <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.M }}>
              <AddButton
                id={id(`c${i}-facets-limit`)}
                label={text("lucenesuite.client.rules.facet.add")}
                limit={limitText(row.facets.length, props.maxFacets, "facets", locale)}
                buttonRef={buttonRef(`add-facet-${i}`)}
                onClick={() => {
                  set(i, { facets: [...row.facets, { dimension: "", value: "" }] });
                  focus(`facet-${i}-${row.facets.length}`);
                }}
              />
              <AddButton
                id={id(`c${i}-contexts-limit`)}
                label={text("lucenesuite.client.rules.context.add")}
                limit={limitText(row.contexts.length, props.maxContexts, "contexts", locale)}
                buttonRef={buttonRef(`add-context-${i}`)}
                onClick={() => {
                  set(i, { contexts: [...row.contexts, ""] });
                  focus(`context-${i}-${row.contexts.length}`);
                }}
              />
            </div>
          )}
        </Stack>
      </div>
    );
  };

  const loadErrors = [groupsResult === null ? text("lucenesuite.client.rules.groups.failed") : undefined, facetsError ?? undefined].filter(Boolean).join(" ");
  const warning = conditionsWarning(rows);
  // Errors no single control owns: a condition's list of facets or contexts, and the field's own (such as too many conditions).
  const listErrors = rows.flatMap((_, i) =>
    [`conditions[${i}].facets`, `conditions[${i}].contexts`]
      .filter((p) => visible(p) && byPath.has(p))
      .map((p) => text("lucenesuite.client.rules.condition.error", { number: i + 1, error: byPath.get(p) })),
  );
  const { invalid, validationMessage } = fieldError(props, [...(visible("") ? unmatched.map((e) => e.message) : []), ...listErrors]);
  const previewEnabled = useMemo(propertiesPreviewEnabled, []);

  return (
    <FormItemWrapper
      label={props.label}
      labelId={labelId}
      invalid={invalid}
      validationMessage={validationMessage}
      validationMessageId={errorId}
      editMode={props.editMode}
    >
      <div role="group" aria-labelledby={labelId} aria-describedby={invalid ? errorId : undefined} onBlur={leaveGroup("")} onKeyDown={keepEnterInside()}>
        <Stack spacing={Spacing.M}>
          {loadErrors && <NotificationBarAlert>{loadErrors}</NotificationBarAlert>}
          {/* The 31.9.1 bar has no live region of its own; this one stays mounted so the warning is announced when it appears. */}
          <div role="status">{warning && <NotificationBarWarning>{warning}</NotificationBarWarning>}</div>
          {/* The rule fires when any condition matches, so "Or" stands between them. */}
          {rows.flatMap((row, i) => (i > 0 ? [<ConditionOperatorLine key={`or-${i}`} operator={operatorText("Or")} />, condition(row, i)] : [condition(row, i)]))}
          {editable && (
            <AddButton
              id={id("conditions-limit")}
              label={text("lucenesuite.client.rules.condition.add")}
              limit={limitText(rows.length, props.maxConditions, "conditions", locale)}
              buttonRef={buttonRef("add-condition")}
              onClick={addCondition}
            />
          )}
          {previewEnabled && <PropertiesPreview editable={editable} idPrefix={id("preview")} />}
        </Stack>
      </div>
    </FormItemWrapper>
  );
};
