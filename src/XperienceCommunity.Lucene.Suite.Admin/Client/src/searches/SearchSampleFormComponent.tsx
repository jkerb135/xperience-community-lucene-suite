import { useEffect, useMemo, useRef, useState } from "react";
import { usePageCommandProvider, type FormComponentProps } from "@kentico/xperience-admin-base";
import { Button, ButtonColor, FormItemWrapper, NotificationBarAlert, Spacing, Spinner, Stack } from "@kentico/xperience-admin-components";
import { returnFocus } from "../query-tester/focus";
import { latestRequest } from "../query-tester/state";
import { keepEnterInside } from "../rules/shared";
import { debounce } from "../rules/state";
import { PreviewPanel } from "./PreviewPanel";
import { HitList, LOW_EMPHASIS, type HitView } from "./shared";
import { draftArguments, type SearchDraftArguments } from "./state";
import type { LanguageChoice } from "../reports/report";
import { text } from "../text.ts";

interface SearchSampleProps extends FormComponentProps<string> {
  readonly maxQueryLength: number;
  /** The index's languages for Preview when it lists several; empty hides Preview's language choice. */
  readonly languages: readonly LanguageChoice[];
}

interface SampleResult {
  readonly hits: readonly HitView[];
  readonly error: string | null;
  /** Why there are no documents although nothing failed. */
  readonly note: string | null;
}

/**
 * Display only, in Results: the Preview button with its side panel, then the first 3 documents that match Show only as result cards with the form's
 * current result fields, from the page's SampleDocuments command 400 ms after the last form change. Never calls onChange.
 */
export const SearchSampleFormComponent = (props: SearchSampleProps) => {
  const { executeCommand } = usePageCommandProvider();
  const executeRef = useRef(executeCommand);
  executeRef.current = executeCommand;
  // undefined while the first answer is pending.
  const [sample, setSample] = useState<SampleResult>();
  const [previewing, setPreviewing] = useState(false);
  const previewButton = useRef<HTMLButtonElement>(null);
  const valuesRef = useRef(props.fieldValues);
  valuesRef.current = props.fieldValues;
  const draft = () => draftArguments(valuesRef.current as Record<string, unknown>);
  // Only a change of the form's values may ask again; the form runtime re-renders for other reasons too.
  const key = JSON.stringify(draft());

  const load = useMemo(() => {
    const request = latestRequest();
    const run = async (args: SearchDraftArguments) => {
      const { latest, value } = await request((abort) => executeRef.current<SampleResult, SearchDraftArguments>("SampleDocuments", args, undefined, abort));
      if (latest) {
        setSample(value ?? { hits: [], error: text("lucenesuite.client.searches.sample.failed"), note: null });
      }
    };
    return { now: run, later: debounce(run, 400) };
  }, []);

  const first = useRef(true);
  useEffect(() => {
    const args = JSON.parse(key) as SearchDraftArguments;
    if (first.current) {
      first.current = false;
      void load.now(args);
    } else {
      load.later(args);
    }
  }, [key, load]);

  const closePreview = () => {
    setPreviewing(false);
    returnFocus(() => previewButton.current);
  };

  return (
    <div onKeyDown={keepEnterInside()}>
      <Stack spacing={Spacing.L}>
        <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.M }}>
          <Button
            label={text("lucenesuite.client.searches.preview")}
            icon="xp-eye"
            color={ButtonColor.Secondary}
            buttonRef={previewButton}
            onClick={() => setPreviewing(true)}
          />
          <span style={LOW_EMPHASIS}>{text("lucenesuite.client.searches.preview.hint")}</span>
        </div>
        <FormItemWrapper label={props.label} editMode={props.editMode}>
          <div aria-live="polite">
            {sample === undefined ? (
              <Spinner />
            ) : sample.error ? (
              <NotificationBarAlert>{sample.error}</NotificationBarAlert>
            ) : sample.hits.length === 0 ? (
              <span style={LOW_EMPHASIS}>{sample.note ?? text("lucenesuite.client.searches.sample.empty")}</span>
            ) : (
              <HitList hits={sample.hits} label={props.label ?? text("lucenesuite.client.searches.sample")} />
            )}
          </div>
        </FormItemWrapper>
        <PreviewPanel isVisible={previewing} draft={draft} maxQueryLength={props.maxQueryLength} languages={props.languages} onClose={closePreview} />
      </Stack>
    </div>
  );
};
