import { useEffect, useState } from "react";
import {
  Button,
  ButtonColor,
  Checkbox,
  Headline,
  HeadlineSize,
  Inline,
  Input,
  NotificationBarAlert,
  SidePanel,
  SidePanelSize,
  Spacing,
  Spinner,
  Stack,
  Tag,
} from "@kentico/xperience-admin-components";
import { addContext, contextLabel, customerDataPlatformGroups, withGroups, type ContactGroup } from "./compare";
import { text } from "../text.ts";

/** The ContactGroups command's answer. */
export interface ContactGroupsState {
  readonly allowed: boolean;
  readonly truncated: boolean;
  readonly groups: ContactGroup[];
  /** True when Kentico's customer data platform is on; allowed is then false and groups empty. */
  readonly customerDataPlatform?: boolean;
}

/** What every contexts panel of the page needs to offer contact groups and check typed contexts. */
export interface ContextChoices {
  /** undefined until loaded; null when loading failed. */
  readonly groups: ContactGroupsState | null | undefined;
  readonly onLoadGroups: () => void;
  /** Most contexts per search (server limit). */
  readonly maxContexts: number;
  /** Most characters per context (server limit). */
  readonly maxContextLength: number;
}

interface ContextsPanelProps {
  /** Unique prefix of the panel's element ids. */
  readonly id: string;
  readonly headline: string;
  /** The contexts being edited; undefined while the panel is closed. */
  readonly draft: readonly string[] | undefined;
  readonly choices: ContextChoices;
  readonly onChange: (draft: readonly string[]) => void;
  /** Closes the panel without a change. */
  readonly onCancel: () => void;
  /** Closes the panel and applies the contexts. */
  readonly onApply: (contexts: readonly string[]) => void;
}

const LOW_EMPHASIS = { color: "var(--color-text-low-emphasis)" } as const;

// Module-level so the callback ref is stable: focuses the panel content once, when it mounts.
const focusOnMount = (element: HTMLElement | null) => element?.focus();

/** True when a contact group's display name or code name contains the filter text, ignoring case. */
const matches = (group: ContactGroup, filter: string) => `${group.displayName}\n${group.name}`.toLowerCase().includes(filter.trim().toLowerCase());

/**
 * The side panel that chooses the contexts of the simulated visitor: the chosen ones as tags, a box for typed contexts,
 * and the site's contact groups with a filter. Nothing applies until Apply; a typed context still in the box is added first.
 */
export const ContextsPanel = ({ id, headline, draft, choices, onChange, onCancel, onApply }: ContextsPanelProps) => {
  const { groups, maxContexts, maxContextLength } = choices;
  const [typed, setTyped] = useState("");
  const [error, setError] = useState<string>();
  const [filter, setFilter] = useState("");
  const open = draft !== undefined;

  // The panel stays mounted, so each opening starts with empty boxes.
  useEffect(() => {
    setTyped("");
    setError(undefined);
    setFilter("");
  }, [open]);

  const chosen = draft ?? [];
  const knownGroups = groups?.groups ?? [];
  const listed = knownGroups.filter((group) => matches(group, filter));

  /** The contexts with the typed one added, or undefined (and the error shown) when it cannot be added. */
  const withTyped = () => {
    if (!typed.trim()) {
      return chosen;
    }
    const result = addContext(chosen, typed, maxContexts, maxContextLength);
    if ("error" in result) {
      setError(result.error);
      return undefined;
    }
    setTyped("");
    return result.contexts;
  };

  const addTyped = () => {
    const next = withTyped();
    if (next && next !== chosen) {
      onChange(next);
    }
  };

  const apply = () => {
    const next = withTyped();
    if (next) {
      onApply(next);
    }
  };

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
            <Button label={text("lucenesuite.client.common.apply")} color={ButtonColor.Primary} onClick={apply} />
          </Inline>
        </div>
      }
    >
      {open && (
        <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
          <Stack spacing={Spacing.XL}>
            <span style={LOW_EMPHASIS}>{text("lucenesuite.client.contexts.intro")}</span>
            {chosen.length > 0 ? (
              <ul aria-label={text("lucenesuite.client.contexts.chosen")} style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S, listStyle: "none", margin: 0, padding: 0 }}>
                {chosen.map((context) => (
                  <li key={context}>
                    <Tag label={contextLabel(context, knownGroups)} onRemoveClick={() => onChange(chosen.filter((c) => c !== context))} />
                  </li>
                ))}
              </ul>
            ) : (
              <span style={LOW_EMPHASIS}>{text("lucenesuite.client.contexts.none")}</span>
            )}
            <Input
              id={`${id}-add-context`}
              label={text("lucenesuite.client.contexts.add")}
              explanationText={groups?.customerDataPlatform ? customerDataPlatformGroups() : text("lucenesuite.client.contexts.add.explanation")}
              value={typed}
              invalid={error !== undefined}
              validationMessage={error}
              onChange={(event) => {
                setTyped(event.target.value);
                setError(undefined);
              }}
              onKeyPress={(event) => {
                if (event.key === "Enter") {
                  event.preventDefault();
                  addTyped();
                }
              }}
              onBlur={addTyped}
            />
            {groups?.allowed !== false && (
              <section aria-labelledby={`${id}-groups`}>
                <Stack spacing={Spacing.M}>
                  <div role="heading" aria-level={3} id={`${id}-groups`}>
                    <Headline size={HeadlineSize.S}>{text("lucenesuite.client.contexts.groups")}</Headline>
                  </div>
                  {groups === undefined ? (
                    <Spinner />
                  ) : groups === null ? (
                    <NotificationBarAlert>{text("lucenesuite.client.contexts.groups.failed")}</NotificationBarAlert>
                  ) : knownGroups.length === 0 ? (
                    <span style={LOW_EMPHASIS}>{text("lucenesuite.client.contexts.groups.none")}</span>
                  ) : (
                    <>
                      {groups.truncated && <span style={LOW_EMPHASIS}>{text("lucenesuite.client.contexts.groups.truncated", { max: 500 })}</span>}
                      <Input
                        id={`${id}-filter-groups`}
                        label={text("lucenesuite.client.contexts.groups.filter")}
                        value={filter}
                        onChange={(event) => setFilter(event.target.value)}
                      />
                      <div role="status">{listed.length === 0 && <span style={LOW_EMPHASIS}>{text("lucenesuite.client.contexts.groups.nomatch")}</span>}</div>
                      {listed.map((group) => (
                        <Checkbox
                          key={group.name}
                          label={`${group.displayName} (${group.name})`}
                          checked={chosen.includes(group.name)}
                          onChange={(_, checked) => onChange(withGroups(chosen, [group], checked ? [group.name] : []))}
                        />
                      ))}
                    </>
                  )}
                </Stack>
              </section>
            )}
          </Stack>
        </div>
      )}
    </SidePanel>
  );
};
