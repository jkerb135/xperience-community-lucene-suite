import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import { useGlobalization, usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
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
  MenuItem,
  NotificationBarWarning,
  Select,
  SidePanel,
  SidePanelSize,
  Spacing,
  Spinner,
  Stack,
  Switch,
  SwitchSize,
  Tag,
  TextWithLabel,
} from "@kentico/xperience-admin-components";
import {
  formatScore,
  humanizeFieldName,
  latestRequest,
  mergeSelectedIntoFacets,
  pinHideReason,
  pinningRuleName,
  toggleSelection,
  visibleValues,
  type FacetSelection,
  type FiredRule,
} from "./state";
import { defaultSides, searchArguments, simulatedMember, type AssumedCondition, type Hit, type SearchResult, type SearchSteps, type ViewedVariant } from "./compare";
import type { AssumeChoices } from "./AssumePanel";
import { AssumedRow } from "./AssumedRow";
import { COMPARE_DEFAULT_ROWS, CompareView } from "./CompareView";
import type { ContactGroupsState, GroupChoices } from "./ContactGroupsPanel";
import { ViewToggle, type View } from "./ViewToggle";
import { VisitorRow } from "./VisitorRow";
import { DeveloperFiltersPanel } from "./DeveloperFiltersPanel";
import {
  hasDeveloperFilters,
  noDeveloperFilters,
  searchAfterFilterChange,
  sortLabel,
  tagLabel,
  withoutRow,
  withoutSort,
  type DeveloperFilters,
} from "./filters";
import { ResultsView } from "./ResultsView";
import { fieldText, type OpenHit } from "./ResultParts";
import { clear, peek, peekLanguage } from "../reports/handoff";
import { ALL_LANGUAGES, languageFromValue, languageHint, languageValue, type LanguageChoice } from "../reports/report";
import { ItemActions } from "../reports/ItemActions";
import { openerOrFallback, returnFocus } from "./focus";
import { pageStyle } from "../layout";
import { usePageCommand } from "../rules/shared";
import type { RuleType } from "../rules/ruleTypes";
import { CONTROL, keyLabel } from "../tests/variants.ts";
import { formatCount, text } from "../text.ts";

interface QueryTesterProps {
  readonly isFaceted: boolean;
  readonly pageSize: number;
  readonly maxResultWindow: number;
  readonly keyFields: string[];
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
  /** Most conditions the visitor can be assumed to meet (server limit). */
  readonly maxAssumedConditions: number;
  /** Most member roles of an assumed Member is in role condition. */
  readonly maxMemberRoles: number;
  readonly canManageRules: boolean;
  readonly canManageSynonyms: boolean;
  readonly ruleCreatePath: string;
  readonly synonymCreatePath: string;
  /** The index's languages with their display names when it lists several; empty hides the language choice. */
  readonly languages: readonly LanguageChoice[];
  /** The index's running A/B test, whose variants the Test variant choice offers; null when none runs. */
  readonly runningTest: TestChoice | null;
}

/** An A/B test whose variants the tester can search as (QueryTesterTest). */
interface TestChoice {
  readonly testId: number;
  readonly name: string;
  /** The control first. */
  readonly variants: readonly { readonly key: string; readonly name: string }[];
}

/** The Test variant choice's value for searching the index as it is. */
const NO_VARIANT = "none";

/** A test variant as the Test variant choice's value: "testId:key". */
const variantValue = (variant: ViewedVariant | null) => (variant === null ? NO_VARIANT : `${variant.testId}:${variant.key}`);

/** The variant a Test variant value or a View as variant handoff ("testId:key") names; null for none. */
const variantFromValue = (value: string | null): ViewedVariant | null => {
  const [id, key] = value === null || value === NO_VARIANT ? [] : value.split(":");
  return id && key ? { testId: Number(id), key } : null;
};

interface OpenDetail {
  readonly hit: Hit;
  readonly firedRules: readonly FiredRule[];
  /** The query the hit was found with. */
  readonly query: string;
  /** Finds the element that gets focus when the panel closes; null when neither the title nor its table is left. */
  readonly returnTo: () => HTMLElement | null;
}

interface SearchArgs {
  readonly query: string;
  readonly page: number;
  readonly facets: FacetSelection;
  readonly size: number;
}

const collapsedFacetValues = 5;
const STEP_SWITCHES: readonly { readonly step: keyof SearchSteps; readonly label: string }[] = [
  {
    step: "applyRules",
    get label() {
      return text("lucenesuite.client.querytester.apply.rules");
    },
  },
  {
    step: "applySynonyms",
    get label() {
      return text("lucenesuite.client.querytester.apply.synonyms");
    },
  },
  {
    step: "applyStopwords",
    get label() {
      return text("lucenesuite.client.querytester.apply.stopwords");
    },
  },
  {
    step: "applyTypoTolerance",
    get label() {
      return text("lucenesuite.client.querytester.apply.typotolerance");
    },
  },
];

// Module-level so the callback ref is stable: it focuses a panel's content once, when it mounts.
const focusOnMount = (element: HTMLElement | null) => element?.focus();

/**
 * The query tester page: what is searched (query, visitor, filters, switches) and the Results or Compare view of it.
 * Holds the state both views share, so switching between them loses nothing.
 */
export const QueryTesterTemplate = ({
  isFaceted,
  pageSize: defaultPageSize,
  maxResultWindow,
  keyFields,
  draftSupported,
  indexSettingsPath,
  typoToleranceEnabled,
  indexFields,
  fieldsReadable,
  maxFilters,
  maxAssumedConditions,
  maxMemberRoles,
  canManageRules,
  canManageSynonyms,
  ruleCreatePath,
  synonymCreatePath,
  languages,
  runningTest,
}: QueryTesterProps) => {
  const { uiLocale: locale } = useGlobalization();
  const { executeCommand } = usePageCommandProvider();
  const run = usePageCommand();
  const [request] = useState(latestRequest);
  // A query handed over by a Search reports row action is searched on arrival (untracked like every tester search).
  const [handedQuery] = useState(() => peek("queryTester", window.location.pathname));
  // Unsaved field weights handed over by Index settings open Compare mode; they live in this page's state only.
  const [handedDraft] = useState(() => peek("queryTesterDraft", window.location.pathname));
  // A report filtered to a language hands it over with the query; a language this index does not list searches every language.
  const [language, setLanguage] = useState<string | null>(() => {
    const handed = peekLanguage("queryTester", window.location.pathname)?.toLowerCase();
    return languages.find((choice) => choice.name.toLowerCase() === handed)?.name ?? null;
  });
  // The ref lets search() read the latest language without a stale closure.
  const languageRef = useRef(language);
  // View as variant names a test and variant; its test (a Draft or the running one) is loaded below, and the page opens in Compare.
  const [handedVariant] = useState(() => variantFromValue(peek("queryTesterVariant", window.location.pathname)));
  // The test the Test variant choice offers: the handed one once loaded, else the running test; a Draft is offered only when handed.
  const [test, setTest] = useState<TestChoice | null>(runningTest ?? null);
  const [variant, setVariant] = useState<ViewedVariant | null>(null);
  const variantRef = useRef(variant);
  const [query, setQuery] = useState(handedQuery ?? "");
  const [submittedQuery, setSubmittedQuery] = useState(handedQuery ?? "");
  // Page and size describe the rows on screen: both are committed only with a successful result.
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(defaultPageSize);
  const lastSearch = useRef<SearchArgs>(undefined);
  const [selection, setSelection] = useState<FacetSelection>({});
  // The refs let search() read the latest switches and contact groups without a stale closure.
  const [steps, setSteps] = useState<SearchSteps>({ applyRules: true, applySynonyms: true, applyStopwords: true, applyTypoTolerance: typoToleranceEnabled });
  const stepsRef = useRef(steps);
  const [result, setResult] = useState<SearchResult>();
  // The query `result` was searched with; the submitted one can already be newer.
  const [resultQuery, setResultQuery] = useState("");
  // The switches `result` was searched with; those on screen can already be newer.
  const [resultSteps, setResultSteps] = useState<SearchSteps>(steps);
  const [failed, setFailed] = useState(false);
  const [failures, setFailures] = useState(0);
  const [inProgress, setInProgress] = useState(false);
  const [expandedFacets, setExpandedFacets] = useState<Record<string, boolean>>({});
  const [detail, setDetail] = useState<OpenDetail>();
  const [view, setView] = useState<View>(handedDraft !== null || handedVariant !== null ? "compare" : "results");
  const compare = view === "compare";
  const [groups, setGroups] = useState<ContactGroupsState | null>();
  const [draft, setDraft] = useState<FacetSelection>();
  // Contact groups of the visitor both views search as; a Compare column can set its own.
  const [contactGroups, setContactGroups] = useState<readonly string[]>([]);
  const contactGroupsRef = useRef(contactGroups);
  // Conditions the visitor both views search as is assumed to meet; a Compare column can set its own.
  const [assumed, setAssumed] = useState<readonly AssumedCondition[]>([]);
  const assumedRef = useRef(assumed);
  const [ruleTypes, setRuleTypes] = useState<readonly RuleType[] | null>();
  // Compare's column settings live here, so they survive a switch to Results and back.
  // A handed-over draft starts on for Tuned, unless the host's query factory would ignore it.
  // A handed variant compares like a draft: both columns search as a visitor does, so the variant's changes are the only difference.
  const [sides, setSides] = useState(() => defaultSides(handedDraft !== null || handedVariant !== null, draftSupported && handedDraft !== null, typoToleranceEnabled));
  const [compareRows, setCompareRows] = useState(COMPARE_DEFAULT_ROWS);
  // Developer filters and sort apply to every search of both views; the ref lets search() read the latest without a stale closure.
  const [developer, setDeveloper] = useState<DeveloperFilters>(noDeveloperFilters);
  const developerRef = useRef<DeveloperFilters>(noDeveloperFilters);
  const [developerDraft, setDeveloperDraft] = useState<DeveloperFilters>();
  const developerButton = useRef<HTMLButtonElement>(null);
  const developerOpener = useRef<HTMLElement | null>(null);
  const filterButton = useRef<HTMLButtonElement>(null);
  const queryInput = useRef<HTMLInputElement>(null);
  // The Filter button or the chip that opened the panel.
  const filterOpener = useRef<HTMLElement | null>(null);

  const search = useCallback(
    async (searchQuery: string, searchPage: number, facets: FacetSelection, size: number) => {
      lastSearch.current = { query: searchQuery, page: searchPage, facets, size };
      setInProgress(true);
      const sentSteps = stepsRef.current;
      const { latest, value } = await request((abort) =>
        executeCommand<
          SearchResult,
          object
        >(
          "Search",
          searchArguments(
            { query: searchQuery, page: searchPage, pageSize: size, facets },
            sentSteps,
            contactGroupsRef.current,
            developerRef.current,
            languageRef.current,
            variantRef.current,
            assumedRef.current,
          ),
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
        setResultQuery(searchQuery);
        setResultSteps(sentSteps);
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

  /** Sets the test variant both views search as and searches again from page 1; null searches the index as it is. */
  const chooseVariant = useCallback(
    (next: ViewedVariant | null) => {
      variantRef.current = next;
      setVariant(next);
      const last = lastSearch.current;
      void search(last?.query ?? "", 1, last?.facets ?? {}, last?.size ?? defaultPageSize);
    },
    [search, defaultPageSize],
  );

  // Loads the handed test once; a test that can no longer be viewed (ended, deleted) leaves the choice on None.
  const handedLoading = useRef(false);
  useEffect(() => {
    if (handedVariant === null || handedLoading.current) {
      return;
    }
    handedLoading.current = true;
    clear("queryTesterVariant", window.location.pathname);
    void (async () => {
      let handed: TestChoice | null = null;
      try {
        handed = (await run<{ test: TestChoice | null }, { testId: number }>("HandedTest", { testId: handedVariant.testId }))?.test ?? null;
      } catch {
        handed = null;
      }
      if (handed?.variants.some((choice) => choice.key === handedVariant.key)) {
        setTest(handed);
        chooseVariant(handedVariant);
      }
    })();
  }, [run, handedVariant, chooseVariant]);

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

  /** Turns typo tolerance on for the tester's searches and searches again; focus moves to the query box because the clicked button disappears. */
  const turnOnTypoTolerance = () => {
    queryInput.current?.focus();
    toggleStep("applyTypoTolerance", true);
  };

  /** Sets the visitor both views search as and searches again from page 1, since other rules can apply. */
  const changeContactGroups = (next: readonly string[]) => {
    contactGroupsRef.current = next;
    setContactGroups(next);
    void search(submittedQuery, 1, selection, pageSize);
  };

  /** Sets the conditions the visitor both views search as is assumed to meet and searches again from page 1, since other rules can apply. */
  const changeAssumed = (next: readonly AssumedCondition[]) => {
    assumedRef.current = next;
    setAssumed(next);
    void search(submittedQuery, 1, selection, pageSize);
  };

  /** Sets the language both views search and searches again from page 1, since the hits, facet counts and pins change with it. */
  const changeLanguage = (value: string | undefined) => {
    if (!value) {
      return;
    }
    const chosen = languageFromValue(value);
    languageRef.current = chosen.kind === "language" ? (chosen.name ?? null) : null;
    setLanguage(languageRef.current);
    void search(submittedQuery, 1, selection, pageSize);
  };

  const changeVariant = (value: string | undefined) => {
    if (value) {
      chooseVariant(variantFromValue(value));
    }
  };

  /** Loads the site's contact groups for the contact groups panels; a failure leaves null, which the panel reports. */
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

  /** Loads the condition types the Assume visitor panels offer; a failure leaves null, which the panel reports with Retry. */
  const loadRuleTypes = () => {
    void (async () => {
      setRuleTypes(undefined);
      try {
        setRuleTypes((await executeCommand<{ types: RuleType[] }, void>("RuleTypes"))?.types ?? null);
      } catch {
        setRuleTypes(null);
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

  /** Opens a hit's details; stable, so the result tables keep their rows, and with them the focused title button. */
  // Compare searches the submitted query; Results shows the answer to the last successful search.
  const detailQuery = compare ? submittedQuery : resultQuery;
  const openHit = useCallback<OpenHit>((hit, firedRules, returnTo) => setDetail({ hit, firedRules, query: detailQuery, returnTo }), [detailQuery]);
  const actions = useMemo(
    () => ({ canManageRules, canManageSynonyms, ruleCreatePath, synonymCreatePath }),
    [canManageRules, canManageSynonyms, ruleCreatePath, synonymCreatePath],
  );

  // Every way the details close (its button, Esc, a click outside, a new result) returns focus to the title that opened them.
  // Nothing when another hit was opened meanwhile: its panel keeps the focus.
  const openDetail = useRef<OpenDetail>(undefined);
  useEffect(() => {
    openDetail.current = detail;
    if (detail) {
      return () => returnFocus(() => (openDetail.current ? null : (detail.returnTo() ?? queryInput.current)));
    }
  }, [detail]);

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
  const detailHit = detail?.hit;
  const facets = isFaceted ? mergeSelectedIntoFacets(result?.facets ?? [], selection) : [];
  const applied = Object.entries(selection).flatMap(([dimension, labels]) => labels.map((label) => ({ dimension, label })));
  const anyFilters = applied.length > 0 || hasDeveloperFilters(developer);
  const groupChoices: GroupChoices = { groups, onLoadGroups: loadGroups };
  const assumeChoices: AssumeChoices = { types: ruleTypes, onLoadTypes: loadRuleTypes, max: maxAssumedConditions, maxMemberRoles };

  return (
    <div style={pageStyle}>
      <Stack spacing={Spacing.XL}>
        <div role="heading" aria-level={1}>
          <Headline size={HeadlineSize.M}>{text("lucenesuite.client.querytester.heading")}</Headline>
        </div>
        {failed && (
          <Callout
            type={CalloutType.FriendlyWarning}
            placement={CalloutPlacementType.OnDesk}
            headline={text("lucenesuite.client.querytester.status.failed")}
            actionButton={<Button label={text("lucenesuite.client.common.tryagain")} color={ButtonColor.Secondary} disabled={inProgress} onClick={retry} />}
          >
            {text("lucenesuite.client.querytester.failed.text")}
          </Callout>
        )}
        {result?.error && (
          <Callout type={CalloutType.FriendlyWarning} placement={CalloutPlacementType.OnDesk} headline={text("lucenesuite.client.querytester.rejected")}>
            {result.error}
          </Callout>
        )}
        <div style={{ display: "flex", alignItems: "flex-start", gap: Spacing.M }}>
          <form onSubmit={submit} role="search" style={{ flex: 1, minWidth: 0 }}>
            <Input
              aria-label={text("lucenesuite.client.querytester.query")}
              inputRef={queryInput}
              placeholder={text("lucenesuite.client.querytester.query.placeholder")}
              actionElement={<Icon name="xp-magnifier" />}
              value={query}
              onChange={(e) => setQuery(e.target.value)}
            />
          </form>
          {isFaceted && (
            <Button
              label={text("lucenesuite.client.querytester.filter")}
              icon="xp-filter-1"
              color={ButtonColor.Secondary}
              badge={applied.length > 0}
              buttonRef={filterButton}
              onClick={openFilters}
            />
          )}
          <Button
            label={text("lucenesuite.client.filters.developer")}
            icon="xp-braces"
            color={ButtonColor.Secondary}
            badge={hasDeveloperFilters(developer)}
            buttonRef={developerButton}
            onClick={openDeveloperFilters}
          />
        </div>
        <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: `${Spacing.M} ${Spacing.XL}` }}>
          <VisitorRow
            id="visitor"
            caption={text("lucenesuite.client.querytester.visitor")}
            changeLabel={text("lucenesuite.client.querytester.visitor.change")}
            member={simulatedMember(assumed)}
            contactGroups={contactGroups}
            choices={groupChoices}
            onChange={changeContactGroups}
          />
          <AssumedRow
            id="visitor"
            caption={text("lucenesuite.client.assume.caption")}
            changeLabel={text("lucenesuite.client.assume.change.label")}
            assumed={assumed}
            choices={assumeChoices}
            onChange={changeAssumed}
          />
          {languages.length > 1 && (
            <div style={{ minWidth: "14rem" }}>
              <Select
                label={text("lucenesuite.client.common.language")}
                explanationText={languageHint()}
                value={languageValue(language === null ? ALL_LANGUAGES : { kind: "language", name: language })}
                onChange={changeLanguage}
              >
                <MenuItem primaryLabel={text("lucenesuite.client.common.language.all")} value={languageValue(ALL_LANGUAGES)} selected={language === null} />
                {languages.map((choice) => (
                  <MenuItem
                    key={choice.name}
                    primaryLabel={choice.displayName}
                    value={languageValue({ kind: "language", name: choice.name })}
                    selected={language === choice.name}
                  />
                ))}
              </Select>
            </div>
          )}
          {test !== null && (
            <div style={{ minWidth: "14rem" }}>
              <Select label={text("lucenesuite.client.querytester.variant")} value={variantValue(variant)} onChange={changeVariant}>
                <MenuItem primaryLabel={text("lucenesuite.client.querytester.variant.none")} value={NO_VARIANT} selected={variant === null} />
                {test.variants.map((choice) => {
                  const value = variantValue({ testId: test.testId, key: choice.key });
                  return (
                    <MenuItem
                      key={choice.key}
                      primaryLabel={
                        choice.key === CONTROL
                          ? text("lucenesuite.client.querytester.variant.control", { test: test.name, key: keyLabel(CONTROL) })
                          : text("lucenesuite.client.querytester.variant.option", { test: test.name, key: keyLabel(choice.key), name: choice.name })
                      }
                      value={value}
                      selected={variantValue(variant) === value}
                    />
                  );
                })}
              </Select>
            </div>
          )}
        </div>
        {anyFilters && (
          <Inline spacingX={Spacing.S} spacingY={Spacing.S}>
            <div style={{ display: "flex", alignItems: "center", height: "100%", color: "var(--color-text-low-emphasis)", whiteSpace: "nowrap" }}>
              {text("lucenesuite.client.querytester.applied")}
            </div>
            <Button
              label={text("lucenesuite.client.common.clearall")}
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
                tooltipText={row.access ? text("lucenesuite.client.filters.access.tooltip") : undefined}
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
        <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: `${Spacing.L} ${Spacing.XL}` }}>
          <ViewToggle view={view} onChange={setView} />
          {!compare && (
            <div role="group" aria-labelledby="search-steps" style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: `${Spacing.S} ${Spacing.L}` }}>
              <span id="search-steps" style={{ color: "var(--color-text-default-on-light)" }}>
                {text("lucenesuite.client.querytester.steps")}
              </span>
              {STEP_SWITCHES.map(({ step, label }) => (
                <Switch key={step} label={label} size={SwitchSize.M} value={steps[step]} onChange={(value) => toggleStep(step, value)} />
              ))}
            </div>
          )}
          {!compare && inProgress && hits.length > 0 && <Spinner />}
        </div>
        {!compare && result?.variantRankingFailed && variant && (
          <NotificationBarWarning>{text("lucenesuite.client.querytester.variant.rankingfailed", { key: keyLabel(variant.key) })}</NotificationBarWarning>
        )}
        {compare ? (
          <CompareView
            query={submittedQuery}
            selection={selection}
            developer={developer}
            titleField={firstField}
            groupChoices={groupChoices}
            assumeChoices={assumeChoices}
            onOpenHit={openHit}
            onRunSuggestion={runSuggestion}
            draft={handedDraft}
            draftSupported={draftSupported}
            indexSettingsPath={indexSettingsPath}
            sides={sides}
            onSidesChange={setSides}
            sharedGroups={contactGroups}
            sharedAssumed={assumed}
            language={language}
            rows={compareRows}
            onRowsChange={setCompareRows}
            variant={variant && { ...variant, name: test?.variants.find((choice) => choice.key === variant.key)?.name ?? "" }}
          />
        ) : (
          <ResultsView
            result={result}
            query={resultQuery}
            actions={actions}
            resultSteps={resultSteps}
            inProgress={inProgress}
            failed={failed}
            failures={failures}
            page={page}
            pageSize={pageSize}
            defaultPageSize={defaultPageSize}
            maxResultWindow={maxResultWindow}
            keyFields={keyFields}
            developer={developer}
            facetsApplied={applied.length > 0}
            onClearFilters={anyFilters ? clearAllFilters : undefined}
            indexSettingsPath={indexSettingsPath}
            onOpenHit={openHit}
            onRunSuggestion={runSuggestion}
            onTurnOnTypoTolerance={turnOnTypoTolerance}
            onPage={(p, size) => void search(submittedQuery, p, selection, size)}
          />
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
          headline={text("lucenesuite.client.filters.filters")}
          size={SidePanelSize.Stackable}
          isVisible={draft !== undefined}
          tooltips={{ close: text("lucenesuite.client.common.close") }}
          onClose={() => closeFilters(false)}
          footer={
            <div style={{ display: "flex", justifyContent: "space-between", width: "100%" }}>
              <Button
                label={text("lucenesuite.client.common.clearall")}
                icon="xp-times-circle"
                destructive
                color={ButtonColor.Secondary}
                onClick={() => setDraft({})}
              />
              <Inline spacingX={Spacing.S}>
                <Button label={text("lucenesuite.client.common.cancel")} color={ButtonColor.Secondary} onClick={() => closeFilters(false)} />
                <Button label={text("lucenesuite.client.common.apply")} color={ButtonColor.Primary} onClick={() => closeFilters(true)} />
              </Inline>
            </div>
          }
        >
          {draft && (
            <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
              <Stack spacing={Spacing.XL}>
                {facets.length === 0 && <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.querytester.nofacets")}</span>}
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
                            label={text("lucenesuite.client.common.labelcount", { label: value.label, number: formatCount(value.count, locale) })}
                            checked={selected.includes(value.label)}
                            onChange={(_, checked) => setDraft(toggleSelection(draft, facet.dimension, value.label, checked))}
                          />
                        ))}
                        {facet.values.length > collapsedFacetValues && (
                          <div>
                            <Button
                              label={expanded ? text("lucenesuite.client.querytester.showless") : text("lucenesuite.client.querytester.showmore")}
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
          headline={(detailHit && firstField && fieldText(detailHit, firstField)) || detailHit?.itemGuid || text("lucenesuite.client.querytester.document")}
          size={SidePanelSize.Stackable}
          isVisible={detailHit !== undefined}
          tooltips={{ close: text("lucenesuite.client.common.close") }}
          onClose={() => setDetail(undefined)}
          footer={
            detail && (
              <ItemActions
                labeled
                itemGuid={detail.hit.itemGuid ?? ""}
                name={text("lucenesuite.client.items.name", {
                  title: (firstField && fieldText(detail.hit, firstField)) || detail.hit.itemGuid || text("lucenesuite.client.querytester.thisdocument"),
                })}
                reason={pinHideReason(detail.hit.itemGuid, detail.query, canManageRules)}
                ruleCreatePath={ruleCreatePath}
                query={detail.query}
              />
            )
          }
        >
          {detailHit && (
            <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
              <Stack spacing={Spacing.M}>
                <TextWithLabel label={text("lucenesuite.client.querytester.itemguid")} value={detailHit.itemGuid ?? text("lucenesuite.client.querytester.none")} />
                {pinningRuleName(detailHit, detail.firedRules) !== null && (
                  <TextWithLabel label={text("lucenesuite.client.querytester.pinnedby.label")} value={pinningRuleName(detailHit, detail.firedRules) ?? ""} />
                )}
                <TextWithLabel label={text("lucenesuite.client.querytester.score")} value={formatScore(detailHit.score, locale)} />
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
