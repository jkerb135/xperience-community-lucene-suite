import { useEffect, useMemo, useRef, useState } from "react";
import { usePageCommandProvider, type FormComponentProps } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  FormItemWrapper,
  Input,
  Spacing,
  Stack,
  Tag,
} from "@kentico/xperience-admin-components";
import { latestRequest } from "../query-tester/state";
import { InlineError, isEditable, useFocusTargets, useTouched } from "../rules/shared";
import { debounce, removeAt, type RuleError } from "../rules/state";
import { addEach, addPasted, commitPending, focusAfterRemove, hasSeparator, parseTerms, pasteMessage, serializeTerms, termErrors, type ChipNoun } from "./state";
import { clear, peekTerms, type HandoffTarget } from "../reports/handoff";

/** Props of {@link ChipEditor}: the form component's props plus what differs between the synonym and stopword editors. */
export interface ChipEditorProps {
  /** The form component's props; the value is the entries JSON. */
  readonly field: FormComponentProps<string>;
  /** Most entries allowed. */
  readonly maxTerms: number;
  /** Most characters per entry. */
  readonly maxLength: number;
  /** Page command that validates the entries on the server. */
  readonly validateCommand: string;
  /** Other form values the command needs, sent with the entries. */
  readonly extraFields?: Readonly<Record<string, string | undefined>>;
  /** Wording of labels and messages; also the server's error path root ("terms" or "words"). */
  readonly noun: ChipNoun;
  /** Whether a paste also splits on spaces (single-word entries only). */
  readonly splitOnSpaces: boolean;
  /** Handoff that may prefill the first entry of an empty editor; only Create synonym takes one. */
  readonly handoffKey?: HandoffTarget;
  /** Help text under the label. */
  readonly explanationText: string;
}

/**
 * Asks the page's validate command for errors 400 ms after the last change, with the given form values; stale answers are dropped.
 * A page command, because form component commands put the form's Save button in progress on every keystroke.
 * @param field The form component's props; nothing is sent while the field is read-only.
 * @param command Page command name.
 * @param json Current entries JSON.
 * @param extraFields Other form values sent with the entries.
 * @returns The latest server errors.
 */
const useEntryErrors = (field: FormComponentProps<string>, command: string, json: string, extraFields: Readonly<Record<string, string | undefined>>) => {
  const { executeCommand } = usePageCommandProvider();
  const [errors, setErrors] = useState<readonly RuleError[]>([]);
  const fieldRef = useRef(field);
  fieldRef.current = field;
  // executeCommand's identity changes with the form values; the validator must not.
  const executeRef = useRef(executeCommand);
  executeRef.current = executeCommand;
  // The extra values arrive as a new object on every render; their content decides when to validate again.
  const extraKey = JSON.stringify(extraFields);

  const validate = useMemo(() => {
    const request = latestRequest();
    return debounce(async (data: Record<string, string | undefined>) => {
      const { latest, value } = await request((abort) =>
        executeRef.current<{ errors: RuleError[] }, typeof data>(command, data, undefined, abort),
      );
      if (latest) {
        setErrors(value?.errors ?? []);
      }
    }, 400);
  }, [command]);

  useEffect(() => {
    if (isEditable(fieldRef.current)) {
      validate({ value: json, ...(JSON.parse(extraKey) as Record<string, string | undefined>) });
    }
  }, [json, extraKey, validate]);

  return errors;
};

/**
 * Chip editor of a list of short text entries (synonym terms, stopwords): chips with remove buttons, an Add input
 * (Enter, Add or leaving the input adds), paste of a list, and server errors shown after focus leaves the group or a save fails.
 * Changes go to the form through `field.onChange` as the entries JSON.
 * @param props What differs between the synonym and stopword editors.
 */
export const ChipEditor = (props: ChipEditorProps) => {
  const { field, noun } = props;
  const plural = `${noun}s` as const;
  const terms = useMemo(() => parseTerms(field.value), [field.value]);
  const json = useMemo(() => serializeTerms(terms), [terms]);
  const editable = isEditable(field);
  const errors = useEntryErrors(field, props.validateCommand, json, props.extraFields ?? {});
  // Entries handed over by a Search reports row action (the query, then e.g. its Did you mean suggestion) fill an empty,
  // editable editor. They go through the same checks as a paste; an entry that fails them is dropped, not shown as an error.
  const [handedTerms] = useState(() => {
    const handed = props.handoffKey !== undefined && editable && terms.length === 0 ? peekTerms(props.handoffKey, window.location.pathname) : null;
    return handed === null ? null : addEach([], handed, props.maxTerms, props.maxLength, noun);
  });
  useEffect(() => {
    if (props.handoffKey === undefined) {
      return;
    }
    clear(props.handoffKey, window.location.pathname);
    if (handedTerms !== null && handedTerms.length > 0) {
      field.onChange?.(serializeTerms(handedTerms));
    }
    // Runs once on mount: the handoff is a one-time prefill.
  }, []);
  const { byIndex, unmatched } = termErrors(errors, plural);
  const { ref, focus } = useFocusTargets();
  const { visible, leaveGroup } = useTouched(field);
  const [text, setText] = useState("");
  const [inputError, setInputError] = useState<string>();
  const addInput = ref("input") as React.RefObject<HTMLInputElement>;

  useEffect(() => {
    if (addInput.current) {
      addInput.current.maxLength = props.maxLength;
    }
  }, [addInput, props.maxLength]);

  // Errors wait until focus leaves the group (or a save failed): adding an entry never flags it on its own.
  const update = (next: readonly string[]) => field.onChange?.(serializeTerms(next));

  const commit = () => {
    const result = commitPending(terms, text, props.maxTerms, props.maxLength, noun);
    setText(result.text);
    setInputError(result.error);
    if (result.terms.length !== terms.length) {
      update(result.terms);
    }
  };

  // The npm Input has no onPaste prop, so the listener goes on the DOM input; it reads the latest render's state through this ref.
  const pasteRef = useRef<(event: ClipboardEvent) => void>(() => undefined);
  pasteRef.current = (event: ClipboardEvent) => {
    const input = event.currentTarget as HTMLInputElement;
    const pasted = event.clipboardData?.getData("text") ?? "";
    // Text without a separator pastes into the input as usual.
    if (!hasSeparator(pasted, props.splitOnSpaces)) {
      return;
    }
    event.preventDefault();
    // The paste replaces the selection, so typed text around it becomes part of the list.
    const combined = text.slice(0, input.selectionStart ?? text.length) + pasted + text.slice(input.selectionEnd ?? text.length);
    const result = addPasted(terms, combined, { maxTerms: props.maxTerms, maxLength: props.maxLength, splitOnSpaces: props.splitOnSpaces, noun });
    setText("");
    setInputError(pasteMessage(result, noun));
    if (result.added > 0) {
      update(result.terms);
    }
  };

  useEffect(() => {
    const input = addInput.current;
    if (!input) {
      return undefined;
    }
    const listener = (event: ClipboardEvent) => pasteRef.current(event);
    input.addEventListener("paste", listener);
    return () => input.removeEventListener("paste", listener);
  }, [addInput, editable]);

  const remove = (index: number) => {
    update(removeAt(terms, index));
    const next = focusAfterRemove(index, terms.length);
    focus(next === "input" ? "input" : `remove-${next}`);
  };

  // Tag renders its remove button inside the chip; focus targets find it by the chip's wrapper.
  const chipRef = (index: number) => (element: HTMLLIElement | null) => {
    const target = ref(`remove-${index}`) as React.MutableRefObject<HTMLElement | null>;
    target.current = element?.querySelector<HTMLElement>('button[aria-label^="remove "]') ?? null;
  };

  return (
    <FormItemWrapper
      label={field.label}
      explanationText={props.explanationText}
      invalid={field.invalid}
      validationMessage={field.validationMessage}
      editMode={field.editMode}
    >
      <div onBlur={leaveGroup(plural)} aria-describedby={`${field.name}-${noun}-errors`}>
        <Stack spacing={Spacing.M}>
          {terms.length > 0 ? (
            <ul aria-label={plural === "terms" ? "Terms" : "Words"} style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S, listStyle: "none", margin: 0, padding: 0 }}>
              {terms.map((term, index) => (
                <li key={`${term}-${index}`} ref={chipRef(index)}>
                  <Tag label={term} readOnly={!editable} onRemoveClick={editable ? () => remove(index) : undefined} />
                </li>
              ))}
            </ul>
          ) : (
            <span style={{ color: "var(--color-text-low-emphasis)" }}>{`No ${plural} yet.`}</span>
          )}
          <InlineError id={`${field.name}-${noun}-errors`}>
            {visible(plural)
              ? [
                  // When the field itself is invalid, its own message already says what the unmatched errors say.
                  ...(field.invalid ? [] : unmatched.map((error) => error.message)),
                  ...[...byIndex].map(([index, message]) => `"${terms[index] ?? ""}": ${message}`),
                ].join(" ")
              : ""}
          </InlineError>
          {editable && (
            <Stack spacing={Spacing.S}>
              <Input
                id={`${field.name}-add-${noun}`}
                label={`Add a ${noun}`}
                value={text}
                inputRef={addInput}
                invalid={inputError !== undefined}
                validationMessage={inputError}
                onChange={(event) => {
                  setText(event.target.value);
                  setInputError(undefined);
                }}
                onKeyPress={(event) => {
                  if (event.key === "Enter") {
                    event.preventDefault();
                    commit();
                  }
                }}
                onBlur={commit}
              />
              <div>
                <Button
                  label="Add"
                  icon="xp-plus"
                  color={ButtonColor.Secondary}
                  disabled={!text.trim() || terms.length >= props.maxTerms}
                  onClick={commit}
                />
              </div>
            </Stack>
          )}
        </Stack>
      </div>
    </FormItemWrapper>
  );
};
