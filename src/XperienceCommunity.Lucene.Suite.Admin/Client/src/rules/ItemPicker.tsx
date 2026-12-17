import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useFormComponentCommandProvider, type FormComponentProps } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  Checkbox,
  Headline,
  HeadlineSize,
  Inline,
  Input,
  NotificationBarAlert,
  SidePanel,
  SidePanelSize,
  Spacing,
  Spinner,
  Stack,
} from "@kentico/xperience-admin-components";
import { latestRequest } from "../query-tester/state";
import { keepEnterInside } from "./shared";
import { pickerRow, sameGuid, toggleItem, type RuleItem } from "./state";
import { text } from "../text.ts";

/** A stored item's title; null is an item no longer in this index, undefined one still loading. */
export const itemLabel = (item: { readonly title: string } | null | undefined) =>
  item?.title ?? (item === null ? text("lucenesuite.client.items.unknown") : text("lucenesuite.client.common.loading"));

interface ItemsResult {
  readonly items: RuleItem[];
  readonly error: string | null;
}

// Module-level so the callback ref is stable: focuses the search field once, when the panel content mounts.
const focusQueryOnMount = (element: HTMLElement | null) => element?.querySelector("input")?.focus();

/**
 * Titles of the given ItemGuids, resolved through the component's Describe command.
 * `null` marks an item no longer in the index; `remember` seeds items the picker already knows.
 */
export const useItemTitles = (props: FormComponentProps<string>, guids: readonly string[]) => {
  const { executeCommand } = useFormComponentCommandProvider();
  const [known, setKnown] = useState<ReadonlyMap<string, RuleItem | null>>(new Map());
  const [error, setError] = useState<string>();
  const request = useMemo(() => latestRequest(), []);
  const propsRef = useRef(props);
  propsRef.current = props;

  const missing = guids.filter((guid) => guid && !known.has(sameGuid(guid)));
  const missingKey = missing.map(sameGuid).sort().join(",");

  useEffect(() => {
    if (!missingKey) {
      return;
    }
    const items = missingKey.split(",");
    void (async () => {
      const { latest, value } = await request((abort) =>
        executeCommand<ItemsResult, { items: string[] }>(propsRef.current, "Describe", { items }, undefined, abort),
      );
      if (!latest) {
        return;
      }
      if (!value || value.error) {
        setError(value?.error ?? text("lucenesuite.client.items.titles.failed"));
        return;
      }
      setError(undefined);
      setKnown((current) => {
        const next = new Map(current);
        for (const guid of items) {
          next.set(guid, value.items.find((item) => sameGuid(item.itemGuid) === guid) ?? null);
        }
        return next;
      });
    })();
  }, [missingKey, executeCommand, request]);

  const remember = useCallback(
    (items: readonly RuleItem[]) =>
      setKnown((current) => {
        const next = new Map(current);
        items.forEach((item) => next.set(sameGuid(item.itemGuid), item));
        return next;
      }),
    [],
  );

  return {
    title: (guid: string) => known.get(sameGuid(guid)),
    error,
    remember,
  };
};

interface ItemPickerProps {
  readonly componentProps: FormComponentProps<string>;
  readonly isVisible: boolean;
  readonly headline: string;
  /** Items already in this list (shown checked and disabled). */
  readonly added: ReadonlySet<string>;
  /** Items in the other list (shown disabled with `excludedNote`). */
  readonly excluded: ReadonlySet<string>;
  readonly excludedNote: string;
  readonly onAdd: (items: RuleItem[]) => void;
  readonly onClose: () => void;
}

/** Searches this index and lets the marketer tick items to add. */
export const ItemPicker = ({ componentProps, isVisible, headline, added, excluded, excludedNote, onAdd, onClose }: ItemPickerProps) => {
  const { executeCommand } = useFormComponentCommandProvider();
  const request = useMemo(() => latestRequest(), []);
  const [query, setQuery] = useState("");
  const [results, setResults] = useState<RuleItem[]>();
  const [error, setError] = useState<string>();
  const [loading, setLoading] = useState(false);
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set());
  const [chosen, setChosen] = useState<RuleItem[]>([]);
  const propsRef = useRef(componentProps);
  propsRef.current = componentProps;

  const search = useCallback(
    async (searched: string) => {
      setLoading(true);
      const { latest, value } = await request((abort) =>
        executeCommand<ItemsResult, { query: string }>(propsRef.current, "Search", { query: searched }, undefined, abort),
      );
      if (!latest) {
        return;
      }
      setLoading(false);
      setError(value ? (value.error ?? undefined) : text("lucenesuite.client.items.picker.failed"));
      setResults(value?.items ?? []);
    },
    [executeCommand, request],
  );

  useEffect(() => {
    if (isVisible) {
      setQuery("");
      setSelected(new Set());
      setChosen([]);
      setResults(undefined);
      setError(undefined);
      void search("");
    }
  }, [isVisible, search]);

  const toggle = (item: RuleItem, checked: boolean) => {
    setSelected(toggleItem(selected, item.itemGuid, checked));
    setChosen(checked ? [...chosen, item] : chosen.filter((c) => sameGuid(c.itemGuid) !== sameGuid(item.itemGuid)));
  };

  const count = chosen.length;
  const queryId = `${componentProps.name}-picker-query`;

  return (
    <SidePanel
      headline={
        <span role="heading" aria-level={2}>
          {headline}
        </span>
      }
      size={SidePanelSize.Stackable}
      isVisible={isVisible}
      tooltips={{ close: text("lucenesuite.client.common.close") }}
      onClose={onClose}
      footer={
        <div style={{ display: "flex", justifyContent: "flex-end", width: "100%" }}>
          <Inline spacingX={Spacing.S}>
            <Button label={text("lucenesuite.client.common.cancel")} color={ButtonColor.Secondary} onClick={onClose} />
            <Button
              label={text("lucenesuite.client.items.picker.add", { number: count })}
              color={ButtonColor.Primary}
              disabled={count === 0}
              onClick={() => onAdd(chosen)}
            />
          </Inline>
        </div>
      }
    >
      {isVisible && (
        // No <form>: React events bubble out of the panel's portal to the rule's edit form, so Enter in the search box runs the search here.
        <div ref={focusQueryOnMount} onKeyDown={keepEnterInside((input) => input.id === queryId && void search(query))}>
          <Stack spacing={Spacing.L}>
            <div role="search">
              <Stack spacing={Spacing.S}>
                <Input
                  id={queryId}
                  label={text("lucenesuite.client.items.picker.search")}
                  explanationText={text("lucenesuite.client.items.picker.search.explanation", { max: 20 })}
                  value={query}
                  onChange={(event) => setQuery(event.target.value)}
                />
                <div>
                  <Button
                    label={text("lucenesuite.client.items.picker.searchbutton")}
                    icon="xp-magnifier"
                    color={ButtonColor.Secondary}
                    disabled={loading}
                    onClick={() => void search(query)}
                  />
                </div>
              </Stack>
            </div>
            {error && <NotificationBarAlert>{error}</NotificationBarAlert>}
            {loading ? (
              <Spinner />
            ) : results && results.length === 0 && !error ? (
              <div role="status">
                <Headline size={HeadlineSize.S}>{text("lucenesuite.client.items.picker.none")}</Headline>
                <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.items.picker.none.text")}</span>
              </div>
            ) : (
              <div role="group" aria-label={text("lucenesuite.client.items.picker.results")}>
                <Stack spacing={Spacing.S}>
                  {(results ?? []).map((item) => {
                    const row = pickerRow(item.itemGuid, selected, added, excluded, excludedNote);
                    const details = [item.contentType, row.note].filter(Boolean).join(" · ");
                    return (
                      <Checkbox
                        key={item.itemGuid}
                        label={details ? `${item.title} (${details})` : item.title}
                        checked={row.checked}
                        disabled={row.disabled}
                        onChange={(_, checked) => toggle(item, checked)}
                      />
                    );
                  })}
                </Stack>
              </div>
            )}
          </Stack>
        </div>
      )}
    </SidePanel>
  );
};
