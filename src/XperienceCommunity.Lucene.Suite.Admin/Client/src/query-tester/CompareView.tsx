import { useCallback, useEffect, useMemo, useRef, useState, type RefObject } from "react";
import { usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Card,
  Cols,
  Column,
  Headline,
  HeadlineSize,
  Icon,
  Inline,
  NotificationBarAlert,
  NotificationBarWarning,
  Row,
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
import type { DeveloperFilters } from "./filters";
import { ContextPicker, type ContactGroupsState } from "./ContextPicker";
import { columnArguments, markerLabel, missingFrom, rankChanges, type Hit, type RankChange, type SearchResult, type SideSettings, type Sides } from "./compare";
import { didYouMeanLine, latestRequest, pinningRuleName, scoreRatio, type FacetSelection, type FiredRule } from "./state";
import { CorrectionTags, DidYouMeanLine, RuleChips, StopwordTags, SynonymTags, TitleCell, cell, column as tableColumn, componentCell } from "./ResultParts";
import { DataBar } from "../reports/patterns";
import { openTarget } from "../reports/QueryTable";
import { visuallyHidden } from "../reports/dashboard";

const ComparePageSize = 20;

const BASELINE_COLUMNS = [tableColumn("position", "#", 5, 5), tableColumn("title", "Title"), tableColumn("score", "Score", 22, 20)];
const TUNED_COLUMNS = [tableColumn("position", "#", 5, 5), tableColumn("title", "Title"), tableColumn("moved", "Moved", 10, 8)];

interface CompareViewProps {
  readonly query: string;
  readonly selection: FacetSelection;
  /** The shared developer filters and sort, sent by both columns. */
  readonly developer: DeveloperFilters;
  readonly titleField: string | undefined;
  readonly maxContexts: number;
  readonly maxContextLength: number;
  readonly onOpenHit: (hit: Hit, firedRules: readonly FiredRule[], returnTo: HTMLElement) => void;
  /** Runs a column's "Did you mean" suggestion as the shared query. */
  readonly onRunSuggestion: (text: string) => void;
  /** Unsaved field weights JSON handed over from Index settings, or null; kept in page state only. */
  readonly draft: string | null;
  /** False when the host replaced the query factory, so drafts cannot be compared. */
  readonly draftSupported: boolean;
  /** Admin path of the index's Index settings page, which the draft warning's button opens with the draft. */
  readonly indexSettingsPath: string | null;
  /** Both columns' settings, held by the page so they survive a switch to Results and back. */
  readonly sides: Sides;
  readonly onSidesChange: (change: (current: Sides) => Sides) => void;
  /** Contexts of the visitor both views share; a column without its own searches with them. */
  readonly sharedContexts: readonly string[];
}

/** Why the draft switch is disabled when the host registered its own query factory. */
export const DRAFT_UNSUPPORTED = "Draft field weights need the built-in query factory";

const titleOf = (hit: Hit, field: string | undefined) => (field && hit.fields[field]?.[0]) || hit.itemGuid || "(no title)";

const hitsOf = (result: SearchResult | undefined) => (result && !result.error ? result.hits : []);

/** How far Tuned moved the document: arrow + n, "—" or a "New" Tag; the arrow and dash are announced as hidden text. */
const Moved = ({ change }: { change: RankChange }) => {
  const { text, hidden } = markerLabel(change);
  if (change.kind === "new") {
    return <Tag label={text} tooltipText={hidden} />;
  }
  const moved = change.kind === "up" || change.kind === "down";
  return (
    <span
      style={{
        display: "inline-flex",
        alignItems: "center",
        gap: Spacing.XXS,
        fontWeight: moved ? 600 : 400,
        color: change.kind === "up" ? "var(--color-success-text)" : change.kind === "down" ? "var(--color-alert-text)" : "var(--color-text-low-emphasis)",
      }}
    >
      {moved && (
        <span aria-hidden="true" style={{ display: "inline-flex", fontSize: "12px" }}>
          <Icon name={change.kind === "up" ? "xp-arrow-up" : "xp-arrow-down"} />
        </span>
      )}
      <span aria-hidden="true">{text}</span>
      <span style={visuallyHidden}>{hidden}</span>
    </span>
  );
};

const titleCell = (hit: Hit, index: number, rules: readonly FiredRule[], titleField: string | undefined) => {
  const pinnedBy = pinningRuleName(hit, rules);
  return componentCell("title", () => <TitleCell title={titleOf(hit, titleField)} pinnedAt={pinnedBy === null ? null : index + 1} pinnedBy={pinnedBy} />);
};

/**
 * Runs one column's search whenever the shared query or its own settings change; stale answers are dropped.
 * @returns The latest result, the last result without an error (shown while a rejection is reported), and the loading and failure flags.
 */
const useColumnSearch = (
  query: string,
  selection: FacetSelection,
  settings: SideSettings,
  sharedContexts: readonly string[],
  draft: string | null,
  developer: DeveloperFilters,
) => {
  // Resolved here, so a change of the shared contexts does not search a column with its own again.
  const contexts = settings.contexts ?? sharedContexts;
  const { executeCommand } = usePageCommandProvider();
  const [request] = useState(latestRequest);
  const [result, setResult] = useState<SearchResult>();
  const [lastGood, setLastGood] = useState<SearchResult>();
  const [loading, setLoading] = useState(false);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    void (async () => {
      setLoading(true);
      const { latest, value } = await request((abort) =>
        executeCommand<SearchResult, object>("Search", columnArguments(query, selection, ComparePageSize, settings, contexts, draft, developer), undefined, abort),
      );
      if (latest) {
        setLoading(false);
        setFailed(value === undefined);
        setResult(value);
        if (value && !value.error) {
          setLastGood(value);
        }
      }
    })();
  }, [executeCommand, request, query, selection, settings, contexts, draft, developer]);

  return { result, lastGood, loading, failed };
};

/** The result a column shows: the latest, or the last good one while the latest is a rejection. */
const shownResult = (search: ReturnType<typeof useColumnSearch>) => (search.result?.error ? search.lastGood : search.result);

export const CompareView = ({
  query,
  selection,
  developer,
  titleField,
  maxContexts,
  maxContextLength,
  onOpenHit,
  onRunSuggestion,
  draft,
  draftSupported,
  indexSettingsPath,
  sides,
  onSidesChange,
  sharedContexts,
}: CompareViewProps) => {
  const { executeCommand } = usePageCommandProvider();
  const [groups, setGroups] = useState<ContactGroupsState | null>();
  const baselineSearch = useColumnSearch(query, selection, sides.baseline, sharedContexts, draft, developer);
  const tunedSearch = useColumnSearch(query, selection, sides.tuned, sharedContexts, draft, developer);
  // What each column shows; a rejection is reported from the latest result while these stay visible.
  const baseline = { result: shownResult(baselineSearch) };
  const tuned = { result: shownResult(tunedSearch) };
  // Table rows cannot take focus, so the details panel returns focus to the column's table.
  const baselineTable = useRef<HTMLDivElement>(null);
  const tunedTable = useRef<HTMLDivElement>(null);

  const loadGroups = useCallback(() => {
    void (async () => {
      try {
        setGroups(undefined);
        setGroups((await executeCommand<ContactGroupsState, void>("ContactGroups")) ?? null);
      } catch {
        setGroups(null);
      }
    })();
  }, [executeCommand]);

  // Loaded once so both columns can label contact-group chips and know whether the picker is allowed.
  useEffect(loadGroups, [loadGroups]);

  const baselineRows = useMemo(() => {
    const hits = hitsOf(baseline.result);
    const rules = baseline.result?.firedRules ?? [];
    const top = Math.max(0, ...hits.map((hit) => hit.score));
    return hits.map(
      (hit, i): TableRow => ({
        identifier: i,
        disabled: false,
        cells: [
          cell(String(i + 1), "position"),
          titleCell(hit, i, rules, titleField),
          componentCell("score", () => <DataBar value={hit.score.toFixed(4)} ratio={scoreRatio(hit.score, top)} tone="info" />),
        ],
      }),
    );
  }, [baseline.result, titleField]);

  const tunedRows = useMemo(() => {
    const hits = hitsOf(tuned.result);
    const rules = tuned.result?.firedRules ?? [];
    const changes = baseline.result && !baseline.result.error ? rankChanges(baseline.result.hits, hits) : [];
    return hits.map((hit, i): TableRow => {
      const change = changes[i];
      return {
        identifier: i,
        disabled: false,
        cells: [
          cell(String(i + 1), "position"),
          titleCell(hit, i, rules, titleField),
          componentCell("moved", () => (change ? <Moved change={change} /> : <span />)),
        ],
      };
    });
  }, [baseline.result, tuned.result, titleField]);

  const column = (
    key: "baseline" | "tuned",
    name: string,
    search: ReturnType<typeof useColumnSearch>,
    rows: TableRow[],
    tableRef: RefObject<HTMLDivElement>,
  ) => {
    const settings = sides[key];
    const update = (next: Partial<SideSettings>) => onSidesChange((current) => ({ ...current, [key]: { ...current[key], ...next } }));
    const result = shownResult(search);
    const rejection = search.result?.error;
    const hits = hitsOf(result);
    const missing =
      key === "tuned" && baseline.result && !baseline.result.error && result && !result.error
        ? missingFrom(baseline.result.hits, hits)
        : [];
    const headingId = `compare-${key}-heading`;

    return (
      <Card
        headline={
          <span role="heading" aria-level={2} id={headingId}>
            {name}
          </span>
        }
      >
        <section aria-labelledby={headingId}>
          <Stack spacing={Spacing.M}>
            {search.failed && <NotificationBarAlert>Search failed. Change a setting to try again.</NotificationBarAlert>}
            {rejection && <NotificationBarAlert>{rejection}</NotificationBarAlert>}
            {key === "tuned" && draft !== null && (
              <Inline spacingX={Spacing.S} spacingY={Spacing.XS}>
                <Switch
                  label="Draft field weights"
                  size={SwitchSize.M}
                  value={settings.draftWeights}
                  disabled={!draftSupported}
                  onChange={(value) => update({ draftWeights: value })}
                />
                {!draftSupported && <span style={{ color: "var(--color-text-low-emphasis)" }}>{DRAFT_UNSUPPORTED}</span>}
              </Inline>
            )}
            <Inline spacingX={Spacing.L} spacingY={Spacing.S}>
              <Switch
                label="Apply rules"
                size={SwitchSize.M}
                value={settings.applyRules}
                onChange={(value) => update({ applyRules: value })}
              />
              <Switch
                label="Apply synonyms"
                size={SwitchSize.M}
                value={settings.applySynonyms}
                onChange={(value) => update({ applySynonyms: value })}
              />
              <Switch
                label="Apply stopwords"
                size={SwitchSize.M}
                value={settings.applyStopwords}
                onChange={(value) => update({ applyStopwords: value })}
              />
              <Switch
                label="Typo tolerance"
                size={SwitchSize.M}
                value={settings.applyTypoTolerance}
                onChange={(value) => update({ applyTypoTolerance: value })}
              />
            </Inline>
            <ContextPicker
              id={`compare-${key}`}
              columnName={name}
              contexts={settings.contexts ?? sharedContexts}
              onChange={(contexts) => update({ contexts })}
              groups={groups}
              onLoadGroups={loadGroups}
              maxContexts={maxContexts}
              maxContextLength={maxContextLength}
            />
            {result?.rulesFailed && (
              <NotificationBarWarning>Rules could not be applied — these results are unruled.</NotificationBarWarning>
            )}
            {result?.synonymsFailed && (
              <NotificationBarWarning>Synonyms could not be applied — the original text was searched.</NotificationBarWarning>
            )}
            {result?.stopwordsFailed && (
              <NotificationBarWarning>Stopwords could not be applied — the full text was searched.</NotificationBarWarning>
            )}
            {result?.typoToleranceFailed && (
              <NotificationBarWarning>Typo tolerance could not be applied. The search ran without corrections.</NotificationBarWarning>
            )}
            {search.loading && result === undefined ? (
              <Spinner />
            ) : (
              result &&
              !result.error && (
                <Stack spacing={Spacing.M}>
                  <TextWithLabel label="Total hits" value={result.totalHits.toLocaleString()} />
                  <DidYouMeanLine line={didYouMeanLine(result)} onRun={onRunSuggestion} />
                  {settings.applyRules && result.firedRules.length > 0 && (
                    <Stack spacing={Spacing.XS}>
                      <span style={{ color: "var(--color-text-default-on-light)" }}>Fired rules:</span>
                      <RuleChips rules={result.firedRules} />
                    </Stack>
                  )}
                  {settings.applySynonyms && result.appliedSynonyms.length > 0 && (
                    <Stack spacing={Spacing.XS}>
                      <span style={{ color: "var(--color-text-default-on-light)" }}>Synonyms applied:</span>
                      <SynonymTags synonyms={result.appliedSynonyms} />
                    </Stack>
                  )}
                  {settings.applyStopwords && result.removedStopwords.length > 0 && (
                    <Stack spacing={Spacing.XS}>
                      <span style={{ color: "var(--color-text-default-on-light)" }}>{`Stopwords removed (${result.removedStopwords.length}):`}</span>
                      <StopwordTags words={result.removedStopwords} />
                    </Stack>
                  )}
                  {settings.applyTypoTolerance && !result.typoToleranceFailed && result.appliedCorrections.length > 0 && (
                    <Stack spacing={Spacing.XS}>
                      <span style={{ color: "var(--color-text-default-on-light)" }}>{`Corrections (${result.appliedCorrections.length}):`}</span>
                      <CorrectionTags corrections={result.appliedCorrections} />
                    </Stack>
                  )}
                  {hits.length === 0 ? (
                    <span style={{ color: "var(--color-text-low-emphasis)" }}>No documents match.</span>
                  ) : (
                    <div ref={tableRef} tabIndex={-1} style={{ outline: "none", minWidth: 0, overflowX: "auto" }}>
                      <Table
                        columns={key === "baseline" ? BASELINE_COLUMNS : TUNED_COLUMNS}
                        rows={rows}
                        onRowClick={(id) => tableRef.current && onOpenHit(hits[id as number], result.firedRules, tableRef.current)}
                      />
                    </div>
                  )}
                  {missing.length > 0 && (
                    <Stack spacing={Spacing.XS}>
                      <div role="heading" aria-level={3}>
                        <Headline size={HeadlineSize.S}>{`Not in this column (${missing.length})`}</Headline>
                      </div>
                      <ul style={{ margin: 0, paddingLeft: Spacing.XL, color: "var(--color-text-low-emphasis)" }}>
                        {missing.map((hit) => (
                          <li key={hit.itemGuid}>{titleOf(hit, titleField)}</li>
                        ))}
                      </ul>
                    </Stack>
                  )}
                </Stack>
              )
            )}
          </Stack>
        </section>
      </Card>
    );
  };

  return (
    <Stack spacing={Spacing.XL}>
      <span style={{ color: "var(--color-text-low-emphasis)" }}>
        {`Each column runs the same query with its own settings. Arrows show how far Tuned moved each document compared with Baseline. Both columns show the first ${ComparePageSize} results. Contexts are sent as the site would send them; contact-group membership is not checked.`}
      </span>
      {draft !== null && (
        <NotificationBarWarning
          actions={
            indexSettingsPath ? (
              <Button
                label="Back to Index settings"
                size={ButtonSize.S}
                color={ButtonColor.Secondary}
                onClick={() => openTarget("indexSettingsDraft", indexSettingsPath, draft)}
              />
            ) : undefined
          }
        >
          {sides.tuned.draftWeights
            ? "Comparing unsaved field weights. Nothing is saved until you save Index settings."
            : "Both columns use the saved field weights. Your unsaved ones go back with you to Index settings."}
        </NotificationBarWarning>
      )}
      <div>
        <Row spacingX={Spacing.L} spacingY={Spacing.L}>
          <Column cols={Cols.Col12} colsMd={Cols.Col6} colsLg={Cols.Col6}>
            {column("baseline", "Baseline", baselineSearch, baselineRows, baselineTable)}
          </Column>
          <Column cols={Cols.Col12} colsMd={Cols.Col6} colsLg={Cols.Col6}>
            {column("tuned", "Tuned", tunedSearch, tunedRows, tunedTable)}
          </Column>
        </Row>
      </div>
    </Stack>
  );
};
