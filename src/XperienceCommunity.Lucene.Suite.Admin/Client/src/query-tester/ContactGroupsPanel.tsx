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
import { groupLabel, toggleGroup, unavailableGroups, type ContactGroup } from "./compare";
import { text } from "../text.ts";

/** The ContactGroups command's answer. */
export interface ContactGroupsState {
  readonly allowed: boolean;
  readonly truncated: boolean;
  readonly groups: ContactGroup[];
  /** True when Kentico's customer data platform is on; allowed is then false and groups empty. */
  readonly customerDataPlatform?: boolean;
}

/** What every contact groups panel of the page needs to offer the site's contact groups. */
export interface GroupChoices {
  /** undefined until loaded; null when loading failed. */
  readonly groups: ContactGroupsState | null | undefined;
  readonly onLoadGroups: () => void;
}

interface ContactGroupsPanelProps {
  /** Unique prefix of the panel's element ids. */
  readonly id: string;
  readonly headline: string;
  /** The contact groups being edited; undefined while the panel is closed. */
  readonly draft: readonly string[] | undefined;
  readonly choices: GroupChoices;
  readonly onChange: (draft: readonly string[]) => void;
  /** Closes the panel without a change. */
  readonly onCancel: () => void;
  /** Closes the panel and applies the contact groups. */
  readonly onApply: (contactGroups: readonly string[]) => void;
}

const LOW_EMPHASIS = { color: "var(--color-text-low-emphasis)" } as const;

// Module-level so the callback ref is stable: focuses the panel content once, when it mounts.
const focusOnMount = (element: HTMLElement | null) => element?.focus();

/** True when a contact group's display name or code name contains the filter text, ignoring case. */
const matches = (group: ContactGroup, filter: string) => `${group.displayName}\n${group.name}`.toLowerCase().includes(filter.trim().toLowerCase());

/**
 * The side panel that chooses the contact groups of the simulated visitor: the chosen ones as tags, and the site's contact groups as checkboxes
 * with a filter. Nothing applies until Apply.
 */
export const ContactGroupsPanel = ({ id, headline, draft, choices, onChange, onCancel, onApply }: ContactGroupsPanelProps) => {
  const { groups } = choices;
  const [filter, setFilter] = useState("");
  const open = draft !== undefined;

  // The panel stays mounted, so each opening starts with an empty filter.
  useEffect(() => {
    setFilter("");
  }, [open]);

  const chosen = draft ?? [];
  const knownGroups = groups?.groups ?? [];
  const listed = knownGroups.filter((group) => matches(group, filter));
  const unavailable = unavailableGroups(groups);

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
            <Button label={text("lucenesuite.client.common.apply")} color={ButtonColor.Primary} onClick={() => onApply(chosen)} />
          </Inline>
        </div>
      }
    >
      {open && (
        <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
          <Stack spacing={Spacing.XL}>
            <span style={LOW_EMPHASIS}>{text("lucenesuite.client.contactgroups.intro")}</span>
            {chosen.length > 0 ? (
              <ul aria-label={text("lucenesuite.client.contactgroups.chosen")} style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S, listStyle: "none", margin: 0, padding: 0 }}>
                {chosen.map((name) => (
                  <li key={name}>
                    <Tag label={groupLabel(name, knownGroups)} onRemoveClick={() => onChange(toggleGroup(chosen, name, false))} />
                  </li>
                ))}
              </ul>
            ) : (
              <span style={LOW_EMPHASIS}>{text("lucenesuite.client.contactgroups.none")}</span>
            )}
            {unavailable !== undefined && <NotificationBarAlert>{unavailable}</NotificationBarAlert>}
            {groups?.allowed !== false && (
              <section aria-labelledby={`${id}-groups`}>
                <Stack spacing={Spacing.M}>
                  <div role="heading" aria-level={3} id={`${id}-groups`}>
                    <Headline size={HeadlineSize.S}>{text("lucenesuite.client.contactgroups.groups")}</Headline>
                  </div>
                  {groups === undefined ? (
                    <Spinner />
                  ) : groups === null ? (
                    <NotificationBarAlert>{text("lucenesuite.client.contactgroups.failed")}</NotificationBarAlert>
                  ) : knownGroups.length === 0 ? (
                    <span style={LOW_EMPHASIS}>{text("lucenesuite.client.contactgroups.sitenone")}</span>
                  ) : (
                    <>
                      {groups.truncated && <span style={LOW_EMPHASIS}>{text("lucenesuite.client.contactgroups.truncated", { max: 500 })}</span>}
                      <Input
                        id={`${id}-filter-groups`}
                        label={text("lucenesuite.client.contactgroups.filter")}
                        value={filter}
                        onChange={(event) => setFilter(event.target.value)}
                      />
                      <div role="status">{listed.length === 0 && <span style={LOW_EMPHASIS}>{text("lucenesuite.client.contactgroups.nomatch")}</span>}</div>
                      {listed.map((group) => (
                        <Checkbox
                          key={group.name}
                          label={`${group.displayName} (${group.name})`}
                          checked={chosen.includes(group.name)}
                          onChange={(_, checked) => onChange(toggleGroup(chosen, group.name, checked))}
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
