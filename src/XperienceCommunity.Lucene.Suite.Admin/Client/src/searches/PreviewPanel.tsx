import { useEffect, useMemo, useRef, useState } from "react";
import { useGlobalization, usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  Checkbox,
  Headline,
  HeadlineSize,
  Input,
  MenuItem,
  NotificationBarAlert,
  Select,
  SidePanel,
  SidePanelSize,
  Spacing,
  Spinner,
  Stack,
} from "@kentico/xperience-admin-components";
import { latestRequest } from "../query-tester/state";
import { ALL_LANGUAGES, languageFromValue, languageHint, languageValue, type Language, type LanguageChoice } from "../reports/report";
import { keepEnterInside } from "../rules/shared";
import { debounce } from "../rules/state";
import { DateBoundInput } from "./DateBoundInput";
import { HitList, LOW_EMPHASIS, STACKING, TEXT, grid, type HitView } from "./shared";
import { rangeValue, resultCount, setPreviewValue, type SearchDraftArguments } from "./state";
import { formatCount, text } from "../text.ts";

interface PreviewOption {
  readonly value: string;
  readonly label: string;
  readonly count: number | null;
  readonly selected: boolean;
}

/** One filter or the sort control as the default widgets would offer it (SearchPreviewFilter). */
interface PreviewFilter {
  readonly name: string;
  readonly label: string;
  readonly kind: "values" | "range" | "yesNo" | "sort";
  readonly options: readonly PreviewOption[] | null;
  /** Whether a range takes dates. */
  readonly isDate: boolean;
}

interface PreviewResult {
  readonly error: string | null;
  readonly totalHits: number;
  readonly hits: readonly HitView[];
  readonly filters: readonly PreviewFilter[];
}

const QUERY_ID = "search-preview-query";

/** A range's two bounds, labeled in the admin's language. */
const bounds = () =>
  [
    { side: "min", label: text("lucenesuite.client.filters.from") },
    { side: "max", label: text("lucenesuite.client.filters.to") },
  ] as const;

// Module-level so the callback ref is stable: puts focus in the search box once, when the panel content mounts, so typing starts a search.
const focusQueryOnMount = (element: HTMLElement | null) => element?.querySelector<HTMLInputElement>(`#${QUERY_ID}`)?.focus();

type Values = Readonly<Record<string, readonly string[]>>;

interface PreviewPanelProps {
  readonly isVisible: boolean;
  /** The form's unsaved values, read when a search runs. */
  readonly draft: () => SearchDraftArguments;
  readonly maxQueryLength: number;
  /** The index's languages when it lists several; empty hides the language choice. */
  readonly languages: readonly LanguageChoice[];
  /** Every close path (X, Escape, Close) ends here; the opener returns focus. */
  readonly onClose: () => void;
}

/**
 * The Preview side panel: runs the form's unsaved values against the index through the page's Preview command, with a query box, the
 * filters with counts, the sort control and page 1 of the results. Saves nothing and records nothing (the server runs it untracked).
 */
export const PreviewPanel = ({ isVisible, draft, maxQueryLength, languages, onClose }: PreviewPanelProps) => {
  const { uiLocale: locale } = useGlobalization();
  const { executeCommand } = usePageCommandProvider();
  const executeRef = useRef(executeCommand);
  executeRef.current = executeCommand;
  const request = useMemo(() => latestRequest(), []);
  const [query, setQuery] = useState("");
  // The query the shown results are for.
  const [ran, setRan] = useState("");
  const [values, setValues] = useState<Values>({});
  // The ref lets run() read the latest language without a stale closure.
  const [language, setLanguage] = useState<Language>(ALL_LANGUAGES);
  const languageRef = useRef(language);
  // Range bounds as typed or picked, per filter.
  const [ranges, setRanges] = useState<Readonly<Record<string, { readonly min: string; readonly max: string }>>>({});
  const [loading, setLoading] = useState(false);
  const [result, setResult] = useState<PreviewResult>();
  const queryInput = useRef<HTMLInputElement>(null);

  const run = async (searched: string, next: Values) => {
    setLoading(true);
    // Set first, so a filter change while this search runs repeats its query, not the one before.
    setRan(searched);
    const { latest, value } = await request((abort) =>
      executeRef.current<PreviewResult, SearchDraftArguments & { query: string; values: Values; languageName?: string }>(
        "Preview",
        { ...draft(), query: searched, values: next, ...(languageRef.current.kind === "language" ? { languageName: languageRef.current.name } : {}) },
        undefined,
        abort,
      ),
    );
    if (latest) {
      setLoading(false);
      setResult(value ?? { error: text("lucenesuite.client.searches.preview.failed"), totalHits: 0, hits: [], filters: [] });
    }
  };

  useEffect(() => {
    if (isVisible) {
      setQuery("");
      setValues({});
      languageRef.current = ALL_LANGUAGES;
      setLanguage(ALL_LANGUAGES);
      setRanges({});
      setResult(undefined);
      void run("", {});
    }
    // Each opening starts a fresh preview of the form as it is now.
  }, [isVisible]);

  // npm Input has no maxLength prop; the server refuses longer queries too.
  useEffect(() => queryInput.current?.setAttribute("maxlength", String(maxQueryLength)), [isVisible, maxQueryLength]);

  const change = (name: string, next: readonly string[]) => {
    const updated = setPreviewValue(values, name, next);
    setValues(updated);
    void run(ran, updated);
  };

  /** Searches the chosen language with the query and filters on screen; the filters' values can change with it. */
  const changeLanguage = (value: string | undefined) => {
    if (value) {
      languageRef.current = languageFromValue(value);
      setLanguage(languageRef.current);
      void run(ran, values);
    }
  };

  // A picker reports every edit of the day, month or year, so a date searches once the edits pause, with the query and filters of that moment.
  const rerun = useRef(() => {});
  rerun.current = () => void run(ran, values);
  const rerunLater = useMemo(() => debounce(() => rerun.current(), 400), []);

  const filter = (item: PreviewFilter) => {
    const options = item.options ?? [];
    const selected = values[item.name] ?? [];
    switch (item.kind) {
      case "sort":
        return (
          <Select label={item.label} value={selected[0] ?? ""} onChange={(next) => change(item.name, next ? [next] : [])}>
            {options.map((option) => (
              <MenuItem key={option.value} primaryLabel={option.label} value={option.value} selected={option.value === (selected[0] ?? "")} />
            ))}
          </Select>
        );
      case "range": {
        const typed = ranges[item.name] ?? { min: "", max: "" };
        const setBounds = (next: typeof typed) => setRanges({ ...ranges, [item.name]: next });
        const apply = () => {
          const value = rangeValue(typed.min, typed.max);
          if ((value ?? undefined) !== selected[0]) {
            change(item.name, value === null ? [] : [value]);
          }
        };
        const pick = (next: typeof typed) => {
          const value = rangeValue(next.min, next.max);
          setBounds(next);
          setValues(setPreviewValue(values, item.name, value === null ? [] : [value]));
          rerunLater();
        };
        return (
          <div role="group" aria-label={item.label}>
            <Stack spacing={Spacing.S}>
              <span style={TEXT}>{item.label}</span>
              <div style={grid(STACKING)}>
                {bounds().map(({ side, label }) =>
                  item.isDate ? (
                    <DateBoundInput key={side} id={`search-preview-${item.name}-${side}`} label={label} value={typed[side]} onChange={(value) => pick({ ...typed, [side]: value })} />
                  ) : (
                    <Input key={side} label={label} value={typed[side]} onChange={(event) => setBounds({ ...typed, [side]: event.target.value })} onBlur={apply} />
                  ),
                )}
              </div>
            </Stack>
          </div>
        );
      }
      default:
        return (
          <div role="group" aria-label={item.label}>
            <Stack spacing={Spacing.S}>
              <span style={TEXT}>{item.label}</span>
              {options.length === 0 && <span style={LOW_EMPHASIS}>{text("lucenesuite.client.searches.preview.novalues")}</span>}
              {options.map((option) => (
                <Checkbox
                  key={option.value}
                  label={
                    option.count === null
                      ? option.label
                      : text("lucenesuite.client.common.labelcount", { label: option.label, number: formatCount(option.count, locale) })
                  }
                  checked={selected.includes(option.value)}
                  onChange={(_, checked) =>
                    change(item.name, checked ? [...selected.filter((v) => v !== option.value), option.value] : selected.filter((v) => v !== option.value))
                  }
                />
              ))}
            </Stack>
          </div>
        );
    }
  };

  return (
    <SidePanel
      headline={
        <span role="heading" aria-level={2}>
          {text("lucenesuite.client.searches.preview")}
        </span>
      }
      size={SidePanelSize.Stackable}
      isVisible={isVisible}
      tooltips={{ close: text("lucenesuite.client.common.close") }}
      onClose={onClose}
      footer={
        <div style={{ display: "flex", justifyContent: "flex-end", width: "100%" }}>
          <Button label={text("lucenesuite.client.common.close")} color={ButtonColor.Secondary} onClick={onClose} />
        </div>
      }
    >
      {isVisible && (
        <div ref={focusQueryOnMount} onKeyDown={keepEnterInside((input) => input.id === QUERY_ID && void run(query, values))}>
          <Stack spacing={Spacing.XL}>
            <span style={LOW_EMPHASIS}>{text("lucenesuite.client.searches.preview.intro")}</span>
            {/* Not a <form>: a nested form's submit bubbles to the native edit form and saves the search. Enter runs the search instead. */}
            <div role="search">
              <Stack spacing={Spacing.S}>
                <Input
                  id={QUERY_ID}
                  label={text("lucenesuite.client.searches.preview.query")}
                  explanationText={text("lucenesuite.client.searches.preview.query.explanation")}
                  value={query}
                  inputRef={queryInput}
                  onChange={(event) => setQuery(event.target.value)}
                />
                {languages.length > 1 && (
                  <Select label={text("lucenesuite.client.common.language")} explanationText={languageHint()} value={languageValue(language)} onChange={changeLanguage}>
                    <MenuItem primaryLabel={text("lucenesuite.client.common.language.all")} value={languageValue(ALL_LANGUAGES)} selected={language.kind === "all"} />
                    {languages.map((choice) => (
                      <MenuItem
                        key={choice.name}
                        primaryLabel={choice.displayName}
                        value={languageValue({ kind: "language", name: choice.name })}
                        selected={language.kind === "language" && language.name === choice.name}
                      />
                    ))}
                  </Select>
                )}
                <div>
                  <Button
                    label={text("lucenesuite.client.items.picker.searchbutton")}
                    icon="xp-magnifier"
                    color={ButtonColor.Secondary}
                    disabled={loading}
                    onClick={() => void run(query, values)}
                  />
                </div>
              </Stack>
            </div>
            {result?.error && <NotificationBarAlert>{result.error}</NotificationBarAlert>}
            {result && !result.error && result.filters.length > 0 && (
              <div role="group" aria-labelledby="search-preview-filters">
                <Stack spacing={Spacing.L}>
                  <div role="heading" aria-level={3} id="search-preview-filters" style={TEXT}>
                    <Headline size={HeadlineSize.S}>{text("lucenesuite.client.searches.preview.filters")}</Headline>
                  </div>
                  {result.filters.map((item) => (
                    <div key={item.name}>{filter(item)}</div>
                  ))}
                </Stack>
              </div>
            )}
            <div aria-live="polite">
              {loading ? (
                <Spinner />
              ) : result && !result.error ? (
                result.hits.length === 0 ? (
                  <span role="status" style={LOW_EMPHASIS}>
                    {ran ? text("lucenesuite.client.searches.preview.none.query", { query: ran }) : text("lucenesuite.client.searches.preview.none")}
                  </span>
                ) : (
                  <Stack spacing={Spacing.M}>
                    <span role="status" style={LOW_EMPHASIS}>
                      {resultCount(result.totalHits, result.hits.length, locale)}
                    </span>
                    <HitList hits={result.hits} label={text("lucenesuite.client.items.picker.results")} />
                  </Stack>
                )
              ) : null}
            </div>
          </Stack>
        </div>
      )}
    </SidePanel>
  );
};
