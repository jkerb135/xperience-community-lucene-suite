import { useRef, useState } from "react";
import { Button, ButtonColor, ButtonSize, Spacing, Tag } from "@kentico/xperience-admin-components";
import { groupLabel } from "./compare";
import { ContactGroupsPanel, type GroupChoices } from "./ContactGroupsPanel";
import { returnFocus } from "./focus";
import { text } from "../text.ts";

interface VisitorRowProps {
  /** Unique prefix of the row's element ids. */
  readonly id: string;
  /** The text before the contact groups, with its colon, e.g. "Visitor:". */
  readonly caption: string;
  /** The Change button's accessible name and the panel's headline, e.g. "Change the visitor for Baseline". */
  readonly changeLabel: string;
  /** Who the visitor is to Kentico's page check, e.g. "Anonymous"; shown before the contact groups. */
  readonly member: string;
  /** The contact groups searched with; empty is a visitor in none. */
  readonly contactGroups: readonly string[];
  /** False when the contact groups belong to another row, so they cannot be removed here. */
  readonly removable?: boolean;
  readonly choices: GroupChoices;
  readonly onChange: (contactGroups: readonly string[]) => void;
  /** Goes back to the shared visitor; its presence shows the button. */
  readonly onUseShared?: () => void;
}

/** Who a search runs as: the simulated member ("Anonymous", "Signed-in member" or its roles), then "In no contact group" or the chosen contact groups as tags, with a Change button that opens the contact groups panel. */
export const VisitorRow = ({ id, caption, changeLabel, member, contactGroups, removable = true, choices, onChange, onUseShared }: VisitorRowProps) => {
  const [draft, setDraft] = useState<readonly string[]>();
  const changeButton = useRef<HTMLButtonElement>(null);

  /** Focus goes to Change after the panel closed or the focused control disappeared. */
  const focusChange = () => returnFocus(() => changeButton.current);

  const open = () => {
    if (!choices.groups) {
      choices.onLoadGroups();
    }
    setDraft(contactGroups);
  };

  return (
    <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.S }}>
      <span id={`${id}-caption`} style={{ color: "var(--color-text-default-on-light)" }}>
        {caption}
      </span>
      <span style={{ color: "var(--color-text-default-on-light)" }}>{member}</span>
      {contactGroups.length === 0 ? (
        <span style={{ color: "var(--color-text-default-on-light)" }}>{text("lucenesuite.client.contactgroups.anonymous")}</span>
      ) : (
        <ul aria-labelledby={`${id}-caption`} style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S, listStyle: "none", margin: 0, padding: 0 }}>
          {contactGroups.map((name) => (
            <li key={name}>
              <Tag
                label={groupLabel(name, choices.groups?.groups ?? [])}
                onRemoveClick={
                  removable
                    ? () => {
                        onChange(contactGroups.filter((group) => group !== name));
                        focusChange();
                      }
                    : undefined
                }
              />
            </li>
          ))}
        </ul>
      )}
      <Button
        label={text("lucenesuite.client.contactgroups.change")}
        aria-label={changeLabel}
        size={ButtonSize.S}
        color={ButtonColor.Tertiary}
        buttonRef={changeButton}
        onClick={open}
      />
      {onUseShared && (
        <Button
          label={text("lucenesuite.client.contactgroups.useshared")}
          size={ButtonSize.S}
          color={ButtonColor.Tertiary}
          onClick={() => {
            onUseShared();
            focusChange();
          }}
        />
      )}
      <ContactGroupsPanel
        id={id}
        headline={changeLabel}
        draft={draft}
        choices={choices}
        onChange={(next) => setDraft((current) => (current === undefined ? current : next))}
        onCancel={() => {
          setDraft(undefined);
          focusChange();
        }}
        onApply={(next) => {
          setDraft(undefined);
          onChange(next);
          focusChange();
        }}
      />
    </div>
  );
};
