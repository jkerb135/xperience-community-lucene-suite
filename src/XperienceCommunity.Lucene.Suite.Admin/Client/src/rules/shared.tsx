import { createRef, useCallback, useEffect, useMemo, useRef, useState, type CSSProperties, type FocusEvent, type KeyboardEvent, type ReactNode, type RefObject } from "react";
import { usePageCommandProvider, type FormComponentProps, type ValidationRule, type ValidationRuleProps } from "@kentico/xperience-admin-base";
import { Button, ButtonColor, ButtonSize, FormEditMode, NotificationBarAlert, Spacing, Spinner } from "@kentico/xperience-admin-components";
import { latestRequest } from "../query-tester/state";
import { visuallyHidden } from "../reports/dashboard";
import type { RuleType } from "./ruleTypes";
import { text } from "../text.ts";
import { debounce, isShown, submitsPageForm, type RuleError } from "./state";

/** Props the server sends to the conditions component (RuleJsonClientProperties). */
export interface RuleJsonFormComponentProps extends FormComponentProps<string> {
  readonly maxConditions: number;
  readonly maxContactGroups: number;
  readonly maxMemberRoles: number;
}

/**
 * Whether the user may change the field: neither disabled nor read-only.
 * @param props The form component's props.
 */
export const isEditable = (props: FormComponentProps<string>) => (props.editMode ?? FormEditMode.Default) === FormEditMode.Default;

/**
 * A keydown handler for a form component's or side panel's root: Enter in one of its inputs never reaches the native edit form, whose Enter
 * would save the form (React events bubble out of side panel portals to the form too). `onEnter` runs the input's own action, such as a search.
 */
export const keepEnterInside = (onEnter?: (input: HTMLInputElement) => void) => (event: KeyboardEvent<HTMLElement>) => {
  if (submitsPageForm(event.key, event.target as HTMLInputElement)) {
    event.preventDefault();
    event.stopPropagation();
    onEnter?.(event.target as HTMLInputElement);
  }
};

/** The rule edit pages' ValidateSection command checks one of these. */
export type RuleSection = "Conditions" | "Actions";

/**
 * Asks the page's ValidateSection command for errors 400 ms after the last change; stale answers are dropped.
 * A page command, because form component commands put the form's Save button in progress on every keystroke.
 */
export const useServerErrors = (props: FormComponentProps<string>, json: string, section: RuleSection) => {
  const { executeCommand } = usePageCommandProvider();
  const [errors, setErrors] = useState<readonly RuleError[]>([]);
  const propsRef = useRef(props);
  propsRef.current = props;
  // executeCommand's identity changes with the form values; the validator must not, or every component re-validates.
  const executeRef = useRef(executeCommand);
  executeRef.current = executeCommand;

  const validate = useMemo(() => {
    const request = latestRequest();
    return debounce(async (value: string) => {
      const { latest, value: result } = await request((abort) =>
        executeRef.current<{ errors: RuleError[] }, { section: RuleSection; value: string }>("ValidateSection", { section, value }, undefined, abort),
      );
      if (latest) {
        setErrors(result?.errors ?? []);
      }
    }, 400);
  }, [section]);

  useEffect(() => {
    if (isEditable(propsRef.current)) {
      validate(json);
    }
  }, [json, validate]);

  return errors;
};

/** Stable refs per control key, and a focus request applied after the next render. */
export const useFocusTargets = <T extends HTMLElement = HTMLElement>() => {
  const refs = useRef(new Map<string, RefObject<T>>());
  const [pending, setPending] = useState<string>();
  const ref = useCallback((key: string) => {
    let existing = refs.current.get(key);
    if (!existing) {
      existing = createRef<T>();
      refs.current.set(key, existing);
    }
    return existing;
  }, []);

  useEffect(() => {
    if (pending !== undefined) {
      refs.current.get(pending)?.current?.focus();
      setPending(undefined);
    }
  }, [pending]);

  return { ref, focus: setPending };
};

/**
 * Server errors show on a control only after the user left it, or once a save failed (the field turns invalid),
 * so a freshly added row is not flagged before anything was typed.
 */
export const useTouched = (props: FormComponentProps<string>) => {
  const [touched, setTouched] = useState<ReadonlySet<string>>(new Set());
  const touch = useCallback((path: string) => setTouched((current) => (current.has(path) ? current : new Set(current).add(path))), []);
  const visible = useCallback((path: string) => isShown(path, touched, props.invalid === true), [props.invalid, touched]);
  /**
   * Marks a path as left when focus leaves its control. When focus moves to a button, it waits until that button is clicked
   * or left: an error appearing at once would push the button away from the pointer before the click lands.
   */
  const leave = useCallback(
    (path: string) => (event: FocusEvent<HTMLElement>) => {
      const next = event.relatedTarget;
      if (!(next instanceof HTMLButtonElement)) {
        touch(path);
        return;
      }
      const done = () => {
        next.removeEventListener("click", done);
        next.removeEventListener("blur", done);
        touch(path);
      };
      next.addEventListener("click", done);
      next.addEventListener("blur", done);
    },
    [touch],
  );
  // Focus leaving the group (to another control, Save, or nowhere) marks the whole group as left.
  const leaveGroup = useCallback(
    (path: string) => (event: FocusEvent<HTMLElement>) => {
      const next = event.relatedTarget as Node | null;
      if (next === null || !event.currentTarget.contains(next)) {
        leave(path)(event);
      }
    },
    [leave],
  );
  return { touch, visible, leave, leaveGroup };
};

/** Carries a value through the form without rendering anything (RuleHiddenFormComponent). */
export const RuleHiddenFormComponent = () => null;

/** The server evaluates these rules; the client always passes (ServerValidatedValidationRule). */
export const ServerValidatedValidationRule: ValidationRule<ValidationRuleProps, string> = () => ({ isValid: true, errorMessage: "" });

/**
 * An input error under a field group: polite, so the 400 ms re-validation while typing doesn't interrupt a screen reader.
 * Always rendered (empty when there is nothing to say) so the live region exists before the first message.
 */
export const InlineError = ({ id, children }: { id: string; children?: ReactNode }) => (
  <span id={id} aria-live="polite" style={{ display: children ? "block" : "none", color: "var(--color-alert-text)", fontSize: "smaller" }}>
    {children}
  </span>
);

/**
 * FormItemWrapper's error props: the form's own message after a failed save, then the component's messages that belong to no single control
 * (each once: the save's message may be the same text).
 * @param props The form component's props.
 * @param messages Messages to show under the field; empty when there are none to show yet.
 */
export const fieldError = (props: FormComponentProps<string>, messages: readonly string[]) => ({
  invalid: props.invalid === true || messages.length > 0,
  validationMessage: [...new Set([props.validationMessage, ...messages])].filter((message) => !!message).join(" ") || undefined,
});

/**
 * An "Add …" button. At its limit it is disabled and the reason shows beside it as plain text, read in place by a screen reader
 * (a disabled button takes no focus) and linked to the button as its description.
 * @param id Id of the reason text.
 * @param limit The reason, or null while more may be added.
 */
export const AddButton = ({
  id,
  label,
  limit,
  buttonRef,
  onClick,
}: {
  readonly id: string;
  readonly label: string;
  readonly limit: string | null;
  readonly buttonRef: RefObject<HTMLButtonElement>;
  readonly onClick: () => void;
}) => {
  // Button takes no aria-describedby prop; it is set on the native button.
  useEffect(() => {
    if (limit === null) {
      buttonRef.current?.removeAttribute("aria-describedby");
    } else {
      buttonRef.current?.setAttribute("aria-describedby", id);
    }
  }, [buttonRef, id, limit]);
  return (
    <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.M }}>
      <Button label={label} icon="xp-plus" color={ButtonColor.Secondary} disabled={limit !== null} buttonRef={buttonRef} onClick={onClick} />
      {limit !== null && (
        <span id={id} style={{ color: "var(--color-text-low-emphasis)" }}>
          {limit}
        </span>
      )}
    </div>
  );
};

/** Listing-style icon-only remove; the label names the row it removes. */
export const RemoveButton = ({ label, buttonRef, onClick }: { label: string; buttonRef?: RefObject<HTMLButtonElement>; onClick: () => void }) => (
  <Button icon="xp-bin" size={ButtonSize.S} color={ButtonColor.Quinary} borderless destructive aria-label={label} title={label} buttonRef={buttonRef} onClick={onClick} />
);

/**
 * Rows of labelled inputs align to the top, so a message under one input doesn't push its neighbours down.
 * This offset (label 26 px + half of 40 − 24) centres the S remove button on the first input box.
 */
export const ROW_ACTION_STYLE = { paddingTop: `calc(${Spacing.XXL} + ${Spacing.XXS})` } as const;

/**
 * A row of labelled controls laid out on a grid, aligned to the top so a message under one control doesn't push its neighbors down.
 * @param columns The grid's column template.
 */
export const grid = (columns: string): CSSProperties => ({ display: "grid", gridTemplateColumns: columns, gap: Spacing.L, alignItems: "start" });

/**
 * Calls the page's commands with a caller whose identity never changes: Kentico's executeCommand changes with every form value, so effects
 * that depend on it would run again on each keystroke.
 * @returns The caller: command name, arguments and an optional abort controller; resolves to the command's result.
 */
export const usePageCommand = () => {
  const { executeCommand } = usePageCommandProvider();
  const executeRef = useRef(executeCommand);
  executeRef.current = executeCommand;
  return useCallback(<TResult, TData = void>(name: string, data?: TData, abort?: AbortController) => executeRef.current<TResult, TData>(name, data, undefined, abort), []);
};

/**
 * The registered condition and action types from the page's RuleTypes command.
 * @returns The types (undefined while loading, null when the command failed) and a reload for Retry.
 */
export const useRuleTypes = () => {
  const run = usePageCommand();
  const [types, setTypes] = useState<readonly RuleType[] | null>();
  const reload = useCallback(async () => {
    setTypes(undefined);
    try {
      setTypes((await run<{ types: RuleType[] }>("RuleTypes"))?.types ?? null);
    } catch {
      setTypes(null);
    }
  }, [run]);
  useEffect(() => {
    void reload();
  }, [reload]);
  return { types, reload };
};

/**
 * What an editor shows instead of its entries while the types load (a spinner) or after they failed (an alert with Retry).
 * @param types The types: undefined while loading, null when the command failed.
 * @param onRetry Loads the types again.
 */
export const RuleTypesStatus = ({ types, onRetry }: { readonly types: readonly RuleType[] | null | undefined; readonly onRetry: () => void }) =>
  types === undefined ? (
    <div role="status">
      <Spinner />
      <span style={visuallyHidden}>{text("lucenesuite.client.rules.entry.loading")}</span>
    </div>
  ) : types === null ? (
    <NotificationBarAlert actions={<Button label={text("lucenesuite.client.common.retry")} size={ButtonSize.S} color={ButtonColor.Secondary} onClick={onRetry} />}>
      {text("lucenesuite.client.rules.types.failed")}
    </NotificationBarAlert>
  ) : null;

/**
 * Moves focus inside `root` after the next render, once what it moves to exists, and after a closing type menu or side panel has handed
 * focus back to its own button.
 * @param root The editor's root element.
 * @returns A request: focus the first element matching `selector`, or `fallback` when none does.
 */
export const useFocusLater = (root: RefObject<HTMLElement>) => {
  const [pending, setPending] = useState<{ readonly run: () => void }>();
  useEffect(() => {
    if (!pending) {
      return;
    }
    const timer = window.setTimeout(pending.run);
    return () => window.clearTimeout(timer);
  }, [pending]);
  return useCallback(
    (selector: string, fallback?: string) =>
      setPending({
        run: () => (root.current?.querySelector<HTMLElement>(selector) ?? (fallback ? root.current?.querySelector<HTMLElement>(fallback) : null))?.focus(),
      }),
    [root],
  );
};

/**
 * The selector of the first control in an entry card's body that takes focus, for focusing an entry just added.
 * @param card The card's selector.
 */
export const firstControl = (card: string) =>
  ["input", "textarea", "button"].map((tag) => `${card} [data-body] ${tag}:not([disabled]):not([type="hidden"]):not([tabindex="-1"])`).join(", ");
