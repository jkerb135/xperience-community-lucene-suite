import { useRef, useState } from "react";
import { Button, ButtonColor, ButtonSize } from "@kentico/xperience-admin-components";
import { groupLabel } from "./compare";
import { ContactGroupsPanel, type GroupChoices } from "./ContactGroupsPanel";
import { returnFocus } from "./focus";
import { PickerBox } from "./PickerBox";
import { text } from "../text.ts";

interface VisitorRowProps {
  /** Unique prefix of the row's element ids. */
  readonly id: string;
  /** The field label above the box, e.g. "Visitor". */
  readonly caption: string;
  /** The picker panel's headline, e.g. "Change the visitor for Baseline". */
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

/** Who a search runs as, in a picker box: the simulated member ("Anonymous", "Signed-in member" or its roles), then "In no contact group" or the chosen contact groups as tags, under a button that opens the searchable contact groups panel. */
export const VisitorRow = ({ id, caption, changeLabel, member, contactGroups, removable = true, choices, onChange, onUseShared }: VisitorRowProps) => {
  const [draft, setDraft] = useState<readonly string[]>();
  const changeButton = useRef<HTMLButtonElement>(null);

  /** Focus goes to the select button after the panel closed or the focused control disappeared. */
  const focusChange = () => returnFocus(() => changeButton.current);

  const open = () => {
    if (!choices.groups) {
      choices.onLoadGroups();
    }
    setDraft(contactGroups);
  };

  return (
    <div>
      <PickerBox
        id={id}
        label={caption}
        selectLabel={text("lucenesuite.client.contactgroups.change")}
        selectRef={changeButton}
        onSelect={open}
        lead={member}
        chips={contactGroups.map((name) => ({ key: name, label: groupLabel(name, choices.groups?.groups ?? []) }))}
        emptyText={text("lucenesuite.client.contactgroups.anonymous")}
        onRemove={
          removable
            ? (name) => {
                onChange(contactGroups.filter((group) => group !== name));
                focusChange();
              }
            : undefined
        }
      >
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
      </PickerBox>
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
