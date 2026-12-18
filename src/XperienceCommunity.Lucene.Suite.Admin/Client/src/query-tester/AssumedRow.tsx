import { useRef, useState } from "react";
import { Button, ButtonColor, ButtonSize } from "@kentico/xperience-admin-components";
import { AssumePanel, type AssumeChoices } from "./AssumePanel";
import { assumedLabel, type AssumedCondition } from "./compare";
import { returnFocus } from "./focus";
import { PickerBox } from "./PickerBox";
import { text } from "../text.ts";

interface AssumedRowProps {
  /** Unique prefix of the row's element ids. */
  readonly id: string;
  /** The field label above the box, e.g. "Assumed conditions". */
  readonly caption: string;
  /** The picker panel's headline. */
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

/** The conditions a search's visitor is assumed to meet, in a picker box: the conditions as tags under a button that opens the Assume visitor panel. */
export const AssumedRow = ({ id, caption, changeLabel, assumed, removable = true, choices, onChange, onUseShared }: AssumedRowProps) => {
  const [editing, setEditing] = useState<readonly AssumedCondition[]>();
  const changeButton = useRef<HTMLButtonElement>(null);

  /** Focus goes to the select button after the panel closed or the focused control disappeared. */
  const focusChange = () => returnFocus(() => changeButton.current);

  return (
    <div>
      <PickerBox
        id={`${id}-assumed`}
        label={caption}
        selectLabel={text("lucenesuite.client.assume.change")}
        selectRef={changeButton}
        onSelect={() => {
          if (!choices.types) {
            choices.onLoadTypes();
          }
          setEditing(assumed);
        }}
        chips={assumed.map((condition, index) => ({ key: String(index), label: assumedLabel(condition, choices.types ?? []) }))}
        emptyText={text("lucenesuite.client.assume.none")}
        onRemove={
          removable
            ? (key) => {
                onChange(assumed.filter((_, i) => String(i) !== key));
                focusChange();
              }
            : undefined
        }
      >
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
      </PickerBox>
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
