import { useEffect, useId, useRef, useState, type CSSProperties } from "react";
import { useFormComponentCommandProvider, useGlobalization } from "@kentico/xperience-admin-base";
import {
  ConditionBuilder,
  ConditionGroup,
  ConditionOperatorLine,
  ConditionOperatorSelect,
  FormItemWrapper,
  Headline,
  HeadlineSize,
  NotificationBarAlert,
  NotificationBarWarning,
  Spacing,
  Stack,
} from "@kentico/xperience-admin-components";
import type { ContactGroupsState } from "../query-tester/ContactGroupsPanel";
import { clear, peek } from "../reports/handoff";
import { visuallyHidden } from "../reports/dashboard";
import { EntryCard } from "./EntryCard";
import {
  EMPTY,
  PRESET,
  addCondition,
  addGroup,
  conditionCount,
  newCondition,
  operatorOf,
  parseConditions,
  partitionConditionErrors,
  record,
  removeCondition,
  removeGroup,
  serializeConditions,
  setGroupMatch,
  settingPath,
  setProperties,
  type ConditionEntry,
  type ConditionGroup as Group,
  type ConditionsModel,
  type EntryControlProps,
  type IndexFieldsResult,
} from "./conditions";
import { DeveloperEntry } from "./DeveloperEntry";
import { FacetCondition, type FacetValuesResult } from "./FacetCondition";
import { MatchSelect } from "./MatchSelect";
import { QueryMatchesFieldCondition } from "./QueryMatchesFieldCondition";
import { QueryTextCondition } from "./QueryTextCondition";
import { findType, type RuleType } from "./ruleTypes";
import {
  InlineError,
  RemoveButton,
  RuleTypesStatus,
  fieldError,
  firstControl,
  isEditable,
  keepEnterInside,
  useFocusLater,
  usePageCommand,
  useRuleTypes,
  useServerErrors,
  useTouched,
  type RuleJsonFormComponentProps,
} from "./shared";
import { limitText, operatorText } from "./state";
import { TypeMenu } from "./TypeMenu";
import { NameListCondition, type NameChoices } from "./NameListCondition";
import { unavailableGroups } from "../query-tester/compare";
import { text } from "../text.ts";

/** Words of an operator sentence; the admin shell's own text color is not meant for content. */
const SENTENCE: CSSProperties = { color: "var(--color-text-default-on-light)" };

/** The paths below a built-in condition's settings that its controls show errors for; developers' conditions show every setting's own. */
const OWNED: Readonly<Record<string, RegExp>> = {
  [PRESET.queryText.toLowerCase()]: /^properties\.(anchoring|pattern)$/,
  [PRESET.facet.toLowerCase()]: /^properties\.(dimension|value)$/,
  [PRESET.contactGroup.toLowerCase()]: /^properties\.contactGroups\[\d+\]$/,
  [PRESET.memberRole.toLowerCase()]: /^properties\.memberRoles\[\d+\]$/,
  [PRESET.queryMatchesField.toLowerCase()]: /^properties\.field$/,
};

/** Member roles as the MemberRoles command answers them. */
interface MemberRolesState {
  readonly allowed: boolean;
  readonly truncated: boolean;
  readonly roles: NameChoices["items"];
}

/** Picker data in the shape the list condition takes; undefined (loading) and null (failed) pass through. */
const choicesOf = <T extends { readonly allowed: boolean; readonly truncated: boolean }>(
  result: T | null | undefined,
  items: (loaded: T) => NameChoices["items"],
): NameChoices | null | undefined => (result ? { allowed: result.allowed, truncated: result.truncated, items: items(result) } : result);

/** Calls `load` once, the first time `needed` is true; the value is undefined while pending and null when the call failed. */
const useLazy = <T,>(load: () => Promise<T | undefined>, needed: boolean) => {
  const [value, setValue] = useState<T | null>();
  const requested = useRef(false);
  const loadRef = useRef(load);
  loadRef.current = load;
  useEffect(() => {
    if (!needed || requested.current) {
      return;
    }
    requested.current = true;
    void (async () => {
      try {
        setValue((await loadRef.current()) ?? null);
      } catch {
        setValue(null);
      }
    })();
  }, [needed]);
  return value;
};

/**
 * The rule's conditions on Kentico's condition builder: Any/All groups of conditions, each condition in its own card with the built-in
 * types' own controls, a developer's type's settings form, or a notice for a type this site does not register (kept as saved). Editors add
 * groups and conditions from the type menu and remove them; viewers see the same layout without inputs.
 */
export const RuleConditionsFormComponent = (props: RuleJsonFormComponentProps) => {
  const { uiLocale: locale } = useGlobalization();
  const { executeCommand: executeComponentCommand } = useFormComponentCommandProvider();
  const run = usePageCommand();
  const editable = isEditable(props);
  const labelId = useId();
  const errorId = useId();
  const root = useRef<HTMLDivElement>(null);

  // The model keeps editor keys between renders; a value the component did not write (a reload) is read again.
  const [state, setState] = useState(() => ({ value: props.value, model: parseConditions(props.value) }));
  let model = state.model;
  if (props.value !== state.value) {
    model = parseConditions(props.value);
    setState({ value: props.value, model });
  }
  // Unreadable stored conditions show as none and stay as stored until the editor adds a condition; the field lists their errors.
  const shown = model ?? EMPTY;
  /** Shows and posts new conditions. */
  const update = (next: ConditionsModel) => {
    const value = serializeConditions(next);
    setState({ value, model: next });
    props.onChange?.(value);
  };

  // A query handed over by a Search reports row action, or the query of an item pinned or hidden from the query tester, becomes an
  // "Is" query text condition; only an empty editor on Create rule takes it.
  const [handedQuery] = useState(() =>
    editable && shown.groups.length === 0 ? (peek("ruleCreate", window.location.pathname) ?? peek("ruleCondition", window.location.pathname)) : null,
  );
  useEffect(() => {
    clear("ruleCreate", window.location.pathname);
    clear("ruleCondition", window.location.pathname);
    if (handedQuery !== null) {
      update(addGroup(EMPTY, newCondition(PRESET.queryText, { anchoring: "is", pattern: handedQuery })));
    }
    // Runs once on mount: the handoff is a one-time prefill.
  }, []);

  const { types, reload: loadTypes } = useRuleTypes();

  // Picker data only feeds the controls; it never changes the stored value.
  /** Whether any condition is of the type, which needs its picker data. */
  const uses = (type: string) => shown.groups.some((group) => group.conditions.some((entry) => entry.type.toLowerCase() === type.toLowerCase()));
  const groupsResult = useLazy(() => executeComponentCommand<ContactGroupsState>(props, "ContactGroups"), uses(PRESET.contactGroup));
  const rolesResult = useLazy(() => executeComponentCommand<MemberRolesState>(props, "MemberRoles"), uses(PRESET.memberRole));
  const facetsResult = useLazy(() => executeComponentCommand<FacetValuesResult>(props, "FacetValues"), uses(PRESET.facet));
  const fieldsResult = useLazy(() => run<IndexFieldsResult>("IndexFields"), uses(PRESET.queryMatchesField));

  const errors = partitionConditionErrors(useServerErrors(props, props.value ?? "", "Conditions"));
  const { touch, visible, leave } = useTouched(props);

  const focusLater = useFocusLater(root);
  const [announcement, setAnnouncement] = useState("");
  // The condition added last; its heading holds focus while its field control is still loading.
  const justAdded = useRef<number>();
  useEffect(() => {
    if (fieldsResult === undefined || justAdded.current === undefined) {
      return;
    }
    const prefix = `${props.name}-c${justAdded.current}`;
    // Only while focus still waits on the new condition's heading: never on page load, never after the editor moved on.
    if (document.activeElement === document.getElementById(`${prefix}-heading`)) {
      document.getElementById(`${prefix}-field`)?.focus();
    }
  }, [fieldsResult, props.name]);

  /** Adds a condition of the picked type to group `g`, or in a new group when `g` is null, and focuses it. */
  const add = (g: number | null) => (type: RuleType) => {
    const entry = newCondition(type.identifier);
    justAdded.current = entry.key;
    update(g === null ? addGroup(shown, entry) : addCondition(shown, g, entry));
    // The new condition's first control, or its heading while it has none (a developer's form still loading).
    const card = `[data-entry="${entry.key}"]`;
    focusLater(firstControl(card), `${card} [data-heading]`);
  };
  /** Removes condition `c` of group `g`, or the whole group when `c` is negative; announces it and focuses the nearest add button. */
  const remove = (g: number, c: number) => {
    const { key, conditions } = shown.groups[g];
    const last = conditions.length === 1;
    update(c < 0 ? removeGroup(shown, g) : removeCondition(shown, g, c));
    setAnnouncement(text(c < 0 || last ? "lucenesuite.client.rules.removed.group" : "lucenesuite.client.rules.removed.condition"));
    focusLater(c < 0 || last ? `[data-add="rule"] button` : `[data-add="${key}"] button`);
  };

  const total = conditionCount(shown);
  const conditionLimit = limitText(total, props.maxConditions, "conditions", locale);
  const groupLimit = limitText(shown.groups.length, props.maxConditions, "groups", locale) ?? conditionLimit;

  /** Condition `c` of group `g` in its card, with its type's controls and its errors. */
  const conditionView = (g: number, entry: ConditionEntry, c: number) => {
    /** A page-unique id for a part of this condition. */
    const id = (suffix: string) => `${props.name}-c${entry.key}-${suffix}`;
    // Left fields are remembered per condition rather than per position, so removing a condition never shows errors on the one that moves up.
    /** The path, below this condition, that a left field is remembered under. */
    const touchedPath = (field: string) => [`c${entry.key}`, field].filter(Boolean).join(".");
    // A field's error shows once that field was left or after a failed save, never on a condition just added.
    const own = errors.entry(g, c).filter((error) => visible(touchedPath(error.field)));
    /** The visible messages at a path below this condition, or undefined. */
    const at = (field: string) => own.filter((error) => error.field === field).map((error) => error.message).join(" ") || undefined;
    /** The remembered path of a setting. */
    const absolute = (field: string) => touchedPath(settingPath(field));
    const control: EntryControlProps = {
      properties: record(entry.properties),
      onChange: (properties) => update(setProperties(shown, g, c, properties)),
      editable,
      id,
      error: (field) => {
        const message = at(settingPath(field));
        return { invalid: message !== undefined, validationMessage: message, onBlur: leave(absolute(field)) };
      },
      touch: (field) => touch(absolute(field)),
      leave: (field) => leave(absolute(field)),
    };

    const type = types ? findType(types, "condition", entry.type) : undefined;
    const owned = OWNED[entry.type.toLowerCase()] ?? (type ? /^properties\.[^.[]+$/ : /^$/);
    let body;
    switch (entry.type.toLowerCase()) {
      case PRESET.queryText.toLowerCase():
        body = <QueryTextCondition {...control} />;
        break;
      case PRESET.facet.toLowerCase():
        body = <FacetCondition {...control} facets={facetsResult} />;
        break;
      case PRESET.contactGroup.toLowerCase():
        body = (
          <NameListCondition
            {...control}
            member="contactGroups"
            idPrefix="contactgroup"
            choices={choicesOf(groupsResult, (loaded) => loaded.groups)}
            unavailable={unavailableGroups(groupsResult)}
            max={props.maxContactGroups}
            list="contactGroups"
            texts={{
              label: text("lucenesuite.client.rules.contactgroup"),
              truncated: text("lucenesuite.client.rules.contactgroup.truncated", { max: 500 }),
              remove: (number) => text("lucenesuite.client.rules.contactgroup.remove", { number }),
              add: text("lucenesuite.client.rules.contactgroup.add"),
            }}
          />
        );
        break;
      case PRESET.memberRole.toLowerCase():
        body = (
          <NameListCondition
            {...control}
            member="memberRoles"
            idPrefix="memberrole"
            choices={choicesOf(rolesResult, (loaded) => loaded.roles)}
            unavailable={rolesResult && !rolesResult.allowed ? text("lucenesuite.client.rules.memberrole.noaccess") : undefined}
            max={props.maxMemberRoles}
            list="memberRoles"
            texts={{
              label: text("lucenesuite.client.rules.memberrole"),
              truncated: text("lucenesuite.client.rules.memberrole.truncated", { max: 500 }),
              remove: (number) => text("lucenesuite.client.rules.memberrole.remove", { number }),
              add: text("lucenesuite.client.rules.memberrole.add"),
            }}
          />
        );
        break;
      case PRESET.queryMatchesField.toLowerCase():
        body = <QueryMatchesFieldCondition {...control} fields={fieldsResult} />;
        break;
      default:
        body = type ? (
          <DeveloperEntry
            kind="condition"
            type={entry.type}
            name={type.displayName}
            properties={entry.properties}
            onChange={control.onChange}
            editable={editable}
            idPrefix={id("settings")}
            serverError={(member) => at(settingPath(member))}
          />
        ) : (
          <NotificationBarWarning>{text("lucenesuite.client.rules.unknown.text", { type: entry.type })}</NotificationBarWarning>
        );
    }

    const name = type?.displayName ?? text("lucenesuite.client.rules.unknown.condition");
    return (
      <EntryCard
        key={entry.key}
        entryKey={entry.key}
        level={4}
        headingId={id("heading")}
        name={name}
        icon={type?.iconName ?? "xp-exclamation-triangle"}
        removeLabel={editable ? text("lucenesuite.client.rules.condition.remove", { name }) : undefined}
        onRemove={() => remove(g, c)}
        errors={own.filter((error) => !owned.test(error.field)).map((error) => error.message).join(" ") || undefined}
      >
        {body}
      </EntryCard>
    );
  };

  /** Group `g`: its heading and Any/All sentence, its conditions with operator lines between them, and its add button. */
  const groupView = (current: Group, g: number) => {
    /** A page-unique id for a part of this group. */
    const id = (suffix: string) => `${props.name}-g${current.key}-${suffix}`;
    const groupErrors = errors.group(g).filter((error) => visible(error.path)).map((error) => error.message).join(" ");
    return (
      <div key={current.key} role="group" aria-labelledby={id("heading")}>
        <ConditionGroup actionLabel={text("lucenesuite.client.rules.condition.add")} isActionVisible={false}>
          <div style={{ display: "flex", alignItems: "flex-start", justifyContent: "space-between", gap: Spacing.S }}>
            <ConditionOperatorSelect>
              <div role="heading" aria-level={3} id={id("heading")}>
                <Headline size={HeadlineSize.S}>{text("lucenesuite.client.rules.group.heading", { number: g + 1 })}</Headline>
              </div>
              <span id={id("before")} style={SENTENCE}>
                {text("lucenesuite.client.rules.group.match.before")}
              </span>
              <MatchSelect
                id={id("match")}
                labelledBy={`${id("before")} ${id("after")}`}
                value={current.match}
                editable={editable}
                onChange={(match) => update(setGroupMatch(shown, g, match))}
              />
              <span id={id("after")} style={SENTENCE}>
                {text("lucenesuite.client.rules.group.match.after")}
              </span>
            </ConditionOperatorSelect>
            {editable && <RemoveButton label={text("lucenesuite.client.rules.group.remove", { number: g + 1 })} onClick={() => remove(g, -1)} />}
          </div>
          <InlineError id={id("error")}>{groupErrors || undefined}</InlineError>
          {current.conditions.flatMap((entry, c) => [
            ...(c > 0 ? [<ConditionOperatorLine key={`op-${entry.key}`} operator={operatorText(operatorOf(current.match))} />] : []),
            conditionView(g, entry, c),
          ])}
          {editable && types && (
            <div data-add={current.key}>
              <TypeMenu types={types} kind="condition" label={text("lucenesuite.client.rules.condition.add")} limit={conditionLimit} onPick={add(g)} />
            </div>
          )}
        </ConditionGroup>
      </div>
    );
  };

  let builder;
  if (!types) {
    builder = <RuleTypesStatus types={types} onRetry={() => void loadTypes()} />;
  } else {
    builder = (
      <ConditionBuilder actionLabel={text("lucenesuite.client.rules.group.add")} isActionVisible={false}>
        {shown.groups.length === 0 ? (
          <span style={SENTENCE}>{text("lucenesuite.client.rules.noconditions")}</span>
        ) : (
          <ConditionOperatorSelect>
            <span id={`${props.name}-match-before`} style={SENTENCE}>
              {text("lucenesuite.client.rules.conditions.match.before")}
            </span>
            <MatchSelect
              id={`${props.name}-match`}
              labelledBy={`${props.name}-match-before ${props.name}-match-after`}
              value={shown.match}
              editable={editable}
              onChange={(match) => update({ ...shown, match })}
            />
            <span id={`${props.name}-match-after`} style={SENTENCE}>
              {text("lucenesuite.client.rules.conditions.match.after")}
            </span>
          </ConditionOperatorSelect>
        )}
        {shown.groups.flatMap((current, g) => [
          ...(g > 0 ? [<ConditionOperatorLine key={`op-${current.key}`} operator={operatorText(operatorOf(shown.match))} />] : []),
          groupView(current, g),
        ])}
        {editable && (
          <div data-add="rule">
            <TypeMenu types={types} kind="condition" label={text("lucenesuite.client.rules.group.add")} limit={groupLimit} onPick={add(null)} />
          </div>
        )}
      </ConditionBuilder>
    );
  }

  const loadErrors = [
    groupsResult === null ? text("lucenesuite.client.rules.groups.failed") : undefined,
    facetsResult === null ? text("lucenesuite.client.rules.facets.failed") : (facetsResult?.error ?? undefined),
  ]
    .filter(Boolean)
    .join(" ");
  // Errors no condition or group owns, such as an unreadable value, show under the field.
  const { invalid, validationMessage } = fieldError(props, errors.field.filter((error) => visible(error.path)).map((error) => error.message));

  return (
    // The section heading above already reads "Conditions", so the field's label is for screen readers only.
    <FormItemWrapper invalid={invalid} validationMessage={validationMessage} validationMessageId={errorId} editMode={props.editMode}>
      <div ref={root} role="group" aria-labelledby={labelId} aria-describedby={invalid ? errorId : undefined} onKeyDown={keepEnterInside()}>
        <span id={labelId} style={visuallyHidden}>
          {props.label}
        </span>
        <Stack spacing={Spacing.M}>
          {loadErrors && <NotificationBarAlert>{loadErrors}</NotificationBarAlert>}
          <div role="status" style={visuallyHidden}>
            {announcement}
          </div>
          {builder}
        </Stack>
      </div>
    </FormItemWrapper>
  );
};
