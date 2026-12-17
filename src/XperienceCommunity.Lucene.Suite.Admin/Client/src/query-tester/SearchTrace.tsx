import { useState, type ReactNode } from "react";
import { Button, ButtonColor, ButtonSize, Headline, HeadlineSize, NotificationBarWarning, Spacing, Stack } from "@kentico/xperience-admin-components";
import type { SearchResult } from "./compare";
import { CorrectionTags, RuleChips, StopwordTags, SynonymTags } from "./ResultParts";
import { STEP_FAILED, firedRuleRows, stepText, type StepId, type TraceStep } from "./state";

const LOW_EMPHASIS = { color: "var(--color-text-low-emphasis)" } as const;

/** The detail of each step: its heading, the text when it is off and when it changed nothing. */
const STEP_DETAIL: Record<StepId, { readonly heading: string; readonly off: string; readonly none: string }> = {
  synonyms: { heading: "Synonyms applied", off: "Apply synonyms is off, so this search ran without them.", none: "No synonyms applied to this search." },
  stopwords: { heading: "Stopwords removed", off: "Apply stopwords is off, so this search kept every word.", none: "No stopwords removed from this search." },
  rules: { heading: "Fired rules", off: "Apply rules is off, so this search ran without them.", none: "No rules fired for this search." },
  corrections: { heading: "Corrections", off: "Apply typo tolerance is off, so no words were corrected.", none: "No words corrected in this search." },
};

/** The icon of a step that did not run; a step that ran has none, so the states differ by shape and text as well as color. */
const STATE_ICON = { off: "xp-ban-sign", failed: "xp-exclamation-triangle-inverted", ran: undefined } as const;

/** Fired rules as chips, followed by the custom data of those that return some. */
const RulesDetail = ({ rules }: { rules: SearchResult["firedRules"] }) => (
  <>
    <RuleChips rules={rules} />
    {firedRuleRows(rules, window.location.pathname)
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
);

/** What a step that changed something did, with links to the rules, synonyms and stopword sets behind it. */
const stepChanges = (id: StepId, result: SearchResult): ReactNode => {
  switch (id) {
    case "synonyms":
      return <SynonymTags synonyms={result.appliedSynonyms} />;
    case "stopwords":
      return <StopwordTags words={result.removedStopwords} />;
    case "rules":
      return <RulesDetail rules={result.firedRules} />;
    case "corrections":
      return <CorrectionTags corrections={result.appliedCorrections} />;
  }
};

/**
 * What the search did, as one line of buttons in the order the server ran the steps. Each names its count, "off" or "failed";
 * selecting one opens its detail below and closes the previous. A failed step also shows its warning, opened or not.
 */
export const SearchTrace = ({ result, steps }: { result: SearchResult; steps: readonly TraceStep[] }) => {
  const [openId, setOpenId] = useState<StepId>();
  const open = steps.find((step) => step.id === openId);
  const detail = open && STEP_DETAIL[open.id];
  return (
    <Stack spacing={Spacing.M}>
      <ol aria-label="What the search did" style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S, listStyle: "none", margin: 0, padding: 0 }}>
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
          <NotificationBarWarning key={step.id}>{STEP_FAILED[step.id]}</NotificationBarWarning>
        ))}
      {open && detail && (
        <section id="search-step-detail" aria-labelledby="search-step-heading">
          <Stack spacing={Spacing.S}>
            <div role="heading" aria-level={2} id="search-step-heading">
              <Headline size={HeadlineSize.S}>{open.state === "ran" ? `${detail.heading} (${open.count})` : detail.heading}</Headline>
            </div>
            {open.state === "ran" && open.count > 0 ? (
              stepChanges(open.id, result)
            ) : (
              <span style={LOW_EMPHASIS}>{open.state === "off" ? detail.off : open.state === "failed" ? STEP_FAILED[open.id] : detail.none}</span>
            )}
          </Stack>
        </section>
      )}
    </Stack>
  );
};
