import type { RefObject } from "react";
import { Button, ButtonColor, Spacing, Stack, TextArea } from "@kentico/xperience-admin-components";
import type { ChipNoun } from "./state";
import { text } from "../text.ts";

/** Props of {@link ChipTextMode}. */
export interface ChipTextModeProps {
  /** Wording of the label. */
  readonly noun: ChipNoun;
  /** The text, one entry per line. */
  readonly value: string;
  /** The first invalid line's message, shown under the text area. */
  readonly error?: string;
  /** Called with the new text on every change. */
  readonly onChange: (text: string) => void;
  /** Applies the text and returns to the list (unless a line is invalid). */
  readonly onBack: () => void;
  /** The text area, focused when the mode opens. */
  readonly textAreaRef: RefObject<HTMLTextAreaElement>;
}

/**
 * The list as plain text in a native text area, one entry per line, with the way back to the list.
 * @param props The text and callbacks.
 */
export const ChipTextMode = ({ noun, value, error, onChange, onBack, textAreaRef }: ChipTextModeProps) => (
  <Stack spacing={Spacing.S}>
    <TextArea
      label={noun === "word" ? text("lucenesuite.client.entries.textmode.word") : text("lucenesuite.client.entries.textmode.term")}
      value={value}
      minRows={8}
      maxRows={20}
      invalid={error !== undefined}
      validationMessage={error}
      textAreaRef={textAreaRef}
      onChange={(event) => onChange(event.target.value)}
    />
    <div>
      <Button label={text("lucenesuite.client.entries.backtolist")} icon="xp-arrow-left" color={ButtonColor.Tertiary} onClick={onBack} />
    </div>
  </Stack>
);
