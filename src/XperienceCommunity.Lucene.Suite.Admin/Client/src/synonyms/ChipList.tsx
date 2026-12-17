import { useEffect, useId, useLayoutEffect, useRef, useState, type KeyboardEvent, type RefObject } from "react";
import { Colors, Spacing, Tag } from "@kentico/xperience-admin-components";
import { visuallyHidden } from "../reports/dashboard";
import { listKeyAction, type ChipNoun, type ShownEntry } from "./state";
import { text } from "../text.ts";

/** Props of {@link ChipList}. */
export interface ChipListProps {
  /** The entries shown, each with its stored position. */
  readonly shown: readonly ShownEntry[];
  /** Wording of the list's name and keyboard hint. */
  readonly noun: ChipNoun;
  /** Whether entries can be removed; a read-only list has no remove buttons and no tab stop. */
  readonly editable: boolean;
  /** Stored positions of entries with a server error that is shown; they are highlighted. */
  readonly flagged: ReadonlySet<number>;
  /** Removes the entry at a stored position. */
  readonly onRemove: (index: number) => void;
  /** Called after the last shown entry was removed, so focus can go to the Add field. */
  readonly onEmptied: () => void;
  /** The list element, so the editor can focus the last entry. */
  readonly listRef: RefObject<HTMLUListElement>;
}

/** The remove button Tag renders inside an entry; it is the entry's focus target and is named "remove {entry}". */
const removeButton = (item: Element | null | undefined) => item?.querySelector<HTMLButtonElement>('button[aria-label^="remove "]') ?? null;

/**
 * Focuses the remove button of a shown entry.
 * @param list The list element.
 * @param position Position in the list as shown; a position past the end focuses nothing.
 */
export const focusEntry = (list: HTMLUListElement | null, position: number) => removeButton(list?.children[position])?.focus();

/**
 * The entries as Kentico tags in one wrapping list that is a single tab stop: Left, Right, Home and End move between entries,
 * Delete or Backspace (or the tag's remove button) removes the focused one and focus moves to the next, else the previous,
 * else the Add field. Flagged entries get the alert background.
 * @param props The entries and callbacks.
 */
export const ChipList = ({ shown, noun, editable, flagged, onRemove, onEmptied, listRef }: ChipListProps) => {
  const hintId = useId();
  // Position of the entry that holds the list's one tab stop.
  const [active, setActive] = useState(0);
  // Position to focus once the list shows one entry fewer: the form's new value may arrive a render after the removal.
  const pending = useRef<{ position: number; count: number }>();
  const current = Math.min(active, Math.max(0, shown.length - 1));

  // Tag gives no way to set its remove button's tabindex, so the roving tab stop and the hint are set on the rendered buttons.
  useLayoutEffect(() => {
    Array.from(listRef.current?.children ?? []).forEach((item, position) => {
      const button = removeButton(item);
      if (button) {
        button.tabIndex = position === current ? 0 : -1;
        button.setAttribute("aria-describedby", hintId);
      }
    });
  });

  useEffect(() => {
    if (pending.current?.count === shown.length) {
      focusEntry(listRef.current, pending.current.position);
      pending.current = undefined;
    }
  }, [shown, listRef]);

  /** Removes the entry at a shown position and moves focus as the keyboard model says. */
  const remove = (position: number) => {
    const action = listKeyAction("Delete", position, shown.length);
    onRemove(shown[position].index);
    if (action?.focus === "input") {
      onEmptied();
    } else if (action !== undefined) {
      setActive(action.focus);
      pending.current = { position: action.focus, count: shown.length - 1 };
    }
  };

  /** Runs the keyboard model for the key pressed on an entry. */
  const onKeyDown = (event: KeyboardEvent<HTMLUListElement>) => {
    const position = Number((event.target as HTMLElement).closest("li")?.dataset.position);
    const action = Number.isNaN(position) ? undefined : listKeyAction(event.key, position, shown.length);
    if (action === undefined) {
      return;
    }
    event.preventDefault();
    if ("remove" in action) {
      remove(position);
    } else {
      setActive(action.focus);
      focusEntry(listRef.current, action.focus);
    }
  };

  return (
    <>
      <ul
        ref={listRef}
        aria-label={noun === "word" ? text("lucenesuite.client.entries.list.word") : text("lucenesuite.client.entries.list.term")}
        onKeyDown={editable ? onKeyDown : undefined}
        // A click or Tab onto an entry makes it the list's tab stop.
        onFocus={(event) => {
          const position = Number((event.target as HTMLElement).closest("li")?.dataset.position);
          if (!Number.isNaN(position)) {
            setActive(position);
          }
        }}
        // Only the bottom margin is reset: the top one is the space the surrounding Stack puts above the list.
        style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S, listStyle: "none", marginBottom: 0, padding: 0 }}
      >
        {shown.map((entry, position) => (
          <li key={`${entry.index}-${entry.term}`} data-position={position}>
            <Tag
              label={entry.term}
              readOnly={!editable}
              background={flagged.has(entry.index) ? { color: Colors.AlertBackgroundLowEmphasis } : undefined}
              onRemoveClick={editable ? () => remove(position) : undefined}
            />
          </li>
        ))}
      </ul>
      {editable && (
        <span id={hintId} style={visuallyHidden}>
          {noun === "word" ? text("lucenesuite.client.entries.keys.word") : text("lucenesuite.client.entries.keys.term")}
        </span>
      )}
    </>
  );
};
