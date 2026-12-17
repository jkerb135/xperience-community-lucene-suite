import { useRef, useState } from "react";
import { Button, ButtonColor, ButtonSize, Spacing, Tag } from "@kentico/xperience-admin-components";
import { contextLabel } from "./compare";
import { ContextsPanel, type ContextChoices } from "./ContextsPanel";
import { returnFocus } from "./focus";

interface VisitorRowProps {
  /** Unique prefix of the row's element ids. */
  readonly id: string;
  /** The text before the contexts, e.g. "Visitor". */
  readonly caption: string;
  /** Who the Change button is about, e.g. "the visitor for Baseline". */
  readonly subject: string;
  /** The contexts searched with; empty is an anonymous visitor. */
  readonly contexts: readonly string[];
  /** False when the contexts belong to another row, so they cannot be removed here. */
  readonly removable?: boolean;
  readonly choices: ContextChoices;
  readonly onChange: (contexts: readonly string[]) => void;
  /** Goes back to the shared visitor; its presence shows the button. */
  readonly onUseShared?: () => void;
}

/** Who a search runs as: "Anonymous" or the chosen contexts as tags, with a Change button that opens the contexts panel. */
export const VisitorRow = ({ id, caption, subject, contexts, removable = true, choices, onChange, onUseShared }: VisitorRowProps) => {
  const [draft, setDraft] = useState<readonly string[]>();
  const changeButton = useRef<HTMLButtonElement>(null);

  /** Focus goes to Change after the panel closed or the focused control disappeared. */
  const focusChange = () => returnFocus(() => changeButton.current);

  const open = () => {
    if (!choices.groups) {
      choices.onLoadGroups();
    }
    setDraft(contexts);
  };

  return (
    <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.S }}>
      <span id={`${id}-caption`} style={{ color: "var(--color-text-default-on-light)" }}>{`${caption}:`}</span>
      {contexts.length === 0 ? (
        <span style={{ color: "var(--color-text-default-on-light)" }}>Anonymous</span>
      ) : (
        <ul aria-labelledby={`${id}-caption`} style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S, listStyle: "none", margin: 0, padding: 0 }}>
          {contexts.map((context) => (
            <li key={context}>
              <Tag
                label={contextLabel(context, choices.groups?.groups ?? [])}
                onRemoveClick={
                  removable
                    ? () => {
                        onChange(contexts.filter((c) => c !== context));
                        focusChange();
                      }
                    : undefined
                }
              />
            </li>
          ))}
        </ul>
      )}
      <Button label="Change" aria-label={`Change ${subject}`} size={ButtonSize.S} color={ButtonColor.Tertiary} buttonRef={changeButton} onClick={open} />
      {onUseShared && (
        <Button
          label="Use the shared visitor"
          size={ButtonSize.S}
          color={ButtonColor.Tertiary}
          onClick={() => {
            onUseShared();
            focusChange();
          }}
        />
      )}
      <ContextsPanel
        id={id}
        headline={`Change ${subject}`}
        draft={draft}
        choices={choices}
        // A text box that loses focus while the panel closes must not open it again.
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
