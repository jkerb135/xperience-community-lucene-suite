import { useCallback, useEffect, useId, useRef, useState, type CSSProperties, type ReactNode } from "react";
import { useGlobalization } from "@kentico/xperience-admin-base";
import { useLocation, useNavigate } from "react-router-dom";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Card,
  Dialog,
  Headline,
  HeadlineSize,
  Icon,
  NotificationBarAlert,
  NotificationBarWarning,
  ProgressBar,
  SimpleStatusSize,
  SimpleStatusSuccess,
  SimpleStatusWarning,
  Spacing,
  Stack,
  Tooltip,
} from "@kentico/xperience-admin-components";
import { adminHref } from "../query-tester/state.ts";
import { BORDER, SectionTitle, visuallyHidden } from "../reports/dashboard";
import { LoadFailed, Loading, STALE_OPACITY } from "../reports/patterns";
import { formatPosition, formatRate, pointsText, positionsText } from "../reports/report.ts";
import { pageStyle } from "../layout.ts";
import { usePageCommand } from "../rules/shared";
import { formatCount, text } from "../text.ts";
import {
  applyEvidence,
  countedText,
  daysProgress,
  headerLine,
  missingForApply,
  requiresText,
  sampleProgress,
  significanceNote,
  variantName,
  verdictText,
  verdictTone,
  type Comparison,
  type RateMetric,
  type ResultsReport,
  type ResultsVariant,
} from "./results.ts";
import { TooltipButton } from "./TooltipButton";
import { CONTROL, keyLabel } from "./variants.ts";

/** Props the server sends to the Results page (TestResultsClientProperties). */
interface TestResultsProps {
  readonly indexName: string;
  readonly canManageTests: boolean;
  readonly canManageIndexSettings: boolean;
  readonly canManageRules: boolean;
  readonly settingsPath: string;
}

/** Why Apply or Stop did not happen (TestCommandResult); a success reloads the page instead. */
interface TestCommandResult {
  readonly alert?: string | null;
  readonly reload?: boolean;
}

/** Below this width of the page the comparison shows one card per variant instead of the table. */
const NARROW_WIDTH = 720;

/** A row of the comparison: its label, explanation and each variant's cell. */
interface MetricRow {
  readonly id: string;
  readonly label: string;
  readonly explanation?: string;
  readonly cell: (variant: ResultsVariant, control: ResultsVariant | undefined) => ReactNode;
}

const cellStyle: CSSProperties = { padding: `${Spacing.S} ${Spacing.M}`, borderBottom: BORDER, textAlign: "left", verticalAlign: "top" };
const lowStyle: CSSProperties = { color: "var(--color-text-low-emphasis)" };

/** The page root: the Suite's page gutter, and the default text color, so plain text never takes the desk's inherited color. */
const rootStyle: CSSProperties = { ...pageStyle, color: "var(--color-text-default-on-light)" };

/** The page heading: the test's name, as the section's headline. */
const PageHeading = ({ name }: { name: string }) => (
  <div role="heading" aria-level={1}>
    <Headline size={HeadlineSize.M}>{name}</Headline>
  </div>
);

/** A rate's difference from the control and its verdict: text first; a significant verdict also gets a success or warning status. */
const Verdict = ({ metric, comparison, locale }: { metric: RateMetric; comparison: Comparison; locale: string | undefined }) => {
  const tone = verdictTone(metric, comparison.verdict);
  const label = verdictText(metric, comparison.verdict);
  return (
    <Stack spacing={Spacing.XXS}>
      <span style={{ fontVariantNumeric: "tabular-nums" }}>{pointsText(comparison.differencePoints, locale)}</span>
      {/* The block wrapper keeps the status at its own width: stretched by the Stack, the kit centers its label. Size XS drops its padding,
          so the label lines up with the text above. */}
      {tone === "good" ? (
        <div>
          <SimpleStatusSuccess content={{ label }} size={SimpleStatusSize.XS} />
        </div>
      ) : tone === "bad" ? (
        <div>
          <SimpleStatusWarning content={{ label }} size={SimpleStatusSize.XS} />
        </div>
      ) : (
        <span style={lowStyle}>{label}</span>
      )}
    </Stack>
  );
};

/** The comparison's rows, in the brief's order. */
const metricRows = (locale: string | undefined): MetricRow[] => {
  const rate = (metric: RateMetric, value: (variant: ResultsVariant) => number | null) => (variant: ResultsVariant) => (
    <Stack spacing={Spacing.XXS}>
      <span style={{ fontVariantNumeric: "tabular-nums" }}>{formatRate(value(variant), locale)}</span>
      {variant[metric] && <Verdict metric={metric} comparison={variant[metric]!} locale={locale} />}
    </Stack>
  );
  return [
    { id: "searches", label: text("lucenesuite.client.tests.results.metric.searches"), cell: (variant) => formatCount(variant.searches, locale) },
    { id: "sessiondays", label: text("lucenesuite.client.tests.results.metric.sessiondays"), cell: (variant) => formatCount(variant.sessionDays, locale) },
    {
      id: "clickthrough",
      label: text("lucenesuite.client.tests.results.metric.clickthrough"),
      explanation: text("lucenesuite.client.tests.results.metric.clickthrough.explain"),
      cell: rate("clickThrough", (variant) => variant.clickThroughRate),
    },
    {
      id: "noresult",
      label: text("lucenesuite.client.tests.results.metric.noresult"),
      explanation: text("lucenesuite.client.tests.results.metric.noresult.explain"),
      cell: rate("noResult", (variant) => variant.noResultRate),
    },
    {
      id: "conversion",
      label: text("lucenesuite.client.tests.results.metric.conversion"),
      explanation: text("lucenesuite.client.tests.results.metric.conversion.explain"),
      cell: rate("conversion", (variant) => variant.conversionRate),
    },
    {
      id: "position",
      label: text("lucenesuite.client.tests.results.metric.position"),
      explanation: text("lucenesuite.client.tests.results.metric.position.explain"),
      cell: (variant, control) => (
        <Stack spacing={Spacing.XXS}>
          <span style={{ fontVariantNumeric: "tabular-nums" }}>{formatPosition(variant.averageClickPosition, locale)}</span>
          {variant.key !== CONTROL && (
            <>
              <span style={{ fontVariantNumeric: "tabular-nums" }}>
                {positionsText(
                  variant.averageClickPosition !== null && control?.averageClickPosition != null ? variant.averageClickPosition - control.averageClickPosition : null,
                  locale,
                )}
              </span>
              <span style={lowStyle}>{text("lucenesuite.client.tests.results.nottested")}</span>
            </>
          )}
        </Stack>
      ),
    },
  ];
};

/** A metric's name with its explanation as an info icon's tooltip and as visually hidden text. */
const MetricLabel = ({ row }: { row: MetricRow }) => (
  <span style={{ display: "inline-flex", alignItems: "center", gap: Spacing.XS }}>
    {row.label}
    {row.explanation && (
      <>
        <Tooltip tooltipText={row.explanation}>
          <span aria-hidden="true" style={{ display: "inline-flex" }}>
            <Icon name="xp-i-circle" />
          </span>
        </Tooltip>
        <span style={visuallyHidden}>{row.explanation}</span>
      </>
    )}
  </span>
);

/**
 * One variant's Apply button, disabled with the missing permissions as its reason.
 * @param missing The names of the permissions the user lacks to apply it; empty when allowed.
 * @param onOpen Opens the Apply dialog; gets the button, which takes focus back when the dialog closes.
 */
const ApplyButton = ({
  variant,
  missing,
  locale,
  onOpen,
}: {
  variant: ResultsVariant;
  missing: readonly string[];
  locale: string | undefined;
  onOpen: (button: HTMLButtonElement | null) => void;
}) => {
  const button = useRef<HTMLButtonElement>(null);
  const reasonId = useId();
  const disabled = missing.length > 0;
  return (
    <TooltipButton tooltip={disabled ? requiresText(missing, locale) : ""} reasonId={reasonId} disabled={disabled} buttonRef={button}>
      <Button
        label={text("lucenesuite.client.tests.results.apply", { key: keyLabel(variant.key), name: variant.name ?? "" })}
        color={ButtonColor.Secondary}
        disabled={disabled}
        buttonRef={button}
        onClick={() => onOpen(button.current)}
      />
    </TooltipButton>
  );
};

/**
 * A test's Results page: the run, who is counted, what changed since the start, the progress toward the minimum sample, each variant
 * against the control, and Apply or Stop. Never names an overall winner; verdicts come from the server's significance test.
 */
export const TestResultsTemplate = (props: TestResultsProps) => {
  const run = usePageCommand();
  const navigate = useNavigate();
  const location = useLocation();
  const { uiLocale: locale } = useGlobalization();
  const [report, setReport] = useState<ResultsReport>();
  const [failed, setFailed] = useState(false);
  const [loading, setLoading] = useState(true);
  const [narrow, setNarrow] = useState(false);
  const [applying, setApplying] = useState<ResultsVariant | null>(null);
  const [stopping, setStopping] = useState(false);
  const [busy, setBusy] = useState(false);
  const [dialogFailed, setDialogFailed] = useState(false);
  const [answer, setAnswer] = useState<string | null>(null);
  const opener = useRef<HTMLElement | null>(null);
  const stopButton = useRef<HTMLButtonElement>(null);
  const observer = useRef<ResizeObserver>();

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const loaded = await run<ResultsReport>("Load");
      setFailed(loaded === undefined);
      if (loaded) {
        setReport(loaded);
      }
    } catch {
      setFailed(true);
    } finally {
      setLoading(false);
    }
  }, [run]);

  useEffect(() => {
    void load();
  }, [load]);

  // The table needs room for a column per variant; a narrow page shows a card per variant instead.
  const measure = useCallback((element: HTMLDivElement | null) => {
    observer.current?.disconnect();
    if (element) {
      observer.current = new ResizeObserver(([entry]) => setNarrow(entry.contentRect.width < NARROW_WIDTH));
      observer.current.observe(element);
    }
  }, []);

  const command = async (name: "Apply" | "StopTest", data: object) => {
    setBusy(true);
    setDialogFailed(false);
    let result: TestCommandResult | undefined;
    try {
      // A success navigates to the reloaded page; anything else answers here.
      result = await run<TestCommandResult, object>(name, data);
    } catch {
      result = undefined;
    } finally {
      setBusy(false);
    }
    if (result?.reload) {
      setAnswer(result.alert ?? null);
      setApplying(null);
      setStopping(false);
    } else if (name === "Apply") {
      // No answer, or an empty one: the changes could not be applied, and the dialog stays open to try again.
      setDialogFailed(true);
    } else {
      setStopping(false);
    }
  };

  const open = (button: HTMLElement | null) => {
    opener.current = button;
    setDialogFailed(false);
  };

  if (report === undefined) {
    return (
      <div style={rootStyle}>
        {failed ? (
          <LoadFailed subject="testResults" stale={false} inProgress={loading} onRetry={() => void load()} />
        ) : (
          <Loading label={text("lucenesuite.client.tests.results.loading")} />
        )}
      </div>
    );
  }

  if (report.missing) {
    return (
      <div style={rootStyle}>
        <NotificationBarAlert>{text("lucenesuite.client.tests.results.missing")}</NotificationBarAlert>
      </div>
    );
  }

  if (report.status === "Draft") {
    return (
      <div style={rootStyle}>
        <Stack spacing={Spacing.M}>
          <PageHeading name={report.name} />
          <strong>{text("lucenesuite.client.tests.results.draft.title")}</strong>
          <span>{text("lucenesuite.client.tests.results.draft.text")}</span>
          <div>
            <Button
              label={text("lucenesuite.client.tests.results.opensettings")}
              color={ButtonColor.Secondary}
              onClick={() => navigate(adminHref(props.settingsPath, location.pathname))}
            />
          </div>
        </Stack>
      </div>
    );
  }

  const control = report.variants.find((variant) => variant.key === CONTROL);
  const others = report.variants.filter((variant) => variant.key !== CONTROL);
  const rows = metricRows(locale);
  const ending = report.status === "Running" || report.status === "Stopped";
  const can = props;
  const stale = failed;

  return (
    <div ref={measure} style={rootStyle}>
      <Stack spacing={Spacing.XL}>
        <Stack spacing={Spacing.S}>
          <PageHeading name={report.name} />
          <span style={lowStyle}>{headerLine(report)}</span>
        </Stack>
        {failed && <LoadFailed subject="testResults" stale inProgress={loading} onRetry={() => void load()} />}
        {/* The last loaded results stay while a reload failed, faded as in Search reports. */}
        <div style={{ opacity: stale ? STALE_OPACITY : 1 }}>
          <Stack spacing={Spacing.XL}>
            <Callout type={CalloutType.QuickTip} placement={CalloutPlacementType.OnDesk}>
              {countedText(report, locale)}
            </Callout>
            {report.warnings.map((warning) => (
              <NotificationBarWarning key={warning}>{warning}</NotificationBarWarning>
            ))}
            {report.countsUpTo === null ? (
              <span>{text("lucenesuite.client.tests.results.nocounts")}</span>
            ) : (
              <>
                <Card headline={<SectionTitle title={text("lucenesuite.client.tests.results.sample.title")} />}>
                  <Stack spacing={Spacing.M}>
                    {others.map((variant) => {
                      const progress = sampleProgress(variant.searches, report.minSearches, locale);
                      return (
                        <div key={variant.key} style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: `${Spacing.S} ${Spacing.L}` }}>
                          <span style={{ flex: "1 1 12rem", minWidth: 0 }}>{variantName(variant.key, variant.name)}</span>
                          <div style={{ flex: "2 1 12rem", minWidth: 0 }} aria-hidden="true">
                            <ProgressBar completed={progress.completed} />
                          </div>
                          <span style={{ flex: "0 0 auto", fontVariantNumeric: "tabular-nums" }}>{progress.label}</span>
                        </div>
                      );
                    })}
                    <span>{daysProgress(report.fullDays, report.minFullDays)}</span>
                    <span style={lowStyle}>
                      {text("lucenesuite.client.tests.results.sample.text", { searches: formatCount(report.minSearches, locale), days: report.minFullDays })}
                    </span>
                  </Stack>
                </Card>
                <Card headline={<SectionTitle title={text("lucenesuite.client.tests.results.compare.title")} />}>
                  <Stack spacing={Spacing.M}>
                    {narrow ? (
                      // One table per variant, the metrics as rows, the control's value first as in the wide table.
                      others.map((variant) => (
                        <table key={variant.key} style={{ width: "100%", borderCollapse: "collapse" }}>
                          <caption style={{ textAlign: "left", fontWeight: 600, paddingBottom: Spacing.S }}>{variantName(variant.key, variant.name)}</caption>
                          <thead>
                            <tr>
                              <th scope="col" style={cellStyle}>
                                <span style={visuallyHidden}>{text("lucenesuite.client.tests.results.metric")}</span>
                              </th>
                              <th scope="col" style={cellStyle}>
                                {variantName(CONTROL, null)}
                              </th>
                              <th scope="col" style={cellStyle}>
                                {variantName(variant.key, variant.name)}
                              </th>
                            </tr>
                          </thead>
                          <tbody>
                            {rows.map((row) => (
                              <tr key={row.id}>
                                <th scope="row" style={{ ...cellStyle, fontWeight: 400 }}>
                                  <MetricLabel row={row} />
                                </th>
                                <td style={cellStyle}>{control ? row.cell(control, control) : null}</td>
                                <td style={cellStyle}>{row.cell(variant, control)}</td>
                              </tr>
                            ))}
                          </tbody>
                        </table>
                      ))
                    ) : (
                      <table style={{ width: "100%", borderCollapse: "collapse" }}>
                        <thead>
                          <tr>
                            <th scope="col" style={cellStyle}>
                              <span style={visuallyHidden}>{text("lucenesuite.client.tests.results.metric")}</span>
                            </th>
                            {report.variants.map((variant) => (
                              <th key={variant.key} scope="col" style={cellStyle}>
                                {variantName(variant.key, variant.name)}
                              </th>
                            ))}
                          </tr>
                        </thead>
                        <tbody>
                          {rows.map((row) => (
                            <tr key={row.id}>
                              <th scope="row" style={{ ...cellStyle, fontWeight: 400 }}>
                                <MetricLabel row={row} />
                              </th>
                              {report.variants.map((variant) => (
                                <td key={variant.key} style={cellStyle}>
                                  {row.cell(variant, control)}
                                </td>
                              ))}
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    )}
                    <span style={lowStyle}>{significanceNote(others.length)}</span>
                    <span style={lowStyle}>{text("lucenesuite.client.tests.results.countsupto", { day: report.countsUpTo })}</span>
                  </Stack>
                </Card>
              </>
            )}
            {ending && (
              <Card headline={<SectionTitle title={text("lucenesuite.client.tests.results.end.title")} />}>
                <Stack spacing={Spacing.M}>
                  <span>{text("lucenesuite.client.tests.results.end.text")}</span>
                  {/* Stays mounted so the answer of Apply or Stop is announced. */}
                  <div aria-live="polite">
                    {answer && (
                      <NotificationBarAlert
                        actions={
                          <Button label={text("lucenesuite.client.rules.reload")} size={ButtonSize.S} color={ButtonColor.Secondary} onClick={() => window.location.reload()} />
                        }
                      >
                        {answer}
                      </NotificationBarAlert>
                    )}
                  </div>
                  <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.M }}>
                    {/* Every Apply button is secondary, so no variant looks recommended. */}
                    {others
                      .filter((variant) => variant.name !== null)
                      .map((variant) => (
                        <ApplyButton
                          key={variant.key}
                          variant={variant}
                          missing={missingForApply(variant, can)}
                          locale={locale}
                          onOpen={(button) => {
                            open(button);
                            setApplying(variant);
                          }}
                        />
                      ))}
                    {report.status === "Running" && (
                      <Button
                        label={text("lucenesuite.client.tests.stop")}
                        color={ButtonColor.Tertiary}
                        disabled={!can.canManageTests}
                        buttonRef={stopButton}
                        onClick={() => {
                          open(stopButton.current);
                          setStopping(true);
                        }}
                      />
                    )}
                    {!can.canManageTests && <span style={lowStyle}>{text("lucenesuite.client.common.requires.managetests")}</span>}
                  </div>
                </Stack>
              </Card>
            )}
          </Stack>
        </div>
      </Stack>
      <Dialog
        isOpen={applying !== null}
        headline={
          applying ? text("lucenesuite.client.tests.apply.headline", { key: keyLabel(applying.key), name: applying.name ?? "", index: props.indexName }) : ""
        }
        headerCloseButton={{ tooltipText: text("lucenesuite.client.common.close") }}
        isDismissable={!busy}
        shouldReturnFocusAfterClose
        onClose={() => setApplying(null)}
        onAfterClose={() => opener.current?.focus()}
        cancelAction={{ label: text("lucenesuite.client.common.cancel"), onClick: () => setApplying(null), disabled: busy }}
        confirmAction={{
          label: applying ? text("lucenesuite.client.tests.apply.confirm", { key: keyLabel(applying.key) }) : "",
          onClick: () => applying && void command("Apply", { variantKey: applying.key, version: report.version }),
          inProgress: busy,
        }}
      >
        {applying && (
          <Stack spacing={Spacing.M}>
            {dialogFailed && <NotificationBarAlert>{text("lucenesuite.client.tests.apply.failed", { key: keyLabel(applying.key) })}</NotificationBarAlert>}
            {applyEvidence(applying) && <span>{applyEvidence(applying)}</span>}
            <span>{text("lucenesuite.client.tests.apply.changes")}</span>
            {applying.changes.length > 0 ? (
              <ul style={{ margin: 0, paddingLeft: Spacing.XL }}>
                {applying.changes.map((change) => (
                  <li key={change}>{change}</li>
                ))}
              </ul>
            ) : (
              <span style={lowStyle}>{text("lucenesuite.client.tests.apply.nochanges")}</span>
            )}
            <span>{text("lucenesuite.client.tests.apply.ends")}</span>
          </Stack>
        )}
      </Dialog>
      <Dialog
        isOpen={stopping}
        headline={text("lucenesuite.client.tests.stop.headline", { name: report.name })}
        headerCloseButton={{ tooltipText: text("lucenesuite.client.common.close") }}
        isDismissable={!busy}
        shouldReturnFocusAfterClose
        onClose={() => setStopping(false)}
        onAfterClose={() => opener.current?.focus()}
        cancelAction={{ label: text("lucenesuite.client.tests.keeprunning"), onClick: () => setStopping(false), disabled: busy }}
        confirmAction={{ label: text("lucenesuite.client.tests.stop"), onClick: () => void command("StopTest", { version: report.version }), destructive: true, inProgress: busy }}
      >
        {text("lucenesuite.client.tests.stop.text")}
      </Dialog>
    </div>
  );
};
