import { useId, useRef, type ReactNode } from "react";
import { DragDropContext, Draggable, Droppable, type DropResult } from "@hello-pangea/dnd";
import { useGlobalization } from "@kentico/xperience-admin-base";
import { BorderRadius, Button, ButtonColor, ButtonSize, type Spacing } from "@kentico/xperience-admin-components";
import { followKeys, moveTo } from "./order.ts";
import { formatCount, text } from "./text.ts";
import { Shadow } from "./layout.ts";

export interface SortableListProps<T> {
  readonly items: readonly T[];
  /** Whether rows can be dragged; a read-only list renders its rows without handles. */
  readonly editable: boolean;
  /** Space between rows. */
  readonly spacing: Spacing;
  /** The row's name in the handle's accessible name and the drag announcements, unique in the list: "Field 2 (Title)". */
  readonly name: (index: number) => string;
  /** Called once per drop that changes the order. */
  readonly onMove: (from: number, to: number) => void;
  /** Renders row `index`; `handle` is its drag handle (null when not editable), placed wherever the row wants it. */
  readonly children: (item: T, index: number, handle: ReactNode) => ReactNode;
}

/**
 * A vertical list whose rows reorder by dragging a handle, with the mouse or the keyboard (Space to lift, arrows to move, Space to
 * drop, Escape to cancel), on the admin's own drag-and-drop engine. Screen readers hear localized instructions and moves. Rows keep a
 * stable identity through moves and edits, so focus stays on the moved row after a keyboard drop.
 */
export const SortableList = <T,>({ items, editable, spacing, name, onMove, children }: SortableListProps<T>) => {
  const { uiLocale: locale } = useGlobalization();
  const droppableId = useId();
  const { keys, moveKey } = useStableKeys(items);
  const count = formatCount(items.length, locale);
  const position = (index: number) => formatCount(index + 1, locale);

  if (!editable) {
    return (
      <div style={{ display: "flex", flexDirection: "column", gap: spacing }}>
        {items.map((item, index) => (
          <div key={keys[index]}>{children(item, index, null)}</div>
        ))}
      </div>
    );
  }

  const end = (result: DropResult, announce: (message: string) => void) => {
    const from = result.source.index;
    const to = result.destination?.index;
    if (result.reason === "CANCEL" || to === undefined) {
      announce(text("lucenesuite.client.common.drag.canceled", { name: name(from), position: position(from), count }));
      return;
    }
    announce(text("lucenesuite.client.common.drag.dropped", { name: name(from), position: position(to), count }));
    if (to !== from) {
      moveKey(from, to);
      onMove(from, to);
    }
  };

  return (
    <DragDropContext
      dragHandleUsageInstructions={text("lucenesuite.client.common.drag.instructions")}
      onDragStart={(start, provided) => provided.announce(text("lucenesuite.client.common.drag.lifted", { name: name(start.source.index), position: position(start.source.index), count }))}
      onDragUpdate={(update, provided) =>
        provided.announce(
          update.destination
            ? text("lucenesuite.client.common.drag.moved", { name: name(update.source.index), position: position(update.destination.index), count })
            : text("lucenesuite.client.common.drag.outside", { name: name(update.source.index) }),
        )
      }
      onDragEnd={(result, provided) => end(result, provided.announce)}
    >
      <Droppable droppableId={droppableId}>
        {(list) => (
          // Rows are spaced with padding, which the engine measures, rather than gap, which it does not; the negative margin takes
          // back the last row's padding.
          <div ref={list.innerRef} {...list.droppableProps} style={{ marginBottom: `calc(-1 * ${spacing})` }}>
            {items.map((item, index) => (
              // The handle is a button, which the engine refuses to start a drag from by default; only the handle starts one.
              <Draggable key={keys[index]} draggableId={String(keys[index])} index={index} disableInteractiveElementBlocking>
                {(row, state) => (
                  <div ref={row.innerRef} {...row.draggableProps} style={{ ...row.draggableProps.style, paddingBottom: spacing }}>
                    <div
                      style={
                        state.isDragging
                          ? { background: "var(--color-paper-background)", boxShadow: Shadow.M, borderRadius: BorderRadius.RadiusM }
                          : undefined
                      }
                    >
                      {children(
                        item,
                        index,
                        <Button
                          icon="xp-dots-vertical"
                          size={ButtonSize.S}
                          color={ButtonColor.Quinary}
                          borderless
                          aria-label={text("lucenesuite.client.common.drag.name", { name: name(index) })}
                          title={text("lucenesuite.client.common.drag")}
                          dragHandleProps={row.dragHandleProps}
                        />,
                      )}
                    </div>
                  </div>
                )}
              </Draggable>
            ))}
            {list.placeholder}
          </div>
        )}
      </Droppable>
    </DragDropContext>
  );
};

/**
 * Stable ids for the rows of `items`, kept across renders: a row keeps its id while it moves or is edited.
 * @param items The rows, as rendered now.
 * @returns The rows' ids, by index, and `moveKey`, which a drop calls before it reports the move: the caller may answer with
 * rebuilt row objects, which cannot be recognized, so the ids move with the drop.
 */
const useStableKeys = <T,>(items: readonly T[]): { keys: readonly number[]; moveKey: (from: number, to: number) => void } => {
  const next = useRef(0);
  const memo = useRef<{ items: readonly T[]; keys: number[] }>({ items: [], keys: [] });
  if (memo.current.items !== items) {
    memo.current = { items, keys: followKeys(memo.current.items, memo.current.keys, items, () => next.current++) };
  }
  const moveKey = (from: number, to: number) => {
    memo.current = { items: moveTo(memo.current.items, from, to), keys: moveTo(memo.current.keys, from, to) };
  };
  return { keys: memo.current.keys, moveKey };
};
