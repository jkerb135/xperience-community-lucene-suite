import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import { usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  BorderRadius,
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Checkbox,
  Headline,
  HeadlineSize,
  Icon,
  Inline,
  Input,
  Link,
  NotificationBarWarning,
  Paper,
  PaperElevation,
  SidePanel,
  SidePanelSize,
  Spacing,
  Spinner,
  Stack,
  Switch,
  SwitchSize,
  Table,
  Tag,
  TextWithLabel,
  type TableRow,
} from "@kentico/xperience-admin-components";
import {
  adminHref,
  didYouMeanLine,
  firedRuleRows,
  humanizeFieldName,
  latestRequest,
  mergeSelectedIntoFacets,
  pinningRuleName,
  position,
  scoreRatio,
  toggleSelection,
  visibleValues,
  type FacetSelection,
  type FiredRule,
} from "./state";
import { defaultSides, searchArguments, type Hit, type SearchResult, type SearchSteps } from "./compare";
import { CompareView } from "./CompareView";
import type { ContactGroupsState, ContextChoices } from "./ContextsPanel";
import { ViewToggle, type View } from "./ViewToggle";
import { VisitorRow } from "./VisitorRow";
import { DeveloperFiltersPanel } from "./DeveloperFiltersPanel";
import {
  hasDeveloperFilters,
  noDeveloperFilters,
  searchAfterFilterChange,
  sortLabel,
  statusText,
  tagLabel,
  withoutRow,
  withoutSort,
  type DeveloperFilters,
} from "./filters";
import { visuallyHidden } from "../reports/dashboard";
import { CorrectionTags, DidYouMeanLine, RuleChips, StopwordTags, SynonymTags, TitleCell, cell, column, componentCell } from "./ResultParts";
import { clear, peek } from "../reports/handoff";
import { DataBar, RangeFooter, Stale } from "../reports/patterns";
import { openerOrFallback, returnFocus } from "./focus";
import { pageStyle } from "../layout";

interface QueryTesterProps {
  readonly isFaceted: boolean;
  readonly pageSize: number;
  readonly maxResultWindow: number;
  readonly keyFields: string[];
  readonly maxContexts: number;
  readonly maxContextLength: number;
  /** False when the host replaced the query factory, so draft field weights cannot be compared. */
  readonly draftSupported: boolean;
  /** Admin path of the index's Index settings page. */
  readonly indexSettingsPath: string | null;
  /** Whether typo tolerance is on for the index as saved when the page loaded; the switch starts there. */
  readonly typoToleranceEnabled: boolean;
  /** The index's indexed field names for the Developer filters panel; empty when they could not be read. */
  readonly indexFields: string[];
  /** False when the index files could not be read, so the panel takes typed field names. */
  readonly fieldsReadable: boolean;
  /** Most developer filter rows per search (server limit). */
  readonly maxFilters: number;
}

interface OpenDetail {
  readonly hit: Hit;
  readonly firedRules: readonly FiredRule[];
  /** Where focus goes when the panel closes; null returns it to the table. */
  readonly returnTo: HTMLElement | null;
}

interface SearchArgs {
  readonly query: string;
  readonly page: number;
  readonly facets: FacetSelection;
  readonly size: number;
}

const collapsedFacetValues = 5;
const STEP_SWITCHES: readonly { readonly step: keyof SearchSteps; readonly label: string }[] = [
  { step: "applyRules", label: "Apply rules" },
  { step: "applySynonyms", label: "Apply synonyms" },
  { step: "applyStopwords", label: "Apply stopwords" },
  { step: "applyTypoTolerance", label: "Apply typo tolerance" },
];
const PAGE_SIZES = [10, 25, 50];

const GuidText = ({ guid }: { guid: string | null }) => (
  <span
    style={{
      display: "block",
      overflow: "hidden",
      textOverflow: "ellipsis",
      whiteSpace: "nowrap",
      fontFamily: "monospace",
      fontSize: "12px",
      color: "var(--color-text-low-emphasis)",
    }}
  >
    {guid ?? "(none)"}
  </span>
);

const fieldText = (hit: Hit, field: string) => (hit.fields[field] ?? []).join(", ");

// Module-level so the callback ref is stable: it focuses a panel's content once, when it mounts.
const focusOnMount = (element: HTMLElement | null) => element?.focus();

export const QueryTesterTemplate = ({
  isFaceted,
  pageSize: defaultPageSize,
  maxResultWindow,
  keyFields,
  maxContexts,
  maxContextLength,
  draftSupported,
  indexSettingsPath,
  typoToleranceEnabled,
  indexFields,
  fieldsReadable,
  maxFilters,
}: QueryTesterProps) => {
  const { executeCommand } = usePageCommandProvider();
  const [request] = useState(latestRequest);
  // A query handed over by a Search reports row action is searched on arrival (untracked like every tester search).
  const [handedQuery] = useState(() => peek("queryTester", window.location.pathname));
  // Unsaved field weights handed over by Index settings open Compare mode; they live in this page's state only.
  const [handedDraft] = useState(() => peek("queryTesterDraft", window.location.pathname));
  const [query, setQuery] = useState(handedQuery ?? "");
  const [submittedQuery, setSubmittedQuery] = useState(handedQuery ?? "");
  // Page and size describe the rows on screen: both are committed only with a successful result.
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(defaultPageSize);
  const lastSearch = useRef<SearchArgs>(undefined);
  const [selection, setSelection] = useState<FacetSelection>({});
  const [result, setResult] = useState<SearchResult>();
  const [failed, setFailed] = useState(false);
  const [failures, setFailures] = useState(0);
  const [inProgress, setInProgress] = useState(false);
  const [expandedFacets, setExpandedFacets] = useState<Record<string, boolean>>({});
  const [detail, setDetail] = useState<OpenDetail>();
  const [view, setView] = useState<View>(handedDraft !== null ? "compare" : "results");
  const compare = view === "compare";
  const [groups, setGroups] = useState<ContactGroupsState | null>();
  const [draft, setDraft] = useState<FacetSelection>();
  // The refs let search() read the latest switches and contexts without a stale closure.
  const [steps, setSteps] = useState<SearchSteps>({ applyRules: true, applySynonyms: true, applyStopwords: true, applyTypoTolerance: typoToleranceEnabled });
  const stepsRef = useRef(steps);
  // Contexts of the visitor both views search as; a Compare column can set its own.
  const [contexts, setContexts] = useState<readonly string[]>([]);
  const contextsRef = useRef(contexts);
  // Compare's column settings live here, so they survive a switch to Results and back.
  // A handed-over draft starts on for Tuned, unless the host's query factory would ignore it.
  const [sides, setSides] = useState(() => defaultSides(handedDraft !== null, draftSupported, typoToleranceEnabled));
  // Developer filters and sort apply to every search of both views; the ref lets search() read the latest without a stale closure.
  const [developer, setDeveloper] = useState<DeveloperFilters>(noDeveloperFilters);
  const developerRef = useRef<DeveloperFilters>(noDeveloperFilters);
  const [developerDraft, setDeveloperDraft] = useState<DeveloperFilters>();
  const developerButton = useRef<HTMLButtonElement>(null);
  const developerOpener = useRef<HTMLElement | null>(null);
  const tableArea = useRef<HTMLDivElement>(null);
  const filterButton = useRef<HTMLButtonElement>(null);
  const queryInput = useRef<HTMLInputElement>(null);
  // The Filter button or the chip that opened the panel.
  const filterOpener = useRef<HTMLElement | null>(null);

  const search = useCallback(
    async (searchQuery: string, searchPage: number, facets: FacetSelection, size: number) => {
      lastSearch.current = { query: searchQuery, page: searchPage, facets, size };
      setInProgress(true);
      const { latest, value } = await request((abort) =>
        executeCommand<
          SearchResult,
          object
        >(
          "Search",
          searchArguments({ query: searchQuery, page: searchPage, pageSize: size, facets }, stepsRef.current, contextsRef.current, developerRef.current),
          undefined,
          abort,
        ),
      );
      if (!latest) {
        return;
      }
      setInProgress(false);
      setFailed(value === undefined);
      if (value === undefined) {
        setFailures((count) => count + 1);
      }
      if (value !== undefined) {
        setResult(value);
        setPage(searchPage);
        setPageSize(size);
        setDetail(undefined);
      }
    },
    [executeCommand, request],
  );

  // The draft is read once in render (peek); clearing it here keeps that render side-effect free.
  useEffect(() => {
    clear("queryTesterDraft", window.location.pathname);
  }, []);

  useEffect(() => {
    clear("queryTester", window.location.pathname);
    void search(handedQuery ?? "", 1, {}, defaultPageSize);
  }, [search, handedQuery, defaultPageSize]);

  const submit = (event: FormEvent) => {
    event.preventDefault();
    setSubmittedQuery(query);
    void search(query, 1, selection, pageSize);
  };

  /** Puts a "Did you mean" suggestion in the query box and searches it, as if it had been typed and submitted; focus moves to the query box because the clicked suggestion disappears. */
  const runSuggestion = (text: string) => {
    queryInput.current?.focus();
    setQuery(text);
    setSubmittedQuery(text);
    void search(text, 1, selection, pageSize);
  };

  const applySelection = (next: FacetSelection) => {
    setSelection(next);
    void search(submittedQuery, 1, next, pageSize);
  };

  /** Applies new developer filters and searches again from page 1, since the result set changed. */
  const applyDeveloper = (next: DeveloperFilters) => {
    developerRef.current = next;
    setDeveloper(next);
    const again = searchAfterFilterChange({ query: submittedQuery, page, facets: selection, size: pageSize });
    void search(again.query, again.page, again.facets, again.size);
  };

  /** Clears facet values, developer filters and the sort together, and searches page 1. */
  const clearAllFilters = () => {
    developerRef.current = noDeveloperFilters;
    setDeveloper(noDeveloperFilters);
    applySelection({});
  };

  const openDeveloperFilters = () => {
    developerOpener.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    setDeveloperDraft(developer);
  };

  const closeDeveloperFilters = (apply: boolean) => {
    if (apply && developerDraft) {
      applyDeveloper(developerDraft);
    }
    setDeveloperDraft(undefined);
    returnFocus(() => openerOrFallback(developerOpener.current, developerButton.current));
  };

  /** Turns one search step on or off and re-runs the current search with it; nothing is saved. */
  const toggleStep = (step: keyof SearchSteps, value: boolean) => {
    stepsRef.current = { ...stepsRef.current, [step]: value };
    setSteps(stepsRef.current);
    void search(submittedQuery, page, selection, pageSize);
  };

  /** Sets the visitor both views search as and searches again from page 1, since other rules can apply. */
  const changeContexts = (next: readonly string[]) => {
    contextsRef.current = next;
    setContexts(next);
    void search(submittedQuery, 1, selection, pageSize);
  };

  /** Loads the site's contact groups for the contexts panels; a failure leaves null, which the panel reports. */
  const loadGroups = () => {
    void (async () => {
      setGroups(undefined);
      try {
        setGroups((await executeCommand<ContactGroupsState, void>("ContactGroups")) ?? null);
      } catch {
        setGroups(null);
      }
    })();
  };

  // Re-runs the last request as sent (query, page, size, filters) with the current switches.
  const retry = () => {
    const last = lastSearch.current;
    if (last) {
      void search(last.query, last.page, last.facets, last.size);
    }
  };

  const closeDetail = () => {
    const returnTo = detail?.returnTo;
    setDetail(undefined);
    // The npm Table's row button is display: contents and cannot take focus, so table rows return focus to the table itself.
    returnFocus(() => returnTo ?? tableArea.current);
  };

  const closeFilters = (commit: boolean) => {
    if (commit && draft) {
      applySelection(draft);
    }
    setDraft(undefined);
    returnFocus(() => openerOrFallback(filterOpener.current, filterButton.current));
  };

  const openFilters = () => {
    filterOpener.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    setDraft(selection);
  };

  const hits = result?.hits ?? [];
  const firstField = keyFields[0];
  const firedRules = result?.firedRules ?? [];
  const { columns, rows } = useMemo(() => {
    const pageHits = result?.hits ?? [];
    const rules = result?.firedRules ?? [];
    // A key field no hit on this page has a value for (e.g. Body without a summary field) gets no empty column.
    const otherFields = keyFields.slice(1).filter((f) => pageHits.length === 0 || pageHits.some((hit) => fieldText(hit, f) !== ""));
    const top = Math.max(0, ...pageHits.map((hit) => hit.score));
    return {
      columns: [
        column("position", "#", 5, 5),
        ...(firstField ? [column("title", "Title")] : []),
        ...otherFields.map((f) => column(f, humanizeFieldName(f), 16)),
        column("score", "Score", 22, 20),
        column("itemGuid", "Item GUID", 18),
      ],
      rows: pageHits.map((hit, i): TableRow => {
        const at = position(page, pageSize, i);
        const pinnedBy = pinningRuleName(hit, rules);
        return {
          identifier: i,
          disabled: false,
          cells: [
            cell(String(at), "position"),
            ...(firstField
              ? [componentCell("title", () => <TitleCell title={fieldText(hit, firstField)} pinnedAt={pinnedBy === null ? null : at} pinnedBy={pinnedBy} />)]
              : []),
            ...otherFields.map((f) => cell(fieldText(hit, f), f)),
            componentCell("score", () => <DataBar value={hit.score.toFixed(4)} ratio={scoreRatio(hit.score, top)} tone="info" />),
            componentCell("itemGuid", () => <GuidText guid={hit.itemGuid} />),
          ],
        };
      }),
    };
  }, [result, page, pageSize, keyFields, firstField]);
  const sizes = [...new Set([defaultPageSize, ...PAGE_SIZES])].sort((a, b) => a - b);
  const detailHit = detail?.hit;
  const facets = isFaceted ? mergeSelectedIntoFacets(result?.facets ?? [], selection) : [];
  const applied = Object.entries(selection).flatMap(([dimension, labels]) => labels.map((label) => ({ dimension, label })));
  const anyFilters = applied.length > 0 || hasDeveloperFilters(developer);
  const contextChoices: ContextChoices = { groups, onLoadGroups: loadGroups, maxContexts, maxContextLength };
  const noHits = result !== undefined && !result.error && result.totalHits === 0 && !inProgress && !failed;

  return (
    <div style={pageStyle}>
      <Stack spacing={Spacing.XL}>
        <div role="heading" aria-level={1}>
          <Headline size={HeadlineSize.M}>Query tester</Headline>
        </div>
        {failed && (
          <Callout
            type={CalloutType.FriendlyWarning}
            placement={CalloutPlacementType.OnDesk}
            headline="Search failed"
            actionButton={<Button label="Try again" color={ButtonColor.Secondary} disabled={inProgress} onClick={retry} />}
          >
            The previous results are still shown. Try again.
          </Callout>
        )}
        {result?.error && (
          <Callout type={CalloutType.FriendlyWarning} placement={CalloutPlacementType.OnDesk} headline="Search rejected">
            {result.error}
          </Callout>
        )}
        {!compare && result?.rulesFailed && (
          <NotificationBarWarning>Rules could not be applied — these results are unruled.</NotificationBarWarning>
        )}
        {!compare && result?.synonymsFailed && (
          <NotificationBarWarning>Synonyms could not be applied — the original text was searched.</NotificationBarWarning>
        )}
        {!compare && result?.stopwordsFailed && (
          <NotificationBarWarning>Stopwords could not be applied — the full text was searched.</NotificationBarWarning>
        )}
        {!compare && result?.typoToleranceFailed && (
          <NotificationBarWarning>Typo tolerance could not be applied. The search ran without corrections.</NotificationBarWarning>
        )}
        <div style={{ display: "flex", alignItems: "flex-start", gap: Spacing.M }}>
          <form onSubmit={submit} role="search" style={{ flex: 1, minWidth: 0 }}>
            <Input
              aria-label="Query"
              inputRef={queryInput}
              placeholder="Search — leave empty to list all documents"
              actionElement={<Icon name="xp-magnifier" />}
              value={query}
              onChange={(e) => setQuery(e.target.value)}
            />
          </form>
          {isFaceted && (
            <Button
              label="Filter"
              icon="xp-filter-1"
              color={ButtonColor.Secondary}
              badge={applied.length > 0}
              buttonRef={filterButton}
              onClick={openFilters}
            />
          )}
          <Button
            label="Developer filters"
            icon="xp-braces"
            color={ButtonColor.Secondary}
            badge={hasDeveloperFilters(developer)}
            buttonRef={developerButton}
            onClick={openDeveloperFilters}
          />
        </div>
        <VisitorRow id="visitor" caption="Visitor" subject="the visitor" contexts={contexts} choices={contextChoices} onChange={changeContexts} />
        {anyFilters && (
          <Inline spacingX={Spacing.S} spacingY={Spacing.S}>
            <div style={{ display: "flex", alignItems: "center", height: "100%", color: "var(--color-text-low-emphasis)", whiteSpace: "nowrap" }}>
              Applied filters:
            </div>
            <Button
              label="Clear all"
              icon="xp-times-circle"
              size={ButtonSize.S}
              color={ButtonColor.Tertiary}
              disabled={inProgress}
              onClick={clearAllFilters}
            />
            {applied.map(({ dimension, label }) => (
              <Tag
                key={`${dimension}\u0000${label}`}
                label={`${humanizeFieldName(dimension)}: ${label}`}
                disabled={inProgress}
                onClick={openFilters}
                onRemoveClick={() => applySelection(toggleSelection(selection, dimension, label, false))}
              />
            ))}
            {developer.rows.map((row) => (
              <Tag
                key={`developer-${row.key}`}
                label={tagLabel(row)}
                tooltipText={row.access ? "Visitor access: also applies to pinned items" : undefined}
                disabled={inProgress}
                onClick={openDeveloperFilters}
                onRemoveClick={() => applyDeveloper(withoutRow(developer, row.key))}
              />
            ))}
            {developer.sort.field.trim() !== "" && (
              <Tag
                label={sortLabel(developer.sort)}
                disabled={inProgress}
                onClick={openDeveloperFilters}
                onRemoveClick={() => applyDeveloper(withoutSort(developer))}
              />
            )}
          </Inline>
        )}
        <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: `${Spacing.S} ${Spacing.XL}` }}>
          <ViewToggle view={view} onChange={setView} />
          {!compare && (
            <div role="group" aria-labelledby="search-steps" style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: `${Spacing.S} ${Spacing.L}` }}>
              <span id="search-steps" style={{ color: "var(--color-text-default-on-light)" }}>
                Search steps
              </span>
              {STEP_SWITCHES.map(({ step, label }) => (
                <Switch key={step} label={label} size={SwitchSize.M} value={steps[step]} onChange={(value) => toggleStep(step, value)} />
              ))}
            </div>
          )}
          {!compare && inProgress && hits.length > 0 && <Spinner />}
        </div>
        {compare ? (
          <CompareView
            query={submittedQuery}
            selection={selection}
            developer={developer}
            titleField={firstField}
            contextChoices={contextChoices}
            onOpenHit={(hit, rules, returnTo) => setDetail({ hit, firedRules: rules, returnTo })}
            onRunSuggestion={runSuggestion}
            draft={handedDraft}
            draftSupported={draftSupported}
            indexSettingsPath={indexSettingsPath}
            sides={sides}
            onSidesChange={setSides}
            sharedContexts={contexts}
          />
        ) : (
          <Stale.Provider value={failed}>
            {/* Old rows stay visible while a search runs, so the region says it is updating. */}
            <div aria-busy={inProgress}>
              <div role="status" style={visuallyHidden}>
                {result && !result.error && !inProgress ? statusText(result.totalHits, developer) : ""}
              </div>
              <Stack spacing={Spacing.XL}>
                {result && !result.error && (
                  <Paper elevation={PaperElevation.S} borderRadius={BorderRadius.RadiusM}>
                    <div style={{ display: "flex", flexDirection: "column", gap: Spacing.L, padding: `${Spacing.L} ${Spacing.XL}` }}>
                      <div style={{ display: "flex", flexWrap: "wrap", gap: Spacing.XXXL }}>
                        <TextWithLabel label="Total hits" value={result.totalHits.toLocaleString()} />
                        <TextWithLabel label="Elapsed" value={`${result.elapsedMilliseconds.toFixed(1)} ms`} />
                      </div>
                      <DidYouMeanLine line={didYouMeanLine(result)} onRun={runSuggestion} />
                      {steps.applyRules && !result.rulesFailed && (
                        <section aria-labelledby="fired-rules-heading">
                          <Stack spacing={Spacing.S}>
                            <div role="heading" aria-level={2} id="fired-rules-heading">
                              <Headline size={HeadlineSize.S}>{`Fired rules (${firedRules.length})`}</Headline>
                            </div>
                            {firedRules.length === 0 ? (
                              <span style={{ color: "var(--color-text-low-emphasis)" }}>No rules fired for this search.</span>
                            ) : (
                              <>
                                <RuleChips rules={firedRules} />
                                {firedRuleRows(firedRules, window.location.pathname)
                                  .filter((rule) => rule.userData)
                                  .map((rule) => (
                                    <pre
                                      key={rule.ruleId}
                                      aria-label={`Custom data of ${rule.label}`}
                                      style={{
                                        margin: 0,
                                        padding: Spacing.S,
                                        overflowX: "auto",
                                        fontFamily: "monospace",
                                        color: "var(--color-text-high-emphasis)",
                                        background: "var(--color-background-shelf-solid)",
                                        border: `${Spacing.Micro} solid var(--color-border-default)`,
                                      }}
                                    >
                                      {rule.userData}
                                    </pre>
                                  ))}
                              </>
                            )}
                          </Stack>
                        </section>
                      )}
                      {steps.applySynonyms && !result.synonymsFailed && submittedQuery.trim() !== "" && (
                        <section aria-labelledby="applied-synonyms-heading">
                          <Stack spacing={Spacing.S}>
                            <div role="heading" aria-level={2} id="applied-synonyms-heading">
                              <Headline size={HeadlineSize.S}>{`Synonyms applied (${result.appliedSynonyms.length})`}</Headline>
                            </div>
                            {result.appliedSynonyms.length === 0 ? (
                              <span style={{ color: "var(--color-text-low-emphasis)" }}>No synonyms applied to this search.</span>
                            ) : (
                              <SynonymTags synonyms={result.appliedSynonyms} />
                            )}
                          </Stack>
                        </section>
                      )}
                      {steps.applyStopwords && !result.stopwordsFailed && submittedQuery.trim() !== "" && (
                        <section aria-labelledby="removed-stopwords-heading">
                          <Stack spacing={Spacing.S}>
                            <div role="heading" aria-level={2} id="removed-stopwords-heading">
                              <Headline size={HeadlineSize.S}>{`Stopwords removed (${result.removedStopwords.length})`}</Headline>
                            </div>
                            {result.removedStopwords.length === 0 ? (
                              <span style={{ color: "var(--color-text-low-emphasis)" }}>No stopwords removed from this search.</span>
                            ) : (
                              <StopwordTags words={result.removedStopwords} />
                            )}
                          </Stack>
                        </section>
                      )}
                      {result.typoTolerancePreview && (
                        <span style={{ color: "var(--color-text-low-emphasis)" }}>
                          Previewing typo tolerance. It is off for this index; turn it on in{" "}
                          {indexSettingsPath ? <Link href={adminHref(indexSettingsPath, window.location.pathname)} text="Index settings" /> : "Index settings"}.
                        </span>
                      )}
                      {steps.applyTypoTolerance && !result.typoToleranceFailed && submittedQuery.trim() !== "" && (
                        <section aria-labelledby="corrections-heading">
                          <Stack spacing={Spacing.S}>
                            <div role="heading" aria-level={2} id="corrections-heading">
                              <Headline size={HeadlineSize.S}>{`Corrections (${result.appliedCorrections.length})`}</Headline>
                            </div>
                            {result.appliedCorrections.length === 0 ? (
                              <span style={{ color: "var(--color-text-low-emphasis)" }}>No words corrected in this search.</span>
                            ) : (
                              <CorrectionTags corrections={result.appliedCorrections} />
                            )}
                          </Stack>
                        </section>
                      )}
                    </div>
                  </Paper>
                )}
                {noHits ? (
                  <Callout
                    type={CalloutType.QuickTip}
                    placement={CalloutPlacementType.OnDesk}
                    headline="No documents match"
                    actionButton={
                      anyFilters ? (
                        <Button label="Clear filters" color={ButtonColor.Secondary} onClick={clearAllFilters} />
                      ) : undefined
                    }
                  >
                    {applied.length > 0 ? "Try removing a filter or changing the query." : "Try a different query."}
                  </Callout>
                ) : inProgress && hits.length === 0 ? (
                  <Spinner />
                ) : (
                  <div ref={tableArea} tabIndex={-1} style={{ outline: "none", minWidth: 0, overflowX: "auto" }}>
                    <Table
                      columns={columns}
                      rows={rows}
                      onRowClick={(id) => setDetail({ hit: hits[id as number], firedRules, returnTo: null })}
                    />
                  </div>
                )}
                {result && !result.error && result.totalHits > 0 && !noHits && (
                  <RangeFooter
                    page={page}
                    pageSize={pageSize}
                    resetKey={failures}
                    total={result.totalHits}
                    noun={result.totalHits === 1 ? "document" : "documents"}
                    sizes={sizes}
                    sizeLabel="Rows per page"
                    pageLimit={Math.floor(maxResultWindow / pageSize)}
                    onPageSize={(size) => void search(submittedQuery, 1, selection, size)}
                    onPage={(p) => void search(submittedQuery, p, selection, pageSize)}
                  />
                )}
              </Stack>
            </div>
          </Stale.Provider>
        )}
        <DeveloperFiltersPanel
          draft={developerDraft}
          fields={indexFields}
          fieldsReadable={fieldsReadable}
          maxFilters={maxFilters}
          onChange={setDeveloperDraft}
          onClose={closeDeveloperFilters}
        />
        <SidePanel
          headline="Filters"
          size={SidePanelSize.Stackable}
          isVisible={draft !== undefined}
          tooltips={{ close: "Close" }}
          onClose={() => closeFilters(false)}
          footer={
            <div style={{ display: "flex", justifyContent: "space-between", width: "100%" }}>
              <Button label="Clear all" icon="xp-times-circle" destructive color={ButtonColor.Secondary} onClick={() => setDraft({})} />
              <Inline spacingX={Spacing.S}>
                <Button label="Cancel" color={ButtonColor.Secondary} onClick={() => closeFilters(false)} />
                <Button label="Apply" color={ButtonColor.Primary} onClick={() => closeFilters(true)} />
              </Inline>
            </div>
          }
        >
          {draft && (
            <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
              <Stack spacing={Spacing.XL}>
                {facets.map((facet) => {
                  const selected = draft[facet.dimension] ?? [];
                  const expanded = expandedFacets[facet.dimension] ?? false;
                  const shown = visibleValues(facet.values, selected, expanded, collapsedFacetValues);
                  const heading = humanizeFieldName(facet.dimension);
                  return (
                    <div key={facet.dimension} role="group" aria-label={heading}>
                      <Stack spacing={Spacing.S}>
                        <div role="heading" aria-level={2}>
                          <Headline size={HeadlineSize.S}>{heading}</Headline>
                        </div>
                        {shown.map((value) => (
                          <Checkbox
                            key={value.label}
                            label={`${value.label} (${value.count.toLocaleString()})`}
                            checked={selected.includes(value.label)}
                            onChange={(_, checked) => setDraft(toggleSelection(draft, facet.dimension, value.label, checked))}
                          />
                        ))}
                        {facet.values.length > collapsedFacetValues && (
                          <div>
                            <Button
                              label={expanded ? "Show less" : "Show more"}
                              size={ButtonSize.S}
                              color={ButtonColor.Tertiary}
                              aria-expanded={expanded}
                              onClick={() => setExpandedFacets({ ...expandedFacets, [facet.dimension]: !expanded })}
                            />
                          </div>
                        )}
                      </Stack>
                    </div>
                  );
                })}
              </Stack>
            </div>
          )}
        </SidePanel>
        <SidePanel
          headline={(detailHit && firstField && fieldText(detailHit, firstField)) || detailHit?.itemGuid || "Document"}
          size={SidePanelSize.Stackable}
          isVisible={detailHit !== undefined}
          tooltips={{ close: "Close" }}
          onClose={closeDetail}
        >
          {detailHit && (
            <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
              <Stack spacing={Spacing.M}>
                <TextWithLabel label="Item GUID" value={detailHit.itemGuid ?? "(none)"} />
                {pinningRuleName(detailHit, detail.firedRules) !== null && (
                  <TextWithLabel label="Pinned by" value={pinningRuleName(detailHit, detail.firedRules) ?? ""} />
                )}
                <TextWithLabel label="Score" value={detailHit.score.toFixed(4)} />
                {Object.keys(detailHit.fields).map((field) => (
                  <TextWithLabel key={field} label={field} value={fieldText(detailHit, field)} />
                ))}
              </Stack>
            </div>
          )}
        </SidePanel>
      </Stack>
    </div>
  );
};
