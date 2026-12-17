import { useEffect, useId, useMemo, useRef, useState, type FocusEvent, type KeyboardEvent } from "react";
import { useGlobalization, usePageCommandProvider, type FormComponentProps } from "@kentico/xperience-admin-base";
import { Button, ButtonColor, FormItemWrapper, Input, Spacing, Stack } from "@kentico/xperience-admin-components";
import { latestRequest } from "../query-tester/state";
import { visuallyHidden } from "../reports/dashboard";
import { clear, peekTerms, type HandoffTarget } from "../reports/handoff";
import { isEditable, keepEnterInside, useTouched } from "../rules/shared";
import { debounce, removeAt, type RuleError } from "../rules/state";
import { ChipList, focusEntry } from "./ChipList";
import { ChipTextMode } from "./ChipTextMode";
import { text } from "../text.ts";
import {
  addEach,
  addPasted,
  commitPending,
  countText,
  droppedMessage,
  filterEntries,
  formatText,
  hasSeparator,
  hiddenByFilter,
  parseTerms,
  parseText,
  pasteMessage,
  serializeTerms,
  showsFilter,
  termErrors,
  type ChipNoun,
} from "./state";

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
  /** Whether a paste and the text mode also split on spaces (single-word entries only). */
  readonly splitOnSpaces: boolean;
  /** Handoff that may prefill the first entry of an empty editor; only Create synonym takes one. */
  readonly handoffKey?: HandoffTarget;
  /** Help text under the label; the field definition's explanation unless given. */
  readonly explanationText?: string;
  /** A sentence on what the entries do, shown after the count. */
  readonly describe?: (terms: readonly string[]) => string;
}

/** The Add field's label is this tall, so a button beside the field lines up with its box. */
const BESIDE_LABELED_INPUT = { paddingTop: `calc(${Spacing.XL} + ${Spacing.XXS})` } as const;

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
 * A polite live region and the function that fills it, so a change is announced once; filter typing is announced after a pause.
 * @returns The region's text and the announcers.
 */
const useAnnouncer = () => {
  const [message, setMessage] = useState("");
  // A no-break space toggles on every announcement, so the same text twice in a row is still read.
  const toggle = useRef(false);
  const announce = (said: string) => {
    toggle.current = !toggle.current;
    setMessage(toggle.current ? said : `${said} `);
  };
  const announceRef = useRef(announce);
  announceRef.current = announce;
  const announceLater = useMemo(() => debounce((said: string) => announceRef.current(said), 400), []);
  return { message, announce, announceLater };
};

/**
 * Editor of a list of short text entries (synonym terms, stopwords), as a native field: the Add field with its Add button, the count
 * (and what the entries do), a filter above 30 entries, the entries as one keyboard list, and a text mode with one entry per line.
 * Server errors show in the field's error slot after focus leaves the field or a save fails. Changes go to the form through
 * `field.onChange` as the entries JSON; in text mode every valid text is the value, and an invalid one is a value the server refuses.
 * @param props What differs between the synonym and stopword editors.
 */
export const ChipEditor = (props: ChipEditorProps) => {
  const { uiLocale: locale } = useGlobalization();
  const { field, noun } = props;
  const plural = `${noun}s` as const;
  const terms = useMemo(() => parseTerms(field.value), [field.value]);
  const json = useMemo(() => serializeTerms(terms), [terms]);
  const editable = isEditable(field);
  const errors = useEntryErrors(field, props.validateCommand, json, props.extraFields ?? {});
  // Entries handed over by a Search reports or query tester action (the query, then e.g. its Did you mean suggestion) fill an empty,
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

  const labelId = useId();
  const errorId = useId();
  const { visible, leaveGroup } = useTouched(field);
  const { message: announcement, announce, announceLater } = useAnnouncer();
  const [typed, setTyped] = useState("");
  const [inputError, setInputError] = useState<string>();
  const [filter, setFilter] = useState("");
  // What the last change dropped or cleared; shown after the count until the next change.
  const [notice, setNotice] = useState<string>();
  // The text mode's text, while it is open.
  const [draft, setDraft] = useState<string>();
  const [draftError, setDraftError] = useState<string>();
  const addInput = useRef<HTMLInputElement>(null);
  const textArea = useRef<HTMLTextAreaElement>(null);
  const editAsText = useRef<HTMLButtonElement>(null);
  const list = useRef<HTMLUListElement>(null);
  const textMode = draft !== undefined;

  useEffect(() => {
    if (addInput.current) {
      addInput.current.maxLength = props.maxLength;
    }
  }, [editable, textMode, props.maxLength]);

  const filtering = showsFilter(terms.length, filter);
  const shown = filtering ? filterEntries(terms, filter) : filterEntries(terms, "");
  const pasteOptions = { maxTerms: props.maxTerms, maxLength: props.maxLength, splitOnSpaces: props.splitOnSpaces, noun };
  /** The status line: the count, what the entries do and the last notice. */
  const statusOf = (entries: readonly string[], shownCount = entries.length, extra?: string) => {
    const rest = [props.describe?.(entries), extra].filter((part) => part !== undefined);
    const count = countText(entries.length, noun, shownCount, locale);
    return rest.length === 0 ? count : `${count}. ${rest.join(" ")}`;
  };

  /** Stores new entries, clears a filter that would hide the added ones, and announces the new count once. */
  const update = (next: readonly string[]) => {
    field.onChange?.(serializeTerms(next));
    const cleared = hiddenByFilter(next.filter((term) => !terms.includes(term)), filter);
    if (cleared) {
      setFilter("");
    }
    const nextNotice = cleared
      ? noun === "word"
        ? text("lucenesuite.client.entries.filtercleared.word")
        : text("lucenesuite.client.entries.filtercleared.term")
      : undefined;
    setNotice(nextNotice);
    announce(statusOf(next, next.length, nextNotice));
  };

  /** Adds the Add field's text, as Enter, the Add button and leaving the field do. */
  const commit = () => {
    const result = commitPending(terms, typed, props.maxTerms, props.maxLength, noun);
    setTyped(result.text);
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
    const combined = typed.slice(0, input.selectionStart ?? typed.length) + pasted + typed.slice(input.selectionEnd ?? typed.length);
    const result = addPasted(terms, combined, pasteOptions);
    setTyped("");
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
  }, [editable, textMode]);

  /** Opens the text mode with the stored entries, one per line, and focuses it. */
  const openText = () => {
    setDraft(formatText(terms));
    setDraftError(undefined);
    setFilter("");
    setNotice(undefined);
  };
  // Whether closing the text mode returns focus to "Edit as text", which renders again only with the list.
  const focusEditAsText = useRef(false);
  useEffect(() => {
    if (textMode) {
      textArea.current?.focus();
    } else if (focusEditAsText.current) {
      focusEditAsText.current = false;
      editAsText.current?.focus();
    }
  }, [textMode]);

  /** Keeps the form value in step with the text: a valid text is the value; an invalid one is a value the server refuses at save. */
  const changeDraft = (next: string) => {
    setDraft(next);
    const parsed = parseText(next, pasteOptions);
    setDraftError(parsed.ok ? undefined : parsed.error);
    field.onChange?.(parsed.ok ? serializeTerms(parsed.terms) : JSON.stringify(parsed.entries));
  };

  /**
   * Applies the text and returns to the list; a text with an invalid line stays open, unchanged, with the line named.
   * @param returnFocus Whether focus goes back to "Edit as text" (Back to the list) or stays where the user moved it.
   */
  const closeText = (returnFocus: boolean) => {
    const parsed = parseText(draft ?? "", pasteOptions);
    if (!parsed.ok) {
      setDraftError(parsed.error);
      return;
    }
    field.onChange?.(serializeTerms(parsed.terms));
    setDraft(undefined);
    setDraftError(undefined);
    const dropped = droppedMessage(parsed.duplicates, parsed.blankLines, noun);
    setNotice(dropped);
    announce(statusOf(parsed.terms, parsed.terms.length, dropped));
    focusEditAsText.current = returnFocus;
  };

  /** Leaving the field applies an open text mode; switching windows (no next focus) does not. */
  const onBlur = (event: FocusEvent<HTMLDivElement>) => {
    leaveGroup(plural)(event);
    const next = event.relatedTarget as Node | null;
    if (textMode && next !== null && !event.currentTarget.contains(next)) {
      closeText(false);
    }
  };

  const keepEnter = keepEnterInside((input) => input === addInput.current && commit());
  /** Enter in the Add field adds (and never saves the form); Backspace in the empty Add field goes to the last entry. */
  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    keepEnter(event);
    if (event.key === "Backspace" && event.target === addInput.current && typed === "" && shown.length > 0) {
      event.preventDefault();
      focusEntry(list.current, shown.length - 1);
    }
  };

  const { byIndex, unmatched } = termErrors(errors, plural);
  const errorsShown = visible(plural);
  // The field's own message (after a failed save) comes first; entry errors name their entry. Text mode names lines instead.
  const messages = [
    ...(field.invalid && field.validationMessage ? [field.validationMessage] : []),
    ...(errorsShown && !field.invalid ? unmatched.map((error) => error.message) : []),
    ...(errorsShown && !textMode ? [...byIndex].map(([index, message]) => `"${terms[index] ?? ""}": ${message}`) : []),
  ];
  const invalid = field.invalid === true || messages.length > 0;
  const flagged = errorsShown || field.invalid ? new Set(byIndex.keys()) : new Set<number>();

  return (
    <FormItemWrapper
      label={field.label}
      labelId={labelId}
      markAsRequired={field.required}
      explanationText={props.explanationText ?? field.explanationText}
      invalid={invalid}
      validationMessage={messages.join(" ") || undefined}
      validationMessageId={errorId}
      editMode={field.editMode}
    >
      <div
        role="group"
        aria-labelledby={labelId}
        aria-describedby={invalid ? errorId : undefined}
        onBlur={onBlur}
        onKeyDown={onKeyDown}
      >
        <Stack spacing={Spacing.M}>
          {editable && !textMode && (
            <div style={{ display: "flex", alignItems: "flex-start", gap: Spacing.M }}>
              <div style={{ flex: 1, minWidth: 0 }}>
                <Input
                  label={noun === "word" ? text("lucenesuite.client.entries.add.word") : text("lucenesuite.client.entries.add.term")}
                  value={typed}
                  inputRef={addInput}
                  invalid={inputError !== undefined}
                  validationMessage={inputError}
                  onChange={(event) => {
                    setTyped(event.target.value);
                    setInputError(undefined);
                  }}
                  onBlur={commit}
                />
              </div>
              <div style={BESIDE_LABELED_INPUT}>
                <Button
                  label={text("lucenesuite.client.entries.add")}
                  icon="xp-plus"
                  color={ButtonColor.Secondary}
                  disabled={!typed.trim() || terms.length >= props.maxTerms}
                  onClick={commit}
                />
              </div>
            </div>
          )}
          <span style={{ color: "var(--color-text-low-emphasis)" }}>{statusOf(terms, shown.length, notice)}</span>
          {textMode ? (
            <ChipTextMode noun={noun} value={draft} error={draftError} onChange={changeDraft} onBack={() => closeText(true)} textAreaRef={textArea} />
          ) : (
            <>
              {(filtering || editable) && (
                <div style={{ display: "flex", alignItems: "flex-start", gap: Spacing.M }}>
                  {filtering && (
                    <div style={{ flex: 1, minWidth: 0 }}>
                      <Input
                        label={noun === "word" ? text("lucenesuite.client.entries.filter.word") : text("lucenesuite.client.entries.filter.term")}
                        value={filter}
                        onChange={(event) => {
                          setFilter(event.target.value);
                          announceLater(countText(terms.length, noun, filterEntries(terms, event.target.value).length, locale));
                        }}
                      />
                    </div>
                  )}
                  {editable && (
                    <div style={filtering ? BESIDE_LABELED_INPUT : undefined}>
                      <Button
                        label={text("lucenesuite.client.entries.editastext")}
                        icon="xp-l-text"
                        color={ButtonColor.Tertiary}
                        buttonRef={editAsText}
                        onClick={openText}
                      />
                    </div>
                  )}
                </div>
              )}
              {terms.length === 0 ? (
                <span style={{ color: "var(--color-text-low-emphasis)" }}>
                  {noun === "word" ? text("lucenesuite.client.entries.empty.word") : text("lucenesuite.client.entries.empty.term")}
                </span>
              ) : shown.length === 0 ? (
                <span style={{ color: "var(--color-text-low-emphasis)" }}>
                  {noun === "word"
                    ? text("lucenesuite.client.entries.nomatch.word", { filter: filter.trim() })
                    : text("lucenesuite.client.entries.nomatch.term", { filter: filter.trim() })}
                </span>
              ) : (
                <ChipList
                  shown={shown}
                  noun={noun}
                  editable={editable}
                  flagged={flagged}
                  onRemove={(index) => update(removeAt(terms, index))}
                  onEmptied={() => addInput.current?.focus()}
                  listRef={list}
                />
              )}
            </>
          )}
        </Stack>
        <div aria-live="polite" style={visuallyHidden}>
          {announcement}
        </div>
      </div>
    </FormItemWrapper>
  );
};
