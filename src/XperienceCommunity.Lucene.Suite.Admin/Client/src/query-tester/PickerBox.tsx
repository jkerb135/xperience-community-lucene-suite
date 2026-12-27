import type { ReactNode, RefObject } from "react";
import { Button, ButtonColor, ButtonSize, FormItemWrapper, Spacing, Tag } from "@kentico/xperience-admin-components";

/** One chosen value shown as a tag in a picker box. */
export interface PickerChip {
  /** Unique within the box. */
  readonly key: string;
  readonly label: string;
}

interface PickerBoxProps {
  /** Unique prefix of the box's element ids. */
  readonly id: string;
  /** The field label above the box, e.g. "Contact groups". */
  readonly label: string;
  /** The text of the button that opens the picker, e.g. "Select contact groups". */
  readonly selectLabel: string;
  readonly selectRef: RefObject<HTMLButtonElement>;
  readonly onSelect: () => void;
  /** Text shown before the chips, e.g. who the visitor is; omitted when empty. */
  readonly lead?: string;
  readonly chips: readonly PickerChip[];
  /** Shown instead of the chips when there are none, e.g. "In no contact group". */
  readonly emptyText: string;
  /** Removes one chip; absent when the chips belong elsewhere and cannot be removed here. */
  readonly onRemove?: (key: string) => void;
  /** Controls placed under the box, e.g. a button that goes back to shared values. */
  readonly children?: ReactNode;
}

/** A labeled dashed box, as Kentico's taxonomy field draws it: a button that opens a searchable picker, then the chosen values as removable tags. */
export const PickerBox = ({ id, label, selectLabel, selectRef, onSelect, lead, chips, emptyText, onRemove, children }: PickerBoxProps) => (
  <FormItemWrapper label={label} labelId={`${id}-label`}>
    <div
      role="group"
      aria-labelledby={`${id}-label`}
      style={{
        display: "flex",
        flexDirection: "column",
        alignItems: "flex-start",
        gap: Spacing.M,
        padding: Spacing.L,
        // Same border as the kit's dashed condition-builder box; the installed admin defines no border-radius token.
        border: `${Spacing.Micro} dashed var(--color-border-default)`,
        borderRadius: Spacing.S,
      }}
    >
      <Button label={selectLabel} size={ButtonSize.S} color={ButtonColor.Secondary} buttonRef={selectRef} onClick={onSelect} />
      <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.S, color: "var(--color-text-default-on-light)" }}>
        {lead && <span>{lead}</span>}
        {chips.length === 0 ? (
          <span style={{ color: "var(--color-text-low-emphasis)" }}>{emptyText}</span>
        ) : (
          <ul aria-labelledby={`${id}-label`} style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S, listStyle: "none", margin: 0, padding: 0 }}>
            {chips.map((chip) => (
              <li key={chip.key}>
                <Tag label={chip.label} onRemoveClick={onRemove ? () => onRemove(chip.key) : undefined} />
              </li>
            ))}
          </ul>
        )}
      </div>
    </div>
    {children && <div style={{ marginTop: Spacing.S }}>{children}</div>}
  </FormItemWrapper>
);
