import { useEffect, useRef, useState } from "react";
import { Button, ButtonColor, Inline, NotificationBarAlert, SidePanel, SidePanelSize, Spacing, Stack } from "@kentico/xperience-admin-components";
import { addAssumed, type AssumedCondition } from "./compare";
import { PRESET, initialProperties } from "../rules/conditions";
import { DeveloperEntry } from "../rules/DeveloperEntry";
import { EntryCard } from "../rules/EntryCard";
import { NameListCondition, type NameChoices } from "../rules/NameListCondition";
import { firstControl, RuleTypesStatus, useFocusLater, usePageCommand } from "../rules/shared";
import { findType, type RuleType } from "../rules/ruleTypes";
import { TypeMenu } from "../rules/TypeMenu";
import { text } from "../text.ts";

/** The MemberRoles command's answer. */
interface MemberRolesState {
  readonly allowed: boolean;
  readonly truncated: boolean;
  readonly roles: NameChoices["items"];
}

/** What every Assume visitor panel of the page needs: the condition types and the server's limits. */
export interface AssumeChoices {
  /** The condition types that can be assumed; undefined until loaded, null when loading failed. */
  readonly types: readonly RuleType[] | null | undefined;
  readonly onLoadTypes: () => void;
  /** Most conditions the server accepts. */
  readonly max: number;
  /** Most member roles of a Member is in role condition. */
  readonly maxMemberRoles: number;
}

interface AssumePanelProps {
  /** Unique prefix of the panel's element ids. */
  readonly id: string;
  readonly headline: string;
  /** The assumed conditions the panel opens with; undefined while it is closed. */
  readonly assumed: readonly AssumedCondition[] | undefined;
  readonly choices: AssumeChoices;
  /** Closes the panel without a change. */
  readonly onCancel: () => void;
  /** Closes the panel and applies the conditions. */
  readonly onApply: (assumed: readonly AssumedCondition[]) => void;
}

/** An edited condition with a key that survives edits and removals of the others. */
interface Keyed {
  readonly key: number;
  readonly condition: AssumedCondition;
}

let lastKey = 0;

/** A key no other edited condition of this page has. */
const nextKey = () => ++lastKey;

const LOW_EMPHASIS = { color: "var(--color-text-low-emphasis)" } as const;

/** A Member is in role condition without its blank rows, which match no role; null when no role is left. */
const withoutBlankRoles = (condition: AssumedCondition): AssumedCondition | null => {
  if (condition.type.toLowerCase() !== PRESET.memberRole.toLowerCase()) {
    return condition;
  }
  const roles = Array.isArray(condition.properties?.memberRoles) ? (condition.properties.memberRoles as unknown[]).filter((role) => typeof role === "string" && role !== "") : [];
  return roles.length > 0 ? { ...condition, properties: { ...condition.properties, memberRoles: roles } } : null;
};

/**
 * The side panel that chooses the conditions the simulated visitor is assumed to meet: each as a card with its settings, added through
 * the rule editor's type menu. Nothing applies until Apply.
 */
export const AssumePanel = ({ id, headline, assumed, choices, onCancel, onApply }: AssumePanelProps) => {
  const open = assumed !== undefined;
  const [draft, setDraft] = useState<readonly Keyed[]>([]);

  // Each opening edits a copy of the applied conditions.
  useEffect(() => {
    setDraft((assumed ?? []).map((condition) => ({ key: nextKey(), condition })));
  }, [assumed]);

  return (
    <SidePanel
      headline={
        <span role="heading" aria-level={2}>
          {headline}
        </span>
      }
      size={SidePanelSize.Stackable}
      isVisible={open}
      tooltips={{ close: text("lucenesuite.client.common.close") }}
      onClose={onCancel}
      footer={
        <div style={{ display: "flex", justifyContent: "flex-end", width: "100%" }}>
          <Inline spacingX={Spacing.S}>
            <Button label={text("lucenesuite.client.common.cancel")} color={ButtonColor.Secondary} onClick={onCancel} />
            <Button
              label={text("lucenesuite.client.common.apply")}
              color={ButtonColor.Primary}
              onClick={() => onApply(draft.map((entry) => withoutBlankRoles(entry.condition)).filter((condition) => condition !== null))}
            />
          </Inline>
        </div>
      }
    >
      {open && <AssumeEditor id={id} draft={draft} choices={choices} onChange={setDraft} />}
    </SidePanel>
  );
};

/** The panel's content while it is open; loads the member roles once a Member is in role condition is edited. */
const AssumeEditor = ({
  id,
  draft,
  choices,
  onChange,
}: {
  readonly id: string;
  readonly draft: readonly Keyed[];
  readonly choices: AssumeChoices;
  readonly onChange: (draft: readonly Keyed[]) => void;
}) => {
  const { types, max, maxMemberRoles } = choices;
  const run = usePageCommand();
  const root = useRef<HTMLDivElement>(null);
  const focusLater = useFocusLater(root);
  const [roles, setRoles] = useState<MemberRolesState | null>();
  const needsRoles = draft.some((entry) => entry.condition.type.toLowerCase() === PRESET.memberRole.toLowerCase());

  useEffect(() => {
    if (!needsRoles || roles !== undefined) {
      return;
    }
    void (async () => {
      try {
        setRoles((await run<MemberRolesState>("MemberRoles")) ?? null);
      } catch {
        setRoles(null);
      }
    })();
  }, [needsRoles, roles, run]);

  // The panel content takes focus once, when the panel opens.
  useEffect(() => root.current?.focus(), []);

  /** Adds a condition of the picked type and moves focus into its card. */
  const add = (type: RuleType) => {
    const condition: AssumedCondition = { type: type.identifier, properties: (initialProperties(type.identifier) as AssumedCondition["properties"]) ?? null };
    if (addAssumed(draft.map((entry) => entry.condition), condition, max).length === draft.length) {
      return;
    }
    const key = nextKey();
    onChange([...draft, { key, condition }]);
    focusLater(firstControl(`[data-entry="${key}"]`), `[data-entry="${key}"] [data-heading]`);
  };

  /** Removes condition `index` and moves focus to the add button. */
  const remove = (index: number) => {
    onChange(draft.filter((_, i) => i !== index));
    focusLater("[data-add] button");
  };

  /** Saves condition `index` with new settings. */
  const update = (index: number, properties: Record<string, unknown>) =>
    onChange(draft.map((entry, i) => (i === index ? { ...entry, condition: { ...entry.condition, properties } } : entry)));

  /** The card of condition `index`: its type's controls, or the developer's settings form. */
  const card = ({ key, condition }: Keyed, index: number) => {
    const type = types ? findType(types, "condition", condition.type) : undefined;
    const name = type?.displayName ?? condition.type;
    const cardId = (suffix: string) => `${id}-assumed-${key}-${suffix}`;
    let body;
    if (condition.type.toLowerCase() === PRESET.memberRole.toLowerCase()) {
      body = (
        <NameListCondition
          properties={condition.properties ?? {}}
          onChange={(properties) => update(index, properties)}
          editable
          id={cardId}
          // Blank rows are dropped on Apply rather than reported, so the controls show no errors.
          error={() => ({ invalid: false, onBlur: () => undefined })}
          touch={() => undefined}
          leave={() => () => undefined}
          member="memberRoles"
          idPrefix="memberrole"
          choices={roles ? { allowed: roles.allowed, truncated: roles.truncated, items: roles.roles } : roles}
          unavailable={roles && !roles.allowed ? text("lucenesuite.client.rules.memberrole.noaccess") : undefined}
          max={maxMemberRoles}
          list="memberRoles"
          texts={{
            label: text("lucenesuite.client.rules.memberrole"),
            truncated: text("lucenesuite.client.rules.memberrole.truncated", { max: 500 }),
            remove: (number) => text("lucenesuite.client.rules.memberrole.remove", { number }),
            add: text("lucenesuite.client.rules.memberrole.add"),
          }}
        />
      );
    } else if (type && !type.isPreset) {
      body = (
        <DeveloperEntry
          kind="condition"
          type={condition.type}
          name={name}
          properties={condition.properties}
          onChange={(properties) => update(index, properties)}
          editable
          idPrefix={cardId("settings")}
          serverError={() => undefined}
        />
      );
    } else {
      body = <span style={LOW_EMPHASIS}>{text("lucenesuite.client.rules.entry.nosettings", { type: name })}</span>;
    }

    return (
      <EntryCard
        key={key}
        entryKey={key}
        level={3}
        headingId={cardId("heading")}
        name={name}
        icon={type?.iconName ?? "xp-exclamation-triangle"}
        removeLabel={text("lucenesuite.client.rules.condition.remove", { name })}
        onRemove={() => remove(index)}
        errors={undefined}
      >
        {body}
      </EntryCard>
    );
  };

  return (
    <div ref={root} tabIndex={-1} style={{ outline: "none" }}>
      <Stack spacing={Spacing.XL}>
        <span style={LOW_EMPHASIS}>{text("lucenesuite.client.assume.intro")}</span>
        {roles === null && <NotificationBarAlert>{text("lucenesuite.client.assume.roles.failed")}</NotificationBarAlert>}
        {types ? (
          <>
            {draft.length === 0 ? <span style={LOW_EMPHASIS}>{text("lucenesuite.client.assume.empty")}</span> : draft.map(card)}
            <div data-add>
              <TypeMenu
                types={types}
                kind="condition"
                label={text("lucenesuite.client.assume.add")}
                limit={draft.length >= max ? text("lucenesuite.client.assume.limit", { max }) : null}
                onPick={add}
              />
            </div>
          </>
        ) : (
          <RuleTypesStatus types={types} onRetry={choices.onLoadTypes} />
        )}
      </Stack>
    </div>
  );
};
