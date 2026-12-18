import { useEffect, useState } from "react";
import { useGlobalization, usePageCommandProvider } from "@kentico/xperience-admin-base";
import { Callout, CalloutPlacementType, CalloutType, Checkbox, Spacing, Stack } from "@kentico/xperience-admin-components";
import { ConfirmDialog } from "../ConfirmDialog.tsx";
import { Loading } from "../reports/patterns.tsx";
import { formatCount, text } from "../text.ts";
import type { ChangeResult, TopSearchesResult } from "./relevance.ts";

export interface AddTopSearchesDialogProps {
  readonly isOpen: boolean;
  /** The language whose searches are offered; null for every language. */
  readonly language: string | null;
  readonly onClose: () => void;
  /** Called with the number of searches listed. */
  readonly onAdded: (count: number) => void;
}

/** Offers the most frequent searches of the last 30 days that are not listed yet; only the ones the editor picks are listed. */
export const AddTopSearchesDialog = ({ isOpen, language, onClose, onAdded }: AddTopSearchesDialogProps) => {
  const { uiLocale: locale } = useGlobalization();
  const { executeCommand } = usePageCommandProvider();
  const [offered, setOffered] = useState<TopSearchesResult>();
  const [picked, setPicked] = useState<ReadonlySet<string>>(new Set());
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  // Each opening reads the searches afresh, nothing picked.
  useEffect(() => {
    if (!isOpen) {
      return;
    }
    setOffered(undefined);
    setPicked(new Set());
    setError(undefined);
    const abort = new AbortController();
    executeCommand<TopSearchesResult, object>("TopSearches", { language }, undefined, abort)
      .then((result) => setOffered(result ?? { error: text("lucenesuite.client.relevance.top.failed"), searches: [] }))
      .catch(() => !abort.signal.aborted && setOffered({ error: text("lucenesuite.client.relevance.top.failed"), searches: [] }));
    return () => abort.abort();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [isOpen, language]);

  const add = async () => {
    setBusy(true);
    let result: ChangeResult | undefined;
    try {
      result = await executeCommand<ChangeResult, object>("AddTopSearches", { language, queries: [...picked] });
    } catch {
      result = undefined;
    }
    setBusy(false);
    if (result === undefined || result.error) {
      setError(result?.error ?? text("lucenesuite.client.relevance.savefailed"));
      return;
    }
    onAdded(result.count);
  };

  const toggle = (query: string, checked: boolean) => {
    const next = new Set(picked);
    if (checked) {
      next.add(query);
    } else {
      next.delete(query);
    }
    setPicked(next);
  };

  return (
    <ConfirmDialog
      isOpen={isOpen}
      headline={text("lucenesuite.client.relevance.top.title")}
      confirmLabel={text("lucenesuite.client.relevance.top.add", { count: picked.size })}
      disabled={picked.size === 0}
      busy={busy}
      error={error ?? offered?.error ?? undefined}
      returnFocus
      onConfirm={() => void add()}
      onClose={onClose}
    >
      {offered === undefined ? (
        <Loading label={text("lucenesuite.client.relevance.top.loading")} />
      ) : offered.searches.length === 0 ? (
        !offered.error && (
          <Callout type={CalloutType.QuickTip} placement={CalloutPlacementType.OnPaper}>
            {text("lucenesuite.client.relevance.top.none")}
          </Callout>
        )
      ) : (
        <Stack spacing={Spacing.M}>
          <span>{text("lucenesuite.client.relevance.top.text")}</span>
          <ul aria-label={text("lucenesuite.client.relevance.top.title")} style={{ listStyle: "none", margin: 0, padding: 0, display: "grid", gap: Spacing.S }}>
            {offered.searches.map((search) => (
              <li key={search.query}>
                <Checkbox
                  label={text("lucenesuite.client.relevance.top.search", { query: search.query, count: search.searches, searches: formatCount(search.searches, locale) })}
                  checked={picked.has(search.query)}
                  disabled={busy}
                  onChange={(_, checked) => toggle(search.query, checked)}
                />
              </li>
            ))}
          </ul>
        </Stack>
      )}
    </ConfirmDialog>
  );
};
