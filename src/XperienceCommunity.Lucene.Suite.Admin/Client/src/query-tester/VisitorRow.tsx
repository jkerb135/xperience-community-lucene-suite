import { useRef, useState } from "react";
import { Button, ButtonColor, ButtonSize, Spacing, Tag } from "@kentico/xperience-admin-components";
import { contextLabel } from "./compare";
import { ContextsPanel, type ContextChoices } from "./ContextsPanel";
import { returnFocus } from "./focus";
import { text } from "../text.ts";

interface VisitorRowProps {
  /** Unique prefix of the row's element ids. */
  readonly id: string;
  /** The text before the contexts, with its colon, e.g. "Visitor:". */
  readonly caption: string;
  /** The Change button's accessible name and the panel's headline, e.g. "Change the visitor for Baseline". */
  readonly changeLabel: string;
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
export const VisitorRow = ({ id, caption, changeLabel, contexts, removable = true, choices, onChange, onUseShared }: VisitorRowProps) => {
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
      <span id={`${id}-caption`} style={{ color: "var(--color-text-default-on-light)" }}>
        {caption}
      </span>
      {contexts.length === 0 ? (
        <span style={{ color: "var(--color-text-default-on-light)" }}>{text("lucenesuite.client.contexts.anonymous")}</span>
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
      <Button
        label={text("lucenesuite.client.contexts.change")}
        aria-label={changeLabel}
        size={ButtonSize.S}
        color={ButtonColor.Tertiary}
        buttonRef={changeButton}
        onClick={open}
      />
      {onUseShared && (
        <Button
          label={text("lucenesuite.client.contexts.useshared")}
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
        headline={changeLabel}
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
