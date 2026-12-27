import { useState, type ReactNode } from "react";
import { Button, ButtonColor, ButtonSize, Headline, HeadlineSize, NotificationBarWarning, Spacing, Stack } from "@kentico/xperience-admin-components";
import { AccessFilterList } from "./AccessRules";
import type { SearchResult } from "./compare";
import { CorrectionTags, RuleChips, SkippedRuleChips, StopwordTags, SynonymTags } from "./ResultParts";
import { firedRuleRows, stepFailed, stepText, type StepId, type TraceStep } from "./state";
import { text } from "../text.ts";

const LOW_EMPHASIS = { color: "var(--color-text-low-emphasis)" } as const;

/** The detail of a step: its heading, the text when it is off and when it changed nothing. */
const stepDetail = (id: StepId): { readonly heading: string; readonly off: string; readonly none: string } => {
  switch (id) {
    case "synonyms":
      return {
        heading: text("lucenesuite.client.querytester.trace.synonyms"),
        off: text("lucenesuite.client.querytester.trace.synonyms.off"),
        none: text("lucenesuite.client.querytester.trace.synonyms.none"),
      };
    case "stopwords":
      return {
        heading: text("lucenesuite.client.querytester.trace.stopwords"),
        off: text("lucenesuite.client.querytester.trace.stopwords.off"),
        none: text("lucenesuite.client.querytester.trace.stopwords.none"),
      };
    case "rules":
      return {
        heading: text("lucenesuite.client.querytester.trace.rules"),
        off: text("lucenesuite.client.querytester.trace.rules.off"),
        none: text("lucenesuite.client.querytester.trace.rules.none"),
      };
    case "corrections":
      return {
        heading: text("lucenesuite.client.querytester.trace.corrections"),
        off: text("lucenesuite.client.querytester.trace.corrections.off"),
        none: text("lucenesuite.client.querytester.trace.corrections.none"),
      };
    case "access":
      // Never off, and there only when the index has filters.
      return { heading: text("lucenesuite.client.querytester.trace.access"), off: "", none: "" };
  }
};

/** The icon of a step that did not run; a step that ran has none, so the states differ by shape and text as well as color. */
const STATE_ICON = { off: "xp-ban-sign", failed: "xp-exclamation-triangle-inverted", ran: undefined } as const;

/** Fired rules as chips, followed by the custom data of those that return some, then the rules the search skipped and why. */
const RulesDetail = ({ rules, skipped }: { rules: SearchResult["firedRules"]; skipped: SearchResult["skippedRules"] }) => (
  <>
    {rules.length > 0 && <RuleChips rules={rules} />}
    {firedRuleRows(rules, window.location.pathname)
      .filter((rule) => rule.userData)
      .map((rule) => (
        <pre
          key={rule.ruleId}
          aria-label={text("lucenesuite.client.querytester.customdata", { rule: rule.label })}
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
    {skipped.length > 0 && (
      <section aria-labelledby="search-step-skipped">
        <Stack spacing={Spacing.S}>
          <div role="heading" aria-level={3} id="search-step-skipped">
            <Headline size={HeadlineSize.S}>
              {text("lucenesuite.client.common.labelcount", { label: text("lucenesuite.client.querytester.trace.rules.skipped"), number: skipped.length })}
            </Headline>
          </div>
          <SkippedRuleChips rules={skipped} />
        </Stack>
      </section>
    )}
  </>
);

/** What a step that changed something did, with links to the rules, synonyms and stopword sets behind it. */
const stepChanges = (id: StepId, result: SearchResult): ReactNode => {
  switch (id) {
    case "synonyms":
      return <SynonymTags synonyms={result.appliedSynonyms} />;
    case "stopwords":
      return <StopwordTags words={result.removedStopwords} />;
    case "rules":
      return <RulesDetail rules={result.firedRules} skipped={result.skippedRules} />;
    case "corrections":
      return <CorrectionTags corrections={result.appliedCorrections} />;
    case "access":
      return <AccessFilterList filters={result.accessFilters ?? []} />;
  }
};

/**
 * What the search did, as one line of buttons in the order the server ran the steps. Each names its count, "off" or "failed";
 * selecting one opens its detail below and closes the previous. A failed step also shows its warning, opened or not.
 */
export const SearchTrace = ({ result, steps }: { result: SearchResult; steps: readonly TraceStep[] }) => {
  const [openId, setOpenId] = useState<StepId>();
  const open = steps.find((step) => step.id === openId);
  const detail = open && stepDetail(open.id);
  return (
    <Stack spacing={Spacing.M}>
      <ol
        aria-label={text("lucenesuite.client.querytester.trace")}
        style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S, listStyle: "none", margin: 0, padding: 0 }}
      >
        {steps.map((step) => (
          <li key={step.id}>
            <Button
              label={stepText(step)}
              size={ButtonSize.S}
              color={step.state === "ran" && step.count > 0 ? ButtonColor.Secondary : ButtonColor.Tertiary}
              icon={STATE_ICON[step.state]}
              trailingIcon={step.id === openId ? "xp-chevron-up" : "xp-chevron-down"}
              active={step.id === openId}
              aria-expanded={step.id === openId}
              aria-controls={step.id === openId ? "search-step-detail" : undefined}
              onClick={() => setOpenId(step.id === openId ? undefined : step.id)}
            />
          </li>
        ))}
      </ol>
      {steps
        .filter((step) => step.state === "failed")
        .map((step) => (
          <NotificationBarWarning key={step.id}>{stepFailed(step.id)}</NotificationBarWarning>
        ))}
      {open && detail && (
        <section id="search-step-detail" aria-labelledby="search-step-heading">
          <Stack spacing={Spacing.S}>
            <div role="heading" aria-level={2} id="search-step-heading">
              <Headline size={HeadlineSize.S}>
                {open.state === "ran" ? text("lucenesuite.client.common.labelcount", { label: detail.heading, number: open.count }) : detail.heading}
              </Headline>
            </div>
            {/* Skipped rules are listed even when no rule fired, and access filters even when one failed, so the editor sees why. */}
            {open.id === "access" || (open.state === "ran" && (open.count > 0 || (open.id === "rules" && result.skippedRules.length > 0))) ? (
              stepChanges(open.id, result)
            ) : (
              <span style={LOW_EMPHASIS}>{open.state === "off" ? detail.off : open.state === "failed" ? stepFailed(open.id) : detail.none}</span>
            )}
          </Stack>
        </section>
      )}
    </Stack>
  );
};
