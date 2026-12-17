import { Button, ButtonColor, ButtonSize, Spacing } from "@kentico/xperience-admin-components";
import { openTarget } from "../reports/QueryTable";
import { queryActionReason } from "./state";
import { text } from "../text.ts";

/** What the tester's rule and synonym actions need: the user's permissions and the index's create pages. */
export interface TesterActions {
  readonly canManageRules: boolean;
  readonly canManageSynonyms: boolean;
  /** Admin-root-relative path of the index's Create rule page. */
  readonly ruleCreatePath: string;
  /** Admin-root-relative path of the index's Create synonym page. */
  readonly synonymCreatePath: string;
}

interface QueryActionsProps {
  /** The query the shown results were searched with. */
  readonly query: string;
  readonly actions: TesterActions;
  /** Offers only Add synonym, e.g. when nothing matched. */
  readonly synonymOnly?: boolean;
}

/**
 * Create rule and Add synonym for the searched query: each opens its create page with the query filled in (a one-time handoff
 * in this tab); nothing is saved until the editor saves. A disabled button cannot take focus, so its reason is shown as text.
 */
export const QueryActions = ({ query, actions, synonymOnly }: QueryActionsProps) => {
  const trimmed = query.trim();
  const ruleReason = queryActionReason(trimmed, actions.canManageRules, "rules");
  const synonymReason = queryActionReason(trimmed, actions.canManageSynonyms, "synonyms");
  // One line for a reason both buttons share, so it is not read twice.
  const reasons = [...new Set([synonymOnly ? null : ruleReason, synonymReason].filter((reason): reason is string => reason !== null))];
  return (
    <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.S }}>
      {!synonymOnly && (
        <Button
          label={text("lucenesuite.client.queries.action.rule")}
          icon="xp-plus-circle"
          size={ButtonSize.S}
          color={ButtonColor.Secondary}
          title={ruleReason ?? text("lucenesuite.client.querytester.action.rule.title", { query: trimmed })}
          aria-label={text("lucenesuite.client.queries.action.rule.name", { query: trimmed })}
          disabled={ruleReason !== null}
          onClick={() => openTarget("ruleCreate", actions.ruleCreatePath, trimmed)}
        />
      )}
      <Button
        label={text("lucenesuite.client.queries.action.synonym")}
        icon="xp-arrows-h"
        size={ButtonSize.S}
        color={ButtonColor.Secondary}
        title={synonymReason ?? text("lucenesuite.client.querytester.action.synonym.title", { query: trimmed })}
        aria-label={text("lucenesuite.client.queries.action.synonym.name", { query: trimmed })}
        disabled={synonymReason !== null}
        onClick={() => openTarget("synonymCreate", actions.synonymCreatePath, trimmed)}
      />
      {reasons.length > 0 && (
        <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.querytester.unavailable", { reasons: reasons.join("; ") })}</span>
      )}
    </div>
  );
};
