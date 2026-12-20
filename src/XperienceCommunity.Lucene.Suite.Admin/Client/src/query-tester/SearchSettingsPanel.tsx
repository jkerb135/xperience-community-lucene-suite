import type { ReactNode } from "react";
import {
  Button,
  ButtonColor,
  Headline,
  HeadlineSize,
  Inline,
  MenuItem,
  Select,
  SidePanel,
  SidePanelSize,
  Spacing,
  Stack,
  Switch,
  SwitchSize,
} from "@kentico/xperience-admin-components";
import { simulatedMember, type SearchSteps, type SideSettings, type Sides } from "./compare";
import type { AssumeChoices } from "./AssumePanel";
import type { AccessFilter } from "./access";
import { AssumedAccessFields } from "./AccessRules";
import { AssumedRow } from "./AssumedRow";
import type { GroupChoices } from "./ContactGroupsPanel";
import { VisitorRow } from "./VisitorRow";
import { canApply, withSide, type SearchSettings, type SettingsDraft } from "./settings";
import { ALL_LANGUAGES, languageFromValue, languageHint, languageValue, type LanguageChoice } from "../reports/report";
import { CONTROL, keyLabel } from "../tests/variants.ts";
import { text } from "../text.ts";

/** An A/B test whose variants the tester can search as (QueryTesterTest). */
export interface TestChoice {
  readonly testId: number;
  readonly name: string;
  /** The control first. */
  readonly variants: readonly { readonly key: string; readonly name: string }[];
}

/** The Test variant choice's value for searching the index as it is. */
export const NO_VARIANT = "none";

/** A test variant as the Test variant choice's value: "testId:key". */
const variantValue = (variant: SearchSettings["variant"]) => (variant === null ? NO_VARIANT : `${variant.testId}:${variant.key}`);

/** The variant a Test variant value or a View as variant handoff ("testId:key") names; null for none. */
export const variantFromValue = (value: string | null): SearchSettings["variant"] => {
  const [id, key] = value === null || value === NO_VARIANT ? [] : value.split(":");
  return id && key ? { testId: Number(id), key } : null;
};

/** The step switches with their labels, in the order the server runs them. */
const STEP_SWITCHES = (): readonly { readonly step: keyof SearchSteps; readonly label: string }[] => [
  { step: "applyRules", label: text("lucenesuite.client.querytester.apply.rules") },
  { step: "applySynonyms", label: text("lucenesuite.client.querytester.apply.synonyms") },
  { step: "applyStopwords", label: text("lucenesuite.client.querytester.apply.stopwords") },
  { step: "applyTypoTolerance", label: text("lucenesuite.client.querytester.apply.typotolerance") },
];

// Module-level so the callback ref is stable: it focuses the panel content once, when it mounts.
const focusOnMount = (element: HTMLElement | null) => element?.focus();

/** A titled section of the panel: a level-2 heading over its controls. */
const Section = ({ id, title, children }: { readonly id: string; readonly title: string; readonly children: ReactNode }) => (
  <section aria-labelledby={id}>
    <Stack spacing={Spacing.M}>
      <div role="heading" aria-level={2} id={id}>
        <Headline size={HeadlineSize.S}>{title}</Headline>
      </div>
      {children}
    </Stack>
  </section>
);

/** One switch per search step, each changing only the given steps. */
const StepSwitches = ({ steps, onChange }: { readonly steps: SearchSteps; readonly onChange: (change: Partial<SearchSteps>) => void }) => (
  <Inline spacingX={Spacing.L} spacingY={Spacing.S}>
    {STEP_SWITCHES().map(({ step, label }) => (
      <Switch key={step} label={label} size={SwitchSize.M} value={steps[step]} onChange={(value) => onChange({ [step]: value })} />
    ))}
  </Inline>
);

interface SearchSettingsPanelProps {
  /** The staged edits; undefined while the panel is closed. */
  readonly draft: SettingsDraft | undefined;
  /** True in Compare, where each column's steps and visitor are set instead of the Results steps. */
  readonly compare: boolean;
  /** The index's languages; the Language choice shows only when it lists several. */
  readonly languages: readonly LanguageChoice[];
  /** The test whose variants the Test variant choice offers; null hides the choice. */
  readonly test: TestChoice | null;
  /** The handed-over draft field weights, or null; the right column's Draft field weights switch shows only with them. */
  readonly fieldWeightsDraft: string | null;
  /** False when the host replaced the query factory, so draft field weights cannot be compared. */
  readonly draftSupported: boolean;
  readonly groupChoices: GroupChoices;
  readonly assumeChoices: AssumeChoices;
  /** The site's access filters for the index; empty hides the Access filters section. */
  readonly accessFilters: readonly AccessFilter[];
  readonly onChange: (draft: SettingsDraft) => void;
  /** Closes the panel; true applies the staged edits. */
  readonly onClose: (apply: boolean) => void;
}

/**
 * The Search settings side panel: who the search runs as, its language and test variant, and the Results view's steps, or in Compare each column's steps
 * and own visitor. Edits are staged until Apply.
 */
export const SearchSettingsPanel = ({
  draft,
  compare,
  languages,
  test,
  fieldWeightsDraft,
  draftSupported,
  groupChoices,
  assumeChoices,
  accessFilters,
  onChange,
  onClose,
}: SearchSettingsPanelProps) => {
  /** Stages a change of the shared settings. */
  const update = (change: Partial<SearchSettings>) => draft && onChange({ ...draft, settings: { ...draft.settings, ...change } });
  /** Stages a change of one Compare column. */
  const updateSide = (side: keyof Sides, change: Partial<SideSettings>) => draft && onChange({ ...draft, sides: withSide(draft.sides, side, change) });

  /** One Compare column's section: its steps, the right column's draft weights, and its own visitor and assumed conditions. */
  const column = (side: keyof Sides) => {
    if (!draft) {
      return null;
    }
    const settings = draft.sides[side];
    const { contactGroups: sharedGroups, assumed: sharedAssumed } = draft.settings;
    const left = side === "baseline";
    return (
      <Section id={`settings-${side}`} title={left ? text("lucenesuite.client.querytester.settings.left") : text("lucenesuite.client.querytester.settings.right")}>
        <StepSwitches steps={settings} onChange={(change) => updateSide(side, change)} />
        {!left && fieldWeightsDraft !== null && (
          <Inline spacingX={Spacing.S} spacingY={Spacing.XS}>
            <Switch
              label={text("lucenesuite.client.compare.draft")}
              size={SwitchSize.M}
              value={settings.draftWeights}
              disabled={!draftSupported}
              onChange={(value) => updateSide(side, { draftWeights: value })}
            />
            {!draftSupported && <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.compare.draft.unsupported")}</span>}
          </Inline>
        )}
        <VisitorRow
          id={`compare-${side}`}
          caption={
            settings.contactGroups === null
              ? text("lucenesuite.client.compare.visitor.shared")
              : left
                ? text("lucenesuite.client.compare.visitor.baseline")
                : text("lucenesuite.client.compare.visitor.tuned")
          }
          changeLabel={left ? text("lucenesuite.client.compare.visitor.change.baseline") : text("lucenesuite.client.compare.visitor.change.tuned")}
          member={simulatedMember(settings.assumed ?? sharedAssumed)}
          contactGroups={settings.contactGroups ?? sharedGroups}
          removable={settings.contactGroups !== null}
          choices={groupChoices}
          onChange={(contactGroups) => updateSide(side, { contactGroups })}
          onUseShared={settings.contactGroups === null ? undefined : () => updateSide(side, { contactGroups: null })}
        />
        <AssumedRow
          id={`compare-${side}`}
          caption={
            settings.assumed === null
              ? text("lucenesuite.client.assume.caption.shared")
              : left
                ? text("lucenesuite.client.assume.caption.baseline")
                : text("lucenesuite.client.assume.caption.tuned")
          }
          changeLabel={left ? text("lucenesuite.client.assume.change.baseline") : text("lucenesuite.client.assume.change.tuned")}
          assumed={settings.assumed ?? sharedAssumed}
          removable={settings.assumed !== null}
          choices={assumeChoices}
          onChange={(assumed) => updateSide(side, { assumed })}
          onUseShared={settings.assumed === null ? undefined : () => updateSide(side, { assumed: null })}
        />
      </Section>
    );
  };

  return (
    <SidePanel
      headline={text("lucenesuite.client.querytester.settings")}
      size={SidePanelSize.Stackable}
      isVisible={draft !== undefined}
      tooltips={{ close: text("lucenesuite.client.common.close") }}
      onClose={() => onClose(false)}
      footer={
        <div style={{ display: "flex", justifyContent: "flex-end", width: "100%" }}>
          <Inline spacingX={Spacing.S}>
            <Button label={text("lucenesuite.client.common.cancel")} color={ButtonColor.Secondary} onClick={() => onClose(false)} />
            <Button label={text("lucenesuite.client.common.apply")} color={ButtonColor.Primary} disabled={draft !== undefined && !canApply(draft.settings)} onClick={() => onClose(true)} />
          </Inline>
        </div>
      }
    >
      {draft && (
        <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
          <Stack spacing={Spacing.XL}>
            <VisitorRow
              id="visitor"
              caption={text("lucenesuite.client.querytester.visitor")}
              changeLabel={text("lucenesuite.client.querytester.visitor.change")}
              member={simulatedMember(draft.settings.assumed)}
              contactGroups={draft.settings.contactGroups}
              choices={groupChoices}
              onChange={(contactGroups) => update({ contactGroups })}
            />
            <AssumedRow
              id="visitor"
              caption={text("lucenesuite.client.assume.caption")}
              changeLabel={text("lucenesuite.client.assume.change.label")}
              assumed={draft.settings.assumed}
              choices={assumeChoices}
              onChange={(assumed) => update({ assumed })}
            />
            {accessFilters.length > 0 && (
              <Section id="settings-access" title={text("lucenesuite.client.querytester.trace.access")}>
                <AssumedAccessFields filters={accessFilters} assumed={draft.settings.assumedAccess} onChange={(assumedAccess) => update({ assumedAccess })} />
              </Section>
            )}
            {languages.length > 1 && (
              <Select
                label={text("lucenesuite.client.common.language")}
                explanationText={languageHint()}
                value={languageValue(draft.settings.language === null ? ALL_LANGUAGES : { kind: "language", name: draft.settings.language })}
                onChange={(value) => {
                  if (value) {
                    const chosen = languageFromValue(value);
                    update({ language: chosen.kind === "language" ? (chosen.name ?? null) : null });
                  }
                }}
              >
                <MenuItem
                  primaryLabel={text("lucenesuite.client.common.language.all")}
                  value={languageValue(ALL_LANGUAGES)}
                  selected={draft.settings.language === null}
                />
                {languages.map((choice) => (
                  <MenuItem
                    key={choice.name}
                    primaryLabel={choice.displayName}
                    value={languageValue({ kind: "language", name: choice.name })}
                    selected={draft.settings.language === choice.name}
                  />
                ))}
              </Select>
            )}
            {test !== null && (
              <Select
                label={text("lucenesuite.client.querytester.variant")}
                value={variantValue(draft.settings.variant)}
                onChange={(value) => value && update({ variant: variantFromValue(value) })}
              >
                <MenuItem primaryLabel={text("lucenesuite.client.querytester.variant.none")} value={NO_VARIANT} selected={draft.settings.variant === null} />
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
                      selected={variantValue(draft.settings.variant) === value}
                    />
                  );
                })}
              </Select>
            )}
            {compare ? (
              <>
                {column("baseline")}
                {column("tuned")}
              </>
            ) : (
              <Section id="settings-steps" title={text("lucenesuite.client.querytester.steps")}>
                <StepSwitches steps={draft.settings.steps} onChange={(change) => update({ steps: { ...draft.settings.steps, ...change } })} />
              </Section>
            )}
          </Stack>
        </div>
      )}
    </SidePanel>
  );
};
