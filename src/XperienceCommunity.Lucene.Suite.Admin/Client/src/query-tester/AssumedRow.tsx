import { useRef, useState } from "react";
import { Button, ButtonColor, ButtonSize, Spacing, Tag } from "@kentico/xperience-admin-components";
import { AssumePanel, type AssumeChoices } from "./AssumePanel";
import { assumedLabel, type AssumedCondition } from "./compare";
import { returnFocus } from "./focus";
import { text } from "../text.ts";

interface AssumedRowProps {
  /** Unique prefix of the row's element ids. */
  readonly id: string;
  /** The text before the conditions, with its colon, e.g. "Assumed conditions:". */
  readonly caption: string;
  /** The Change button's accessible name and the panel's headline. */
  readonly changeLabel: string;
  /** The conditions searched with; empty assumes none. */
  readonly assumed: readonly AssumedCondition[];
  /** False when the conditions belong to another row, so they cannot be removed here. */
  readonly removable?: boolean;
  readonly choices: AssumeChoices;
  readonly onChange: (assumed: readonly AssumedCondition[]) => void;
  /** Goes back to the shared conditions; its presence shows the button. */
  readonly onUseShared?: () => void;
}

/** The conditions a search's visitor is assumed to meet, as tags, with a Change button that opens the Assume visitor panel. */
export const AssumedRow = ({ id, caption, changeLabel, assumed, removable = true, choices, onChange, onUseShared }: AssumedRowProps) => {
  const [editing, setEditing] = useState<readonly AssumedCondition[]>();
  const changeButton = useRef<HTMLButtonElement>(null);

  /** Focus goes to Change after the panel closed or the focused control disappeared. */
  const focusChange = () => returnFocus(() => changeButton.current);

  return (
    <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.S }}>
      <span id={`${id}-assumed-caption`} style={{ color: "var(--color-text-default-on-light)" }}>
        {caption}
      </span>
      {assumed.length === 0 ? (
        <span style={{ color: "var(--color-text-default-on-light)" }}>{text("lucenesuite.client.assume.none")}</span>
      ) : (
        <ul aria-labelledby={`${id}-assumed-caption`} style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S, listStyle: "none", margin: 0, padding: 0 }}>
          {assumed.map((condition, index) => (
            <li key={index}>
              <Tag
                label={assumedLabel(condition, choices.types ?? [])}
                onRemoveClick={
                  removable
                    ? () => {
                        onChange(assumed.filter((_, i) => i !== index));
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
        label={text("lucenesuite.client.assume.change")}
        aria-label={changeLabel}
        size={ButtonSize.S}
        color={ButtonColor.Tertiary}
        buttonRef={changeButton}
        onClick={() => {
          if (!choices.types) {
            choices.onLoadTypes();
          }
          setEditing(assumed);
        }}
      />
      {onUseShared && (
        <Button
          label={text("lucenesuite.client.assume.useshared")}
          size={ButtonSize.S}
          color={ButtonColor.Tertiary}
          onClick={() => {
            onUseShared();
            focusChange();
          }}
        />
      )}
      <AssumePanel
        id={id}
        headline={changeLabel}
        assumed={editing}
        choices={choices}
        onCancel={() => {
          setEditing(undefined);
          focusChange();
        }}
        onApply={(next) => {
          setEditing(undefined);
          onChange(next);
          focusChange();
        }}
      />
    </div>
  );
};
