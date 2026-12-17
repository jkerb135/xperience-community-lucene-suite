import { useGlobalization } from "@kentico/xperience-admin-base";
import { useMemo, useRef } from "react";
import { Trans } from "react-i18next";
import {
  BorderRadius,
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Paper,
  PaperElevation,
  Spacing,
  Spinner,
  Stack,
  Table,
  TextWithLabel,
  type TableRow,
} from "@kentico/xperience-admin-components";
import { visuallyHidden } from "../reports/dashboard";
import { DataBar, RangeFooter, Stale, TextLink } from "../reports/patterns";
import type { Hit, SearchResult, SearchSteps } from "./compare";
import { resultsStatus, type DeveloperFilters } from "./filters";
import { DidYouMeanLine, TitleCell, cell, column, componentCell, fieldText, positionColumn, scoreColumn, titleButtonId, type OpenHit } from "./ResultParts";
import { SearchTrace } from "./SearchTrace";
import { ItemActions } from "../reports/ItemActions";
import { QueryActions, type TesterActions } from "./QueryActions";
import { adminHref, didYouMeanLine, formatElapsed, formatScore, humanizeFieldName, pinHideReason, pinningRuleName, position, scoreRatio, traceSteps } from "./state";
import { formatCount, text } from "../text.ts";

const PAGE_SIZES = [10, 25, 50];

// Column widths are in 8 px units, and the npm Table adds 32 px of padding to each cell.
const TITLE_MIN = 20;
const FIELD_MAX_MIN = 12;
// The Pin and Hide buttons: two 32 px icon buttons and their gap.
const ACTIONS_MIN = 9;
// What the other fields share of a 740 px wide table (a 1280 px screen) after the #, Title, Score and actions columns.
const OTHER_FIELDS_PX = 360 - (ACTIONS_MIN * 8 + 32);

/** The minimum width of each other field's column, small enough for all of them to fit beside #, Title and Score at 1280 px. */
const fieldMinWidth = (fields: number) => Math.max(1, Math.min(FIELD_MAX_MIN, Math.floor((OTHER_FIELDS_PX / fields - 32) / 8)));

interface ResultsViewProps {
  /** The last answer; undefined before the first one. */
  readonly result: SearchResult | undefined;
  /** The query `result` was searched with. */
  readonly query: string;
  readonly actions: TesterActions;
  /** The switches that answer was searched with. */
  readonly resultSteps: SearchSteps;
  readonly inProgress: boolean;
  /** Whether the latest search failed, so `result` is the one before it. */
  readonly failed: boolean;
  /** Number of failed searches so far; the page size control resets when it changes. */
  readonly failures: number;
  readonly page: number;
  readonly pageSize: number;
  readonly defaultPageSize: number;
  readonly maxResultWindow: number;
  /** The index's searched fields; the first is the title. */
  readonly keyFields: readonly string[];
  readonly developer: DeveloperFilters;
  /** Whether facet values are applied, which the no-results text mentions. */
  readonly facetsApplied: boolean;
  /** Clears every filter; undefined when none is applied. */
  readonly onClearFilters: (() => void) | undefined;
  /** Admin path of the index's Index settings page. */
  readonly indexSettingsPath: string | null;
  readonly onOpenHit: OpenHit;
  readonly onRunSuggestion: (text: string) => void;
  /** Turns the tester's typo tolerance switch on and searches again. */
  readonly onTurnOnTypoTolerance: () => void;
  /** Searches another page or page size. */
  readonly onPage: (page: number, size: number) => void;
}

/** The Results view: what the search did, then the hits it returned with paging. Old rows stay on screen while a search runs. */
export const ResultsView = ({
  result,
  query,
  actions,
  resultSteps,
  inProgress,
  failed,
  failures,
  page,
  pageSize,
  defaultPageSize,
  maxResultWindow,
  keyFields,
  developer,
  facetsApplied,
  onClearFilters,
  indexSettingsPath,
  onOpenHit,
  onRunSuggestion,
  onTurnOnTypoTolerance,
  onPage,
}: ResultsViewProps) => {
  const { uiLocale: locale } = useGlobalization();
  const tableArea = useRef<HTMLDivElement>(null);
  const trace = useMemo(() => (result && !result.error ? traceSteps(result, resultSteps) : []), [result, resultSteps]);

  // Memoized on the answer alone: a new cell function would remount the title buttons and drop their focus.
  const { columns, rows, open } = useMemo(() => {
    const hits = result?.hits ?? [];
    const rules = result?.firedRules ?? [];
    const titleField = keyFields[0];
    // A key field no hit on this page has a value for (e.g. Body without a summary field) gets no empty column.
    const otherFields = keyFields.slice(1).filter((f) => hits.length === 0 || hits.some((hit) => fieldText(hit, f) !== ""));
    const fieldMin = fieldMinWidth(otherFields.length);
    const top = Math.max(0, ...hits.map((hit) => hit.score));
    const title = (hit: Hit) => (titleField && fieldText(hit, titleField)) || hit.itemGuid || text("lucenesuite.client.querytester.notitle");
    const name = (hit: Hit) => text("lucenesuite.client.items.name", { title: title(hit) });
    const open = (i: number) => {
      const id = titleButtonId("results", hits, i);
      onOpenHit(hits[i], rules, () => document.getElementById(id) ?? tableArea.current);
    };
    return {
      open,
      columns: [
        positionColumn,
        column("title", text("lucenesuite.client.querytester.title"), 40, TITLE_MIN),
        ...otherFields.map((f) => column(f, humanizeFieldName(f), 16, fieldMin)),
        scoreColumn(),
        column("actions", text("lucenesuite.client.common.actions"), ACTIONS_MIN, ACTIONS_MIN),
      ],
      rows: hits.map((hit, i): TableRow => {
        const at = position(page, pageSize, i);
        const pinnedBy = pinningRuleName(hit, rules);
        return {
          identifier: i,
          disabled: false,
          cells: [
            cell(String(at), "position"),
            componentCell("title", () => (
              <TitleCell
                id={titleButtonId("results", hits, i)}
                title={title(hit)}
                pinnedAt={pinnedBy === null ? null : at}
                pinnedBy={pinnedBy}
                onOpen={() => open(i)}
              />
            )),
            ...otherFields.map((f) => cell(fieldText(hit, f), f)),
            componentCell("score", () => <DataBar value={formatScore(hit.score, locale)} ratio={scoreRatio(hit.score, top)} tone="info" />),
            componentCell("actions", () => (
              <ItemActions
                itemGuid={hit.itemGuid ?? ""}
                name={name(hit)}
                reason={pinHideReason(hit.itemGuid, query, actions.canManageRules)}
                ruleCreatePath={actions.ruleCreatePath}
                query={query}
              />
            )),
          ],
        };
      }),
    };
  }, [result, query, actions, page, pageSize, keyFields, onOpenHit]);

  const sizes = [...new Set([defaultPageSize, ...PAGE_SIZES])].sort((a, b) => a - b);
  const noHits = result !== undefined && !result.error && result.totalHits === 0 && !inProgress && !failed;

  return (
    <Stale.Provider value={failed}>
      {/* Outside the busy region, whose announcements wait until it is no longer busy. */}
      <div role="status" style={visuallyHidden}>
        {inProgress ? "" : resultsStatus(result, failed, trace, developer, locale)}
      </div>
      {/* Old rows stay visible while a search runs, so the region says it is updating. */}
      <div aria-busy={inProgress}>
        <Stack spacing={Spacing.XL}>
          {result && !result.error && (
            <Paper elevation={PaperElevation.S} borderRadius={BorderRadius.RadiusM}>
              <div style={{ display: "flex", flexDirection: "column", gap: Spacing.M, padding: `${Spacing.L} ${Spacing.XL}` }}>
                <div style={{ display: "flex", flexWrap: "wrap", gap: Spacing.XXXL }}>
                  <TextWithLabel label={text("lucenesuite.client.querytester.totalhits")} value={formatCount(result.totalHits, locale)} />
                  <TextWithLabel label={text("lucenesuite.client.querytester.elapsed")} value={formatElapsed(result.elapsedMilliseconds, locale)} />
                </div>
                <SearchTrace result={result} steps={trace} />
                {/* Without hits, the empty state offers these as its next steps instead. */}
                {!noHits && <QueryActions query={query} actions={actions} />}
                {!noHits && <DidYouMeanLine line={didYouMeanLine(result)} onRun={onRunSuggestion} />}
                {result.typoTolerancePreview && (
                  <span style={{ color: "var(--color-text-low-emphasis)" }}>
                    <Trans
                      i18nKey="lucenesuite.client.querytester.typopreview"
                      components={{ settings: indexSettingsPath ? <TextLink href={adminHref(indexSettingsPath, window.location.pathname)} /> : <span /> }}
                    />
                  </span>
                )}
              </div>
            </Paper>
          )}
          {noHits ? (
            <Callout
              type={CalloutType.QuickTip}
              placement={CalloutPlacementType.OnDesk}
              headline={text("lucenesuite.client.querytester.nomatch")}
              actionButton={onClearFilters && <Button label={text("lucenesuite.client.querytester.clearfilters")} color={ButtonColor.Secondary} onClick={onClearFilters} />}
            >
              <Stack spacing={Spacing.M}>
                <span>{facetsApplied ? text("lucenesuite.client.querytester.nomatch.filters") : text("lucenesuite.client.querytester.nomatch.query")}</span>
                <DidYouMeanLine line={didYouMeanLine(result)} onRun={onRunSuggestion} />
                <QueryActions query={query} actions={actions} synonymOnly />
                {!resultSteps.applyTypoTolerance && (
                  <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.S }}>
                    <Button label={text("lucenesuite.client.querytester.typoon")} size={ButtonSize.S} color={ButtonColor.Secondary} onClick={onTurnOnTypoTolerance} />
                    <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.querytester.typoon.note")}</span>
                  </div>
                )}
              </Stack>
            </Callout>
          ) : inProgress && rows.length === 0 ? (
            <Spinner />
          ) : (
            <div ref={tableArea} tabIndex={-1} style={{ outline: "none", minWidth: 0, overflowX: "auto" }}>
              <Table columns={columns} rows={rows} onRowClick={(i) => open(i as number)} />
            </div>
          )}
          {result && !result.error && result.totalHits > 0 && !noHits && (
            <RangeFooter
              page={page}
              pageSize={pageSize}
              resetKey={failures}
              total={result.totalHits}
              noun="documents"
              sizes={sizes}
              sizeLabel={text("lucenesuite.client.common.rowsperpage")}
              pageLimit={Math.floor(maxResultWindow / pageSize)}
              onPageSize={(size) => onPage(1, size)}
              onPage={(p) => onPage(p, pageSize)}
            />
          )}
        </Stack>
      </div>
    </Stale.Provider>
  );
};
