import { useEffect, useMemo, useRef, useState, type RefObject } from "react";
import { useGlobalization, usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Card,
  Cols,
  Column,
  Headline,
  HeadlineSize,
  Icon,
  Inline,
  MenuItem,
  NotificationBarAlert,
  NotificationBarWarning,
  Row,
  Select,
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
import { compareStatus, type DeveloperFilters } from "./filters";
import type { GroupChoices } from "./ContactGroupsPanel";
import { VisitorRow } from "./VisitorRow";
import type { AssumeChoices } from "./AssumePanel";
import { AssumedRow } from "./AssumedRow";
import {
  columnArguments,
  compareSummary,
  markerLabel,
  missingFrom,
  rankChanges,
  simulatedMember,
  type Hit,
  type RankChange,
  type SearchResult,
  type SideSettings,
  type Sides,
  type ViewedVariant,
  type AssumedCondition,
} from "./compare";
import { didYouMeanLine, formatElapsed, formatScore, latestRequest, pinningRuleName, scoreRatio, stepFailed, traceSteps, type FacetSelection, type FiredRule } from "./state";
import { CorrectionTags, DidYouMeanLine, RuleChips, StopwordTags, SynonymTags, TitleCell, cell, column as tableColumn, componentCell, positionColumn, scoreColumn, titleButtonId, type OpenHit } from "./ResultParts";
import { DataBar } from "../reports/patterns";
import { openTarget } from "../reports/QueryTable";
import { visuallyHidden } from "../reports/dashboard";
import { formatCount, text } from "../text.ts";
import { CONTROL, keyLabel } from "../tests/variants.ts";

/** The results per column the Rows select offers; the first page of each column is compared. */
export const COMPARE_ROWS = [10, 20, 50];

/** The results per column Compare starts with. */
export const COMPARE_DEFAULT_ROWS = 20;

/** The Baseline column's table columns. */
const baselineColumns = () => [positionColumn, tableColumn("title", text("lucenesuite.client.querytester.title")), scoreColumn()];

/** The Tuned column's table columns. */
const tunedColumns = () => [positionColumn, tableColumn("title", text("lucenesuite.client.querytester.title")), tableColumn("moved", text("lucenesuite.client.compare.moved"), 10, 8)];

interface CompareViewProps {
  readonly query: string;
  readonly selection: FacetSelection;
  /** The shared developer filters and sort, sent by both columns. */
  readonly developer: DeveloperFilters;
  readonly titleField: string | undefined;
  readonly groupChoices: GroupChoices;
  readonly assumeChoices: AssumeChoices;
  readonly onOpenHit: OpenHit;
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
  /** Contact groups of the visitor both views share; a column without its own searches with them. */
  readonly sharedGroups: readonly string[];
  /** Conditions the visitor both views share is assumed to meet; a column without its own searches with them. */
  readonly sharedAssumed: readonly AssumedCondition[];
  /** The content language both columns search, as the page's Language choice sets it; null for every language. */
  readonly language: string | null;
  /** Results per column, one of {@link COMPARE_ROWS}; held by the page like the column settings. */
  readonly rows: number;
  readonly onRowsChange: (rows: number) => void;
  /** The chosen test variant: Baseline then searches as the test's control and Tuned as this variant; null compares without a test. */
  readonly variant: (ViewedVariant & { readonly name: string }) | null;
}

const titleOf = (hit: Hit, field: string | undefined) => (field && hit.fields[field]?.[0]) || hit.itemGuid || text("lucenesuite.client.querytester.notitle");

const hitsOf = (result: SearchResult | undefined) => (result && !result.error ? result.hits : []);

/**
 * How far Tuned moved the document: arrow + n, "—" or a "New" Tag; the arrow and dash are announced as hidden text. With a test variant
 * chosen (againstControl), a new document is described against the control.
 */
const Moved = ({ change, againstControl }: { change: RankChange; againstControl: boolean }) => {
  const { text: label, hidden } = markerLabel(change, againstControl);
  if (change.kind === "new") {
    return <Tag label={label} tooltipText={hidden} />;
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
      <span aria-hidden="true">{label}</span>
      <span style={visuallyHidden}>{hidden}</span>
    </span>
  );
};

/** Opens the details of a column's i-th hit; focus returns to its title button, or to the table when the hit is gone by then. */
const openRow = (table: string, hits: readonly Hit[], i: number, rules: readonly FiredRule[], tableRef: RefObject<HTMLDivElement>, onOpenHit: OpenHit) =>
  onOpenHit(hits[i], rules, () => document.getElementById(titleButtonId(table, hits, i)) ?? tableRef.current);

/** The title cell of a column's i-th hit. */
const titleCell = (table: string, hits: readonly Hit[], i: number, rules: readonly FiredRule[], titleField: string | undefined, onOpen: () => void) => {
  const pinnedBy = pinningRuleName(hits[i], rules);
  return componentCell("title", () => (
    <TitleCell
      id={titleButtonId(table, hits, i)}
      title={titleOf(hits[i], titleField)}
      pinnedAt={pinnedBy === null ? null : i + 1}
      pinnedBy={pinnedBy}
      onOpen={onOpen}
    />
  ));
};

/**
 * Runs one column's search whenever the shared query or its own settings change; stale answers are dropped.
 * @returns The latest result, the last result without an error (shown while a rejection is reported), and the loading and failure flags.
 */
const useColumnSearch = (
  query: string,
  selection: FacetSelection,
  settings: SideSettings,
  sharedGroups: readonly string[],
  draft: string | null,
  developer: DeveloperFilters,
  rows: number,
  language: string | null,
  variant: ViewedVariant | null,
  sharedAssumed: readonly AssumedCondition[],
) => {
  // Resolved here, so a change of the shared visitor does not search a column with its own again.
  const contactGroups = settings.contactGroups ?? sharedGroups;
  const assumed = settings.assumed ?? sharedAssumed;
  const { executeCommand } = usePageCommandProvider();
  const [request] = useState(latestRequest);
  const [result, setResult] = useState<SearchResult>();
  const [lastGood, setLastGood] = useState<SearchResult>();
  const [loading, setLoading] = useState(true);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    void (async () => {
      setLoading(true);
      const { latest, value } = await request((abort) =>
        executeCommand<SearchResult, object>(
          "Search",
          columnArguments(query, selection, rows, settings, contactGroups, draft, developer, language, variant, assumed),
          undefined,
          abort,
        ),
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
  }, [executeCommand, request, query, selection, settings, contactGroups, draft, developer, rows, language, variant, assumed]);

  return { result, lastGood, loading, failed };
};

/** The result a column shows: the latest, or the last good one while the latest is a rejection. */
const shownResult = (search: ReturnType<typeof useColumnSearch>) => (search.result?.error ? search.lastGood : search.result);

/**
 * A column's name: Baseline and Tuned, or with a test variant chosen, the control and the variant ("Variant B: Titles first").
 * @param variant The chosen test variant, or null.
 * @param baselineSide True for the left (Baseline) column.
 * @returns The name shown in the column's heading and in the summary.
 */
const columnName = (variant: CompareViewProps["variant"], baselineSide: boolean): string =>
  variant
    ? baselineSide || variant.key === CONTROL
      ? keyLabel(CONTROL)
      : text("lucenesuite.client.querytester.variant.heading", { key: keyLabel(variant.key), name: variant.name })
    : baselineSide
      ? text("lucenesuite.client.compare.baseline")
      : text("lucenesuite.client.compare.tuned");

/** The Compare view: the shared query searched with two sets of settings, Baseline and Tuned, side by side. */
export const CompareView = ({
  query,
  selection,
  developer,
  titleField,
  groupChoices,
  assumeChoices,
  onOpenHit,
  onRunSuggestion,
  draft,
  draftSupported,
  indexSettingsPath,
  sides,
  onSidesChange,
  sharedGroups,
  sharedAssumed,
  language,
  rows,
  onRowsChange,
  variant,
}: CompareViewProps) => {
  const { uiLocale: locale } = useGlobalization();
  // With a test variant chosen, Baseline is the test's control, so the variant's changes are the difference between the columns.
  const testId = variant?.testId;
  const variantKey = variant?.key;
  const baselineVariant = useMemo(() => (testId === undefined ? null : { testId, key: CONTROL }), [testId]);
  const tunedVariant = useMemo(() => (testId === undefined || variantKey === undefined ? null : { testId, key: variantKey }), [testId, variantKey]);
  const baselineSearch = useColumnSearch(query, selection, sides.baseline, sharedGroups, draft, developer, rows, language, baselineVariant, sharedAssumed);
  const tunedSearch = useColumnSearch(query, selection, sides.tuned, sharedGroups, draft, developer, rows, language, tunedVariant, sharedAssumed);
  // What each column shows; a rejection is reported from the latest result while these stay visible.
  const baseline = { result: shownResult(baselineSearch) };
  const tuned = { result: shownResult(tunedSearch) };
  const baselineTable = useRef<HTMLDivElement>(null);
  const tunedTable = useRef<HTMLDivElement>(null);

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
          titleCell("baseline", hits, i, rules, titleField, () => openRow("baseline", hits, i, rules, baselineTable, onOpenHit)),
          componentCell("score", () => <DataBar value={formatScore(hit.score, locale)} ratio={scoreRatio(hit.score, top)} tone="info" />),
        ],
      }),
    );
  }, [baseline.result, titleField, onOpenHit]);

  // With a test variant chosen, the left column is the test's control.
  const againstControl = variant !== null;
  const tunedRows = useMemo(() => {
    const hits = hitsOf(tuned.result);
    const rules = tuned.result?.firedRules ?? [];
    const changes = baseline.result && !baseline.result.error ? rankChanges(baseline.result.hits, hits) : [];
    return hits.map((_, i): TableRow => {
      const change = changes[i];
      return {
        identifier: i,
        disabled: false,
        cells: [
          cell(String(i + 1), "position"),
          titleCell("tuned", hits, i, rules, titleField, () => openRow("tuned", hits, i, rules, tunedTable, onOpenHit)),
          componentCell("moved", () => (change ? <Moved change={change} againstControl={againstControl} /> : <span />)),
        ],
      };
    });
  }, [baseline.result, tuned.result, titleField, onOpenHit, againstControl]);

  const column = (
    key: "baseline" | "tuned",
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
    const failedSteps = result ? traceSteps(result, settings).filter((step) => step.state === "failed") : [];
    const headingId = `compare-${key}-heading`;
    const baselineSide = key === "baseline";

    return (
      <Card
        headline={
          <span role="heading" aria-level={2} id={headingId}>
            {columnName(variant, baselineSide)}
          </span>
        }
      >
        <section aria-labelledby={headingId}>
          <Stack spacing={Spacing.M}>
            {search.failed && <NotificationBarAlert>{text("lucenesuite.client.compare.failed")}</NotificationBarAlert>}
            {rejection && <NotificationBarAlert>{rejection}</NotificationBarAlert>}
            {key === "tuned" && draft !== null && (
              <Inline spacingX={Spacing.S} spacingY={Spacing.XS}>
                <Switch
                  label={text("lucenesuite.client.compare.draft")}
                  size={SwitchSize.M}
                  value={settings.draftWeights}
                  disabled={!draftSupported}
                  onChange={(value) => update({ draftWeights: value })}
                />
                {!draftSupported && <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.compare.draft.unsupported")}</span>}
              </Inline>
            )}
            <Inline spacingX={Spacing.L} spacingY={Spacing.S}>
              <Switch
                label={text("lucenesuite.client.querytester.apply.rules")}
                size={SwitchSize.M}
                value={settings.applyRules}
                onChange={(value) => update({ applyRules: value })}
              />
              <Switch
                label={text("lucenesuite.client.querytester.apply.synonyms")}
                size={SwitchSize.M}
                value={settings.applySynonyms}
                onChange={(value) => update({ applySynonyms: value })}
              />
              <Switch
                label={text("lucenesuite.client.querytester.apply.stopwords")}
                size={SwitchSize.M}
                value={settings.applyStopwords}
                onChange={(value) => update({ applyStopwords: value })}
              />
              <Switch
                label={text("lucenesuite.client.querytester.apply.typotolerance")}
                size={SwitchSize.M}
                value={settings.applyTypoTolerance}
                onChange={(value) => update({ applyTypoTolerance: value })}
              />
            </Inline>
            <VisitorRow
              id={`compare-${key}`}
              caption={
                settings.contactGroups === null
                  ? text("lucenesuite.client.compare.visitor.shared")
                  : baselineSide
                    ? text("lucenesuite.client.compare.visitor.baseline")
                    : text("lucenesuite.client.compare.visitor.tuned")
              }
              changeLabel={baselineSide ? text("lucenesuite.client.compare.visitor.change.baseline") : text("lucenesuite.client.compare.visitor.change.tuned")}
              member={simulatedMember(settings.assumed ?? sharedAssumed)}
              contactGroups={settings.contactGroups ?? sharedGroups}
              removable={settings.contactGroups !== null}
              choices={groupChoices}
              onChange={(contactGroups) => update({ contactGroups })}
              onUseShared={settings.contactGroups === null ? undefined : () => update({ contactGroups: null })}
            />
            <AssumedRow
              id={`compare-${key}`}
              caption={
                settings.assumed === null
                  ? text("lucenesuite.client.assume.caption.shared")
                  : baselineSide
                    ? text("lucenesuite.client.assume.caption.baseline")
                    : text("lucenesuite.client.assume.caption.tuned")
              }
              changeLabel={baselineSide ? text("lucenesuite.client.assume.change.baseline") : text("lucenesuite.client.assume.change.tuned")}
              assumed={settings.assumed ?? sharedAssumed}
              removable={settings.assumed !== null}
              choices={assumeChoices}
              onChange={(assumed) => update({ assumed })}
              onUseShared={settings.assumed === null ? undefined : () => update({ assumed: null })}
            />
            {failedSteps.map((step) => (
              <NotificationBarWarning key={step.id}>{stepFailed(step.id)}</NotificationBarWarning>
            ))}
            {result?.variantRankingFailed && variant && (
              <NotificationBarWarning>{text("lucenesuite.client.querytester.variant.rankingfailed", { key: keyLabel(variant.key) })}</NotificationBarWarning>
            )}
            {search.loading && result === undefined ? (
              <Spinner />
            ) : (
              result &&
              !result.error && (
                <Stack spacing={Spacing.M}>
                  <div style={{ display: "flex", flexWrap: "wrap", gap: Spacing.XXXL }}>
                    <TextWithLabel label={text("lucenesuite.client.querytester.totalhits")} value={formatCount(result.totalHits, locale)} />
                    <TextWithLabel label={text("lucenesuite.client.querytester.elapsed")} value={formatElapsed(result.elapsedMilliseconds, locale)} />
                  </div>
                  <DidYouMeanLine line={didYouMeanLine(result)} onRun={onRunSuggestion} />
                  {settings.applyRules && result.firedRules.length > 0 && (
                    <Stack spacing={Spacing.XS}>
                      <span style={{ color: "var(--color-text-default-on-light)" }}>{text("lucenesuite.client.compare.firedrules")}</span>
                      <RuleChips rules={result.firedRules} />
                    </Stack>
                  )}
                  {settings.applySynonyms && result.appliedSynonyms.length > 0 && (
                    <Stack spacing={Spacing.XS}>
                      <span style={{ color: "var(--color-text-default-on-light)" }}>{text("lucenesuite.client.compare.synonyms")}</span>
                      <SynonymTags synonyms={result.appliedSynonyms} />
                    </Stack>
                  )}
                  {settings.applyStopwords && result.removedStopwords.length > 0 && (
                    <Stack spacing={Spacing.XS}>
                      <span style={{ color: "var(--color-text-default-on-light)" }}>
                        {text("lucenesuite.client.compare.stopwords", { number: result.removedStopwords.length })}
                      </span>
                      <StopwordTags words={result.removedStopwords} />
                    </Stack>
                  )}
                  {settings.applyTypoTolerance && !result.typoToleranceFailed && result.appliedCorrections.length > 0 && (
                    <Stack spacing={Spacing.XS}>
                      <span style={{ color: "var(--color-text-default-on-light)" }}>
                        {text("lucenesuite.client.compare.corrections", { number: result.appliedCorrections.length })}
                      </span>
                      <CorrectionTags corrections={result.appliedCorrections} />
                    </Stack>
                  )}
                  {hits.length === 0 ? (
                    <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.compare.nomatch")}</span>
                  ) : (
                    <div ref={tableRef} tabIndex={-1} style={{ outline: "none", minWidth: 0, overflowX: "auto" }}>
                      <Table
                        columns={baselineSide ? baselineColumns() : tunedColumns()}
                        rows={rows}
                        onRowClick={(i) => openRow(key, hits, i as number, result.firedRules, tableRef, onOpenHit)}
                      />
                    </div>
                  )}
                  {missing.length > 0 && (
                    <Stack spacing={Spacing.XS}>
                      <div role="heading" aria-level={3}>
                        <Headline size={HeadlineSize.S}>{text("lucenesuite.client.compare.missing", { number: missing.length })}</Headline>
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

  const loading = baselineSearch.loading || tunedSearch.loading;
  const total = ({ result }: ReturnType<typeof useColumnSearch>) => (result && !result.error ? result.totalHits : null);
  // Only two current, successful answers are summarized: none while a column loads, failed or was rejected.
  const answered = (search: ReturnType<typeof useColumnSearch>) => !search.loading && search.result !== undefined && !search.result.error;
  const summary =
    answered(baselineSearch) && answered(tunedSearch)
      ? compareSummary(baselineSearch.result!.hits, tunedSearch.result!.hits, rows, columnName(variant, false))
      : null;

  return (
    <Stack spacing={Spacing.XL}>
      {/* Outside the busy region, whose announcements wait until it is no longer busy. */}
      <div role="status" style={visuallyHidden}>
        {loading ? "" : compareStatus(total(baselineSearch), total(tunedSearch), locale, {
              baselineName: columnName(variant, true),
              tunedName: columnName(variant, false),
            })}
      </div>
      <span style={{ color: "var(--color-text-low-emphasis)" }}>
        {variant ? text("lucenesuite.client.compare.intro.variant", { rows }) : text("lucenesuite.client.compare.intro", { rows })}
      </span>
      <div style={{ display: "flex", flexWrap: "wrap", alignItems: "flex-end", justifyContent: "space-between", gap: Spacing.L }}>
        <span style={{ color: "var(--color-text-default-on-light)", fontWeight: 600 }}>{summary}</span>
        <div style={{ width: "160px" }}>
          <Select label={text("lucenesuite.client.compare.rows")} value={String(rows)} onChange={(value) => value && onRowsChange(Number(value))}>
            {COMPARE_ROWS.map((size) => (
              <MenuItem key={size} primaryLabel={String(size)} value={String(size)} selected={size === rows} />
            ))}
          </Select>
        </div>
      </div>
      {draft !== null && (
        <Callout
          type={CalloutType.FriendlyWarning}
          placement={CalloutPlacementType.OnDesk}
          headline={sides.tuned.draftWeights ? text("lucenesuite.client.compare.draft.on") : text("lucenesuite.client.compare.draft.off")}
          actionButton={
            indexSettingsPath ? (
              <Button
                label={text("lucenesuite.client.compare.draft.back")}
                size={ButtonSize.S}
                color={ButtonColor.Secondary}
                onClick={() => openTarget("indexSettingsDraft", indexSettingsPath, draft)}
              />
            ) : undefined
          }
        >
          {sides.tuned.draftWeights ? text("lucenesuite.client.compare.draft.on.text") : text("lucenesuite.client.compare.draft.off.text")}
        </Callout>
      )}
      <div aria-busy={loading}>
        <Row spacingX={Spacing.L} spacingY={Spacing.L}>
          <Column cols={Cols.Col12} colsMd={Cols.Col6} colsLg={Cols.Col6}>
            {column("baseline", baselineSearch, baselineRows, baselineTable)}
          </Column>
          <Column cols={Cols.Col12} colsMd={Cols.Col6} colsLg={Cols.Col6}>
            {column("tuned", tunedSearch, tunedRows, tunedTable)}
          </Column>
        </Row>
      </div>
    </Stack>
  );
};
