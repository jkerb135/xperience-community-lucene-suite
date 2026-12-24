/**
 * The items with the one at `from` taken out and put back at `to`; the others keep their order. Unchanged when either index is
 * outside the list, so a Move up on the first row or a drop outside the list changes nothing.
 * @param items The list.
 * @param from The moved item's index.
 * @param to The index it ends up at.
 * @returns A new list; `items` is not changed.
 */
export const moveTo = <T>(items: readonly T[], from: number, to: number): T[] => {
  const next = [...items];
  if (from < 0 || from >= items.length || to < 0 || to >= items.length) {
    return next;
  }
  const [moved] = next.splice(from, 1);
  next.splice(to, 0, moved);
  return next;
};

/**
 * Stable ids for a list's rows after the list changed: a row the list still holds (the same object) keeps its id wherever it moved,
 * a replaced row (an edit) takes over the id of a row that is gone, in order, and a row past those gets a new id.
 * @param prev The list before the change.
 * @param prevKeys The ids of `prev`, by index.
 * @param next The list after the change.
 * @param fresh Makes a new id.
 * @returns The ids of `next`, by index.
 */
export const followKeys = <T>(prev: readonly T[], prevKeys: readonly number[], next: readonly T[], fresh: () => number): number[] => {
  const used = prev.map(() => false);
  const kept = next.map((item) => {
    const at = prev.findIndex((p, i) => !used[i] && p === item);
    if (at < 0) {
      return undefined;
    }
    used[at] = true;
    return prevKeys[at];
  });
  const spare = prevKeys.filter((_, i) => !used[i]);
  return kept.map((key) => key ?? spare.shift() ?? fresh());
};
